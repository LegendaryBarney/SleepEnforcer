package com.sleepenforcer.android

import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.sync.SyncConnectionState
import com.sleepenforcer.android.sync.SyncCoordinator
import com.sleepenforcer.android.sync.SyncPairOutcome
import com.sleepenforcer.android.sync.SyncStatusSnapshot
import com.sleepenforcer.android.ui.MainTab
import com.sleepenforcer.android.ui.MainViewModel
import com.sleepenforcer.android.ui.SleepEngineGateway
import com.sleepenforcer.android.ui.SyncGateway
import com.sleepenforcer.android.ui.WorkGuardGateway
import com.sleepenforcer.android.work.WorkSensorStatus
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.sync.SyncFlags
import com.sleepenforcer.domain.work.DailyHealthStats
import com.sleepenforcer.domain.work.HpFeedbackTier
import com.sleepenforcer.domain.work.SedentaryPreset
import com.sleepenforcer.domain.work.WorkGuardSettings
import com.sleepenforcer.domain.work.WorkGuardSnapshot
import com.sleepenforcer.domain.work.WorkGuardState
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
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.time.DayOfWeek
import java.time.Duration
import java.time.LocalDate
import java.time.LocalDateTime

@OptIn(ExperimentalCoroutinesApi::class)
class MainViewModelSyncAndWorkTest {

    private val testDispatcher = StandardTestDispatcher()

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
    }

    @After
    fun tearDown() {
        Dispatchers.resetMain()
    }

    @Test
    fun tabSwitchingAndUpdateScrollNonceWorkAcrossAllTabs() = runTest {
        val viewModel = createViewModel()
        advanceUntilIdle()

        assertEquals(MainTab.Night, viewModel.uiState.value.selectedTab)

        viewModel.onSelectTab(MainTab.Work)
        assertEquals(MainTab.Work, viewModel.uiState.value.selectedTab)
        viewModel.onNotificationOpenUpdateSection()
        assertEquals(1L, viewModel.uiState.value.scrollToUpdateSectionNonce)
        viewModel.consumeScrollToUpdateSection()
        assertEquals(0L, viewModel.uiState.value.scrollToUpdateSectionNonce)

        viewModel.onSelectTab(MainTab.Sync)
        assertEquals(MainTab.Sync, viewModel.uiState.value.selectedTab)
        viewModel.onNotificationOpenUpdateSection()
        assertEquals(1L, viewModel.uiState.value.scrollToUpdateSectionNonce)
        viewModel.consumeScrollToUpdateSection()
        assertEquals(0L, viewModel.uiState.value.scrollToUpdateSectionNonce)
    }

    @Test
    fun workGuardDefaultsKeepLocationOffAndSupportPresetsClampingAndSave() = runTest {
        val workGateway = FakeWorkGuardGateway()
        val viewModel = createViewModel(workGateway = workGateway)
        advanceUntilIdle()

        val initial = viewModel.uiState.value.workDraftSettings
        assertFalse(initial.enabled)
        assertFalse(initial.allDayEyeCare)
        assertTrue(initial.stepDetectionEnabled)
        assertEquals(30, initial.stepThreshold)
        assertFalse(initial.locationMoveEnabled)
        assertFalse(viewModel.uiState.value.workHasUnsavedChanges)

        // 套用三組預設節奏
        viewModel.onWorkPresetSelected(SedentaryPreset.StrictHealth)
        var draft = viewModel.uiState.value.workDraftSettings
        assertEquals(20, draft.eyeIntervalMinutes)
        assertEquals(40, draft.eyeDurationSeconds)
        assertEquals(3, draft.sedentaryMultiplier)
        assertEquals(5, draft.sedentaryBreakMinutes)
        assertTrue(viewModel.uiState.value.workHasUnsavedChanges)

        viewModel.onWorkPresetSelected(SedentaryPreset.DeepFlow)
        draft = viewModel.uiState.value.workDraftSettings
        assertEquals(50, draft.eyeIntervalMinutes)
        assertEquals(1, draft.sedentaryMultiplier)

        viewModel.onWorkPresetSelected(SedentaryPreset.FlowBalanced)
        draft = viewModel.uiState.value.workDraftSettings
        assertEquals(25, draft.eyeIntervalMinutes)
        assertEquals(2, draft.sedentaryMultiplier)

        // 邊界夾限測試（含跨午夜時段）
        viewModel.onWorkEnabledChanged(true)
        viewModel.onWorkAllDayEyeCareChanged(true)
        viewModel.onWorkStartTimeChanged(22, 0)
        viewModel.onWorkEndTimeChanged(6, 30)
        viewModel.onWorkDayToggled(DayOfWeek.MONDAY)
        viewModel.onWorkEyeIntervalChanged(5)
        assertEquals(WorkGuardSettings.MIN_EYE_INTERVAL_MINUTES, viewModel.uiState.value.workDraftSettings.eyeIntervalMinutes)
        viewModel.onWorkEyeIntervalChanged(200)
        assertEquals(WorkGuardSettings.MAX_EYE_INTERVAL_MINUTES, viewModel.uiState.value.workDraftSettings.eyeIntervalMinutes)
        viewModel.onWorkEyeDurationChanged(1)
        assertEquals(WorkGuardSettings.MIN_EYE_DURATION_SECONDS, viewModel.uiState.value.workDraftSettings.eyeDurationSeconds)
        viewModel.onWorkEyeDurationChanged(999)
        assertEquals(WorkGuardSettings.MAX_EYE_DURATION_SECONDS, viewModel.uiState.value.workDraftSettings.eyeDurationSeconds)
        viewModel.onWorkSedentaryMultiplierChanged(0)
        assertEquals(WorkGuardSettings.MIN_SEDENTARY_MULTIPLIER, viewModel.uiState.value.workDraftSettings.sedentaryMultiplier)
        viewModel.onWorkSedentaryMultiplierChanged(10)
        assertEquals(WorkGuardSettings.MAX_SEDENTARY_MULTIPLIER, viewModel.uiState.value.workDraftSettings.sedentaryMultiplier)
        viewModel.onWorkSedentaryBreakMinutesChanged(0)
        assertEquals(WorkGuardSettings.MIN_SEDENTARY_BREAK_MINUTES, viewModel.uiState.value.workDraftSettings.sedentaryBreakMinutes)
        viewModel.onWorkSedentaryBreakMinutesChanged(90)
        assertEquals(WorkGuardSettings.MAX_SEDENTARY_BREAK_MINUTES, viewModel.uiState.value.workDraftSettings.sedentaryBreakMinutes)
        viewModel.onWorkStepThresholdChanged(3)
        assertEquals(WorkGuardSettings.MIN_STEP_THRESHOLD, viewModel.uiState.value.workDraftSettings.stepThreshold)
        viewModel.onWorkStepThresholdChanged(180)
        assertEquals(WorkGuardSettings.MAX_STEP_THRESHOLD, viewModel.uiState.value.workDraftSettings.stepThreshold)

        // 儲存後同步回 Saved 並清除 Dirty
        viewModel.onWorkSelectEveryDay()
        viewModel.onWorkLocationMoveChanged(true)
        viewModel.saveWorkDraftSettings()
        advanceUntilIdle()

        val saved = viewModel.uiState.value.workSavedSettings
        assertTrue(saved.enabled)
        assertTrue(saved.allDayEyeCare)
        assertEquals(22, saved.workStartHour)
        assertEquals(6, saved.workEndHour)
        assertEquals(30, saved.workEndMinute)
        assertEquals(SleepSettings.EVERY_DAY, saved.workDays)
        assertTrue(saved.locationMoveEnabled)
        assertFalse(viewModel.uiState.value.workHasUnsavedChanges)
        assertEquals(MainViewModel.MSG_WORK_SETTINGS_SAVED, viewModel.uiState.value.snackbarMessage)
        assertEquals(1, workGateway.saveCalls.size)
    }

    @Test
    fun workPreviewTestAndRemoteResetBadgePropagateProperly() = runTest {
        val workGateway = FakeWorkGuardGateway()
        val viewModel = createViewModel(workGateway = workGateway)
        advanceUntilIdle()

        viewModel.onPreviewEyeCareBanner()
        assertEquals(1, workGateway.previewCalls)
        assertEquals(MainViewModel.MSG_EYE_PREVIEW_STARTED, viewModel.uiState.value.snackbarMessage)

        viewModel.onStartSedentaryBreakTest()
        assertEquals(1, workGateway.sedentaryTestCalls)

        // 遠端活動重置標記反映至 UI 狀態
        workGateway.emitRemoteReset("已由電腦活動重置")
        advanceUntilIdle()
        assertTrue(viewModel.uiState.value.workSnapshot.isRecentlyResetByRemote)
        assertEquals("已由電腦活動重置", viewModel.uiState.value.workSnapshot.remoteResetStatusText)

        // 夜間鎖期間阻擋預覽與久坐測試
        workGateway.allowPreviewOrTest = false
        viewModel.onPreviewEyeCareBanner()
        assertEquals(MainViewModel.MSG_WORK_BLOCKED_BY_NIGHT_LOCK, viewModel.uiState.value.snackbarMessage)
        viewModel.onStartSedentaryBreakTest()
        assertEquals(MainViewModel.MSG_WORK_BLOCKED_BY_NIGHT_LOCK, viewModel.uiState.value.snackbarMessage)
    }

    @Test
    fun syncFlagsToggleIndividuallyAndDefaultAllOn() = runTest {
        val syncGateway = FakeSyncGateway()
        val viewModel = createViewModel(syncGateway = syncGateway)
        advanceUntilIdle()

        assertEquals(SyncFlags(true, true, true, true), viewModel.uiState.value.syncSnapshot.flags)

        viewModel.onSyncNightFlagChanged(false)
        advanceUntilIdle()
        assertEquals(SyncFlags(false, true, true, true), viewModel.uiState.value.syncSnapshot.flags)

        viewModel.onSyncAudioFlagChanged(false)
        advanceUntilIdle()
        assertEquals(SyncFlags(false, false, true, true), viewModel.uiState.value.syncSnapshot.flags)

        viewModel.onSyncWorkFlagChanged(false)
        advanceUntilIdle()
        assertEquals(SyncFlags(false, false, false, true), viewModel.uiState.value.syncSnapshot.flags)

        viewModel.onSyncActivityFlagChanged(false)
        advanceUntilIdle()
        assertEquals(SyncFlags(false, false, false, false), viewModel.uiState.value.syncSnapshot.flags)

        assertEquals(4, syncGateway.flagUpdates.size)
    }

    @Test
    fun syncQrPairingPinValidationImmediateSyncAndUnpairWorkCleanly() = runTest {
        val syncGateway = FakeSyncGateway()
        val viewModel = createViewModel(syncGateway = syncGateway)
        advanceUntilIdle()

        // 1. QR 掃描對話框開啟與成功配對
        viewModel.onOpenQrScanner()
        assertTrue(viewModel.uiState.value.showQrScannerDialog)

        syncGateway.nextPairOutcome = SyncPairOutcome.Success("BARNEY-PC", "192.168.1.25", 47821)
        viewModel.onQrCodeScanned("SE1|192.168.1.25|47821|0123456789abcdef|AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA|9999999999")
        advanceUntilIdle()

        assertFalse(viewModel.uiState.value.showQrScannerDialog)
        assertFalse(viewModel.uiState.value.syncIsPairing)
        assertNull(viewModel.uiState.value.syncPairErrorMessage)
        assertTrue(viewModel.uiState.value.syncSnapshot.paired)
        assertEquals("BARNEY-PC", viewModel.uiState.value.syncSnapshot.peerDeviceName)

        // 2. 立即同步
        viewModel.onTriggerImmediateSync()
        advanceUntilIdle()
        assertEquals(1, syncGateway.immediateSyncCalls)
        assertFalse(viewModel.uiState.value.syncIsSyncing)

        // 3. 解除配對
        viewModel.onUnpairClick()
        advanceUntilIdle()
        assertEquals(1, syncGateway.unpairCalls)
        assertFalse(viewModel.uiState.value.syncSnapshot.paired)
        assertEquals(MainViewModel.MSG_SYNC_UNPAIRED, viewModel.uiState.value.snackbarMessage)

        // 4. 手動 6 位數 PIN 輸入驗證
        viewModel.onManualIpChanged("")
        viewModel.onPairByPinClick()
        assertEquals("請輸入電腦區網 IP 位址（例如 192.168.1.10）", viewModel.uiState.value.syncPairErrorMessage)

        viewModel.onManualIpChanged("192.168.1.25")
        viewModel.onManualPortChanged("80")
        viewModel.onPairByPinClick()
        assertEquals("請輸入有效的 TCP 埠號（1024–65535）", viewModel.uiState.value.syncPairErrorMessage)

        viewModel.onManualPortChanged("47821")
        viewModel.onManualPinChanged("123")
        viewModel.onPairByPinClick()
        assertEquals("請輸入電腦畫面上的 6 位數配對碼", viewModel.uiState.value.syncPairErrorMessage)

        // 合法 PIN（含空格）失敗回傳友善訊息
        syncGateway.nextPairOutcome = SyncPairOutcome.Failure("配對碼已過期或錯誤")
        viewModel.onManualPinChanged("482 913")
        viewModel.onPairByPinClick()
        advanceUntilIdle()
        assertEquals("配對碼已過期或錯誤", viewModel.uiState.value.syncPairErrorMessage)
        assertEquals(listOf("482913"), syncGateway.pinAttempts)

        // 合法 PIN 成功清空輸入欄
        syncGateway.nextPairOutcome = SyncPairOutcome.Success("BARNEY-PC", "192.168.1.25", 47821)
        viewModel.onPairByPinClick()
        advanceUntilIdle()
        assertNull(viewModel.uiState.value.syncPairErrorMessage)
        assertEquals("", viewModel.uiState.value.syncManualPinInput)
        assertTrue(viewModel.uiState.value.syncSnapshot.paired)
    }

    @Test
    fun healthStatsExposeAndPropagateUpdatesFromWorkGuardGateway() = runTest {
        val workGateway = FakeWorkGuardGateway()
        val viewModel = createViewModel(workGateway = workGateway)
        advanceUntilIdle()

        assertEquals(DailyHealthStats.INITIAL_HP, viewModel.uiState.value.healthStats.eyeHp)
        assertEquals(DailyHealthStats.INITIAL_HP, viewModel.uiState.value.healthStats.sedentaryHp)

        val updated = DailyHealthStats(
            dateIso = "2026-12-24",
            eyeRemindedCount = 3,
            eyeCompletedCount = 3,
            eyeHp = 90,
            sedentaryRemindedCount = 2,
            sedentaryCompletedCount = 1,
            sedentaryHp = 55
        )
        workGateway.emitHealthStats(updated)
        advanceUntilIdle()

        val actual = viewModel.uiState.value.healthStats
        assertEquals(updated, actual)
        assertEquals(HpFeedbackTier.Great, actual.eyeFeedbackTier())
        assertEquals("超棒！", actual.eyeFeedbackMessage())
        assertEquals(HpFeedbackTier.Steady, actual.sedentaryFeedbackTier())
        assertEquals("還不錯，再多休息一下會更穩", actual.sedentaryFeedbackMessage())
    }

    @Test
    fun preWarningCheckboxDisablesAndRestoresMinutesWhilePreservingAudioPrefs() = runTest {
        val viewModel = createViewModel()
        advanceUntilIdle()

        viewModel.onReminderModeSelected(ReminderMode.AudioAndNotification)
        viewModel.onMusicVolumeChanged(85)
        viewModel.onPreWarningSelected(10)

        viewModel.onPreWarningEnabledChanged(false)
        assertEquals(0, viewModel.uiState.value.draftSettings.preWarningMinutes)
        assertEquals(ReminderMode.AudioAndNotification, viewModel.uiState.value.draftSettings.reminderMode)
        assertEquals(85, viewModel.uiState.value.draftSettings.musicVolumePercent)
        assertTrue(viewModel.uiState.value.hasUnsavedChanges)

        viewModel.onPreWarningEnabledChanged(true)
        assertEquals(10, viewModel.uiState.value.draftSettings.preWarningMinutes)
        assertEquals(ReminderMode.AudioAndNotification, viewModel.uiState.value.draftSettings.reminderMode)
        assertEquals(85, viewModel.uiState.value.draftSettings.musicVolumePercent)

        // 若初始已儲存為關閉（0），重新勾選應還原預設 5 分鐘
        val sleepGateway = MinimalSleepEngineGateway(
            initialSettings = SleepSettings(preWarningMinutes = 0)
        )
        val vmDisabled = createViewModel(sleepGateway = sleepGateway)
        advanceUntilIdle()
        vmDisabled.onPreWarningEnabledChanged(true)
        assertEquals(SleepSettings.DEFAULT_PRE_WARNING_MINUTES, vmDisabled.uiState.value.draftSettings.preWarningMinutes)
    }

    @Test
    fun remoteSettingsUpdateWhileDirtyShowsSnackbarWithoutOverwritingDraft() = runTest {
        val sleepGateway = MinimalSleepEngineGateway()
        val workGateway = FakeWorkGuardGateway()
        val viewModel = createViewModel(sleepGateway = sleepGateway, workGateway = workGateway)
        advanceUntilIdle()

        // 夜間設定有未存變更時收到遠端新設定
        viewModel.onStartTimeChanged(3, 0)
        assertTrue(viewModel.uiState.value.hasUnsavedChanges)
        sleepGateway.emitRemoteSettings(SleepSettings(startHour = 2, startMinute = 15))
        advanceUntilIdle()

        assertEquals(2, viewModel.uiState.value.savedSettings.startHour)
        assertEquals(15, viewModel.uiState.value.savedSettings.startMinute)
        assertEquals(3, viewModel.uiState.value.draftSettings.startHour)
        assertEquals(MainViewModel.MSG_REMOTE_SETTINGS_RECEIVED_WHILE_DIRTY, viewModel.uiState.value.snackbarMessage)

        // 久坐設定有未存變更時收到遠端新設定
        viewModel.consumeSnackbarMessage()
        viewModel.onWorkEyeIntervalChanged(35)
        assertTrue(viewModel.uiState.value.workHasUnsavedChanges)
        workGateway.emitRemoteSettings(WorkGuardSettings(eyeIntervalMinutes = 40))
        advanceUntilIdle()

        assertEquals(40, viewModel.uiState.value.workSavedSettings.eyeIntervalMinutes)
        assertEquals(35, viewModel.uiState.value.workDraftSettings.eyeIntervalMinutes)
        assertEquals(MainViewModel.MSG_REMOTE_SETTINGS_RECEIVED_WHILE_DIRTY, viewModel.uiState.value.snackbarMessage)
    }

    @Test
    fun immediateSyncDoesNotFakeSuccessWhenOfflineOrLegacySyncAck() = runTest {
        val syncGateway = FakeSyncGateway()
        val viewModel = createViewModel(syncGateway = syncGateway)
        advanceUntilIdle()

        // A: 離線且 lastErrorMessage 為空 -> 絕不假報完成
        syncGateway.nextImmediateSyncSnapshot = SyncStatusSnapshot(
            connectionState = SyncConnectionState.Offline,
            paired = true,
            statusMessage = "未在同區網（離線照常守護）",
            lastErrorMessage = null
        )
        viewModel.onTriggerImmediateSync()
        advanceUntilIdle()
        assertNotEquals(MainViewModel.MSG_SYNC_COMPLETED, viewModel.uiState.value.snackbarMessage)
        assertEquals("未在同區網（離線照常守護）", viewModel.uiState.value.snackbarMessage)

        // B: 舊版電腦 SyncAck（Connected 但提示舊版且無「剛才同步」）-> 絕不假報完成
        syncGateway.nextImmediateSyncSnapshot = SyncStatusSnapshot(
            connectionState = SyncConnectionState.Connected,
            paired = true,
            statusMessage = SyncCoordinator.MSG_LEGACY_HOST_UPDATE_HINT,
            lastErrorMessage = null
        )
        viewModel.onTriggerImmediateSync()
        advanceUntilIdle()
        assertNotEquals(MainViewModel.MSG_SYNC_COMPLETED, viewModel.uiState.value.snackbarMessage)
        assertEquals(SyncCoordinator.MSG_LEGACY_HOST_UPDATE_HINT, viewModel.uiState.value.snackbarMessage)

        // C: Connected 但未含「剛才同步」-> 絕不假報完成
        syncGateway.nextImmediateSyncSnapshot = SyncStatusSnapshot(
            connectionState = SyncConnectionState.Connected,
            paired = true,
            statusMessage = "已連線",
            lastErrorMessage = null
        )
        viewModel.onTriggerImmediateSync()
        advanceUntilIdle()
        assertNotEquals(MainViewModel.MSG_SYNC_COMPLETED, viewModel.uiState.value.snackbarMessage)

        // D: 有明確錯誤 -> 優先顯示 lastErrorMessage
        syncGateway.nextImmediateSyncSnapshot = SyncStatusSnapshot(
            connectionState = SyncConnectionState.Error,
            paired = true,
            statusMessage = "同步失敗",
            lastErrorMessage = "連線逾時"
        )
        viewModel.onTriggerImmediateSync()
        advanceUntilIdle()
        assertEquals("連線逾時", viewModel.uiState.value.snackbarMessage)

        // E: 真正收到 StateExchange（Connected + 剛才同步）-> 才顯示完成
        syncGateway.nextImmediateSyncSnapshot = SyncStatusSnapshot(
            connectionState = SyncConnectionState.Connected,
            paired = true,
            statusMessage = SyncCoordinator.MSG_SYNCED_JUST_NOW,
            lastErrorMessage = null
        )
        viewModel.onTriggerImmediateSync()
        advanceUntilIdle()
        assertEquals(MainViewModel.MSG_SYNC_COMPLETED, viewModel.uiState.value.snackbarMessage)
    }

    private fun createViewModel(
        sleepGateway: SleepEngineGateway = MinimalSleepEngineGateway(),
        workGateway: WorkGuardGateway = FakeWorkGuardGateway(),
        syncGateway: SyncGateway = FakeSyncGateway()
    ): MainViewModel = MainViewModel(
        gateway = sleepGateway,
        nowProvider = { LocalDateTime.of(2026, 12, 21, 14, 0, 0) },
        startClockTicker = false,
        workGuardGateway = workGateway,
        syncGateway = syncGateway
    )

    private class FakeWorkGuardGateway(
        initial: WorkGuardSettings = WorkGuardSettings()
    ) : WorkGuardGateway {
        private val _settings = MutableStateFlow(initial)
        override val settingsFlow: Flow<WorkGuardSettings> = _settings

        private val _snapshot = MutableStateFlow(emptySnapshot())
        override val snapshot: StateFlow<WorkGuardSnapshot> = _snapshot.asStateFlow()

        private val _sensorStatus = MutableStateFlow(WorkSensorStatus())
        override val sensorStatus: StateFlow<WorkSensorStatus> = _sensorStatus.asStateFlow()

        private val _healthStats = MutableStateFlow(DailyHealthStats.initialFor(LocalDate.of(2026, 12, 24)))
        override val healthStats: StateFlow<DailyHealthStats> = _healthStats.asStateFlow()

        val saveCalls = mutableListOf<WorkGuardSettings>()
        var previewCalls = 0
        var sedentaryTestCalls = 0
        var allowPreviewOrTest = true

        override suspend fun saveSettings(settings: WorkGuardSettings): WorkGuardSettings {
            val clean = settings.sanitized()
            saveCalls += clean
            _settings.value = clean
            return clean
        }

        override fun startEyeCarePreview(durationSeconds: Int): Boolean {
            previewCalls += 1
            return allowPreviewOrTest
        }

        override fun startSedentaryBreakTest(durationSeconds: Int): Boolean {
            sedentaryTestCalls += 1
            return allowPreviewOrTest
        }

        override fun refreshPermissionAndSensorState() = Unit

        fun emitHealthStats(stats: DailyHealthStats) {
            _healthStats.value = stats
        }

        fun emitRemoteSettings(settings: WorkGuardSettings) {
            _settings.value = settings.sanitized()
        }

        fun emitRemoteReset(text: String) {
            _snapshot.value = _snapshot.value.copy(
                isRecentlyResetByRemote = true,
                remoteResetStatusText = text
            )
        }

        private fun emptySnapshot() = WorkGuardSnapshot(
            state = WorkGuardState.Disabled,
            previousState = WorkGuardState.Disabled,
            phaseRemaining = Duration.ZERO,
            timeUntilNextCycle = Duration.ZERO,
            timeUntilNextSedentaryBreak = Duration.ZERO,
            isNextCycleSedentaryBreak = false,
            completedEyeCycles = 0,
            sedentaryMultiplier = 2,
            sedentaryBreakMinutes = 5,
            isScreenOffResting = false,
            isPreBreakBannerDismissed = false,
            isAllDayEyeCareOnlyMode = false,
            isRecentlyResetByRemote = false,
            remoteResetStatusText = null,
            shouldEmitEyeCareStartEvent = false,
            shouldEmitPreBreakWarningEvent = false
        )
    }

    private class FakeSyncGateway : SyncGateway {
        private val _status = MutableStateFlow(SyncStatusSnapshot())
        override val statusSnapshot: StateFlow<SyncStatusSnapshot> = _status.asStateFlow()

        val flagUpdates = mutableListOf<SyncFlags>()
        val pinAttempts = mutableListOf<String>()
        var immediateSyncCalls = 0
        var unpairCalls = 0
        var nextPairOutcome: SyncPairOutcome = SyncPairOutcome.Failure("預設失敗")
        var nextImmediateSyncSnapshot: SyncStatusSnapshot? = null

        override suspend fun pairByQrUri(uri: String): SyncPairOutcome {
            applySuccessIfNeeded(nextPairOutcome)
            return nextPairOutcome
        }

        override suspend fun pairByPin(ip: String, port: Int, pin6: String): SyncPairOutcome {
            pinAttempts += pin6
            applySuccessIfNeeded(nextPairOutcome)
            return nextPairOutcome
        }

        private fun applySuccessIfNeeded(outcome: SyncPairOutcome) {
            if (outcome is SyncPairOutcome.Success) {
                _status.value = _status.value.copy(
                    connectionState = SyncConnectionState.Connected,
                    paired = true,
                    peerDeviceName = outcome.peerDeviceName,
                    peerLastIp = outcome.peerIp,
                    peerLastPort = outcome.peerPort,
                    statusMessage = "已連線"
                )
            }
        }

        override suspend fun updateSyncFlags(flags: SyncFlags): SyncStatusSnapshot {
            flagUpdates += flags
            val next = _status.value.copy(flags = flags)
            _status.value = next
            return next
        }

        override suspend fun triggerImmediateSync(): SyncStatusSnapshot {
            immediateSyncCalls += 1
            val overrideSnapshot = nextImmediateSyncSnapshot
            if (overrideSnapshot != null) {
                _status.value = overrideSnapshot
            }
            return _status.value
        }

        override suspend fun unpair(): SyncStatusSnapshot {
            unpairCalls += 1
            val next = SyncStatusSnapshot(connectionState = SyncConnectionState.Unpaired, paired = false)
            _status.value = next
            return next
        }

        override fun setForegroundActive(active: Boolean) = Unit
    }

    private class MinimalSleepEngineGateway(
        initialSettings: SleepSettings = SleepSettings()
    ) : SleepEngineGateway {
        private val _settings = MutableStateFlow(initialSettings)
        private val _runtime = MutableStateFlow(
            LockRuntimeSnapshot(
                guardState = SleepGuardState.Paused(initialSettings),
                settings = initialSettings,
                accessibilityServiceConnected = true,
                lastUpdatedEpochMs = 0L
            )
        )
        override val runtimeSnapshot: StateFlow<LockRuntimeSnapshot> = _runtime.asStateFlow()
        override val settingsFlow: Flow<SleepSettings> = _settings
        override val isMelodyPreviewPlaying: StateFlow<Boolean> = MutableStateFlow(false)
        fun emitRemoteSettings(next: SleepSettings) {
            _settings.value = next.sanitized()
        }
        override fun currentPermissionSnapshot(): PermissionSnapshot = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = true,
            notificationGranted = true,
            exactAlarmGranted = true,
            batteryOptimizationIgnored = true
        )
        override suspend fun saveSettings(settings: SleepSettings): LockRuntimeSnapshot = _runtime.value
        override suspend fun startTestLock(durationSeconds: Int): Boolean = true
        override suspend fun evaluateNow(triggerSource: TriggerSource): LockRuntimeSnapshot = _runtime.value
        override fun consumeTestCompletedEvent(eventId: Long) = Unit
        override fun startMelodyPreview(volumePercent: Int): Boolean = true
        override fun stopMelodyPreview() = Unit
    }
}
