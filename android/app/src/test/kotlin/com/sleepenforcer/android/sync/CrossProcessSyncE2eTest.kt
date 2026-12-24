package com.sleepenforcer.android.sync

import com.sleepenforcer.android.InMemoryPreferencesDataStore
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.sync.SyncFlags
import com.sleepenforcer.domain.work.WorkGuardSettings
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.BufferedReader
import java.io.BufferedWriter
import java.io.File
import java.io.InputStreamReader
import java.io.OutputStreamWriter
import java.nio.charset.StandardCharsets
import java.security.SecureRandom
import java.util.Base64
import java.util.concurrent.TimeUnit
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * Mandatory real cross-process C# <-> Kotlin Socket E2E gate (design.md §4.2).
 * Invoked via `tests/run-sync-e2e.ps1` passing `-DsyncE2eHostExe=<path>`.
 * Uses REAL Windows SyncCoordinator + LanSyncTransport + hidden SettingsForm
 * against REAL Android JVM SyncCoordinator + LanSyncTransport(context = null, allowLoopbackForTest = true).
 */
@OptIn(ExperimentalCoroutinesApi::class)
class CrossProcessSyncE2eTest {

    private class InMemoryAesGcmKeyVault : SyncKeyVault {
        private val secretKey: SecretKey = KeyGenerator.getInstance("AES").apply { init(256) }.generateKey()
        private val rng = SecureRandom()

        override fun wrap(masterKey: ByteArray): String {
            val iv = ByteArray(12).also { rng.nextBytes(it) }
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.ENCRYPT_MODE, secretKey, GCMParameterSpec(128, iv))
            val ct = cipher.doFinal(masterKey)
            return Base64.getEncoder().encodeToString(iv) + ":" + Base64.getEncoder().encodeToString(ct)
        }

        override fun unwrap(wrapped: String): ByteArray? {
            if (wrapped.isBlank()) return null
            val parts = wrapped.split(':')
            if (parts.size != 2) return null
            return runCatching {
                val iv = Base64.getDecoder().decode(parts[0])
                val ct = Base64.getDecoder().decode(parts[1])
                val cipher = Cipher.getInstance("AES/GCM/NoPadding")
                cipher.init(Cipher.DECRYPT_MODE, secretKey, GCMParameterSpec(128, iv))
                cipher.doFinal(ct)
            }.getOrNull()
        }
    }

    private class HostProcess(exePath: String) : AutoCloseable {
        private val process: Process = ProcessBuilder(exePath)
            .redirectErrorStream(false)
            .start()
        private val reader = BufferedReader(InputStreamReader(process.inputStream, StandardCharsets.UTF_8))
        private val writer = BufferedWriter(OutputStreamWriter(process.outputStream, StandardCharsets.UTF_8))
        val port: Int

        init {
            val ready = reader.readLine() ?: error("SyncE2eHost exited before READY")
            assertTrue("Expected READY line, got: $ready", ready.startsWith("READY port="))
            port = ready.substringAfter("READY port=").trim().toInt()
        }

        fun send(cmd: String): Map<String, String> {
            writer.write(cmd)
            writer.newLine()
            writer.flush()
            val line = reader.readLine() ?: error("SyncE2eHost EOF on command: $cmd")
            assertTrue("Host returned error for '$cmd': $line", line.startsWith("OK"))
            val map = LinkedHashMap<String, String>()
            val tokens = line.removePrefix("OK").trim().split(' ').filter { it.isNotBlank() }
            for (t in tokens) {
                val eq = t.indexOf('=')
                if (eq > 0) {
                    map[t.substring(0, eq)] = t.substring(eq + 1)
                }
            }
            return map
        }

        override fun close() {
            runCatching {
                writer.write("QUIT")
                writer.newLine()
                writer.flush()
            }
            if (!process.waitFor(3, TimeUnit.SECONDS)) {
                process.destroyForcibly()
            }
        }
    }

    private fun resolveHostExe(): String {
        val prop = System.getProperty("syncE2eHostExe").orEmpty().ifBlank {
            System.getenv("SYNC_E2E_HOST_EXE").orEmpty()
        }.trim()
        assumeTrue("Skipping cross-process E2E because syncE2eHostExe / SYNC_E2E_HOST_EXE was not provided", prop.isNotEmpty() && File(prop).isFile)
        return prop
    }

    private fun createAndroidCoordinator(
        scope: TestScope,
        onSleepUpdate: (SleepSettings) -> Unit,
        onWorkUpdate: (WorkGuardSettings) -> Unit,
        sleepProvider: () -> SleepSettings,
        workProvider: () -> WorkGuardSettings,
        activeLockEndProvider: () -> Long = { 0L },
        alignedEndConsumer: (Long) -> Unit = {},
        nowMsProvider: () -> Long = { System.currentTimeMillis() }
    ): Pair<SettingsRepository, SyncCoordinator> {
        val repo = SettingsRepository(InMemoryPreferencesDataStore())
        val transport = LanSyncTransport(context = null, allowLoopbackForTest = true)
        val coordinator = SyncCoordinator(
            syncStore = repo,
            keyVault = InMemoryAesGcmKeyVault(),
            transport = transport,
            scope = scope,
            nowMsProvider = nowMsProvider,
            foregroundPollIntervalMs = 0L
        )
        coordinator.setCallbacks(
            SyncCallbacks(
                currentSleepSettings = sleepProvider,
                onApplySyncedSleepSettings = onSleepUpdate,
                currentWorkSettings = workProvider,
                onApplySyncedWorkSettings = onWorkUpdate,
                activeScheduledLockEndMs = activeLockEndProvider,
                onAlignedLockEndChanged = alignedEndConsumer,
                onRemoteActivityReset = { _ -> }
            )
        )
        return repo to coordinator
    }

    @Test(timeout = 60_000L)
    fun scenarios1To6_realCrossProcessWindowsAndAndroidSocketE2e() = runTest {
        val hostExe = resolveHostExe()
        HostProcess(hostExe).use { host ->
            var androidSleep = SleepSettings(
                scheduleEnabled = true,
                startHour = 1,
                startMinute = 30,
                durationMinutes = 60,
                musicVolumePercent = 60,
                reminderMode = ReminderMode.AudioOnly,
                autoMuteOnLock = false
            )
            var androidWork = WorkGuardSettings(
                enabled = true,
                eyeIntervalMinutes = 25,
                eyeDurationSeconds = 40,
                sedentaryMultiplier = 2,
                sedentaryBreakMinutes = 5
            )
            var androidAlignedEnd = 0L

            val (repo, android) = createAndroidCoordinator(
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                onSleepUpdate = { androidSleep = it },
                onWorkUpdate = { androidWork = it },
                sleepProvider = { androidSleep },
                workProvider = { androidWork },
                alignedEndConsumer = { androidAlignedEnd = it }
            )
            android.initialize()
            try {

            // === Scenario 1 & 2: Real QR pairing + 0 vs 0 convergence + 3.5s stability (ZERO Offline flashes) ===
            val pairInfo = host.send("START_PAIRING")
            val qrUri = pairInfo["qr"] ?: error("Missing QR URI")
            val pairOutcome = android.pairByQrUri(qrUri)
            assertTrue("QR pairing must succeed: $pairOutcome", pairOutcome is SyncPairOutcome.Success)

            // Wait 3.5s across multiple short-lived sync rounds (mimics 5s/1s polling & short-lived EOFs)
            // Keep offlineFlashes tracking uninterrupted from PairingCompleted so pairing-socket EOF is also audited!
            repeat(4) {
                Thread.sleep(900)
                val snap = android.triggerImmediateSync()
                assertEquals("Android must remain Connected", SyncConnectionState.Connected, snap.connectionState)
                assertTrue("Expected synced-just-now message, got: ${snap.statusMessage}", snap.statusMessage.contains("剛才同步"))
            }

            val afterPairHost = host.send("GET_STATE")
            assertEquals("Windows must remain Connected", "Connected", afterPairHost["state"])
            assertEquals("Windows must have ZERO Offline flashes after pairing & short EOFs", "0", afterPairHost["offlineFlashes"])
            assertEquals("0 vs 0: Windows 02:00 must win", 2, androidSleep.startHour)
            assertEquals("0 vs 0: Windows 02:00 minute must win", 0, androidSleep.startMinute)
            val winNightTs = afterPairHost["nightTs"]!!.toLong()
            assertTrue("0 vs 0: Windows must stamp non-zero nightUpdatedAtMs", winNightTs > 0L)
            assertEquals("0 vs 0: Android must converge to identical nightUpdatedAtMs", winNightTs, repo.getSyncSettings().nightUpdatedAtMs)
            assertTrue("Windows LastSyncUtc must be persisted", afterPairHost["lastSync"] != "-")

            // === Scenario 3: Bidirectional sync + hidden Windows SettingsForm control refresh ===
            val t1 = System.currentTimeMillis() + 5_000L
            host.send("SET_NIGHT 1 45 90 $t1")
            val pullSnap = android.triggerImmediateSync()
            assertEquals(SyncConnectionState.Connected, pullSnap.connectionState)
            assertEquals("Android must receive Windows 01:45 hour", 1, androidSleep.startHour)
            assertEquals("Android must receive Windows 01:45 minute", 45, androidSleep.startMinute)
            assertEquals("Android must receive Windows 90m duration", 90, androidSleep.durationMinutes)
            val lastSyncAfterPull = pullSnap.lastSyncEpochMs
            assertTrue("Android lastSyncEpochMs must advance", lastSyncAfterPull > 0L)

            // Android modifies night schedule -> 01:30 / 60 and eyeIntervalMinutes -> 30
            androidSleep = androidSleep.copy(startHour = 1, startMinute = 30, durationMinutes = 60)
            androidWork = androidWork.copy(eyeIntervalMinutes = 30)
            val t2 = t1 + 5_000L
            val curSync = repo.getSyncSettings()
            repo.saveSyncSettings(
                curSync.copy(
                    nightUpdatedAtMs = t2,
                    nightSourceDeviceId = curSync.deviceId,
                    workUpdatedAtMs = t2,
                    workSourceDeviceId = curSync.deviceId
                )
            )
            val pushSnap = android.triggerImmediateSync()
            assertEquals(SyncConnectionState.Connected, pushSnap.connectionState)

            val afterAndroidPush = host.send("GET_STATE")
            assertEquals("Windows backing start must be 01:30", "01:30", afterAndroidPush["start"])
            assertEquals("Windows backing dur must be 60", "60", afterAndroidPush["dur"])
            assertEquals("Windows backing eyeInt must be 30", "30", afterAndroidPush["eyeInt"])
            assertEquals("SettingsForm must stay strictly hidden", "false", afterAndroidPush["formVisible"])
            assertEquals("Hidden SettingsForm control MUST refresh to 01:30", "01:30", afterAndroidPush["formStart"])
            assertEquals("Hidden SettingsForm control MUST refresh duration to 60", "60", afterAndroidPush["formDur"])
            assertEquals("Hidden SettingsForm control MUST refresh eyeInterval to 30", "30", afterAndroidPush["formEyeInt"])

            // === Scenario 4: Unchecked category isolation ===
            android.updateSyncFlags(SyncFlags(night = true, audio = false, work = true, activity = true))
            val t3 = t2 + 5_000L
            host.send("SET_AUDIO AudioOnly 25 true $t3")
            host.send("SET_WORK true 35 40 2 5 $t3")
            val isoSnap = android.triggerImmediateSync()
            assertEquals(SyncConnectionState.Connected, isoSnap.connectionState)
            assertEquals("Unchecked audio MUST NOT be overwritten", 60, androidSleep.musicVolumePercent)
            assertEquals("Checked work MUST still update", 35, androidWork.eyeIntervalMinutes)

            // === Scenario 5: Night lock anti-regret in single StateExchange frame ===
            val activeEndMs = System.currentTimeMillis() + 3_600_000L
            host.send("SET_ACTIVE_LOCK $activeEndMs")
            androidSleep = androidSleep.copy(scheduleEnabled = false, startHour = 4, startMinute = 0)
            val t4 = t3 + 5_000L
            val s4 = repo.getSyncSettings()
            repo.saveSyncSettings(s4.copy(nightUpdatedAtMs = t4, nightSourceDeviceId = s4.deviceId))
            val antiRegretSnap = android.triggerImmediateSync()
            assertEquals(SyncConnectionState.Connected, antiRegretSnap.connectionState)
            val afterAntiRegret = host.send("GET_STATE")
            assertEquals("Windows active lock must reject downgrade", "01:30", afterAntiRegret["start"])
            assertEquals("Windows single frame must report rejectedNightLockActive=true", "true", afterAntiRegret["rejected"])
            assertEquals("Windows must store rejected downgrade in deferredNightSchedule", "true", afterAntiRegret["deferred"])
            assertEquals("Android status must report night lock aligned", SyncCoordinator.MSG_NIGHT_LOCK_ALIGNED, antiRegretSnap.statusMessage)
            assertTrue("Android must align lock end time", androidAlignedEnd >= activeEndMs - 5_000L)
            host.send("SET_ACTIVE_LOCK 0")

            // === Scenario 6: 45s liveness window + STOP_LISTENER zero false sync ===
            val s44 = host.send("ADVANCE_CLOCK 44")
            assertEquals("Windows at +44s MUST stay Connected", "Connected", s44["state"])
            val s46 = host.send("ADVANCE_CLOCK 2")
            assertEquals("Windows at +46s MUST transition to Offline", "Offline", s46["state"])

            val lastSyncBeforeDisconnect = android.statusSnapshot.value.lastSyncEpochMs
            host.send("STOP_LISTENER")
            val offlineSnap = android.triggerImmediateSync()
            assertEquals("Android after disconnect MUST go Offline", SyncConnectionState.Offline, offlineSnap.connectionState)
            assertFalse("Offline status MUST NOT claim synced just now", offlineSnap.statusMessage.contains("剛才同步"))
            assertEquals("Offline failure MUST NOT advance lastSyncEpochMs", lastSyncBeforeDisconnect, offlineSnap.lastSyncEpochMs)
            } finally {
                android.dispose()
            }
        }
    }
}
