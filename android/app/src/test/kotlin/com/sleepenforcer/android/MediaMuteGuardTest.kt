package com.sleepenforcer.android

import com.sleepenforcer.android.audio.MediaAudioBackend
import com.sleepenforcer.android.audio.MediaMuteGuard
import com.sleepenforcer.android.audio.MuteRecoverySnapshot
import com.sleepenforcer.android.data.SettingsRepository
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class MediaMuteGuardTest {

    private fun createTestDataStore(): InMemoryPreferencesDataStore = InMemoryPreferencesDataStore()

    private class FakeMediaAudioBackend(
        initialVolume: Int,
        initialMuted: Boolean = false,
        private val maxVolume: Int = 15
    ) : MediaAudioBackend {
        var currentVolume: Int = initialVolume
        var muted: Boolean = initialMuted
        var simulateBackgroundIgnoredWrites: Boolean = false

        var setVolumeCalls: Int = 0
        var unmuteCalls: Int = 0
        val setVolumeHistory = mutableListOf<Int>()

        override fun getMusicVolume(): Int = currentVolume

        override fun getMusicMaxVolume(): Int = maxVolume

        override fun isMusicMuted(): Boolean = muted

        override fun setMusicVolume(volume: Int) {
            setVolumeCalls++
            val clamped = volume.coerceIn(0, maxVolume)
            setVolumeHistory += clamped
            if (!simulateBackgroundIgnoredWrites) {
                currentVolume = clamped
                if (clamped > 0) {
                    muted = false
                }
            }
        }

        override fun ensureMusicUnmuted() {
            unmuteCalls++
            if (!simulateBackgroundIgnoredWrites) {
                muted = false
            }
        }
    }

    @Test
    fun enterLockMutesMediaAndRestoreRestoresExactOriginalVolume() = runTest {
        val repo = SettingsRepository(createTestDataStore())
        val backend = FakeMediaAudioBackend(initialVolume = 9, initialMuted = false)
        val guard = MediaMuteGuard(backend = backend, store = repo)

        guard.onEnterLock(lockEndEpochMs = 1_760_000_000_000L, isTestMode = false)

        assertEquals(0, backend.currentVolume)
        val saved = repo.load()
        assertNotNull(saved)
        assertEquals(9, saved!!.priorMusicVolume)
        assertFalse(saved.priorMusicMuted)
        assertFalse(saved.isTestMode)

        val restored = guard.restoreIfNeeded()
        assertTrue(restored)
        assertEquals(9, backend.currentVolume)
        assertEquals(1, backend.unmuteCalls)
        assertNull(repo.load())
    }

    @Test
    fun originallyMutedOrZeroVolumeNeverUnmutesOnRestore() = runTest {
        // 案例 A：原本音量就是 0
        val repoZero = SettingsRepository(createTestDataStore())
        val backendZero = FakeMediaAudioBackend(initialVolume = 0, initialMuted = false)
        val guardZero = MediaMuteGuard(backend = backendZero, store = repoZero)

        guardZero.onEnterLock(lockEndEpochMs = 1_760_000_000_000L, isTestMode = false)
        assertEquals(0, backendZero.setVolumeCalls)

        assertTrue(guardZero.restoreIfNeeded())
        assertEquals(0, backendZero.currentVolume)
        assertEquals(0, backendZero.unmuteCalls)
        assertEquals(0, backendZero.setVolumeCalls)
        assertNull(repoZero.load())

        // 案例 B：原本為靜音旗標 true（即使系統保留舊格數）
        val repoMuted = SettingsRepository(createTestDataStore())
        val backendMuted = FakeMediaAudioBackend(initialVolume = 6, initialMuted = true)
        val guardMuted = MediaMuteGuard(backend = backendMuted, store = repoMuted)

        guardMuted.onEnterLock(lockEndEpochMs = 1_760_000_000_000L, isTestMode = false)
        assertTrue(guardMuted.restoreIfNeeded())
        assertEquals(0, backendMuted.unmuteCalls)
        assertTrue(backendMuted.muted)
        assertNull(repoMuted.load())
    }

    @Test
    fun rebootInsideLockWindowPreservesOriginalPriorVolumeWithoutOverwriting() = runTest {
        val dataStore = createTestDataStore()
        val repoBeforeReboot = SettingsRepository(dataStore)
        val backendBeforeReboot = FakeMediaAudioBackend(initialVolume = 11)
        val guardBeforeReboot = MediaMuteGuard(backend = backendBeforeReboot, store = repoBeforeReboot)

        guardBeforeReboot.onEnterLock(lockEndEpochMs = 1_760_000_060_000L, isTestMode = false)
        assertEquals(0, backendBeforeReboot.currentVolume)

        // 模擬裝置強制重開機：全新 Guard 實例讀回同一個 DataStore，此時媒體音量仍是 0
        val repoAfterReboot = SettingsRepository(dataStore)
        val backendAfterReboot = FakeMediaAudioBackend(initialVolume = 0)
        val guardAfterReboot = MediaMuteGuard(backend = backendAfterReboot, store = repoAfterReboot)

        // 仍在鎖定窗內再次進入鎖屏，絕不可把 priorMusicVolume 覆寫為 0
        guardAfterReboot.onEnterLock(lockEndEpochMs = 1_760_000_120_000L, isTestMode = false)

        val persisted = repoAfterReboot.load()
        assertNotNull(persisted)
        assertEquals(11, persisted!!.priorMusicVolume)
        assertFalse(persisted.priorMusicMuted)
        assertEquals(1_760_000_120_000L, persisted.lockEndEpochMs)

        // 鎖定結束後成功還原原始 11 格
        assertTrue(guardAfterReboot.restoreIfNeeded())
        assertEquals(11, backendAfterReboot.currentVolume)
        assertNull(repoAfterReboot.load())
    }

    @Test
    fun rebootAfterLockExpiredOrTestCrashRestoresOriginalVolumeAndClearsSnapshot() = runTest {
        // 正式排程鎖定後重開機且已逾時
        val dataStore1 = createTestDataStore()
        val repo1 = SettingsRepository(dataStore1)
        repo1.save(
            MuteRecoverySnapshot(
                mutedByApp = true,
                priorMusicVolume = 8,
                priorMusicMuted = false,
                lockEndEpochMs = 1_760_000_000_000L,
                isTestMode = false
            )
        )
        val backend1 = FakeMediaAudioBackend(initialVolume = 0)
        val guard1 = MediaMuteGuard(backend = backend1, store = repo1)
        assertTrue(guard1.restoreIfNeeded())
        assertEquals(8, backend1.currentVolume)
        assertNull(repo1.load())

        // 測試模式異常中斷後重啟
        val dataStore2 = createTestDataStore()
        val repo2 = SettingsRepository(dataStore2)
        repo2.save(
            MuteRecoverySnapshot(
                mutedByApp = true,
                priorMusicVolume = 12,
                priorMusicMuted = false,
                lockEndEpochMs = 1_760_000_015_000L,
                isTestMode = true
            )
        )
        val backend2 = FakeMediaAudioBackend(initialVolume = 0)
        val guard2 = MediaMuteGuard(backend = backend2, store = repo2)
        assertTrue(guard2.restoreIfNeeded())
        assertEquals(12, backend2.currentVolume)
        assertNull(repo2.load())
    }

    @Test
    fun restoreWhenNoActiveSnapshotDoesNotTouchBackend() = runTest {
        val repo = SettingsRepository(createTestDataStore())
        val backend = FakeMediaAudioBackend(initialVolume = 7)
        val guard = MediaMuteGuard(backend = backend, store = repo)

        // 未啟用自動靜音時未寫入快照，呼叫 restoreIfNeeded 絕不觸碰系統音量
        assertTrue(guard.restoreIfNeeded())
        assertTrue(guard.restoreIfNeeded())
        assertEquals(7, backend.currentVolume)
        assertEquals(0, backend.setVolumeCalls)
        assertEquals(0, backend.unmuteCalls)
    }

    @Test
    fun android17BackgroundIgnoredRestoreRetainsSnapshotUntilForegroundRetrySucceeds() = runTest {
        val repo = SettingsRepository(createTestDataStore())
        val backend = FakeMediaAudioBackend(initialVolume = 10)
        val guard = MediaMuteGuard(backend = backend, store = repo)

        guard.onEnterLock(lockEndEpochMs = 1_760_000_000_000L, isTestMode = false)
        assertEquals(0, backend.currentVolume)

        // 模擬 Android 17 背景靜默忽略 setStreamVolume（回讀仍為 0）
        backend.simulateBackgroundIgnoredWrites = true
        val backgroundResult = guard.restoreIfNeeded()
        assertFalse("Must return false when read-back stays 0", backgroundResult)
        assertEquals(0, backend.currentVolume)
        val retained = repo.load()
        assertNotNull("Snapshot must be retained for foreground retry", retained)
        assertEquals(10, retained!!.priorMusicVolume)

        // 切回前景後重試（如 MainActivity.onResume）
        backend.simulateBackgroundIgnoredWrites = false
        val foregroundResult = guard.restoreIfNeeded()
        assertTrue(foregroundResult)
        assertEquals(10, backend.currentVolume)
        assertNull("Snapshot must be cleared after verified foreground restore", repo.load())
    }

    @Test
    fun ensureLockMuteAppliedReappliesZeroIfVolumeWasStillNonZero() = runTest {
        val repo = SettingsRepository(createTestDataStore())
        val backend = FakeMediaAudioBackend(initialVolume = 9)
        val guard = MediaMuteGuard(backend = backend, store = repo)

        // 模擬進入鎖屏瞬間背景設 0 被忽略
        backend.simulateBackgroundIgnoredWrites = true
        guard.onEnterLock(lockEndEpochMs = 1_760_000_000_000L, isTestMode = false)
        assertEquals(9, backend.currentVolume)

        // LockOverlayActivity / LockEnforcerService 進入前景後補呼保底
        backend.simulateBackgroundIgnoredWrites = false
        guard.ensureLockMuteApplied()
        assertEquals(0, backend.currentVolume)
    }

    @Test
    fun mediaMuteGuardSourceCodeStrictlyIsolatesStreamMusicOnly() {
        val cwd = File(System.getProperty("user.dir") ?: ".")
        val appDir = when {
            File(cwd, "src/main/kotlin").exists() -> cwd
            File(cwd, "app/src/main/kotlin").exists() -> File(cwd, "app")
            File(cwd, "android/app/src/main/kotlin").exists() -> File(cwd, "android/app")
            else -> error("Unable to locate app module dir from ${cwd.absolutePath}")
        }
        val sourceFile = File(
            appDir,
            "src/main/kotlin/com/sleepenforcer/android/audio/MediaMuteGuard.kt"
        )
        assertTrue("MediaMuteGuard.kt must exist", sourceFile.exists())
        val text = sourceFile.readText()

        assertTrue("Must operate on AudioManager.STREAM_MUSIC", text.contains("AudioManager.STREAM_MUSIC"))
        val forbiddenTokens = listOf(
            "STREAM_RING",
            "STREAM_ALARM",
            "STREAM_VOICE_CALL",
            "STREAM_NOTIFICATION",
            "setRingerMode",
            "ACCESS_NOTIFICATION_POLICY"
        )
        for (token in forbiddenTokens) {
            assertFalse("Forbidden non-media audio token found: $token", text.contains(token))
        }
    }
}
