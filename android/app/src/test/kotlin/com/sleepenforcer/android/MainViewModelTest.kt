package com.sleepenforcer.android

import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.platform.PermissionId
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.ui.MainUiState
import com.sleepenforcer.android.ui.MainViewModel
import com.sleepenforcer.android.ui.SleepEngineGateway
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepSettings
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
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.time.DayOfWeek
import java.time.LocalDateTime

@OptIn(ExperimentalCoroutinesApi::class)
class MainViewModelTest {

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
    fun initialLoadSyncsSavedAndDraftSettingsWithNoUnsavedChanges() = runTest {
        val persisted = SleepSettings(
            scheduleEnabled = true,
            startHour = 23,
            startMinute = 45,
            durationMinutes = 90,
            enabledDays = SleepSettings.WEEKDAYS,
            preWarningMinutes = 10,
            reminderMessage = "早點休息"
        )
        val gateway = FakeSleepEngineGateway(initialSettings = persisted)
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )

        advanceUntilIdle()

        val state = viewModel.uiState.value
        assertEquals(persisted, state.savedSettings)
        assertEquals(persisted, state.draftSettings)
        assertEquals("90", state.durationInputText)
        assertFalse(state.hasUnsavedChanges)
        assertFalse(state.isDurationInputOutOfRange)
    }

    @Test
    fun editingDraftSetsHasUnsavedChangesAndSupportsEmptyEnabledDays() = runTest {
        val gateway = FakeSleepEngineGateway(
            initialSettings = SleepSettings(enabledDays = setOf(DayOfWeek.MONDAY))
        )
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        // 取消最後一個勾選的星期
        viewModel.onDayToggled(DayOfWeek.MONDAY)
        assertTrue(viewModel.uiState.value.draftSettings.enabledDays.isEmpty())
        assertTrue(viewModel.uiState.value.hasUnsavedChanges)

        // 儲存後仍保留空集合（不自動補滿）
        viewModel.saveDraftSettings()
        advanceUntilIdle()

        val savedState = viewModel.uiState.value
        assertTrue(savedState.savedSettings.enabledDays.isEmpty())
        assertTrue(savedState.draftSettings.enabledDays.isEmpty())
        assertFalse(savedState.hasUnsavedChanges)
        assertEquals(MainViewModel.MSG_SETTINGS_SAVED, savedState.snackbarMessage)

        // 快捷切換平日與每天
        viewModel.onSelectWeekdays()
        assertEquals(SleepSettings.WEEKDAYS, viewModel.uiState.value.draftSettings.enabledDays)
        viewModel.onSelectEveryDay()
        assertEquals(SleepSettings.EVERY_DAY, viewModel.uiState.value.draftSettings.enabledDays)
    }

    @Test
    fun saveDraftNormalizesBlankOrOverlongReminderAndOutOfRangeDuration() = runTest {
        val gateway = FakeSleepEngineGateway()
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        // 情境 1：空白標語 + 超出上限分鐘數 999
        viewModel.onStartTimeChanged(23, 30)
        viewModel.onDurationInputChanged("999")
        viewModel.onReminderMessageChanged("    ")
        viewModel.onPreWarningSelected(15)
        assertTrue(viewModel.uiState.value.isDurationInputOutOfRange)
        assertTrue(viewModel.uiState.value.hasUnsavedChanges)

        viewModel.saveDraftSettings()
        advanceUntilIdle()

        var saved = viewModel.uiState.value.savedSettings
        assertEquals(23, saved.startHour)
        assertEquals(30, saved.startMinute)
        assertEquals(SleepSettings.MAX_DURATION_MINUTES, saved.durationMinutes)
        assertEquals(SleepSettings.DEFAULT_REMINDER_MESSAGE, saved.reminderMessage)
        assertEquals(15, saved.preWarningMinutes)
        assertEquals("480", viewModel.uiState.value.durationInputText)
        assertFalse(viewModel.uiState.value.hasUnsavedChanges)

        // 情境 2：超過 40 字標語 + 低於下限分鐘數 2
        val longMessage = "睡".repeat(55)
        viewModel.onDurationInputChanged("2")
        viewModel.onReminderMessageChanged(longMessage)
        assertTrue(viewModel.uiState.value.isDurationInputOutOfRange)

        viewModel.saveDraftSettings()
        advanceUntilIdle()

        saved = viewModel.uiState.value.savedSettings
        assertEquals(SleepSettings.MIN_DURATION_MINUTES, saved.durationMinutes)
        assertEquals(SleepSettings.MAX_REMINDER_LENGTH, saved.reminderMessage.length)
        assertEquals("睡".repeat(40), saved.reminderMessage)
        assertEquals("5", viewModel.uiState.value.durationInputText)
    }

    @Test
    fun requestingTestWithMissingRequiredPermissionsShowsGuidanceDialogAndBlocksTest() = runTest {
        val gateway = FakeSleepEngineGateway(
            permissions = PermissionSnapshot(
                accessibilityGranted = false,
                overlayGranted = true,
                notificationGranted = true,
                exactAlarmGranted = true,
                batteryOptimizationIgnored = true
            )
        )
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        viewModel.onRequestRunTest()

        val state = viewModel.uiState.value
        assertTrue(state.showMissingPermissionDialog)
        assertFalse(state.showTestConfirmDialog)
        assertEquals(listOf(PermissionId.ACCESSIBILITY), state.missingPermissions.map { it.id })
        assertEquals(PermissionId.RESTRICTED_SETTINGS, state.permissionSnapshot.items.first().id)
        assertFalse(state.permissionSnapshot.items.first().isGranted)
        assertTrue(gateway.startedTestDurations.isEmpty())

        // 使用者從系統設定頁授權後返回觸發 ON_RESUME 刷新 -> 自動更新權限並關閉缺漏對話框
        gateway.permissions = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = true,
            notificationGranted = true,
            exactAlarmGranted = true,
            batteryOptimizationIgnored = true
        )
        viewModel.refreshPermissionsAndState()
        advanceUntilIdle()

        assertTrue(viewModel.uiState.value.permissionSnapshot.hasAllRequiredPermissions)
        assertTrue(viewModel.uiState.value.permissionSnapshot.items.first().isGranted)
        assertFalse(viewModel.uiState.value.showMissingPermissionDialog)
        assertEquals(1, gateway.evaluateNowCount)
    }

    @Test
    fun requestingTestWithOnlyRequiredPermissionsReadyEntersConfirmDialogWithoutBlocking() = runTest {
        val gateway = FakeSleepEngineGateway(
            permissions = PermissionSnapshot(
                accessibilityGranted = true,
                overlayGranted = true,
                notificationGranted = false,
                exactAlarmGranted = false,
                batteryOptimizationIgnored = false
            ),
            startTestReturnValue = true
        )
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        val permissions = viewModel.uiState.value.permissionSnapshot
        assertTrue(permissions.hasAllRequiredPermissions)
        assertEquals(2, permissions.requiredReadyCount)
        assertEquals(2, permissions.requiredTotalCount)
        assertTrue(permissions.missingRequiredItems().isEmpty())
        assertTrue(permissions.items.first().isGranted)

        viewModel.onRequestRunTest()

        assertFalse(viewModel.uiState.value.showMissingPermissionDialog)
        assertTrue(viewModel.uiState.value.showTestConfirmDialog)

        viewModel.onConfirmStartTest()
        advanceUntilIdle()

        assertEquals(listOf(MainUiState.DEFAULT_TEST_SECONDS), gateway.startedTestDurations)
    }

    @Test
    fun requestingTestWithAllRequiredPermissionsShowsConfirmDialogAndStartsTest() = runTest {
        val gateway = FakeSleepEngineGateway(
            permissions = ALL_GRANTED_PERMISSIONS,
            startTestReturnValue = true
        )
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        viewModel.onSelectTestSeconds(30)
        viewModel.onRequestRunTest()

        assertFalse(viewModel.uiState.value.showMissingPermissionDialog)
        assertTrue(viewModel.uiState.value.showTestConfirmDialog)
        assertEquals(30, viewModel.uiState.value.selectedTestSeconds)

        viewModel.onConfirmStartTest()
        advanceUntilIdle()

        assertFalse(viewModel.uiState.value.showTestConfirmDialog)
        assertEquals(listOf(30), gateway.startedTestDurations)
        assertNull(viewModel.uiState.value.snackbarMessage)
    }

    @Test
    fun confirmStartTestDuringScheduledLockShowsSnackbarNotice() = runTest {
        val gateway = FakeSleepEngineGateway(
            permissions = ALL_GRANTED_PERMISSIONS,
            startTestReturnValue = false
        )
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        viewModel.onRequestRunTest()
        viewModel.onConfirmStartTest()
        advanceUntilIdle()

        assertEquals(
            MainViewModel.MSG_CANNOT_TEST_DURING_SCHEDULED_LOCK,
            viewModel.uiState.value.snackbarMessage
        )
        viewModel.consumeSnackbarMessage()
        assertNull(viewModel.uiState.value.snackbarMessage)
    }

    @Test
    fun testCompletedEventOpensCompletionDialogAndConsumesEventOnDismiss() = runTest {
        val gateway = FakeSleepEngineGateway(permissions = ALL_GRANTED_PERMISSIONS)
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        assertFalse(viewModel.uiState.value.showTestCompletedDialog)

        // 模擬協調層發出測試結束事件 #7
        gateway.emitTestCompleted(eventId = 7L)
        advanceUntilIdle()

        assertTrue(viewModel.uiState.value.showTestCompletedDialog)
        assertEquals(7L, viewModel.uiState.value.pendingTestCompletedEventId)

        // 使用者點擊「我知道了」
        viewModel.onDismissTestCompletedDialog()

        assertFalse(viewModel.uiState.value.showTestCompletedDialog)
        assertEquals(0L, viewModel.uiState.value.pendingTestCompletedEventId)
        assertEquals(listOf(7L), gateway.consumedTestEventIds)
    }

    @Test
    fun tickClockUpdatesNowLocalAndScheduleToggleUpdatesDraft() = runTest {
        var currentNow = FIXED_NOW
        val gateway = FakeSleepEngineGateway()
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { currentNow },
            startClockTicker = false
        )
        advanceUntilIdle()

        assertEquals(FIXED_NOW, viewModel.uiState.value.nowLocal)

        currentNow = FIXED_NOW.plusMinutes(5)
        viewModel.tickClock()
        assertEquals(FIXED_NOW.plusMinutes(5), viewModel.uiState.value.nowLocal)

        viewModel.onScheduleEnabledChanged(false)
        assertFalse(viewModel.uiState.value.draftSettings.scheduleEnabled)
        assertTrue(viewModel.uiState.value.hasUnsavedChanges)
    }

    @Test
    fun audioExperienceDraftChangesMarkUnsavedAndPersistOnSave() = runTest {
        val gateway = FakeSleepEngineGateway()
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        assertEquals(ReminderMode.AudioOnly, viewModel.uiState.value.draftSettings.reminderMode)
        assertEquals(60, viewModel.uiState.value.draftSettings.musicVolumePercent)
        assertTrue(viewModel.uiState.value.draftSettings.autoMuteOnLock)
        assertFalse(viewModel.uiState.value.hasUnsavedChanges)

        // 切換提醒方式、音量滑桿與鎖屏自動靜音開關
        viewModel.onReminderModeSelected(ReminderMode.AudioAndNotification)
        assertTrue(viewModel.uiState.value.hasUnsavedChanges)
        assertEquals(ReminderMode.AudioAndNotification, viewModel.uiState.value.draftSettings.reminderMode)

        viewModel.onMusicVolumeChanged(85)
        assertEquals(85, viewModel.uiState.value.draftSettings.musicVolumePercent)

        // 測試越界輸入夾限至 10..100
        viewModel.onMusicVolumeChanged(3)
        assertEquals(10, viewModel.uiState.value.draftSettings.musicVolumePercent)
        viewModel.onMusicVolumeChanged(120)
        assertEquals(100, viewModel.uiState.value.draftSettings.musicVolumePercent)
        viewModel.onMusicVolumeChanged(75)

        viewModel.onAutoMuteOnLockChanged(false)
        assertFalse(viewModel.uiState.value.draftSettings.autoMuteOnLock)
        assertTrue(viewModel.uiState.value.hasUnsavedChanges)

        viewModel.saveDraftSettings()
        advanceUntilIdle()

        val saved = viewModel.uiState.value.savedSettings
        assertEquals(ReminderMode.AudioAndNotification, saved.reminderMode)
        assertEquals(75, saved.musicVolumePercent)
        assertFalse(saved.autoMuteOnLock)
        assertFalse(viewModel.uiState.value.hasUnsavedChanges)
    }

    @Test
    fun toggleMelodyPreviewStartsAndStopsWithCurrentDraftVolume() = runTest {
        val gateway = FakeSleepEngineGateway()
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        viewModel.onMusicVolumeChanged(45)
        assertFalse(viewModel.uiState.value.isMelodyPreviewPlaying)

        // 首次點擊：以目前草稿音量 45% 開始試聽
        viewModel.onToggleMelodyPreview()
        advanceUntilIdle()
        assertEquals(listOf(45), gateway.previewStartedVolumes)
        assertTrue(viewModel.uiState.value.isMelodyPreviewPlaying)
        assertNull(viewModel.uiState.value.snackbarMessage)

        // 播放中再次點擊：立即停止試聽
        viewModel.onToggleMelodyPreview()
        advanceUntilIdle()
        assertEquals(1, gateway.stopPreviewCalls)
        assertFalse(viewModel.uiState.value.isMelodyPreviewPlaying)
    }

    @Test
    fun melodyPreviewBlockedDuringCallShowsFriendlySnackbar() = runTest {
        val gateway = FakeSleepEngineGateway(startPreviewReturnValue = false)
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        viewModel.onToggleMelodyPreview()
        advanceUntilIdle()

        assertFalse(viewModel.uiState.value.isMelodyPreviewPlaying)
        assertEquals(
            MainViewModel.MSG_MELODY_PREVIEW_BLOCKED_IN_CALL,
            viewModel.uiState.value.snackbarMessage
        )
    }

    @Test
    fun onStopMelodyPreviewAndConfirmStartTestStopActivePreview() = runTest {
        val gateway = FakeSleepEngineGateway(
            permissions = ALL_GRANTED_PERMISSIONS,
            startTestReturnValue = true
        )
        val viewModel = MainViewModel(
            gateway = gateway,
            nowProvider = { FIXED_NOW },
            startClockTicker = false
        )
        advanceUntilIdle()

        // 離開畫面（ON_STOP）觸發 onStopMelodyPreview
        viewModel.onToggleMelodyPreview()
        advanceUntilIdle()
        assertTrue(viewModel.uiState.value.isMelodyPreviewPlaying)

        viewModel.onStopMelodyPreview()
        advanceUntilIdle()
        assertFalse(viewModel.uiState.value.isMelodyPreviewPlaying)
        assertEquals(1, gateway.stopPreviewCalls)

        // 播放試聽中直接點擊確認啟動測試 -> 先停播試聽再啟測試
        viewModel.onToggleMelodyPreview()
        advanceUntilIdle()
        assertTrue(viewModel.uiState.value.isMelodyPreviewPlaying)

        viewModel.onRequestRunTest()
        viewModel.onConfirmStartTest()
        advanceUntilIdle()

        assertEquals(2, gateway.stopPreviewCalls)
        assertFalse(viewModel.uiState.value.isMelodyPreviewPlaying)
        assertEquals(listOf(MainUiState.DEFAULT_TEST_SECONDS), gateway.startedTestDurations)
    }

    private class FakeSleepEngineGateway(
        initialSettings: SleepSettings = SleepSettings(),
        var permissions: PermissionSnapshot = PermissionSnapshot(
            accessibilityGranted = false,
            overlayGranted = false,
            notificationGranted = false,
            exactAlarmGranted = false,
            batteryOptimizationIgnored = false
        ),
        var startTestReturnValue: Boolean = true,
        var startPreviewReturnValue: Boolean = true
    ) : SleepEngineGateway {

        private val _settingsFlow = MutableStateFlow(initialSettings)
        override val settingsFlow: Flow<SleepSettings> = _settingsFlow

        private val _runtimeSnapshot = MutableStateFlow(
            LockRuntimeSnapshot(
                guardState = SleepGuardState.Paused(initialSettings),
                settings = initialSettings,
                accessibilityServiceConnected = permissions.accessibilityGranted,
                lastUpdatedEpochMs = 1_000L,
                testCompletedEventId = 0L
            )
        )
        override val runtimeSnapshot: StateFlow<LockRuntimeSnapshot> = _runtimeSnapshot.asStateFlow()

        private val _isMelodyPreviewPlaying = MutableStateFlow(false)
        override val isMelodyPreviewPlaying: StateFlow<Boolean> = _isMelodyPreviewPlaying.asStateFlow()

        val startedTestDurations = mutableListOf<Int>()
        val consumedTestEventIds = mutableListOf<Long>()
        val previewStartedVolumes = mutableListOf<Int>()
        var stopPreviewCalls: Int = 0
        var evaluateNowCount: Int = 0

        override fun currentPermissionSnapshot(): PermissionSnapshot = permissions

        override suspend fun saveSettings(settings: SleepSettings): LockRuntimeSnapshot {
            val clean = settings.sanitized()
            _settingsFlow.value = clean
            val updated = _runtimeSnapshot.value.copy(
                guardState = if (!clean.scheduleEnabled) {
                    SleepGuardState.Paused(clean)
                } else if (clean.enabledDays.isEmpty()) {
                    SleepGuardState.NoDaysSelected(clean)
                } else {
                    _runtimeSnapshot.value.guardState
                },
                settings = clean
            )
            _runtimeSnapshot.value = updated
            return updated
        }

        override suspend fun startTestLock(durationSeconds: Int): Boolean {
            startedTestDurations += durationSeconds
            return startTestReturnValue
        }

        override suspend fun evaluateNow(triggerSource: TriggerSource): LockRuntimeSnapshot {
            evaluateNowCount += 1
            return _runtimeSnapshot.value
        }

        override fun consumeTestCompletedEvent(eventId: Long) {
            consumedTestEventIds += eventId
            if (_runtimeSnapshot.value.testCompletedEventId == eventId) {
                _runtimeSnapshot.value = _runtimeSnapshot.value.copy(testCompletedEventId = 0L)
            }
        }

        override fun startMelodyPreview(volumePercent: Int): Boolean {
            previewStartedVolumes += volumePercent
            if (startPreviewReturnValue) {
                _isMelodyPreviewPlaying.value = true
            }
            return startPreviewReturnValue
        }

        override fun stopMelodyPreview() {
            stopPreviewCalls += 1
            _isMelodyPreviewPlaying.value = false
        }

        fun emitTestCompleted(eventId: Long) {
            _runtimeSnapshot.value = _runtimeSnapshot.value.copy(
                testCompletedEventId = eventId
            )
        }
    }

    companion object {
        private val FIXED_NOW: LocalDateTime = LocalDateTime.of(2026, 12, 17, 22, 0, 0)

        private val ALL_GRANTED_PERMISSIONS = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = true,
            notificationGranted = true,
            exactAlarmGranted = true,
            batteryOptimizationIgnored = true
        )
    }
}
