package com.sleepenforcer.android.ui

import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.viewModelScope
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.platform.PermissionItemStatus
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.sync.SyncConnectionState
import com.sleepenforcer.android.sync.SyncCoordinator
import com.sleepenforcer.android.sync.SyncPairOutcome
import com.sleepenforcer.android.sync.SyncStatusSnapshot
import com.sleepenforcer.android.update.UpdateCoordinator
import com.sleepenforcer.android.update.UpdateUiSnapshot
import com.sleepenforcer.android.work.WorkGuardCoordinator
import com.sleepenforcer.android.work.WorkSensorStatus
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.sync.QrPayloadParser
import com.sleepenforcer.domain.sync.SyncFlags
import com.sleepenforcer.domain.sync.SyncProtocol
import com.sleepenforcer.domain.update.UpdateCheckResult
import com.sleepenforcer.domain.update.UpdateState
import com.sleepenforcer.domain.work.DailyHealthStats
import com.sleepenforcer.domain.work.SedentaryPreset
import com.sleepenforcer.domain.work.WorkGuardSettings
import com.sleepenforcer.domain.work.WorkGuardSnapshot
import com.sleepenforcer.domain.work.WorkGuardState
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.time.DayOfWeek
import java.time.Duration
import java.time.LocalDate
import java.time.LocalDateTime

/**
 * 雙平台對稱 3 分頁：夜間守護 / 久坐護眼 / 裝置同步。
 */
enum class MainTab {
    Night,
    Work,
    Sync
}

/**
 * 協調層介面抽象，讓 MainViewModel 與 Android Framework 解耦，可直接於純 JVM 單元測試完整互動流程。
 */
interface SleepEngineGateway {
    val runtimeSnapshot: StateFlow<LockRuntimeSnapshot>
    val settingsFlow: Flow<SleepSettings>
    val isMelodyPreviewPlaying: StateFlow<Boolean>
    fun currentPermissionSnapshot(): PermissionSnapshot
    suspend fun saveSettings(settings: SleepSettings): LockRuntimeSnapshot
    suspend fun startTestLock(durationSeconds: Int): Boolean
    suspend fun evaluateNow(triggerSource: TriggerSource = TriggerSource.MANUAL_REFRESH): LockRuntimeSnapshot
    fun consumeTestCompletedEvent(eventId: Long)
    fun startMelodyPreview(volumePercent: Int): Boolean
    fun stopMelodyPreview()
}

/**
 * 實際執行期轉接至全域單例 SleepEngineCoordinator。
 */
class CoordinatorSleepEngineGateway(
    private val coordinator: SleepEngineCoordinator
) : SleepEngineGateway {

    override val runtimeSnapshot: StateFlow<LockRuntimeSnapshot>
        get() = coordinator.runtimeSnapshot

    override val settingsFlow: Flow<SleepSettings>
        get() = coordinator.settingsRepository.settingsFlow

    override val isMelodyPreviewPlaying: StateFlow<Boolean>
        get() = coordinator.isMelodyPreviewPlaying

    override fun currentPermissionSnapshot(): PermissionSnapshot =
        coordinator.currentPermissionSnapshot()

    override suspend fun saveSettings(settings: SleepSettings): LockRuntimeSnapshot =
        coordinator.saveSettings(settings)

    override suspend fun startTestLock(durationSeconds: Int): Boolean =
        coordinator.startTestLock(durationSeconds)

    override suspend fun evaluateNow(triggerSource: TriggerSource): LockRuntimeSnapshot =
        coordinator.evaluateNow(triggerSource)

    override fun consumeTestCompletedEvent(eventId: Long) {
        coordinator.consumeTestCompletedEvent(eventId)
    }

    override fun startMelodyPreview(volumePercent: Int): Boolean =
        coordinator.startMelodyPreview(volumePercent)

    override fun stopMelodyPreview() {
        coordinator.stopMelodyPreview()
    }
}

/**
 * 更新協調層介面抽象，讓 MainViewModel 的更新流程可直接於純 JVM 單元測試注入 Fake。
 */
interface UpdateGateway {
    val snapshot: StateFlow<UpdateUiSnapshot>
    suspend fun checkForUpdates(isManual: Boolean): UpdateCheckResult?
    suspend fun startDownloadAndVerify(): Boolean
    fun cancelDownload()
    fun launchVerifiedInstall(): Boolean
    fun openUnknownAppSourcesSettings(): Boolean
    fun onPermissionResumeCheck(): Boolean
    suspend fun snoozeCurrentUpdate()
    suspend fun skipCurrentUpdate()
    suspend fun setAutoCheckUpdates(enabled: Boolean)
}

/**
 * 實際執行期轉接至全域單例 UpdateCoordinator。
 */
class CoordinatorUpdateGateway(
    private val coordinator: UpdateCoordinator
) : UpdateGateway {
    override val snapshot: StateFlow<UpdateUiSnapshot>
        get() = coordinator.snapshot

    override suspend fun checkForUpdates(isManual: Boolean): UpdateCheckResult? =
        coordinator.checkForUpdates(isManual)

    override suspend fun startDownloadAndVerify(): Boolean =
        coordinator.startDownloadAndVerify()

    override fun cancelDownload() =
        coordinator.cancelDownload()

    override fun launchVerifiedInstall(): Boolean =
        coordinator.launchVerifiedInstall()

    override fun openUnknownAppSourcesSettings(): Boolean =
        coordinator.openUnknownAppSourcesSettings()

    override fun onPermissionResumeCheck(): Boolean =
        coordinator.onPermissionResumeCheck()

    override suspend fun snoozeCurrentUpdate() =
        coordinator.snoozeCurrentUpdate()

    override suspend fun skipCurrentUpdate() =
        coordinator.skipCurrentUpdate()

    override suspend fun setAutoCheckUpdates(enabled: Boolean) =
        coordinator.setAutoCheckUpdates(enabled)
}

private object NoOpUpdateGateway : UpdateGateway {
    private val idleSnapshot = MutableStateFlow(UpdateUiSnapshot())
    override val snapshot: StateFlow<UpdateUiSnapshot> = idleSnapshot
    override suspend fun checkForUpdates(isManual: Boolean): UpdateCheckResult? = null
    override suspend fun startDownloadAndVerify(): Boolean = false
    override fun cancelDownload() = Unit
    override fun launchVerifiedInstall(): Boolean = false
    override fun openUnknownAppSourcesSettings(): Boolean = false
    override fun onPermissionResumeCheck(): Boolean = false
    override suspend fun snoozeCurrentUpdate() = Unit
    override suspend fun skipCurrentUpdate() = Unit
    override suspend fun setAutoCheckUpdates(enabled: Boolean) = Unit
}

/**
 * 亮屏護眼／久坐守護協調層介面抽象，讓純 JVM 單元測試可直接注入 Fake。
 */
interface WorkGuardGateway {
    val settingsFlow: Flow<WorkGuardSettings>
    val snapshot: StateFlow<WorkGuardSnapshot>
    val sensorStatus: StateFlow<WorkSensorStatus>
    val healthStats: StateFlow<DailyHealthStats>
    suspend fun saveSettings(settings: WorkGuardSettings): WorkGuardSettings
    fun startEyeCarePreview(durationSeconds: Int = WorkGuardSettings.DEFAULT_EYE_CARE_PREVIEW_SECONDS): Boolean
    fun startSedentaryBreakTest(durationSeconds: Int = WorkGuardSettings.DEFAULT_SEDENTARY_TEST_SECONDS): Boolean
    fun refreshPermissionAndSensorState()
}

/**
 * 實際執行期轉接至全域單例 WorkGuardCoordinator。
 */
class CoordinatorWorkGuardGateway(
    private val coordinator: WorkGuardCoordinator
) : WorkGuardGateway {
    override val settingsFlow: Flow<WorkGuardSettings>
        get() = coordinator.workSettingsFlow

    override val snapshot: StateFlow<WorkGuardSnapshot>
        get() = coordinator.snapshot

    override val sensorStatus: StateFlow<WorkSensorStatus>
        get() = coordinator.sensorStatus

    override val healthStats: StateFlow<DailyHealthStats>
        get() = coordinator.healthStats

    override suspend fun saveSettings(settings: WorkGuardSettings): WorkGuardSettings =
        coordinator.saveSettings(settings)

    override fun startEyeCarePreview(durationSeconds: Int): Boolean =
        coordinator.startEyeCarePreview(durationSeconds)

    override fun startSedentaryBreakTest(durationSeconds: Int): Boolean =
        coordinator.startSedentaryBreakTest(durationSeconds)

    override fun refreshPermissionAndSensorState() =
        coordinator.refreshPermissionAndSensorState()
}

private object NoOpWorkGuardGateway : WorkGuardGateway {
    private val settings = MutableStateFlow(WorkGuardSettings())
    override val settingsFlow: Flow<WorkGuardSettings> = settings
    override val snapshot: StateFlow<WorkGuardSnapshot> = MutableStateFlow(defaultWorkGuardSnapshot())
    override val sensorStatus: StateFlow<WorkSensorStatus> = MutableStateFlow(WorkSensorStatus())
    override val healthStats: StateFlow<DailyHealthStats> =
        MutableStateFlow(DailyHealthStats.initialFor(LocalDate.now()))
    override suspend fun saveSettings(settings: WorkGuardSettings): WorkGuardSettings = settings.sanitized()
    override fun startEyeCarePreview(durationSeconds: Int): Boolean = false
    override fun startSedentaryBreakTest(durationSeconds: Int): Boolean = false
    override fun refreshPermissionAndSensorState() = Unit
}

/**
 * 同區網加密同步協調層介面抽象，讓純 JVM 單元測試可直接注入 Fake。
 */
interface SyncGateway {
    val statusSnapshot: StateFlow<SyncStatusSnapshot>
    suspend fun pairByQrUri(uri: String): SyncPairOutcome
    suspend fun pairByPin(ip: String, port: Int, pin6: String): SyncPairOutcome
    suspend fun updateSyncFlags(flags: SyncFlags): SyncStatusSnapshot
    suspend fun triggerImmediateSync(): SyncStatusSnapshot
    suspend fun unpair(): SyncStatusSnapshot
    fun setForegroundActive(active: Boolean)
}

/**
 * 實際執行期轉接至全域單例 SyncCoordinator。
 */
class CoordinatorSyncGateway(
    private val coordinator: SyncCoordinator
) : SyncGateway {
    override val statusSnapshot: StateFlow<SyncStatusSnapshot>
        get() = coordinator.statusSnapshot

    override suspend fun pairByQrUri(uri: String): SyncPairOutcome =
        coordinator.pairByQrUri(uri)

    override suspend fun pairByPin(ip: String, port: Int, pin6: String): SyncPairOutcome =
        coordinator.pairByPin(ip, port, pin6)

    override suspend fun updateSyncFlags(flags: SyncFlags): SyncStatusSnapshot =
        coordinator.updateSyncFlags(flags)

    override suspend fun triggerImmediateSync(): SyncStatusSnapshot =
        coordinator.triggerImmediateSync()

    override suspend fun unpair(): SyncStatusSnapshot =
        coordinator.unpair()

    override fun setForegroundActive(active: Boolean) =
        coordinator.setForegroundActive(active)
}

private object NoOpSyncGateway : SyncGateway {
    private val idle = MutableStateFlow(SyncStatusSnapshot())
    override val statusSnapshot: StateFlow<SyncStatusSnapshot> = idle
    override suspend fun pairByQrUri(uri: String): SyncPairOutcome =
        SyncPairOutcome.Failure("尚未初始化同步服務")
    override suspend fun pairByPin(ip: String, port: Int, pin6: String): SyncPairOutcome =
        SyncPairOutcome.Failure("尚未初始化同步服務")
    override suspend fun updateSyncFlags(flags: SyncFlags): SyncStatusSnapshot =
        idle.value.copy(flags = flags)
    override suspend fun triggerImmediateSync(): SyncStatusSnapshot = idle.value
    override suspend fun unpair(): SyncStatusSnapshot = idle.value
    override fun setForegroundActive(active: Boolean) = Unit
}

internal fun defaultWorkGuardSnapshot(): WorkGuardSnapshot = WorkGuardSnapshot(
    state = WorkGuardState.Disabled,
    previousState = WorkGuardState.Disabled,
    phaseRemaining = Duration.ZERO,
    timeUntilNextCycle = Duration.ZERO,
    timeUntilNextSedentaryBreak = Duration.ZERO,
    isNextCycleSedentaryBreak = false,
    completedEyeCycles = 0,
    sedentaryMultiplier = WorkGuardSettings.DEFAULT_SEDENTARY_MULTIPLIER,
    sedentaryBreakMinutes = WorkGuardSettings.DEFAULT_SEDENTARY_BREAK_MINUTES,
    isScreenOffResting = false,
    isPreBreakBannerDismissed = false,
    isAllDayEyeCareOnlyMode = false,
    isRecentlyResetByRemote = false,
    remoteResetStatusText = null,
    shouldEmitEyeCareStartEvent = false,
    shouldEmitPreBreakWarningEvent = false
)

data class MainUiState(
    val selectedTab: MainTab = MainTab.Night,
    val savedSettings: SleepSettings = SleepSettings(),
    val draftSettings: SleepSettings = SleepSettings(),
    val durationInputText: String = SleepSettings.DEFAULT_DURATION_MINUTES.toString(),
    val hasUnsavedChanges: Boolean = false,
    val runtimeSnapshot: LockRuntimeSnapshot = LockRuntimeSnapshot(
        guardState = SleepGuardState.Paused(SleepSettings()),
        settings = SleepSettings(),
        accessibilityServiceConnected = false,
        lastUpdatedEpochMs = 0L,
        testCompletedEventId = 0L
    ),
    val permissionSnapshot: PermissionSnapshot = PermissionSnapshot(
        accessibilityGranted = false,
        overlayGranted = false,
        notificationGranted = false,
        exactAlarmGranted = false,
        batteryOptimizationIgnored = false
    ),
    val selectedTestSeconds: Int = DEFAULT_TEST_SECONDS,
    val showMissingPermissionDialog: Boolean = false,
    val missingPermissions: List<PermissionItemStatus> = emptyList(),
    val showTestConfirmDialog: Boolean = false,
    val showTestCompletedDialog: Boolean = false,
    val pendingTestCompletedEventId: Long = 0L,
    val snackbarMessage: String? = null,
    val nowLocal: LocalDateTime = LocalDateTime.now(),
    val isSaving: Boolean = false,
    val isMelodyPreviewPlaying: Boolean = false,
    val updateSnapshot: UpdateUiSnapshot = UpdateUiSnapshot(),
    val showInstallPermissionDialog: Boolean = false,
    val scrollToUpdateSectionNonce: Long = 0L,
    val workSavedSettings: WorkGuardSettings = WorkGuardSettings(),
    val workDraftSettings: WorkGuardSettings = WorkGuardSettings(),
    val workHasUnsavedChanges: Boolean = false,
    val workIsSaving: Boolean = false,
    val workSnapshot: WorkGuardSnapshot = defaultWorkGuardSnapshot(),
    val workSensorStatus: WorkSensorStatus = WorkSensorStatus(),
    val healthStats: DailyHealthStats = DailyHealthStats.initialFor(LocalDate.now()),
    val syncSnapshot: SyncStatusSnapshot = SyncStatusSnapshot(),
    val syncIsPairing: Boolean = false,
    val syncIsSyncing: Boolean = false,
    val showQrScannerDialog: Boolean = false,
    val syncManualIpInput: String = "",
    val syncManualPortInput: String = SyncProtocol.DEFAULT_TCP_PORT.toString(),
    val syncManualPinInput: String = "",
    val syncPairErrorMessage: String? = null
) {
    /**
     * 當輸入欄空白或數值超出 5～480 分鐘合法範圍時為 true，提供即時友善提示。
     */
    val isDurationInputOutOfRange: Boolean
        get() {
            val parsed = durationInputText.toIntOrNull() ?: return true
            return parsed !in SleepSettings.MIN_DURATION_MINUTES..SleepSettings.MAX_DURATION_MINUTES
        }

    /**
     * 供狀態總覽卡即時預覽草稿鎖定區間與下次倒數之正規化設定。
     */
    val previewSettings: SleepSettings
        get() {
            val parsedDuration = durationInputText.toIntOrNull() ?: draftSettings.durationMinutes
            return draftSettings.copy(durationMinutes = parsedDuration).sanitized()
        }

    companion object {
        const val DEFAULT_TEST_SECONDS = 15
    }
}

class MainViewModel(
    private val gateway: SleepEngineGateway,
    private val nowProvider: () -> LocalDateTime = { LocalDateTime.now() },
    private val startClockTicker: Boolean = true,
    updateGateway: UpdateGateway? = null,
    workGuardGateway: WorkGuardGateway? = null,
    syncGateway: SyncGateway? = null
) : ViewModel() {

    private val effectiveUpdateGateway: UpdateGateway = updateGateway ?: NoOpUpdateGateway
    private val effectiveWorkGateway: WorkGuardGateway = workGuardGateway ?: NoOpWorkGuardGateway
    private val effectiveSyncGateway: SyncGateway = syncGateway ?: NoOpSyncGateway

    private var hasInitializedSettings: Boolean = false
    private var hasInitializedWorkSettings: Boolean = false
    private var lastShownTestCompletedEventId: Long = 0L
    private var lastNonZeroPreWarningMinutes: Int = SleepSettings.DEFAULT_PRE_WARNING_MINUTES

    private val _uiState = MutableStateFlow(
        MainUiState(
            runtimeSnapshot = gateway.runtimeSnapshot.value,
            permissionSnapshot = gateway.currentPermissionSnapshot(),
            nowLocal = nowProvider(),
            isMelodyPreviewPlaying = gateway.isMelodyPreviewPlaying.value,
            updateSnapshot = effectiveUpdateGateway.snapshot.value,
            workSnapshot = effectiveWorkGateway.snapshot.value,
            workSensorStatus = effectiveWorkGateway.sensorStatus.value,
            healthStats = effectiveWorkGateway.healthStats.value,
            syncSnapshot = effectiveSyncGateway.statusSnapshot.value
        )
    )
    val uiState: StateFlow<MainUiState> = _uiState.asStateFlow()

    init {
        observeSettings()
        observeRuntimeSnapshot()
        observeMelodyPreview()
        observeUpdateSnapshot()
        observeWorkSettings()
        observeWorkSnapshot()
        observeWorkSensorStatus()
        observeWorkHealthStats()
        observeSyncSnapshot()
        if (startClockTicker) {
            startClockUpdates()
        }
    }

    private fun observeUpdateSnapshot() {
        viewModelScope.launch {
            effectiveUpdateGateway.snapshot.collect { snapshot ->
                _uiState.update { current ->
                    current.copy(updateSnapshot = snapshot)
                }
            }
        }
    }

    private fun observeWorkSettings() {
        viewModelScope.launch {
            effectiveWorkGateway.settingsFlow.collect { loaded ->
                val clean = loaded.sanitized()
                _uiState.update { current ->
                    if (!hasInitializedWorkSettings || !current.workHasUnsavedChanges) {
                        hasInitializedWorkSettings = true
                        current.copy(
                            workSavedSettings = clean,
                            workDraftSettings = clean,
                            workHasUnsavedChanges = false
                        )
                    } else {
                        val remoteChanged = !current.workIsSaving && clean != current.workSavedSettings
                        current.copy(
                            workSavedSettings = clean,
                            workHasUnsavedChanges = current.workDraftSettings != clean,
                            snackbarMessage = if (remoteChanged) {
                                MSG_REMOTE_SETTINGS_RECEIVED_WHILE_DIRTY
                            } else {
                                current.snackbarMessage
                            }
                        )
                    }
                }
            }
        }
    }

    private fun observeWorkSnapshot() {
        viewModelScope.launch {
            effectiveWorkGateway.snapshot.collect { snap ->
                _uiState.update { it.copy(workSnapshot = snap) }
            }
        }
    }

    private fun observeWorkSensorStatus() {
        viewModelScope.launch {
            effectiveWorkGateway.sensorStatus.collect { status ->
                _uiState.update { it.copy(workSensorStatus = status) }
            }
        }
    }

    private fun observeWorkHealthStats() {
        viewModelScope.launch {
            effectiveWorkGateway.healthStats.collect { stats ->
                _uiState.update { it.copy(healthStats = stats) }
            }
        }
    }

    private fun observeSyncSnapshot() {
        viewModelScope.launch {
            effectiveSyncGateway.statusSnapshot.collect { snap ->
                _uiState.update { it.copy(syncSnapshot = snap) }
            }
        }
    }

    private fun observeMelodyPreview() {
        viewModelScope.launch {
            gateway.isMelodyPreviewPlaying.collect { playing ->
                _uiState.update { current ->
                    current.copy(isMelodyPreviewPlaying = playing)
                }
            }
        }
    }

    private fun observeSettings() {
        viewModelScope.launch {
            gateway.settingsFlow.collect { loaded ->
                val clean = loaded.sanitized()
                _uiState.update { current ->
                    if (!hasInitializedSettings || !current.hasUnsavedChanges) {
                        hasInitializedSettings = true
                        if (clean.preWarningMinutes > 0) {
                            lastNonZeroPreWarningMinutes = clean.preWarningMinutes
                        }
                        current.copy(
                            savedSettings = clean,
                            draftSettings = clean,
                            durationInputText = clean.durationMinutes.toString(),
                            hasUnsavedChanges = false
                        )
                    } else {
                        val remoteChanged = !current.isSaving && clean != current.savedSettings
                        current.copy(
                            savedSettings = clean,
                            hasUnsavedChanges = computeHasUnsavedChanges(
                                saved = clean,
                                draft = current.draftSettings,
                                durationText = current.durationInputText
                            ),
                            snackbarMessage = if (remoteChanged) {
                                MSG_REMOTE_SETTINGS_RECEIVED_WHILE_DIRTY
                            } else {
                                current.snackbarMessage
                            }
                        )
                    }
                }
            }
        }
    }

    private fun observeRuntimeSnapshot() {
        viewModelScope.launch {
            gateway.runtimeSnapshot.collect { snapshot ->
                _uiState.update { current ->
                    val eventId = snapshot.testCompletedEventId
                    val shouldShowCompleted = eventId > 0L && eventId != lastShownTestCompletedEventId
                    if (shouldShowCompleted) {
                        lastShownTestCompletedEventId = eventId
                    }
                    current.copy(
                        runtimeSnapshot = snapshot,
                        showTestCompletedDialog = current.showTestCompletedDialog || shouldShowCompleted,
                        pendingTestCompletedEventId = if (shouldShowCompleted) {
                            eventId
                        } else {
                            current.pendingTestCompletedEventId
                        }
                    )
                }
            }
        }
    }

    private fun startClockUpdates() {
        viewModelScope.launch {
            while (isActive) {
                delay(CLOCK_TICK_MS)
                tickClock()
            }
        }
    }

    fun onSelectTab(tab: MainTab) {
        _uiState.update { it.copy(selectedTab = tab) }
    }

    fun tickClock() {
        _uiState.update { it.copy(nowLocal = nowProvider()) }
    }

    fun refreshPermissionsAndState() {
        val latestPermissions = gateway.currentPermissionSnapshot()
        val now = nowProvider()
        _uiState.update { current ->
            val updatedMissing = latestPermissions.missingRequiredItems()
            val keepMissingDialog = current.showMissingPermissionDialog && updatedMissing.isNotEmpty()
            current.copy(
                permissionSnapshot = latestPermissions,
                nowLocal = now,
                showMissingPermissionDialog = keepMissingDialog,
                missingPermissions = if (keepMissingDialog) updatedMissing else emptyList()
            )
        }
        effectiveWorkGateway.refreshPermissionAndSensorState()
        viewModelScope.launch {
            gateway.evaluateNow(TriggerSource.MANUAL_REFRESH)
        }
    }

    // region 夜間守護設定

    fun onScheduleEnabledChanged(enabled: Boolean) {
        updateDraft { it.copy(scheduleEnabled = enabled) }
    }

    fun onStartTimeChanged(hour: Int, minute: Int) {
        val safeHour = hour.coerceIn(0, 23)
        val safeMinute = minute.coerceIn(0, 59)
        updateDraft { it.copy(startHour = safeHour, startMinute = safeMinute) }
    }

    fun onDurationPresetSelected(minutes: Int) {
        val clamped = minutes.coerceIn(
            SleepSettings.MIN_DURATION_MINUTES,
            SleepSettings.MAX_DURATION_MINUTES
        )
        _uiState.update { current ->
            val updatedDraft = current.draftSettings.copy(durationMinutes = clamped)
            val updatedText = clamped.toString()
            current.copy(
                draftSettings = updatedDraft,
                durationInputText = updatedText,
                hasUnsavedChanges = computeHasUnsavedChanges(
                    saved = current.savedSettings,
                    draft = updatedDraft,
                    durationText = updatedText
                )
            )
        }
    }

    fun onDurationInputChanged(text: String) {
        val digitsOnly = text.filter { it.isDigit() }.take(MAX_DURATION_DIGITS)
        _uiState.update { current ->
            val parsed = digitsOnly.toIntOrNull()
            val updatedDraft = if (parsed != null) {
                current.draftSettings.copy(durationMinutes = parsed)
            } else {
                current.draftSettings
            }
            current.copy(
                draftSettings = updatedDraft,
                durationInputText = digitsOnly,
                hasUnsavedChanges = computeHasUnsavedChanges(
                    saved = current.savedSettings,
                    draft = updatedDraft,
                    durationText = digitsOnly
                )
            )
        }
    }

    fun onDayToggled(day: DayOfWeek) {
        updateDraft { current ->
            val nextDays = if (day in current.enabledDays) {
                current.enabledDays - day
            } else {
                current.enabledDays + day
            }
            current.copy(enabledDays = nextDays)
        }
    }

    fun onSelectEveryDay() {
        updateDraft { it.copy(enabledDays = SleepSettings.EVERY_DAY) }
    }

    fun onSelectWeekdays() {
        updateDraft { it.copy(enabledDays = SleepSettings.WEEKDAYS) }
    }

    fun onPreWarningEnabledChanged(enabled: Boolean) {
        if (!enabled) {
            val currentMinutes = _uiState.value.draftSettings.preWarningMinutes
            if (currentMinutes > 0) {
                lastNonZeroPreWarningMinutes = currentMinutes
            }
            updateDraft { it.copy(preWarningMinutes = 0) }
        } else {
            val restored = lastNonZeroPreWarningMinutes
                .takeIf { it in 1..SleepSettings.MAX_PRE_WARNING_MINUTES }
                ?: SleepSettings.DEFAULT_PRE_WARNING_MINUTES
            updateDraft { it.copy(preWarningMinutes = restored) }
        }
    }

    fun onPreWarningSelected(minutes: Int) {
        val safeMinutes = if (minutes in 0..SleepSettings.MAX_PRE_WARNING_MINUTES) {
            minutes
        } else {
            SleepSettings.DEFAULT_PRE_WARNING_MINUTES
        }
        if (safeMinutes > 0) {
            lastNonZeroPreWarningMinutes = safeMinutes
        }
        updateDraft { it.copy(preWarningMinutes = safeMinutes) }
    }

    fun onReminderMessageChanged(text: String) {
        val singleLine = text.replace('\n', ' ').replace('\r', ' ')
        updateDraft { it.copy(reminderMessage = singleLine) }
    }

    fun onReminderModeSelected(mode: ReminderMode) {
        updateDraft { it.copy(reminderMode = mode) }
    }

    fun onMusicVolumeChanged(volumePercent: Int) {
        val clamped = volumePercent.coerceIn(
            SleepSettings.MIN_MUSIC_VOLUME_PERCENT,
            SleepSettings.MAX_MUSIC_VOLUME_PERCENT
        )
        updateDraft { it.copy(musicVolumePercent = clamped) }
    }

    fun onAutoMuteOnLockChanged(enabled: Boolean) {
        updateDraft { it.copy(autoMuteOnLock = enabled) }
    }

    fun onToggleMelodyPreview() {
        if (_uiState.value.isMelodyPreviewPlaying || gateway.isMelodyPreviewPlaying.value) {
            gateway.stopMelodyPreview()
            return
        }
        val volume = _uiState.value.draftSettings.musicVolumePercent.coerceIn(
            SleepSettings.MIN_MUSIC_VOLUME_PERCENT,
            SleepSettings.MAX_MUSIC_VOLUME_PERCENT
        )
        val started = gateway.startMelodyPreview(volume)
        if (!started) {
            _uiState.update { current ->
                current.copy(snackbarMessage = MSG_MELODY_PREVIEW_BLOCKED_IN_CALL)
            }
        }
    }

    fun onStopMelodyPreview() {
        gateway.stopMelodyPreview()
    }

    fun saveDraftSettings() {
        val snapshotState = _uiState.value
        val candidateDuration = snapshotState.durationInputText.toIntOrNull()
            ?: snapshotState.draftSettings.durationMinutes
        val candidate = snapshotState.draftSettings
            .copy(durationMinutes = candidateDuration)
            .sanitized()

        _uiState.update { it.copy(isSaving = true) }
        viewModelScope.launch {
            val savedSnapshot = gateway.saveSettings(candidate)
            val savedClean = savedSnapshot.settings.sanitized()
            hasInitializedSettings = true
            _uiState.update { current ->
                current.copy(
                    savedSettings = savedClean,
                    draftSettings = savedClean,
                    durationInputText = savedClean.durationMinutes.toString(),
                    hasUnsavedChanges = false,
                    runtimeSnapshot = savedSnapshot,
                    nowLocal = nowProvider(),
                    isSaving = false,
                    snackbarMessage = MSG_SETTINGS_SAVED
                )
            }
        }
    }

    fun onSelectTestSeconds(seconds: Int) {
        val safeSeconds = seconds.coerceIn(
            SleepSettings.MIN_TEST_SECONDS,
            SleepSettings.MAX_TEST_SECONDS
        )
        _uiState.update { it.copy(selectedTestSeconds = safeSeconds) }
    }

    fun onRequestRunTest() {
        val latestPermissions = gateway.currentPermissionSnapshot()
        if (!latestPermissions.hasAllRequiredPermissions) {
            _uiState.update { current ->
                current.copy(
                    permissionSnapshot = latestPermissions,
                    showMissingPermissionDialog = true,
                    missingPermissions = latestPermissions.missingRequiredItems(),
                    showTestConfirmDialog = false
                )
            }
        } else {
            _uiState.update { current ->
                current.copy(
                    permissionSnapshot = latestPermissions,
                    showMissingPermissionDialog = false,
                    missingPermissions = emptyList(),
                    showTestConfirmDialog = true
                )
            }
        }
    }

    fun onDismissMissingPermissionDialog() {
        _uiState.update {
            it.copy(
                showMissingPermissionDialog = false,
                missingPermissions = emptyList()
            )
        }
    }

    fun onDismissTestConfirmDialog() {
        _uiState.update { it.copy(showTestConfirmDialog = false) }
    }

    fun onConfirmStartTest() {
        val latestPermissions = gateway.currentPermissionSnapshot()
        if (!latestPermissions.hasAllRequiredPermissions) {
            _uiState.update { current ->
                current.copy(
                    permissionSnapshot = latestPermissions,
                    showTestConfirmDialog = false,
                    showMissingPermissionDialog = true,
                    missingPermissions = latestPermissions.missingRequiredItems()
                )
            }
            return
        }

        gateway.stopMelodyPreview()

        val testSeconds = _uiState.value.selectedTestSeconds
        _uiState.update {
            it.copy(
                permissionSnapshot = latestPermissions,
                showTestConfirmDialog = false
            )
        }

        viewModelScope.launch {
            val started = gateway.startTestLock(testSeconds)
            if (!started) {
                _uiState.update { current ->
                    current.copy(snackbarMessage = MSG_CANNOT_TEST_DURING_SCHEDULED_LOCK)
                }
            }
        }
    }

    fun onDismissTestCompletedDialog() {
        val eventId = _uiState.value.pendingTestCompletedEventId
            .takeIf { it > 0L }
            ?: _uiState.value.runtimeSnapshot.testCompletedEventId
        if (eventId > 0L) {
            gateway.consumeTestCompletedEvent(eventId)
        }
        _uiState.update {
            it.copy(
                showTestCompletedDialog = false,
                pendingTestCompletedEventId = 0L
            )
        }
    }

    // endregion

    // region 久坐護眼設定

    fun onWorkEnabledChanged(enabled: Boolean) {
        updateWorkDraft { it.copy(enabled = enabled) }
    }

    fun onWorkAllDayEyeCareChanged(enabled: Boolean) {
        updateWorkDraft { it.copy(allDayEyeCare = enabled) }
    }

    fun onWorkStartTimeChanged(hour: Int, minute: Int) {
        val safeHour = hour.coerceIn(0, 23)
        val safeMinute = minute.coerceIn(0, 59)
        updateWorkDraft { it.copy(workStartHour = safeHour, workStartMinute = safeMinute) }
    }

    fun onWorkEndTimeChanged(hour: Int, minute: Int) {
        val safeHour = hour.coerceIn(0, 23)
        val safeMinute = minute.coerceIn(0, 59)
        updateWorkDraft { it.copy(workEndHour = safeHour, workEndMinute = safeMinute) }
    }

    fun onWorkDayToggled(day: DayOfWeek) {
        updateWorkDraft { current ->
            val nextDays = if (day in current.workDays) {
                current.workDays - day
            } else {
                current.workDays + day
            }
            current.copy(workDays = nextDays)
        }
    }

    fun onWorkSelectWeekdays() {
        updateWorkDraft { it.copy(workDays = SleepSettings.WEEKDAYS) }
    }

    fun onWorkSelectEveryDay() {
        updateWorkDraft { it.copy(workDays = SleepSettings.EVERY_DAY) }
    }

    fun onWorkPresetSelected(preset: SedentaryPreset) {
        updateWorkDraft { it.applyPreset(preset) }
    }

    fun onWorkEyeIntervalChanged(minutes: Int) {
        val clamped = minutes.coerceIn(
            WorkGuardSettings.MIN_EYE_INTERVAL_MINUTES,
            WorkGuardSettings.MAX_EYE_INTERVAL_MINUTES
        )
        updateWorkDraft { it.copy(eyeIntervalMinutes = clamped) }
    }

    fun onWorkEyeDurationChanged(seconds: Int) {
        val clamped = seconds.coerceIn(
            WorkGuardSettings.MIN_EYE_DURATION_SECONDS,
            WorkGuardSettings.MAX_EYE_DURATION_SECONDS
        )
        updateWorkDraft { it.copy(eyeDurationSeconds = clamped) }
    }

    fun onWorkSedentaryMultiplierChanged(multiplier: Int) {
        val clamped = multiplier.coerceIn(
            WorkGuardSettings.MIN_SEDENTARY_MULTIPLIER,
            WorkGuardSettings.MAX_SEDENTARY_MULTIPLIER
        )
        updateWorkDraft { it.copy(sedentaryMultiplier = clamped) }
    }

    fun onWorkSedentaryBreakMinutesChanged(minutes: Int) {
        val clamped = minutes.coerceIn(
            WorkGuardSettings.MIN_SEDENTARY_BREAK_MINUTES,
            WorkGuardSettings.MAX_SEDENTARY_BREAK_MINUTES
        )
        updateWorkDraft { it.copy(sedentaryBreakMinutes = clamped) }
    }

    fun onWorkStepDetectionChanged(enabled: Boolean) {
        updateWorkDraft { it.copy(stepDetectionEnabled = enabled) }
    }

    fun onWorkStepThresholdChanged(threshold: Int) {
        val clamped = threshold.coerceIn(
            WorkGuardSettings.MIN_STEP_THRESHOLD,
            WorkGuardSettings.MAX_STEP_THRESHOLD
        )
        updateWorkDraft { it.copy(stepThreshold = clamped) }
    }

    fun onWorkLocationMoveChanged(enabled: Boolean) {
        updateWorkDraft { it.copy(locationMoveEnabled = enabled) }
    }

    fun saveWorkDraftSettings() {
        val clean = _uiState.value.workDraftSettings.sanitized()
        _uiState.update { it.copy(workIsSaving = true) }
        viewModelScope.launch {
            val saved = effectiveWorkGateway.saveSettings(clean).sanitized()
            hasInitializedWorkSettings = true
            _uiState.update { current ->
                current.copy(
                    workSavedSettings = saved,
                    workDraftSettings = saved,
                    workHasUnsavedChanges = false,
                    workIsSaving = false,
                    snackbarMessage = MSG_WORK_SETTINGS_SAVED
                )
            }
        }
    }

    fun onPreviewEyeCareBanner() {
        val started = effectiveWorkGateway.startEyeCarePreview()
        _uiState.update { current ->
            current.copy(
                snackbarMessage = if (started) {
                    MSG_EYE_PREVIEW_STARTED
                } else {
                    MSG_WORK_BLOCKED_BY_NIGHT_LOCK
                }
            )
        }
    }

    fun onStartSedentaryBreakTest() {
        val started = effectiveWorkGateway.startSedentaryBreakTest()
        if (!started) {
            _uiState.update { current ->
                current.copy(snackbarMessage = MSG_WORK_BLOCKED_BY_NIGHT_LOCK)
            }
        }
    }

    fun onRefreshWorkSensors() {
        effectiveWorkGateway.refreshPermissionAndSensorState()
    }

    // endregion

    // region 裝置同步

    fun onSyncNightFlagChanged(enabled: Boolean) {
        updateSyncFlags { it.copy(night = enabled) }
    }

    fun onSyncAudioFlagChanged(enabled: Boolean) {
        updateSyncFlags { it.copy(audio = enabled) }
    }

    fun onSyncWorkFlagChanged(enabled: Boolean) {
        updateSyncFlags { it.copy(work = enabled) }
    }

    fun onSyncActivityFlagChanged(enabled: Boolean) {
        updateSyncFlags { it.copy(activity = enabled) }
    }

    private fun updateSyncFlags(transform: (SyncFlags) -> SyncFlags) {
        val nextFlags = transform(_uiState.value.syncSnapshot.flags)
        _uiState.update { current ->
            current.copy(syncSnapshot = current.syncSnapshot.copy(flags = nextFlags))
        }
        viewModelScope.launch {
            val updated = effectiveSyncGateway.updateSyncFlags(nextFlags)
            _uiState.update { it.copy(syncSnapshot = updated) }
        }
    }

    fun onOpenQrScanner() {
        _uiState.update {
            it.copy(
                showQrScannerDialog = true,
                syncPairErrorMessage = null
            )
        }
    }

    fun onDismissQrScanner() {
        _uiState.update { it.copy(showQrScannerDialog = false) }
    }

    fun onQrCodeScanned(uri: String) {
        _uiState.update {
            it.copy(
                showQrScannerDialog = false,
                syncIsPairing = true,
                syncPairErrorMessage = null
            )
        }
        viewModelScope.launch {
            val outcome = effectiveSyncGateway.pairByQrUri(uri)
            handlePairOutcome(outcome)
        }
    }

    fun onManualIpChanged(text: String) {
        val filtered = text.filter { it in '0'..'9' || it == '.' }.take(15)
        _uiState.update {
            it.copy(
                syncManualIpInput = filtered,
                syncPairErrorMessage = null
            )
        }
    }

    fun onManualPortChanged(text: String) {
        val filtered = text.filter { it in '0'..'9' }.take(5)
        _uiState.update {
            it.copy(
                syncManualPortInput = filtered,
                syncPairErrorMessage = null
            )
        }
    }

    fun onManualPinChanged(text: String) {
        val filtered = text.filter { it in '0'..'9' || it == ' ' || it == '-' }.take(8)
        _uiState.update {
            it.copy(
                syncManualPinInput = filtered,
                syncPairErrorMessage = null
            )
        }
    }

    fun onPairByPinClick() {
        val state = _uiState.value
        val ip = state.syncManualIpInput.trim()
        val port = state.syncManualPortInput.toIntOrNull()
        val normalizedPin = QrPayloadParser.normalizePin6(state.syncManualPinInput)
        if (ip.isEmpty()) {
            _uiState.update { it.copy(syncPairErrorMessage = "請輸入電腦區網 IP 位址（例如 192.168.1.10）") }
            return
        }
        if (port == null || port !in SyncProtocol.MIN_TCP_PORT..SyncProtocol.MAX_TCP_PORT) {
            _uiState.update { it.copy(syncPairErrorMessage = "請輸入有效的 TCP 埠號（1024–65535）") }
            return
        }
        if (normalizedPin == null) {
            _uiState.update { it.copy(syncPairErrorMessage = "請輸入電腦畫面上的 6 位數配對碼") }
            return
        }

        _uiState.update {
            it.copy(
                syncIsPairing = true,
                syncPairErrorMessage = null
            )
        }
        viewModelScope.launch {
            val outcome = effectiveSyncGateway.pairByPin(ip, port, normalizedPin)
            handlePairOutcome(outcome)
        }
    }

    private fun handlePairOutcome(outcome: SyncPairOutcome) {
        when (outcome) {
            is SyncPairOutcome.Success -> {
                _uiState.update {
                    it.copy(
                        syncIsPairing = false,
                        syncPairErrorMessage = null,
                        syncManualPinInput = "",
                        snackbarMessage = "已與「${outcome.peerDeviceName}」完成加密配對"
                    )
                }
            }

            is SyncPairOutcome.Failure -> {
                _uiState.update {
                    it.copy(
                        syncIsPairing = false,
                        syncPairErrorMessage = outcome.message,
                        snackbarMessage = outcome.message
                    )
                }
            }
        }
    }

    fun onTriggerImmediateSync() {
        _uiState.update { it.copy(syncIsSyncing = true) }
        viewModelScope.launch {
            val updated = effectiveSyncGateway.triggerImmediateSync()
            val feedbackMessage = when {
                !updated.lastErrorMessage.isNullOrBlank() -> updated.lastErrorMessage
                updated.connectionState != SyncConnectionState.Connected ->
                    updated.statusMessage.ifBlank { "尚未連線，無法完成同步" }
                updated.statusMessage.contains("舊版電腦") -> updated.statusMessage
                updated.statusMessage.contains("剛才同步") -> MSG_SYNC_COMPLETED
                else -> updated.statusMessage.ifBlank { "尚未收到電腦同步資料" }
            }
            _uiState.update {
                it.copy(
                    syncSnapshot = updated,
                    syncIsSyncing = false,
                    snackbarMessage = feedbackMessage
                )
            }
        }
    }

    fun onUnpairClick() {
        viewModelScope.launch {
            val updated = effectiveSyncGateway.unpair()
            _uiState.update {
                it.copy(
                    syncSnapshot = updated,
                    syncPairErrorMessage = null,
                    snackbarMessage = MSG_SYNC_UNPAIRED
                )
            }
        }
    }

    fun onSyncForegroundChanged(active: Boolean) {
        effectiveSyncGateway.setForegroundActive(active)
    }

    // endregion

    fun showSnackbar(message: String) {
        _uiState.update { it.copy(snackbarMessage = message) }
    }

    fun consumeSnackbarMessage() {
        _uiState.update { it.copy(snackbarMessage = null) }
    }

    fun onAutoCheckUpdatesChanged(enabled: Boolean) {
        viewModelScope.launch {
            effectiveUpdateGateway.setAutoCheckUpdates(enabled)
        }
    }

    fun onCheckForUpdatesClick() {
        viewModelScope.launch {
            effectiveUpdateGateway.checkForUpdates(isManual = true)
        }
    }

    fun onStartOrInstallUpdateClick() {
        val currentUpdate = effectiveUpdateGateway.snapshot.value
        if (currentUpdate.state == UpdateState.ReadyToInstall) {
            val launched = effectiveUpdateGateway.launchVerifiedInstall()
            if (!launched && effectiveUpdateGateway.snapshot.value.needsInstallPermission) {
                _uiState.update { it.copy(showInstallPermissionDialog = true) }
            }
            return
        }
        viewModelScope.launch {
            val ok = effectiveUpdateGateway.startDownloadAndVerify()
            if (!ok && effectiveUpdateGateway.snapshot.value.needsInstallPermission) {
                _uiState.update { it.copy(showInstallPermissionDialog = true) }
            }
        }
    }

    fun onOpenInstallPermissionSettings() {
        _uiState.update { it.copy(showInstallPermissionDialog = false) }
        effectiveUpdateGateway.openUnknownAppSourcesSettings()
    }

    fun onDismissInstallPermissionDialog() {
        _uiState.update { it.copy(showInstallPermissionDialog = false) }
    }

    fun onCancelUpdateDownload() {
        effectiveUpdateGateway.cancelDownload()
    }

    fun onSnoozeUpdate() {
        viewModelScope.launch {
            effectiveUpdateGateway.snoozeCurrentUpdate()
        }
    }

    fun onSkipUpdate() {
        viewModelScope.launch {
            effectiveUpdateGateway.skipCurrentUpdate()
        }
    }

    /**
     * 每次 `ON_RESUME` 檢查使用者是否已完成「允許安裝未知應用程式」授權；
     * 若待授權旗標成立且已獲授權並處於非鎖屏狀態，自動接續下載或拉起安裝畫面。
     */
    fun onResumeRefreshUpdatePermission() {
        val shouldContinue = effectiveUpdateGateway.onPermissionResumeCheck()
        val latestSnapshot = effectiveUpdateGateway.snapshot.value
        if (!latestSnapshot.needsInstallPermission && _uiState.value.showInstallPermissionDialog) {
            _uiState.update { it.copy(showInstallPermissionDialog = false) }
        }
        if (!shouldContinue) return

        _uiState.update { it.copy(showInstallPermissionDialog = false) }
        if (latestSnapshot.state == UpdateState.ReadyToInstall) {
            effectiveUpdateGateway.launchVerifiedInstall()
        } else if (latestSnapshot.state == UpdateState.UpdateAvailable) {
            viewModelScope.launch {
                effectiveUpdateGateway.startDownloadAndVerify()
            }
        }
    }

    fun onNotificationOpenUpdateSection() {
        _uiState.update {
            it.copy(scrollToUpdateSectionNonce = it.scrollToUpdateSectionNonce + 1L)
        }
    }

    fun consumeScrollToUpdateSection() {
        _uiState.update { it.copy(scrollToUpdateSectionNonce = 0L) }
    }

    override fun onCleared() {
        gateway.stopMelodyPreview()
        super.onCleared()
    }

    private fun updateDraft(transform: (SleepSettings) -> SleepSettings) {
        _uiState.update { current ->
            val updatedDraft = transform(current.draftSettings)
            current.copy(
                draftSettings = updatedDraft,
                hasUnsavedChanges = computeHasUnsavedChanges(
                    saved = current.savedSettings,
                    draft = updatedDraft,
                    durationText = current.durationInputText
                )
            )
        }
    }

    private fun updateWorkDraft(transform: (WorkGuardSettings) -> WorkGuardSettings) {
        _uiState.update { current ->
            val updatedDraft = transform(current.workDraftSettings)
            current.copy(
                workDraftSettings = updatedDraft,
                workHasUnsavedChanges = updatedDraft != current.workSavedSettings
            )
        }
    }

    private fun computeHasUnsavedChanges(
        saved: SleepSettings,
        draft: SleepSettings,
        durationText: String
    ): Boolean {
        return draft != saved || durationText != saved.durationMinutes.toString()
    }

    companion object {
        private const val CLOCK_TICK_MS = 1_000L
        private const val MAX_DURATION_DIGITS = 4

        const val MSG_SETTINGS_SAVED = "排程已儲存並更新提醒"
        const val MSG_WORK_SETTINGS_SAVED = "護眼與久坐設定已儲存"
        const val MSG_EYE_PREVIEW_STARTED = "已啟動護眼提示條預覽（將於螢幕底部顯示 10 秒）"
        const val MSG_WORK_BLOCKED_BY_NIGHT_LOCK = "目前處於正式夜間睡眠鎖定期間，暫停護眼與久坐預覽"
        const val MSG_CANNOT_TEST_DURING_SCHEDULED_LOCK =
            "目前正處於正式睡眠鎖定時段中，無法啟動測試模式"
        const val MSG_MELODY_PREVIEW_BLOCKED_IN_CALL =
            "目前正在通話或來電中，暫停播放試聽音樂"
        const val MSG_SYNC_COMPLETED = "已完成同步狀態交換"
        const val MSG_SYNC_UNPAIRED = "已解除裝置配對"
        const val MSG_REMOTE_SETTINGS_RECEIVED_WHILE_DIRTY = "已收到電腦同步新設定，請確認或重新儲存"

        fun factory(
            coordinator: SleepEngineCoordinator,
            updateCoordinator: UpdateCoordinator? = null,
            workGuardCoordinator: WorkGuardCoordinator? = null,
            syncCoordinator: SyncCoordinator? = null
        ): ViewModelProvider.Factory {
            return object : ViewModelProvider.Factory {
                @Suppress("UNCHECKED_CAST")
                override fun <T : ViewModel> create(modelClass: Class<T>): T {
                    return MainViewModel(
                        gateway = CoordinatorSleepEngineGateway(coordinator),
                        updateGateway = updateCoordinator?.let { CoordinatorUpdateGateway(it) },
                        workGuardGateway = workGuardCoordinator?.let { CoordinatorWorkGuardGateway(it) },
                        syncGateway = syncCoordinator?.let { CoordinatorSyncGateway(it) }
                    ) as T
                }
            }
        }
    }
}
