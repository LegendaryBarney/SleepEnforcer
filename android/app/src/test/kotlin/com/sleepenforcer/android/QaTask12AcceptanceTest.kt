package com.sleepenforcer.android

import android.media.AudioManager
import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import androidx.datastore.preferences.core.edit
import com.sleepenforcer.android.audio.AudioAlertDispatcher
import com.sleepenforcer.android.audio.CallStateChecker
import com.sleepenforcer.android.audio.MediaAudioBackend
import com.sleepenforcer.android.audio.MediaMuteGuard
import com.sleepenforcer.android.audio.MuteRecoverySnapshot
import com.sleepenforcer.android.audio.SleepMelodyPlayer
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.guard.DynamicWhitelistResolver
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.ui.MainUiState
import com.sleepenforcer.android.ui.MainViewModel
import com.sleepenforcer.android.ui.SleepEngineGateway
import com.sleepenforcer.domain.MelodyKind
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepMelodySynthesizer
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.WarningEvent
import com.sleepenforcer.domain.WarningKind
import com.sleepenforcer.domain.WarningTracker
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.time.DayOfWeek
import java.time.LocalDateTime
import kotlin.math.abs
import kotlin.math.sqrt

/**
 * 獨立 QA 任務 #12（R-20261218-audio-experience）跨平台規格驗收測試套件。
 * 嚴格依據 docs/specs/R-20261218-audio-experience/requirements.md
 * 故事 1～4、§3 反目標與 §5 規則與限制撰寫。
 */
@OptIn(ExperimentalCoroutinesApi::class)
class QaTask12AcceptanceTest {

    @get:Rule
    val tempFolder = TemporaryFolder()

    private val testDispatcher = StandardTestDispatcher()

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
    }

    @After
    fun tearDown() {
        Dispatchers.resetMain()
    }

    // =========================================================================
    // 故事 1：3 種提醒方式路由 + 預警關閉雙抑制 + 同場次不重複 + 進鎖屏即時停播
    // =========================================================================

    @Test
    fun story1_reminderModeMatrixRoutesPrimaryAndFinalWarningsStrictlyPerSpec() {
        val lockStart = LocalDateTime.of(2026, 12, 22, 1, 30, 0)
        val primaryWarning = WarningEvent(WarningKind.PRIMARY, lockStart, 5)
        val finalWarning = WarningEvent(WarningKind.FINAL_ONE_MINUTE, lockStart, 1)

        // 1. AudioOnly（預設）：播放主預警與最後 1 分鐘旋律，絕不發任何系統通知
        run {
            val player = FakeMelodyPlayer()
            val notifications = mutableListOf<WarningEvent>()
            val dispatcher = AudioAlertDispatcher(
                melodyPlayer = player,
                startForegroundMelodyService = { _, _ -> false },
                showPreWarningNotification = { notifications += it; true }
            )
            val settings = SleepSettings(
                scheduleEnabled = true,
                preWarningMinutes = 5,
                reminderMode = ReminderMode.AudioOnly,
                musicVolumePercent = 60
            )
            dispatcher.dispatchPreWarning(settings, primaryWarning, TriggerSource.MANUAL_REFRESH)
            dispatcher.dispatchPreWarning(settings, finalWarning, TriggerSource.MANUAL_REFRESH)

            assertEquals(
                listOf(MelodyKind.PRIMARY to 60, MelodyKind.FINAL_ONE_MINUTE to 60),
                player.played
            )
            assertTrue("AudioOnly must never emit notifications", notifications.isEmpty())
        }

        // 2. AudioAndNotification：聲音與系統通知雙發
        run {
            val player = FakeMelodyPlayer()
            val notifications = mutableListOf<WarningEvent>()
            val dispatcher = AudioAlertDispatcher(
                melodyPlayer = player,
                startForegroundMelodyService = { _, _ -> false },
                showPreWarningNotification = { notifications += it; true }
            )
            val settings = SleepSettings(
                scheduleEnabled = true,
                preWarningMinutes = 10,
                reminderMode = ReminderMode.AudioAndNotification,
                musicVolumePercent = 75
            )
            dispatcher.dispatchPreWarning(settings, primaryWarning, TriggerSource.MANUAL_REFRESH)
            dispatcher.dispatchPreWarning(settings, finalWarning, TriggerSource.MANUAL_REFRESH)

            assertEquals(
                listOf(MelodyKind.PRIMARY to 75, MelodyKind.FINAL_ONE_MINUTE to 75),
                player.played
            )
            assertEquals(listOf(primaryWarning, finalWarning), notifications)
        }

        // 3. NotificationOnly：僅發系統通知，完全不出聲亦不啟旋律 FGS
        run {
            val player = FakeMelodyPlayer()
            val fgsStarts = mutableListOf<Pair<MelodyKind, Int>>()
            val notifications = mutableListOf<WarningEvent>()
            val dispatcher = AudioAlertDispatcher(
                melodyPlayer = player,
                startForegroundMelodyService = { k, v -> fgsStarts += (k to v); true },
                showPreWarningNotification = { notifications += it; true }
            )
            val settings = SleepSettings(
                scheduleEnabled = true,
                preWarningMinutes = 15,
                reminderMode = ReminderMode.NotificationOnly,
                musicVolumePercent = 80
            )
            dispatcher.dispatchPreWarning(settings, primaryWarning, TriggerSource.ALARM_TRIGGERED)
            dispatcher.dispatchPreWarning(settings, finalWarning, TriggerSource.ALARM_TRIGGERED)

            assertTrue("NotificationOnly must not play melody", player.played.isEmpty())
            assertTrue("NotificationOnly must not start melody FGS", fgsStarts.isEmpty())
            assertEquals(listOf(primaryWarning, finalWarning), notifications)
        }
    }

    @Test
    fun story1_preWarningZeroSuppressesBothAudioAndNotificationAcrossAllModes() {
        val lockStart = LocalDateTime.of(2026, 12, 22, 1, 30, 0)
        val primaryWarning = WarningEvent(WarningKind.PRIMARY, lockStart, 5)
        val finalWarning = WarningEvent(WarningKind.FINAL_ONE_MINUTE, lockStart, 1)

        for (mode in ReminderMode.entries) {
            val player = FakeMelodyPlayer()
            val fgsStarts = mutableListOf<Pair<MelodyKind, Int>>()
            val notifications = mutableListOf<WarningEvent>()
            val dispatcher = AudioAlertDispatcher(
                melodyPlayer = player,
                startForegroundMelodyService = { k, v -> fgsStarts += (k to v); true },
                showPreWarningNotification = { notifications += it; true }
            )
            val zeroWarningSettings = SleepSettings(
                scheduleEnabled = true,
                preWarningMinutes = 0,
                reminderMode = mode,
                musicVolumePercent = 60
            )

            dispatcher.dispatchPreWarning(zeroWarningSettings, primaryWarning, TriggerSource.ALARM_TRIGGERED)
            dispatcher.dispatchPreWarning(zeroWarningSettings, finalWarning, TriggerSource.MANUAL_REFRESH)

            assertTrue("preWarning=0 must suppress audio for $mode", player.played.isEmpty())
            assertTrue("preWarning=0 must suppress FGS melody for $mode", fgsStarts.isEmpty())
            assertTrue("preWarning=0 must suppress notifications for $mode", notifications.isEmpty())
        }
    }

    @Test
    fun story1_sameSessionFiresOncePerStageAndLockEntryImmediatelyStopsMelody() {
        val tracker = WarningTracker()
        val player = FakeMelodyPlayer()
        val notifications = mutableListOf<WarningEvent>()
        val dispatcher = AudioAlertDispatcher(
            melodyPlayer = player,
            startForegroundMelodyService = { _, _ -> false },
            showPreWarningNotification = { notifications += it; true }
        )

        val settings = SleepSettings(
            scheduleEnabled = true,
            startHour = 1,
            startMinute = 30,
            durationMinutes = 60,
            preWarningMinutes = 5,
            reminderMode = ReminderMode.AudioOnly,
            musicVolumePercent = 60
        )
        val policy = settings.toSchedulePolicy()
        val lockStart = LocalDateTime.of(2026, 12, 22, 1, 30, 0)

        // 進 5 分鐘內：觸發 1 次主旋律；重複評估不再播
        val w1 = tracker.evaluate(settings, policy, lockStart.minusMinutes(5))
        assertNotNull(w1)
        dispatcher.dispatchPreWarning(settings, w1!!, TriggerSource.MANUAL_REFRESH)
        assertNull(tracker.evaluate(settings, policy, lockStart.minusMinutes(3)))
        assertEquals(1, player.played.size)
        assertEquals(MelodyKind.PRIMARY, player.played[0].first)
        assertTrue(player.isPlaying.value)

        // 進最後 1 分鐘：觸發 1 次 1 分鐘旋律；重複評估不再播
        val w2 = tracker.evaluate(settings, policy, lockStart.minusSeconds(50))
        assertNotNull(w2)
        dispatcher.dispatchPreWarning(settings, w2!!, TriggerSource.MANUAL_REFRESH)
        assertNull(tracker.evaluate(settings, policy, lockStart.minusSeconds(20)))
        assertEquals(2, player.played.size)
        assertEquals(MelodyKind.FINAL_ONE_MINUTE, player.played[1].first)
        assertTrue(player.isPlaying.value)
        assertTrue(notifications.isEmpty())

        // 鎖定開始瞬間：立即停止正在播放的旋律，避免與鎖屏靜音衝突
        dispatcher.onEnterLock()
        assertEquals(1, player.stopCalls)
        assertFalse(player.isPlaying.value)
    }

    // =========================================================================
    // 故事 2：波形品質（時長/無 click/pop/無削波/單調遞增/越界回落 60%）＋ 通話跳過 ＋ 試聽控制
    // =========================================================================

    @Test
    fun story2_melodyWaveformsMeetDurationAntiClickEnvelopeAndNoClippingSpecs() {
        val sampleRate = SleepMelodySynthesizer.SAMPLE_RATE_HZ

        val primaryPcm = SleepMelodySynthesizer.synthesizePcm(MelodyKind.PRIMARY, 100)
        val primarySec = primaryPcm.size.toDouble() / sampleRate.toDouble()
        assertTrue("PRIMARY duration $primarySec must be in [10.0, 12.0]s", primarySec in 10.0..12.0)

        val finalPcm = SleepMelodySynthesizer.synthesizePcm(MelodyKind.FINAL_ONE_MINUTE, 100)
        val finalSec = finalPcm.size.toDouble() / sampleRate.toDouble()
        assertTrue("FINAL_ONE_MINUTE duration $finalSec must be in [5.0, 6.0]s", finalSec in 5.0..6.0)

        for ((kind, pcm) in listOf(MelodyKind.PRIMARY to primaryPcm, MelodyKind.FINAL_ONE_MINUTE to finalPcm)) {
            assertEquals("$kind first sample must be 0", 0.toShort(), pcm.first())
            assertEquals("$kind last sample must be 0", 0.toShort(), pcm.last())

            var maxAbs = 0
            var maxDelta = 0
            for (i in pcm.indices) {
                val sampleInt = pcm[i].toInt()
                val magnitude = abs(sampleInt)
                if (magnitude > maxAbs) {
                    maxAbs = magnitude
                }
                if (i > 0) {
                    val delta = abs(sampleInt - pcm[i - 1].toInt())
                    if (delta > maxDelta) {
                        maxDelta = delta
                    }
                }
            }

            assertTrue("$kind must be audible at 100%, maxAbs=$maxAbs", maxAbs > 5_000)
            assertTrue("$kind must not clip (maxAbs <= 25000), got $maxAbs", maxAbs <= 25_000)
            // 最高音 C5 含 3 次泛音於 22050Hz 取樣率下，相鄰樣本最大平滑斜率應遠低於突兀爆音門檻（8000）
            assertTrue(
                "$kind adjacent sample delta must be smooth (no click/pop), got maxDelta=$maxDelta",
                maxDelta < 8_000
            )

            // 驗證起頭與結尾 20ms 趨近靜音，中段主體清晰可聞
            val win20ms = (0.020 * sampleRate).toInt()
            val headRms = computeRms(pcm, 0, win20ms)
            val tailRms = computeRms(pcm, pcm.size - win20ms, pcm.size)
            val bodyRms = computeRms(pcm, pcm.size / 3, (pcm.size * 2) / 3)
            assertTrue("$kind head 20ms RMS ($headRms) must be near silent", headRms < bodyRms * 0.1)
            assertTrue("$kind tail 20ms RMS ($tailRms) must be near silent", tailRms < 60.0)
        }
    }

    @Test
    fun story2_volumeMonotonicityAndOutOfRangeFallbackTo60AndInvalidModeFallback() {
        for (kind in MelodyKind.entries) {
            val pcm10 = SleepMelodySynthesizer.synthesizePcm(kind, 10)
            val pcm60 = SleepMelodySynthesizer.synthesizePcm(kind, 60)
            val pcm100 = SleepMelodySynthesizer.synthesizePcm(kind, 100)

            val rms10 = computeRms(pcm10, 0, pcm10.size)
            val rms60 = computeRms(pcm60, 0, pcm60.size)
            val rms100 = computeRms(pcm100, 0, pcm100.size)

            assertTrue("RMS(10%) > 0 for $kind", rms10 > 0.0)
            assertTrue("RMS(10%) < RMS(60%) for $kind", rms10 < rms60)
            assertTrue("RMS(60%) < RMS(100%) for $kind", rms60 < rms100)

            for (invalid in listOf(-10, 0, 9, 101, 500)) {
                assertArrayEquals(
                    "Invalid volume $invalid must normalize to 60% for $kind",
                    pcm60,
                    SleepMelodySynthesizer.synthesizePcm(kind, invalid)
                )
                assertEquals(
                    "SleepSettings.sanitized() must normalize volume $invalid to 60%",
                    60,
                    SleepSettings(musicVolumePercent = invalid).sanitized().musicVolumePercent
                )
            }
        }

        // 邊界合法值 10 與 100 原樣保留
        assertEquals(10, SleepSettings(musicVolumePercent = 10).sanitized().musicVolumePercent)
        assertEquals(100, SleepSettings(musicVolumePercent = 100).sanitized().musicVolumePercent)

        // 無效提醒方式字串一律安全回落至 AudioOnly
        for (raw in listOf(null, "", "   ", "Silent", "Alarm", "AudioOnly_V2")) {
            assertEquals(ReminderMode.AudioOnly, ReminderMode.fromNameOrDefault(raw))
        }
    }

    @Test
    fun story2_inCallModesSkipPlaybackAndPreviewShowsFriendlyNoticeAndStopsOnLeaveOrTestStart() = runTest {
        // 涵蓋所有 Android 通話／來電／篩選模式
        val callModes = listOf(
            AudioManager.MODE_IN_CALL,
            AudioManager.MODE_RINGTONE,
            AudioManager.MODE_IN_COMMUNICATION,
            AudioManager.MODE_CALL_SCREENING
        )
        for (mode in callModes) {
            assertTrue(
                "AudioManager mode $mode must be detected as in-call/ringing",
                DynamicWhitelistResolver.isCallOrRingingAudioMode(mode)
            )
        }
        assertFalse(DynamicWhitelistResolver.isCallOrRingingAudioMode(AudioManager.MODE_NORMAL))

        val inCallPlayer = FakeMelodyPlayer(callStateChecker = CallStateChecker { true })
        assertFalse(inCallPlayer.play(MelodyKind.PRIMARY, 60, skipIfInCall = true))
        assertTrue(inCallPlayer.played.isEmpty())

        // ViewModel 層：通話中試聽顯示友善提示
        val blockedGateway = FakeGateway(allowPreviewStart = false)
        val blockedVm = MainViewModel(
            gateway = blockedGateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()
        blockedVm.onToggleMelodyPreview()
        advanceUntilIdle()
        assertFalse(blockedVm.uiState.value.isMelodyPreviewPlaying)
        assertEquals(MainViewModel.MSG_MELODY_PREVIEW_BLOCKED_IN_CALL, blockedVm.uiState.value.snackbarMessage)

        // ViewModel 層：離開畫面 (ON_STOP) 與點擊確認測試皆立即停播試聽
        val activeGateway = FakeGateway(allowPreviewStart = true)
        val vm = MainViewModel(
            gateway = activeGateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        vm.onMusicVolumeChanged(90)
        vm.onToggleMelodyPreview()
        advanceUntilIdle()
        assertTrue(vm.uiState.value.isMelodyPreviewPlaying)
        assertEquals(listOf(90), activeGateway.previewVolumes)

        // 模擬離開畫面 ON_STOP
        vm.onStopMelodyPreview()
        advanceUntilIdle()
        assertFalse(vm.uiState.value.isMelodyPreviewPlaying)
        assertEquals(1, activeGateway.stopPreviewCalls)

        // 再次開始試聽後直接啟動安全測試 -> 必須立即停播試聽並開始測試
        vm.onToggleMelodyPreview()
        advanceUntilIdle()
        assertTrue(vm.uiState.value.isMelodyPreviewPlaying)

        vm.onSelectTestSeconds(15)
        vm.onRequestRunTest()
        vm.onConfirmStartTest()
        advanceUntilIdle()

        assertFalse(vm.uiState.value.isMelodyPreviewPlaying)
        assertEquals(2, activeGateway.stopPreviewCalls)
        assertEquals(listOf(15), activeGateway.startedTestDurations)
    }

    // =========================================================================
    // 故事 3：鎖屏媒體自動靜音、零誤開聲、跨重開機復原、Android 17 背景重試、零非媒體聲道紅線
    // =========================================================================

    @Test
    fun story3_autoMuteEndToEndAndZeroFalseUnmuteAndRebootAndAndroid17Retry() = runTest {
        // 1. 正常鎖屏靜音 -> 解鎖精準還原（多輪無殘留）
        run {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val backend = FakeMediaBackend(initialVolume = 12, initialMuted = false)
            val guard = MediaMuteGuard(backend = backend, store = repo)

            guard.onEnterLock(lockEndEpochMs = 1_760_000_000_000L, isTestMode = false)
            assertEquals(0, backend.volume)
            assertEquals(12, repo.load()?.priorMusicVolume)

            assertTrue(guard.restoreIfNeeded())
            assertEquals(12, backend.volume)
            assertNull(repo.load())

            // 第二輪（改用不同音量 5，安全測試模式）
            backend.volume = 5
            guard.onEnterLock(lockEndEpochMs = 1_760_000_015_000L, isTestMode = true)
            assertEquals(0, backend.volume)
            assertTrue(guard.restoreIfNeeded())
            assertEquals(5, backend.volume)
            assertNull(repo.load())
        }

        // 2. 原本音量 0 或已靜音 -> 絕不誤開聲
        run {
            val repoZero = SettingsRepository(InMemoryPreferencesDataStore())
            val backendZero = FakeMediaBackend(initialVolume = 0, initialMuted = false)
            val guardZero = MediaMuteGuard(backend = backendZero, store = repoZero)
            guardZero.onEnterLock(1_760_000_000_000L, false)
            assertTrue(guardZero.restoreIfNeeded())
            assertEquals(0, backendZero.volume)
            assertEquals(0, backendZero.unmuteCalls)
            assertEquals(0, backendZero.setVolumeCalls)
            assertNull(repoZero.load())

            val repoMuted = SettingsRepository(InMemoryPreferencesDataStore())
            val backendMuted = FakeMediaBackend(initialVolume = 8, initialMuted = true)
            val guardMuted = MediaMuteGuard(backend = backendMuted, store = repoMuted)
            guardMuted.onEnterLock(1_760_000_000_000L, false)
            assertTrue(guardMuted.restoreIfNeeded())
            assertEquals(0, backendMuted.unmuteCalls)
            assertTrue(backendMuted.muted)
            assertNull(repoMuted.load())
        }

        // 3. 重開機仍在鎖定窗：沿用原本音量 13，不覆寫為 0；結束後精準還原 13
        run {
            val sharedDs = InMemoryPreferencesDataStore()
            val guardBefore = MediaMuteGuard(FakeMediaBackend(initialVolume = 13), SettingsRepository(sharedDs))
            guardBefore.onEnterLock(1_760_000_600_000L, false)

            val backendAfter = FakeMediaBackend(initialVolume = 0)
            val guardAfter = MediaMuteGuard(backendAfter, SettingsRepository(sharedDs))
            guardAfter.onEnterLock(1_760_000_600_000L, false)
            assertEquals(13, SettingsRepository(sharedDs).load()?.priorMusicVolume)

            assertTrue(guardAfter.restoreIfNeeded())
            assertEquals(13, backendAfter.volume)
            assertNull(SettingsRepository(sharedDs).load())
        }

        // 4. 重開機已逾結束時間：立刻還原原音量並清快照
        run {
            val ds = InMemoryPreferencesDataStore()
            val repo = SettingsRepository(ds)
            repo.save(
                MuteRecoverySnapshot(
                    mutedByApp = true,
                    priorMusicVolume = 9,
                    priorMusicMuted = false,
                    lockEndEpochMs = 1_760_000_000_000L,
                    isTestMode = false
                )
            )
            val backend = FakeMediaBackend(initialVolume = 0)
            val guard = MediaMuteGuard(backend, repo)
            assertTrue(guard.restoreIfNeeded())
            assertEquals(9, backend.volume)
            assertNull(repo.load())
        }

        // 5. Android 17 背景還原被靜默忽略：保留快照回傳 false，前景重試成功後才清鍵
        run {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val backend = FakeMediaBackend(initialVolume = 11)
            val guard = MediaMuteGuard(backend, repo)

            guard.onEnterLock(1_760_000_000_000L, false)
            backend.ignoreWrites = true
            assertFalse(guard.restoreIfNeeded())
            assertNotNull("Snapshot must remain when background restore ignored", repo.load())
            assertEquals(11, repo.load()!!.priorMusicVolume)

            backend.ignoreWrites = false
            assertTrue(guard.restoreIfNeeded())
            assertEquals(11, backend.volume)
            assertNull("Snapshot must be cleared after foreground retry succeeds", repo.load())
        }

        // 6. 關閉自動靜音（未寫入快照）：完全不動音量
        run {
            val repo = SettingsRepository(InMemoryPreferencesDataStore())
            val backend = FakeMediaBackend(initialVolume = 6)
            val guard = MediaMuteGuard(backend, repo)
            assertTrue(guard.restoreIfNeeded())
            assertEquals(6, backend.volume)
            assertEquals(0, backend.setVolumeCalls)
            assertEquals(0, backend.unmuteCalls)
        }
    }

    @Test
    fun story3_allAndroidMainSourcesContainZeroNonMediaStreamOrDndTokens() {
        val androidRoot = resolveAndroidRootDir()
        val scanDirs = listOf(
            File(androidRoot, "app/src/main"),
            File(androidRoot, "core-domain/src/main")
        )
        val forbiddenTokens = listOf(
            "STREAM_RING",
            "STREAM_ALARM",
            "STREAM_VOICE_CALL",
            "STREAM_NOTIFICATION",
            "setRingerMode",
            "ACCESS_NOTIFICATION_POLICY"
        )

        var scannedFiles = 0
        for (dir in scanDirs) {
            assertTrue("Expected source dir to exist: ${dir.absolutePath}", dir.exists())
            dir.walkTopDown()
                .filter { it.isFile && (it.extension == "kt" || it.extension == "xml") }
                .forEach { file ->
                    scannedFiles++
                    val content = file.readText()
                    for (token in forbiddenTokens) {
                        assertFalse(
                            "Forbidden token '$token' found in ${file.relativeTo(androidRoot).path}",
                            content.contains(token)
                        )
                    }
                }
        }
        assertTrue("Expected to scan Android main source files, scanned=$scannedFiles", scannedFiles >= 20)
    }

    // =========================================================================
    // 故事 4：舊版 v1.0.0 實體 DataStore 僅含舊 7 鍵無損升級
    // =========================================================================

    @Test
    fun story4_physicalLegacyV100DataStoreUpgradesLosslesslyWithAudioDefaults() = runTest {
        val dir = tempFolder.newFolder("legacy-v100-datastore")
        val dataStore = PreferenceDataStoreFactory.create(
            scope = backgroundScope,
            produceFile = { File(dir, "sleep_enforcer_settings.preferences_pb") }
        )
        val repo = SettingsRepository(dataStore)

        // 精準模擬 v1.0.0 僅存在的 7 個舊鍵
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_SCHEDULE_ENABLED] = true
            prefs[SettingsRepository.KEY_START_HOUR] = 23
            prefs[SettingsRepository.KEY_START_MINUTE] = 30
            prefs[SettingsRepository.KEY_DURATION_MINUTES] = 120
            prefs[SettingsRepository.KEY_ENABLED_DAYS_CSV] = "MONDAY,TUESDAY,WEDNESDAY,THURSDAY,FRIDAY"
            prefs[SettingsRepository.KEY_PRE_WARNING_MINUTES] = 15
            prefs[SettingsRepository.KEY_REMINDER_MESSAGE] = "明天早起運動"
        }

        val upgraded = repo.getCurrentSettings()
        assertEquals(true, upgraded.scheduleEnabled)
        assertEquals(23, upgraded.startHour)
        assertEquals(30, upgraded.startMinute)
        assertEquals(120, upgraded.durationMinutes)
        assertEquals(SleepSettings.WEEKDAYS, upgraded.enabledDays)
        assertEquals(15, upgraded.preWarningMinutes)
        assertEquals("明天早起運動", upgraded.reminderMessage)

        // 新版 3 個音訊欄位自動套用預設值
        assertEquals(ReminderMode.AudioOnly, upgraded.reminderMode)
        assertEquals(60, upgraded.musicVolumePercent)
        assertTrue(upgraded.autoMuteOnLock)
    }

    // =========================================================================
    // Helpers & Fakes
    // =========================================================================

    private fun resolveAndroidRootDir(): File {
        val cwd = File(System.getProperty("user.dir") ?: ".")
        return when {
            File(cwd, "src/main/AndroidManifest.xml").exists() -> cwd.parentFile
            File(cwd, "app/src/main/AndroidManifest.xml").exists() -> cwd
            File(cwd, "android/app/src/main/AndroidManifest.xml").exists() -> File(cwd, "android")
            else -> error("Unable to locate android root from ${cwd.absolutePath}")
        }
    }

    private fun computeRms(samples: ShortArray, startInclusive: Int, endExclusive: Int): Double {
        if (endExclusive <= startInclusive) return 0.0
        var sumSq = 0.0
        for (i in startInclusive until endExclusive) {
            val v = samples[i].toDouble()
            sumSq += v * v
        }
        return sqrt(sumSq / (endExclusive - startInclusive).toDouble())
    }

    private class FakeMelodyPlayer(
        private val callStateChecker: CallStateChecker = CallStateChecker { false }
    ) : SleepMelodyPlayer {
        private val _isPlaying = MutableStateFlow(false)
        override val isPlaying: StateFlow<Boolean> = _isPlaying
        val played = mutableListOf<Pair<MelodyKind, Int>>()
        var stopCalls: Int = 0

        override fun play(
            kind: MelodyKind,
            volumePercent: Int,
            skipIfInCall: Boolean,
            onFinished: (() -> Unit)?
        ): Boolean {
            if (skipIfInCall && callStateChecker.isInCallOrRinging()) {
                return false
            }
            played += (kind to volumePercent)
            _isPlaying.value = true
            return true
        }

        override fun stop() {
            stopCalls++
            _isPlaying.value = false
        }
    }

    private class FakeMediaBackend(
        initialVolume: Int,
        initialMuted: Boolean = false,
        private val maxVolume: Int = 15
    ) : MediaAudioBackend {
        var volume: Int = initialVolume
        var muted: Boolean = initialMuted
        var ignoreWrites: Boolean = false
        var setVolumeCalls: Int = 0
        var unmuteCalls: Int = 0

        override fun getMusicVolume(): Int = volume
        override fun getMusicMaxVolume(): Int = maxVolume
        override fun isMusicMuted(): Boolean = muted

        override fun setMusicVolume(volume: Int) {
            setVolumeCalls++
            if (!ignoreWrites) {
                this.volume = volume.coerceIn(0, maxVolume)
                if (this.volume > 0) muted = false
            }
        }

        override fun ensureMusicUnmuted() {
            unmuteCalls++
            if (!ignoreWrites) {
                muted = false
            }
        }
    }

    private class FakeGateway(
        private val allowPreviewStart: Boolean
    ) : SleepEngineGateway {
        private val settings = SleepSettings()
        private val _runtime = MutableStateFlow(
            LockRuntimeSnapshot(
                guardState = SleepGuardState.Paused(settings),
                settings = settings,
                accessibilityServiceConnected = true,
                lastUpdatedEpochMs = 0L,
                testCompletedEventId = 0L
            )
        )
        private val _isPreviewPlaying = MutableStateFlow(false)

        override val runtimeSnapshot: StateFlow<LockRuntimeSnapshot> = _runtime.asStateFlow()
        override val settingsFlow: Flow<SleepSettings> = MutableStateFlow(settings)
        override val isMelodyPreviewPlaying: StateFlow<Boolean> = _isPreviewPlaying.asStateFlow()

        val previewVolumes = mutableListOf<Int>()
        val startedTestDurations = mutableListOf<Int>()
        var stopPreviewCalls: Int = 0

        override fun currentPermissionSnapshot(): PermissionSnapshot = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = true,
            notificationGranted = true,
            exactAlarmGranted = true,
            batteryOptimizationIgnored = true
        )

        override suspend fun saveSettings(settings: SleepSettings): LockRuntimeSnapshot = _runtime.value

        override suspend fun startTestLock(durationSeconds: Int): Boolean {
            startedTestDurations += durationSeconds
            return true
        }

        override suspend fun evaluateNow(triggerSource: TriggerSource): LockRuntimeSnapshot = _runtime.value
        override fun consumeTestCompletedEvent(eventId: Long) = Unit

        override fun startMelodyPreview(volumePercent: Int): Boolean {
            previewVolumes += volumePercent
            if (allowPreviewStart) {
                _isPreviewPlaying.value = true
            }
            return allowPreviewStart
        }

        override fun stopMelodyPreview() {
            stopPreviewCalls++
            _isPreviewPlaying.value = false
        }
    }

    companion object {
        private val FIXED_NOW: LocalDateTime = LocalDateTime.of(2026, 12, 21, 22, 0, 0)
    }
}
