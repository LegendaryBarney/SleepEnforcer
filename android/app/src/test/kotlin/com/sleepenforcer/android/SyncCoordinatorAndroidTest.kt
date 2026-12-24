package com.sleepenforcer.android

import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.sync.AndroidKeystoreSyncKeyVault
import com.sleepenforcer.android.sync.LanSyncTransport
import com.sleepenforcer.android.sync.SyncCallbacks
import com.sleepenforcer.android.sync.SyncConnectionState
import com.sleepenforcer.android.sync.SyncCoordinator
import com.sleepenforcer.android.sync.SyncKeyVault
import com.sleepenforcer.android.sync.SyncPairOutcome
import com.sleepenforcer.android.sync.SyncTransportErrorKind
import com.sleepenforcer.android.work.CoarseLocationBackend
import com.sleepenforcer.android.work.StepSensorBackend
import com.sleepenforcer.android.work.WorkGuardSensors
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.sync.ActivityResetPayload
import com.sleepenforcer.domain.sync.ActivityResetReason
import com.sleepenforcer.domain.sync.AudioPrefsPayload
import com.sleepenforcer.domain.sync.DayOfWeekMask
import com.sleepenforcer.domain.sync.NightSchedulePayload
import com.sleepenforcer.domain.sync.PairInitRespPayload
import com.sleepenforcer.domain.sync.PairInitType
import com.sleepenforcer.domain.sync.PairResponsePayload
import com.sleepenforcer.domain.sync.PingPongPayload
import com.sleepenforcer.domain.sync.ReplayNonceCache
import com.sleepenforcer.domain.sync.Ses1DecodeResult
import com.sleepenforcer.domain.sync.StatePayload
import com.sleepenforcer.domain.sync.SyncAckPayload
import com.sleepenforcer.domain.sync.SyncCrypto
import com.sleepenforcer.domain.sync.SyncFlags
import com.sleepenforcer.domain.sync.SyncJsonCodec
import com.sleepenforcer.domain.sync.SyncJsonResult
import com.sleepenforcer.domain.sync.SyncMsgType
import com.sleepenforcer.domain.sync.SyncProtocol
import com.sleepenforcer.domain.work.WorkGuardSettings
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.EOFException
import java.io.InputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.ServerSocket
import java.security.SecureRandom
import java.security.interfaces.ECPublicKey
import java.time.LocalDateTime
import java.time.ZoneId
import java.util.Base64
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong
import java.util.concurrent.atomic.AtomicReference
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import kotlin.concurrent.thread

@OptIn(ExperimentalCoroutinesApi::class)
class SyncCoordinatorAndroidTest {

    @Test
    fun keyVaultRoundTripAndKeystoreInvalidInputReturnsNull() {
        val vault = FakeAesGcmKeyVault()
        val key = SyncCrypto.randomBytes(SyncCrypto.KEY_BYTES)
        val wrapped = vault.wrap(key)

        assertTrue("Wrapped format must be ivB64:cipherB64", wrapped.contains(':'))
        assertArrayEquals(key, vault.unwrap(wrapped))
        assertNull(vault.unwrap(""))
        assertNull(vault.unwrap("no-colon"))
        assertNull(vault.unwrap("bad:data:extra"))
        assertNull(vault.unwrap("AAAA:BBBB"))

        // AndroidKeystoreSyncKeyVault 在 JVM 無 provider 時遇非法輸入須安全回傳 null 不閃退
        val realVault = AndroidKeystoreSyncKeyVault()
        assertNull(realVault.unwrap(""))
        assertNull(realVault.unwrap("not-valid"))
    }

    @Test
    fun qrPairingAndInitialStateExchangeViaLoopbackMatchSharedMasterKeyAndRespectIntersection() = runTest {
        val fixedNowMs = 1_766_323_200_000L
        val tempPairKey = SyncCrypto.randomBytes(32)
        val sessionIdHex = "a1b2c3d4e5f60708"
        val hostFlags = SyncFlags(night = true, audio = true, work = true, activity = true)
        val hostState = StatePayload(
            deviceId = "win-host-0001",
            deviceName = "BARNEY-PC",
            sentAtMs = fixedNowMs,
            flags = hostFlags,
            activeScheduledLockEndMs = 0L,
            nightSchedule = NightSchedulePayload(
                updatedAtMs = fixedNowMs - 1000L,
                sourceDeviceId = "win-host-0001",
                scheduleEnabled = true,
                startHour = 1,
                startMinute = 0,
                durationMinutes = 60,
                enabledDaysMask = DayOfWeekMask.EVERY_DAY,
                preWarningMinutes = 5,
                reminderMessage = "電腦同步來的標語"
            ),
            audioPrefs = AudioPrefsPayload(
                updatedAtMs = fixedNowMs - 1000L,
                sourceDeviceId = "win-host-0001",
                reminderMode = ReminderMode.NotificationOnly.name,
                musicVolumePercent = 90,
                autoMuteOnLock = false
            )
        )

        val server = LoopbackMockWindowsServer(
            sessionIdHex = sessionIdHex,
            pairSecretBytes = tempPairKey.copyOf(),
            hostFlags = hostFlags,
            hostStateProvider = { hostState },
            nowMsProvider = { fixedNowMs }
        )
        server.start()
        try {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            // 本機故意取消勾選 audio，驗證嚴格交集原則（audioPrefs 不可被覆蓋）
            repo.saveSyncSettings(
                repo.getSyncSettings().copy(
                    flags = SyncFlags(night = true, audio = false, work = true, activity = true)
                )
            )
            val vault = FakeAesGcmKeyVault()
            val transport = LanSyncTransport(allowLoopbackForTest = true)
            var currentSleep = SleepSettings(
                reminderMode = ReminderMode.AudioOnly,
                musicVolumePercent = 55,
                autoMuteOnLock = true
            )
            var appliedSleep: SleepSettings? = null
            val coordinator = SyncCoordinator(
                syncStore = repo,
                keyVault = vault,
                transport = transport,
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                nowMsProvider = { fixedNowMs },
                foregroundPollIntervalMs = 0L
            )
            coordinator.setCallbacks(
                SyncCallbacks(
                    currentSleepSettings = { currentSleep },
                    onApplySyncedSleepSettings = {
                        currentSleep = it
                        appliedSleep = it
                    }
                )
            )

            val tempKeyB64 = SyncCrypto.encodeBase64UrlNoPad(tempPairKey)
            val expiresSec = (fixedNowMs / 1000L) + 300L
            val qrUri = "SE1|127.0.0.1|${server.tcpPort}|$sessionIdHex|$tempKeyB64|$expiresSec"

            val outcome = coordinator.pairByQrUri(qrUri)
            assertTrue("Expected QR pairing success, got $outcome", outcome is SyncPairOutcome.Success)

            // 驗證雙端衍生之永久 masterKey 完全一致
            val clientMasterKey = vault.unwrap(repo.loadWrappedMasterKey())
            assertNotNull(clientMasterKey)
            assertArrayEquals(server.derivedMasterKey.get(), clientMasterKey)

            // 驗證已連線與狀態對齊
            val snap = coordinator.statusSnapshot.value
            assertTrue(snap.paired)
            assertEquals(SyncConnectionState.Connected, snap.connectionState)
            assertEquals("BARNEY-PC", snap.peerDeviceName)

            // 驗證嚴格交集原則：night 已同步，audio 未被覆蓋！
            assertNotNull(appliedSleep)
            assertEquals(1, appliedSleep!!.startHour)
            assertEquals(0, appliedSleep!!.startMinute)
            assertEquals("電腦同步來的標語", appliedSleep!!.reminderMessage)
            assertEquals(ReminderMode.AudioOnly, appliedSleep!!.reminderMode)
            assertEquals(55, appliedSleep!!.musicVolumePercent)
            assertTrue(appliedSleep!!.autoMuteOnLock)

            // 驗證防回音風暴：主機只收到 1 筆 PairRequest 與 1 筆 StateExchange，絕無重複回播 SyncDelta
            assertEquals(
                listOf(SyncMsgType.PairRequest, SyncMsgType.StateExchange),
                server.receivedMsgTypes.toList()
            )
        } finally {
            server.close()
        }
    }

    @Test
    fun pinPairingNormalizesSpacesAndRejectsNonPrivateIp() = runTest {
        val fixedNowMs = 1_766_323_200_000L
        val pin6 = "482913"
        val server = LoopbackMockWindowsServer(
            sessionIdHex = "0102030405060708",
            pairSecretBytes = pin6.toByteArray(Charsets.UTF_8),
            hostFlags = SyncFlags(),
            hostStateProvider = {
                StatePayload("win-host", "PC", fixedNowMs, SyncFlags())
            },
            nowMsProvider = { fixedNowMs }
        )
        server.start()
        try {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val vault = FakeAesGcmKeyVault()
            val coordinator = SyncCoordinator(
                syncStore = repo,
                keyVault = vault,
                transport = LanSyncTransport(allowLoopbackForTest = true),
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                nowMsProvider = { fixedNowMs },
                foregroundPollIntervalMs = 0L
            )

            // 公網 IP 必遭拒絕
            val publicFail = coordinator.pairByPin("8.8.8.8", 47821, "482 913")
            assertTrue(publicFail is SyncPairOutcome.Failure)
            assertEquals(
                SyncTransportErrorKind.NonPrivateIp,
                (publicFail as SyncPairOutcome.Failure).errorKind
            )

            // 含空白之 6 位 PIN 碼配對成功
            val pinOk = coordinator.pairByPin("127.0.0.1", server.tcpPort, "482 913")
            assertTrue("Expected PIN pairing success, got $pinOk", pinOk is SyncPairOutcome.Success)
            assertArrayEquals(server.derivedMasterKey.get(), vault.unwrap(repo.loadWrappedMasterKey()))
        } finally {
            server.close()
        }
    }

    @Test
    fun udpProbeFallbackDiscoversNewPortWhenCachedPortIsStale() = runTest {
        val fixedNowMs = 1_766_323_200_000L
        val masterKey = SyncCrypto.randomBytes(32)
        val macKey = SyncCrypto.deriveSessionKeys(masterKey).macKey

        val tcpServer = LoopbackMockWindowsServer(
            sessionIdHex = "0102030405060708",
            pairSecretBytes = "123456".toByteArray(Charsets.UTF_8),
            hostFlags = SyncFlags(),
            hostStateProvider = {
                StatePayload("win-host", "PC", fixedNowMs, SyncFlags())
            },
            nowMsProvider = { fixedNowMs },
            preSharedMasterKey = masterKey
        )
        tcpServer.start()

        val udpSocket = DatagramSocket(0, InetAddress.getByName("127.0.0.1"))
        val udpRunning = AtomicBoolean(true)
        val udpResponder = thread(isDaemon = true) {
            val buf = ByteArray(64)
            while (udpRunning.get()) {
                try {
                    val pkt = DatagramPacket(buf, buf.size)
                    udpSocket.receive(pkt)
                    val data = pkt.data.copyOfRange(pkt.offset, pkt.offset + pkt.length)
                    val decoded = SyncProtocol.decodeUdpDiscovery(data, macKey, SyncProtocol.MAGIC_SEP1)
                    if (decoded != null) {
                        val beacon = SyncProtocol.encodeUdpBeacon(macKey, tcpServer.tcpPort)
                        udpSocket.send(DatagramPacket(beacon, beacon.size, pkt.address, pkt.port))
                    }
                } catch (_: Exception) {
                    break
                }
            }
        }

        try {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val vault = FakeAesGcmKeyVault()
            repo.saveWrappedMasterKey(vault.wrap(masterKey))
            // 故意寫入失效的舊埠號 59999，迫使觸發 UDP SEP1 -> SEB1 探針
            repo.saveSyncSettings(
                repo.getSyncSettings().copy(
                    deviceId = "android-01",
                    deviceName = "S24",
                    paired = true,
                    peerDeviceId = "win-host",
                    peerDeviceName = "PC",
                    peerLastIp = "127.0.0.1",
                    peerLastPort = 59999
                )
            )
            val coordinator = SyncCoordinator(
                syncStore = repo,
                keyVault = vault,
                transport = LanSyncTransport(
                    allowLoopbackForTest = true,
                    udpPort = udpSocket.localPort,
                    connectTimeoutMs = 300,
                    udpTimeoutMs = 1500
                ),
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                nowMsProvider = { fixedNowMs },
                foregroundPollIntervalMs = 0L
            )

            val snap = coordinator.triggerImmediateSync()
            assertEquals(SyncConnectionState.Connected, snap.connectionState)
            assertEquals("127.0.0.1", repo.getSyncSettings().peerLastIp)
            assertEquals(tcpServer.tcpPort, repo.getSyncSettings().peerLastPort)
        } finally {
            udpRunning.set(false)
            udpSocket.close()
            udpResponder.join(500)
            tcpServer.close()
        }
    }

    @Test
    fun antiRegretDefersWeakeningScheduleDuringNightLockAndTestLockNeverSendsLockAlign() = runTest {
        val zone = ZoneId.of("UTC")
        val lockStart = LocalDateTime.of(2026, 12, 22, 1, 0, 0)
        val lockEnd = lockStart.plusHours(1)
        val nowMs = lockStart.plusMinutes(10).atZone(zone).toInstant().toEpochMilli()
        val lockEndMs = lockEnd.atZone(zone).toInstant().toEpochMilli()

        val masterKey = SyncCrypto.randomBytes(32)
        val server = LoopbackMockWindowsServer(
            sessionIdHex = "0102030405060708",
            pairSecretBytes = "123456".toByteArray(Charsets.UTF_8),
            hostFlags = SyncFlags(),
            hostStateProvider = { StatePayload("win-host", "PC", nowMs, SyncFlags()) },
            nowMsProvider = { nowMs },
            preSharedMasterKey = masterKey
        )
        server.start()

        try {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val vault = FakeAesGcmKeyVault()
            repo.saveWrappedMasterKey(vault.wrap(masterKey))
            repo.saveSyncSettings(
                repo.getSyncSettings().copy(
                    deviceId = "android-01",
                    deviceName = "S24",
                    paired = true,
                    peerDeviceId = "win-host",
                    peerDeviceName = "PC",
                    peerLastIp = "127.0.0.1",
                    peerLastPort = server.tcpPort,
                    flags = SyncFlags()
                )
            )

            var currentSleep = SleepSettings(
                scheduleEnabled = true,
                startHour = 1,
                startMinute = 0,
                durationMinutes = 60
            )
            var currentLockEndMs = lockEndMs
            val nowRef = AtomicLong(nowMs)

            val coordinator = SyncCoordinator(
                syncStore = repo,
                keyVault = vault,
                transport = LanSyncTransport(allowLoopbackForTest = true),
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                nowMsProvider = { nowRef.get() },
                zoneIdProvider = { zone },
                foregroundPollIntervalMs = 0L
            )
            coordinator.setCallbacks(
                SyncCallbacks(
                    currentSleepSettings = { currentSleep },
                    activeScheduledLockEndMs = { currentLockEndMs },
                    onApplySyncedSleepSettings = { currentSleep = it }
                )
            )

            // 1. 收到遠端嘗試停用夜間守護 -> 防反悔拒絕立即套用，暫存至 deferredNightSchedule，僅回 SyncAck
            val incomingWeaken = StatePayload(
                deviceId = "win-host",
                deviceName = "PC",
                sentAtMs = nowMs,
                flags = SyncFlags(),
                nightSchedule = NightSchedulePayload(
                    updatedAtMs = nowMs + 1000L,
                    sourceDeviceId = "win-host",
                    scheduleEnabled = false,
                    startHour = 3,
                    startMinute = 0,
                    durationMinutes = 30,
                    enabledDaysMask = DayOfWeekMask.EVERY_DAY,
                    preWarningMinutes = 5,
                    reminderMessage = "想提前關閉"
                )
            )
            val reply = coordinator.handleIncomingFrame(
                SyncMsgType.SyncDelta,
                SyncJsonCodec.encodeState(incomingWeaken),
                nowMs
            )
            assertNotNull(reply)
            assertEquals(SyncMsgType.SyncAck, reply!!.first)
            val ack = (SyncJsonCodec.decodeSyncAck(reply.second) as SyncJsonResult.Success).value
            assertTrue(ack.rejectedNightLockActive)
            assertEquals(lockEndMs, ack.activeScheduledLockEndMs)
            assertTrue("Must not disable during active night lock", currentSleep.scheduleEnabled)
            assertNotNull(repo.getSyncSettings().deferredNightSchedule)

            // 2. TestLock 絕不廣播 LockAlign！
            val sentForTestLock = coordinator.notifyNightLockStateChanged(
                isScheduledLock = false,
                isTestLock = true,
                activeLockEndEpochMs = nowMs + 15_000L,
                reminderMessage = "測試鎖",
                windowRange = "01:00 – 02:00"
            )
            assertFalse(sentForTestLock)
            assertTrue(server.receivedMsgTypes.isEmpty())

            // 3. 正式排程鎖定會廣播 LockAlign
            val sentForScheduled = coordinator.notifyNightLockStateChanged(
                isScheduledLock = true,
                isTestLock = false,
                activeLockEndEpochMs = lockEndMs,
                reminderMessage = "正式鎖",
                windowRange = "01:00 – 02:00"
            )
            assertTrue(sentForScheduled)
            assertTrue("Expected LockAlign frame to arrive at mock server", server.awaitReceivedMsgCount(1))
            assertEquals(listOf(SyncMsgType.LockAlign), server.receivedMsgTypes.toList())

            // 4. 鎖定自然結束後，延遲之排程自動套用
            currentLockEndMs = 0L
            nowRef.set(lockEndMs + 1000L)
            assertTrue(coordinator.applyDeferredNightIfReady(0L))
            assertFalse(currentSleep.scheduleEnabled)
            assertNull(repo.getSyncSettings().deferredNightSchedule)
        } finally {
            server.close()
        }
    }

    @Test
    fun activityResetDeduplicatesAndClockSkewSurfacesFriendlyMessage() = runTest {
        val nowMs = 1_766_323_200_000L
        val masterKey = SyncCrypto.randomBytes(32)
        val server = LoopbackMockWindowsServer(
            sessionIdHex = "0102030405060708",
            pairSecretBytes = "123456".toByteArray(Charsets.UTF_8),
            hostFlags = SyncFlags(),
            hostStateProvider = { StatePayload("win-host", "PC", nowMs + 600_000L, SyncFlags()) },
            nowMsProvider = { nowMs + 600_000L }, // 模擬電腦時間快 10 分鐘（回應封包帶 +10 分鐘時間戳）
            incomingVerifyNowMsProvider = { nowMs }, // 讓模擬主機完成解包並回傳偏移回應以驗證 Android 端偵測
            preSharedMasterKey = masterKey
        )
        server.start()
        try {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val vault = FakeAesGcmKeyVault()
            repo.saveWrappedMasterKey(vault.wrap(masterKey))
            repo.saveSyncSettings(
                repo.getSyncSettings().copy(
                    deviceId = "android-01",
                    deviceName = "S24",
                    paired = true,
                    peerDeviceId = "win-host",
                    peerDeviceName = "PC",
                    peerLastIp = "127.0.0.1",
                    peerLastPort = server.tcpPort,
                    flags = SyncFlags(activity = true)
                )
            )
            val resetEvents = mutableListOf<ActivityResetReason>()
            val coordinator = SyncCoordinator(
                syncStore = repo,
                keyVault = vault,
                transport = LanSyncTransport(allowLoopbackForTest = true),
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                nowMsProvider = { nowMs },
                foregroundPollIntervalMs = 0L
            )
            coordinator.setCallbacks(
                SyncCallbacks(onRemoteActivityReset = { resetEvents.add(it) })
            )

            // ActivityReset 去重
            val resetJson = SyncJsonCodec.encodeActivityReset(
                ActivityResetPayload("win-host", "evt-1", "pc_idle", nowMs, SyncFlags(activity = true))
            )
            coordinator.handleIncomingFrame(SyncMsgType.ActivityReset, resetJson, nowMs)
            coordinator.handleIncomingFrame(SyncMsgType.ActivityReset, resetJson, nowMs)
            assertEquals(listOf(ActivityResetReason.PcIdle), resetEvents)

            // 時鐘偏差 > 5 分鐘顯示友善錯誤訊息
            val snap = coordinator.triggerImmediateSync()
            assertEquals(SyncConnectionState.ClockSkewError, snap.connectionState)
            assertEquals(SyncCoordinator.MSG_CLOCK_SKEW, snap.lastErrorMessage)
        } finally {
            server.close()
        }
    }

    @Test
    fun workGuardSensorsNeverTouchLocationManagerWhenDisabledAndDegradeSafely() {
        val fakeStep = FakeStepBackend(available = true)
        val fakeLoc = FakeLocationBackend()
        val nowMs = AtomicLong(1_000_000L)
        val detectedReasons = mutableListOf<ActivityResetReason>()

        // 1. 關閉定位開關（預設）即使已授權，也絕不呼叫 locationBackend.start()
        val sensors = WorkGuardSensors(
            stepBackend = fakeStep,
            locationBackend = fakeLoc,
            activityPermissionProvider = { true },
            coarseLocationPermissionProvider = { true },
            nowMsProvider = { nowMs.get() },
            onActiveMoveDetected = { detectedReasons.add(it) }
        )

        val disabledLocSettings = WorkGuardSettings(
            enabled = true,
            stepDetectionEnabled = true,
            stepThreshold = 30,
            locationMoveEnabled = false
        )
        sensors.syncWithState(disabledLocSettings, shouldMonitor = true)
        assertEquals(1, fakeStep.startCalls)
        assertEquals("LocationManager must NEVER be started when locationMoveEnabled=false", 0, fakeLoc.startCalls)

        // 步數達標觸發 steps 重置
        fakeStep.emit(100L)
        nowMs.addAndGet(10_000L)
        fakeStep.emit(135L)
        assertEquals(listOf(ActivityResetReason.Steps), detectedReasons)

        // 2. 開啟定位且已授權 -> 使用約略定位，位移 >= 50m 觸發 location 重置
        val enabledLocSettings = disabledLocSettings.copy(locationMoveEnabled = true)
        sensors.syncWithState(enabledLocSettings, shouldMonitor = true)
        assertEquals(1, fakeLoc.startCalls)
        fakeLoc.emit(25.0330, 121.5654)
        nowMs.addAndGet(120_000L)
        fakeLoc.emit(25.0340, 121.5654) // 約 111 公尺
        assertEquals(listOf(ActivityResetReason.Steps, ActivityResetReason.Location), detectedReasons)

        // 3. 關屏停止 -> 兩組感測器皆立即解除註冊
        sensors.stopAll()
        assertEquals(1, fakeStep.stopCalls)
        assertEquals(1, fakeLoc.stopCalls)

        // 4. 未授權任何感測器權限 -> 絕不崩潰且不啟動監聽
        val deniedSensors = WorkGuardSensors(
            stepBackend = FakeStepBackend(available = true),
            locationBackend = FakeLocationBackend(),
            activityPermissionProvider = { false },
            coarseLocationPermissionProvider = { false },
            onActiveMoveDetected = {}
        )
        val status = deniedSensors.syncWithState(WorkGuardSettings(enabled = true, locationMoveEnabled = true), true)
        assertFalse(status.stepTrackingActive)
        assertFalse(status.locationTrackingActive)
    }

    @Test
    fun permissionSnapshotOptionalFieldsDefaultFalseAndPreserve6CoreItems() {
        val snap = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = true,
            notificationGranted = false,
            exactAlarmGranted = false,
            batteryOptimizationIgnored = false
        )
        assertTrue(snap.hasAllRequiredPermissions)
        assertEquals(6, snap.items.size)
        assertFalse(snap.cameraGranted)
        assertFalse(snap.activityRecognitionGranted)
        assertFalse(snap.coarseLocationGranted)
    }

    @Test
    fun legacySyncAckNeverUpdatesLastSyncOrClaimsJustSyncedAndAlignsActiveLock() = runTest {
        assertEquals(5_000L, SyncCoordinator.FOREGROUND_POLL_INTERVAL_MS)
        assertEquals(15_000L, SyncCoordinator.BACKGROUND_WIFI_POLL_INTERVAL_MS)

        val nowMs = 1_766_548_000_000L
        val priorSyncMs = nowMs - 120_000L
        val lockEndMs = nowMs + 3_600_000L
        val masterKey = SyncCrypto.randomBytes(32)
        val replyAckRef = AtomicReference(
            SyncAckPayload(
                deviceId = "win-host-0001",
                acceptedCategories = emptyList(),
                rejectedNightLockActive = false,
                activeScheduledLockEndMs = 0L
            )
        )
        val server = LoopbackMockWindowsServer(
            sessionIdHex = "0102030405060708",
            pairSecretBytes = "123456".toByteArray(Charsets.UTF_8),
            hostFlags = SyncFlags(),
            hostStateProvider = { StatePayload("win-host-0001", "PC", nowMs, SyncFlags()) },
            nowMsProvider = { nowMs },
            preSharedMasterKey = masterKey,
            stateExchangeReplyProvider = {
                SyncMsgType.SyncAck to SyncJsonCodec.encodeSyncAck(replyAckRef.get())
            }
        )
        server.start()
        try {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val vault = FakeAesGcmKeyVault()
            repo.saveWrappedMasterKey(vault.wrap(masterKey))
            repo.saveSyncSettings(
                repo.getSyncSettings().copy(
                    deviceId = "android-01",
                    deviceName = "S24",
                    paired = true,
                    peerDeviceId = "win-host-0001",
                    peerDeviceName = "PC",
                    peerLastIp = "127.0.0.1",
                    peerLastPort = server.tcpPort,
                    lastSyncEpochMs = priorSyncMs
                )
            )
            val alignedEnds = mutableListOf<Long>()
            val coordinator = SyncCoordinator(
                syncStore = repo,
                keyVault = vault,
                transport = LanSyncTransport(allowLoopbackForTest = true),
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                nowMsProvider = { nowMs },
                foregroundPollIntervalMs = 0L
            )
            coordinator.setCallbacks(
                SyncCallbacks(onAlignedLockEndChanged = { alignedEnds.add(it) })
            )

            // 1. 舊版 v2.4.0 只回空 SyncAck -> 絕不推進 lastSyncEpochMs、絕不顯示「剛才同步」
            val snap1 = coordinator.triggerImmediateSync()
            assertEquals(SyncConnectionState.Connected, snap1.connectionState)
            assertEquals(SyncCoordinator.MSG_LEGACY_HOST_UPDATE_HINT, snap1.statusMessage)
            assertFalse(snap1.statusMessage.contains("剛才同步"))
            assertEquals(priorSyncMs, snap1.lastSyncEpochMs)
            assertEquals(priorSyncMs, repo.getSyncSettings().lastSyncEpochMs)
            assertTrue(alignedEnds.isEmpty())

            // 2. 舊版 SyncAck 若帶有效 activeScheduledLockEndMs -> 安全對齊鎖定結束時間，仍不偽造 lastSyncEpochMs
            replyAckRef.set(
                SyncAckPayload(
                    deviceId = "win-host-0001",
                    acceptedCategories = emptyList(),
                    rejectedNightLockActive = true,
                    activeScheduledLockEndMs = lockEndMs
                )
            )
            val snap2 = coordinator.triggerImmediateSync()
            assertEquals(SyncConnectionState.Connected, snap2.connectionState)
            assertEquals(SyncCoordinator.MSG_LEGACY_HOST_UPDATE_HINT, snap2.statusMessage)
            assertFalse(snap2.statusMessage.contains("剛才同步"))
            assertEquals(priorSyncMs, snap2.lastSyncEpochMs)
            assertEquals(priorSyncMs, repo.getSyncSettings().lastSyncEpochMs)
            assertEquals(lockEndMs, repo.getSyncSettings().alignedLockEndEpochMs)
            assertEquals(listOf(lockEndMs), alignedEnds)
        } finally {
            server.close()
        }
    }

    @Test
    fun unexpectedReplyFrameTypeSetsErrorAndLeavesLastSyncUntouched() = runTest {
        val nowMs = 1_766_548_000_000L
        val priorSyncMs = nowMs - 90_000L
        val masterKey = SyncCrypto.randomBytes(32)
        val server = LoopbackMockWindowsServer(
            sessionIdHex = "0102030405060708",
            pairSecretBytes = "123456".toByteArray(Charsets.UTF_8),
            hostFlags = SyncFlags(),
            hostStateProvider = { StatePayload("win-host-0001", "PC", nowMs, SyncFlags()) },
            nowMsProvider = { nowMs },
            preSharedMasterKey = masterKey,
            stateExchangeReplyProvider = {
                SyncMsgType.Pong to SyncJsonCodec.encodePingPong(PingPongPayload("win-host-0001", nowMs))
            }
        )
        server.start()
        try {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val vault = FakeAesGcmKeyVault()
            repo.saveWrappedMasterKey(vault.wrap(masterKey))
            repo.saveSyncSettings(
                repo.getSyncSettings().copy(
                    deviceId = "android-01",
                    deviceName = "S24",
                    paired = true,
                    peerDeviceId = "win-host-0001",
                    peerDeviceName = "PC",
                    peerLastIp = "127.0.0.1",
                    peerLastPort = server.tcpPort,
                    lastSyncEpochMs = priorSyncMs
                )
            )
            val coordinator = SyncCoordinator(
                syncStore = repo,
                keyVault = vault,
                transport = LanSyncTransport(allowLoopbackForTest = true),
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                nowMsProvider = { nowMs },
                foregroundPollIntervalMs = 0L
            )

            val snap = coordinator.triggerImmediateSync()
            assertEquals(SyncConnectionState.Error, snap.connectionState)
            assertEquals(SyncCoordinator.MSG_UNEXPECTED_SYNC_REPLY, snap.statusMessage)
            assertFalse(snap.statusMessage.contains("剛才同步"))
            assertEquals(priorSyncMs, snap.lastSyncEpochMs)
            assertEquals(priorSyncMs, repo.getSyncSettings().lastSyncEpochMs)
        } finally {
            server.close()
        }
    }

    @Test
    fun singleFrameStateExchangeWithRejectedNightLockAlignsWithoutBouncingLockAlign() = runTest {
        val zone = ZoneId.of("UTC")
        val lockStart = LocalDateTime.of(2026, 12, 24, 1, 0, 0)
        val lockEnd = lockStart.plusHours(1)
        val nowMs = lockStart.plusMinutes(10).atZone(zone).toInstant().toEpochMilli()
        val lockEndMs = lockEnd.atZone(zone).toInstant().toEpochMilli()
        val masterKey = SyncCrypto.randomBytes(32)
        val server = LoopbackMockWindowsServer(
            sessionIdHex = "0102030405060708",
            pairSecretBytes = "123456".toByteArray(Charsets.UTF_8),
            hostFlags = SyncFlags(),
            hostStateProvider = {
                StatePayload(
                    deviceId = "win-host-0001",
                    deviceName = "PC",
                    sentAtMs = nowMs,
                    flags = SyncFlags(),
                    activeScheduledLockEndMs = lockEndMs,
                    rejectedNightLockActive = true,
                    nightSchedule = NightSchedulePayload(
                        updatedAtMs = nowMs + 500L,
                        sourceDeviceId = "win-host-0001",
                        scheduleEnabled = false,
                        startHour = 4,
                        startMinute = 0,
                        durationMinutes = 30,
                        enabledDaysMask = DayOfWeekMask.EVERY_DAY,
                        preWarningMinutes = 5,
                        reminderMessage = "延遲套用"
                    )
                )
            },
            nowMsProvider = { nowMs },
            preSharedMasterKey = masterKey
        )
        server.start()
        try {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val vault = FakeAesGcmKeyVault()
            repo.saveWrappedMasterKey(vault.wrap(masterKey))
            repo.saveSyncSettings(
                repo.getSyncSettings().copy(
                    deviceId = "android-01",
                    deviceName = "S24",
                    paired = true,
                    peerDeviceId = "win-host-0001",
                    peerDeviceName = "PC",
                    peerLastIp = "127.0.0.1",
                    peerLastPort = server.tcpPort,
                    lastSyncEpochMs = 1_000L
                )
            )
            val alignedEnds = mutableListOf<Long>()
            val coordinator = SyncCoordinator(
                syncStore = repo,
                keyVault = vault,
                transport = LanSyncTransport(allowLoopbackForTest = true),
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                nowMsProvider = { nowMs },
                zoneIdProvider = { zone },
                foregroundPollIntervalMs = 0L
            )
            coordinator.setCallbacks(
                SyncCallbacks(
                    currentSleepSettings = { SleepSettings(scheduleEnabled = true, startHour = 1, startMinute = 0, durationMinutes = 60) },
                    onAlignedLockEndChanged = { alignedEnds.add(it) }
                )
            )

            val snap = coordinator.triggerImmediateSync()
            assertEquals(SyncConnectionState.Connected, snap.connectionState)
            assertEquals(SyncCoordinator.MSG_NIGHT_LOCK_ALIGNED, snap.statusMessage)
            assertEquals(nowMs, snap.lastSyncEpochMs)
            assertEquals(lockEndMs, repo.getSyncSettings().alignedLockEndEpochMs)
            assertNotNull(repo.getSyncSettings().deferredNightSchedule)
            assertEquals(listOf(lockEndMs), alignedEnds)
            // 絕不回彈 LockAlign 幀
            assertEquals(listOf(SyncMsgType.StateExchange), server.receivedMsgTypes.toList())
        } finally {
            server.close()
        }
    }

    @Test
    fun mismatchedDeviceIdResponsesAreRejectedWithoutUpdatingLastSync() = runTest {
        val nowMs = 1_766_548_000_000L
        val priorSyncMs = nowMs - 60_000L
        val masterKey = SyncCrypto.randomBytes(32)
        val server = LoopbackMockWindowsServer(
            sessionIdHex = "0102030405060708",
            pairSecretBytes = "123456".toByteArray(Charsets.UTF_8),
            hostFlags = SyncFlags(),
            hostStateProvider = {
                StatePayload(
                    deviceId = "intruder-pc",
                    deviceName = "OTHER-PC",
                    sentAtMs = nowMs,
                    flags = SyncFlags(),
                    nightSchedule = NightSchedulePayload(
                        updatedAtMs = nowMs,
                        sourceDeviceId = "intruder-pc",
                        scheduleEnabled = false,
                        startHour = 4,
                        startMinute = 0,
                        durationMinutes = 30,
                        enabledDaysMask = DayOfWeekMask.EVERY_DAY,
                        preWarningMinutes = 5,
                        reminderMessage = "不應覆蓋"
                    )
                )
            },
            nowMsProvider = { nowMs },
            preSharedMasterKey = masterKey
        )
        server.start()
        try {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val vault = FakeAesGcmKeyVault()
            repo.saveWrappedMasterKey(vault.wrap(masterKey))
            repo.saveSyncSettings(
                repo.getSyncSettings().copy(
                    deviceId = "android-01",
                    deviceName = "S24",
                    paired = true,
                    peerDeviceId = "win-host-0001",
                    peerDeviceName = "PC",
                    peerLastIp = "127.0.0.1",
                    peerLastPort = server.tcpPort,
                    lastSyncEpochMs = priorSyncMs
                )
            )
            var appliedSleep: SleepSettings? = null
            val coordinator = SyncCoordinator(
                syncStore = repo,
                keyVault = vault,
                transport = LanSyncTransport(allowLoopbackForTest = true),
                scope = TestScope(UnconfinedTestDispatcher(testScheduler)),
                nowMsProvider = { nowMs },
                foregroundPollIntervalMs = 0L
            )
            coordinator.setCallbacks(
                SyncCallbacks(onApplySyncedSleepSettings = { appliedSleep = it })
            )

            val snap = coordinator.triggerImmediateSync()
            assertEquals(SyncConnectionState.Error, snap.connectionState)
            assertEquals(SyncCoordinator.MSG_PEER_DEVICE_MISMATCH, snap.statusMessage)
            assertEquals(priorSyncMs, snap.lastSyncEpochMs)
            assertEquals(priorSyncMs, repo.getSyncSettings().lastSyncEpochMs)
            assertNull(appliedSleep)
        } finally {
            server.close()
        }
    }

    // =========================================================================
    // Test doubles & loopback mock Windows host
    // =========================================================================

    private class FakeAesGcmKeyVault : SyncKeyVault {
        private val secretKey: SecretKey = KeyGenerator.getInstance("AES").apply {
            init(256, SecureRandom())
        }.generateKey()

        override fun wrap(masterKey: ByteArray): String {
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.ENCRYPT_MODE, secretKey)
            val ct = cipher.doFinal(masterKey)
            val enc = Base64.getEncoder()
            return "${enc.encodeToString(cipher.iv)}:${enc.encodeToString(ct)}"
        }

        override fun unwrap(wrapped: String): ByteArray? {
            val idx = wrapped.indexOf(':')
            if (idx <= 0 || idx != wrapped.lastIndexOf(':')) return null
            return try {
                val dec = Base64.getDecoder()
                val iv = dec.decode(wrapped.substring(0, idx))
                val ct = dec.decode(wrapped.substring(idx + 1))
                val cipher = Cipher.getInstance("AES/GCM/NoPadding")
                cipher.init(Cipher.DECRYPT_MODE, secretKey, GCMParameterSpec(128, iv))
                cipher.doFinal(ct)
            } catch (_: Exception) {
                null
            }
        }
    }

    private class FakeStepBackend(private val available: Boolean) : StepSensorBackend {
        var startCalls = 0
        var stopCalls = 0
        private var callback: ((Long) -> Unit)? = null

        override fun isHardwareAvailable(): Boolean = available
        override fun start(onCumulativeSteps: (Long) -> Unit): Boolean {
            startCalls++
            callback = onCumulativeSteps
            return available
        }

        override fun stop() {
            stopCalls++
            callback = null
        }

        fun emit(steps: Long) {
            callback?.invoke(steps)
        }
    }

    private class FakeLocationBackend : CoarseLocationBackend {
        var startCalls = 0
        var stopCalls = 0
        private var callback: ((Double, Double) -> Unit)? = null

        override fun start(onCoarseLocation: (Double, Double) -> Unit): Boolean {
            startCalls++
            callback = onCoarseLocation
            return true
        }

        override fun stop() {
            stopCalls++
            callback = null
        }

        fun emit(lat: Double, lon: Double) {
            callback?.invoke(lat, lon)
        }
    }

    private class LoopbackMockWindowsServer(
        private val sessionIdHex: String,
        private val pairSecretBytes: ByteArray,
        private val hostFlags: SyncFlags,
        private val hostStateProvider: () -> StatePayload,
        private val nowMsProvider: () -> Long,
        preSharedMasterKey: ByteArray? = null,
        private val incomingVerifyNowMsProvider: () -> Long = nowMsProvider,
        private val stateExchangeReplyProvider: (() -> Pair<SyncMsgType, String>)? = null
    ) {
        private val serverSocket = ServerSocket(0, 8, InetAddress.getByName("127.0.0.1"))
        private val running = AtomicBoolean(false)
        private val replayCache = ReplayNonceCache()
        private val msgLock = Object()
        val receivedMsgTypes = CopyOnWriteArrayList<SyncMsgType>()
        val derivedMasterKey = AtomicReference<ByteArray?>(preSharedMasterKey?.copyOf())
        private var worker: Thread? = null

        val tcpPort: Int
            get() = serverSocket.localPort

        fun awaitReceivedMsgCount(expectedCount: Int, timeoutMs: Long = 2_000L): Boolean {
            val deadlineMs = System.currentTimeMillis() + timeoutMs
            synchronized(msgLock) {
                while (receivedMsgTypes.size < expectedCount) {
                    val remaining = deadlineMs - System.currentTimeMillis()
                    if (remaining <= 0L) return false
                    msgLock.wait(remaining)
                }
                return true
            }
        }

        private fun recordReceivedMsg(msgType: SyncMsgType) {
            synchronized(msgLock) {
                receivedMsgTypes.add(msgType)
                msgLock.notifyAll()
            }
        }

        fun start() {
            running.set(true)
            worker = thread(isDaemon = true) {
                while (running.get()) {
                    val client = try {
                        serverSocket.accept()
                    } catch (_: Exception) {
                        break
                    }
                    client.use { socket ->
                        socket.soTimeout = 3_000
                        runCatching { handleConnection(socket.getInputStream(), socket.getOutputStream()) }
                    }
                }
            }
        }

        private fun handleConnection(input: InputStream, output: java.io.OutputStream) {
            val first4 = ByteArray(4)
            readFully(input, first4)
            val magic = String(first4, Charsets.US_ASCII)

            if (magic == SyncProtocol.MAGIC_SEI1) {
                val restHeader = ByteArray(SyncProtocol.SEI1_HEADER_BYTES - 4)
                readFully(input, restHeader)
                val fullHeader = first4 + restHeader
                val sei1Header = SyncProtocol.parseSei1Header(fullHeader) ?: return
                val payloadBytes = ByteArray(sei1Header.payloadLength)
                readFully(input, payloadBytes)
                val initReqFrame = fullHeader + payloadBytes
                val initReq = SyncJsonCodec.decodePairInitReq(
                    SyncProtocol.decodeSei1Frame(initReqFrame)!!.jsonText
                ) as SyncJsonResult.Success

                val hostKp = SyncCrypto.generateP256KeyPair()
                val hostPubSec1 = SyncCrypto.exportPublicKeySec1(hostKp.public as ECPublicKey)
                val hostNonce = SyncCrypto.randomBytes(16)
                val respPayload = PairInitRespPayload(
                    v = 1,
                    sessionId = sessionIdHex,
                    expiresAtMs = nowMsProvider() + 300_000L,
                    hostPub = SyncCrypto.encodeBase64UrlNoPad(hostPubSec1),
                    hostNonce = SyncCrypto.encodeBase64UrlNoPad(hostNonce)
                )
                output.write(
                    SyncProtocol.encodeSei1Frame(
                        PairInitType.PairInitResp,
                        SyncJsonCodec.encodePairInitResp(respPayload)
                    )
                )
                output.flush()

                val clientPubSec1 = SyncCrypto.decodeBase64UrlNoPad(initReq.value.clientPub)!!
                val clientNonce = SyncCrypto.decodeBase64UrlNoPad(initReq.value.clientNonce)!!
                val clientPub = SyncCrypto.importPublicKeySec1(clientPubSec1)
                val ecdhHash = SyncCrypto.computeEcdhHash(hostKp.private, clientPub)
                val transcript = SyncCrypto.computeTranscriptHash(sessionIdHex, hostPubSec1, clientPubSec1)
                val pairKeys = SyncCrypto.derivePairKeys(ecdhHash, pairSecretBytes, transcript)

                val reqHeader = ByteArray(SyncProtocol.SES1_HEADER_BYTES)
                readFully(input, reqHeader)
                val parsed = readSes1Body(input, reqHeader, pairKeys.encKey, pairKeys.macKey) ?: return
                recordReceivedMsg(parsed.msgType)

                val master = SyncCrypto.deriveMasterKey(ecdhHash, pairKeys.pairBaseKey, hostNonce, clientNonce)
                derivedMasterKey.set(master)

                val pairResp = PairResponsePayload(
                    accepted = true,
                    deviceId = "win-host-0001",
                    deviceName = "BARNEY-PC",
                    platform = "windows",
                    tcpPort = tcpPort,
                    flags = hostFlags
                )
                val respFrame = SyncProtocol.encodeSes1Frame(
                    msgType = SyncMsgType.PairResponse,
                    plaintextJson = SyncJsonCodec.encodePairResponse(pairResp),
                    encKey = pairKeys.encKey,
                    macKey = pairKeys.macKey,
                    timestampEpochMs = nowMsProvider()
                )
                output.write(respFrame)
                output.flush()
            } else if (magic == SyncProtocol.MAGIC_SES1) {
                val master = derivedMasterKey.get() ?: return
                val sessionKeys = SyncCrypto.deriveSessionKeys(master)
                val restHeader = ByteArray(SyncProtocol.SES1_HEADER_BYTES - 4)
                readFully(input, restHeader)
                val header = first4 + restHeader
                val decoded = readSes1Body(input, header, sessionKeys.encKey, sessionKeys.macKey) ?: return
                recordReceivedMsg(decoded.msgType)

                when (decoded.msgType) {
                    SyncMsgType.StateExchange -> {
                        val (replyType, replyJson) = stateExchangeReplyProvider?.invoke()
                            ?: (SyncMsgType.StateExchange to SyncJsonCodec.encodeState(hostStateProvider()))
                        val replyFrame = SyncProtocol.encodeSes1Frame(
                            msgType = replyType,
                            plaintextJson = replyJson,
                            encKey = sessionKeys.encKey,
                            macKey = sessionKeys.macKey,
                            timestampEpochMs = nowMsProvider()
                        )
                        output.write(replyFrame)
                        output.flush()
                    }
                    SyncMsgType.SyncDelta -> {
                        val ack = SyncAckPayload("win-host-0001", emptyList(), false, 0L)
                        val replyFrame = SyncProtocol.encodeSes1Frame(
                            msgType = SyncMsgType.SyncAck,
                            plaintextJson = SyncJsonCodec.encodeSyncAck(ack),
                            encKey = sessionKeys.encKey,
                            macKey = sessionKeys.macKey,
                            timestampEpochMs = nowMsProvider()
                        )
                        output.write(replyFrame)
                        output.flush()
                    }
                    else -> Unit
                }
            }
        }

        private fun readSes1Body(
            input: InputStream,
            header52: ByteArray,
            encKey: ByteArray,
            macKey: ByteArray
        ): Ses1DecodeResult.Success? {
            val header = (SyncProtocol.parseSes1Header(header52) as? com.sleepenforcer.domain.sync.Ses1HeaderResult.Valid)?.header
                ?: return null
            val ct = ByteArray(header.ciphertextLength)
            readFully(input, ct)
            val tag = ByteArray(SyncProtocol.SES1_TAG_BYTES)
            readFully(input, tag)
            return SyncProtocol.decodeSes1FrameFromParts(
                header52, ct, tag, encKey, macKey, incomingVerifyNowMsProvider(), replayCache
            ) as? Ses1DecodeResult.Success
        }

        private fun readFully(input: InputStream, buf: ByteArray) {
            var off = 0
            while (off < buf.size) {
                val n = input.read(buf, off, buf.size - off)
                if (n < 0) throw EOFException()
                off += n
            }
        }

        fun close() {
            running.set(false)
            runCatching { serverSocket.close() }
            worker?.join(500)
        }
    }
}
