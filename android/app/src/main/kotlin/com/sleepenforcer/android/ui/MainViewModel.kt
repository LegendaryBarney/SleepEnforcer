package com.sleepenforcer.android.ui

import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.viewModelScope
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.platform.PermissionItemStatus
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.update.UpdateCoordinator
import com.sleepenforcer.android.update.UpdateUiSnapshot
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.update.UpdateCheckResult
import com.sleepenforcer.domain.update.UpdateState
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.time.DayOfWeek
import java.time.LocalDateTime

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

data class MainUiState(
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
    val scrollToUpdateSectionNonce: Long = 0L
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
    updateGateway: UpdateGateway? = null
) : ViewModel() {

    private val effectiveUpdateGateway: UpdateGateway = updateGateway ?: NoOpUpdateGateway
    private var hasInitializedSettings: Boolean = false
    private var lastShownTestCompletedEventId: Long = 0L

    private val _uiState = MutableStateFlow(
        MainUiState(
            runtimeSnapshot = gateway.runtimeSnapshot.value,
            permissionSnapshot = gateway.currentPermissionSnapshot(),
            nowLocal = nowProvider(),
            isMelodyPreviewPlaying = gateway.isMelodyPreviewPlaying.value,
            updateSnapshot = effectiveUpdateGateway.snapshot.value
        )
    )
    val uiState: StateFlow<MainUiState> = _uiState.asStateFlow()

    init {
        observeSettings()
        observeRuntimeSnapshot()
        observeMelodyPreview()
        observeUpdateSnapshot()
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
                        current.copy(
                            savedSettings = clean,
                            draftSettings = clean,
                            durationInputText = clean.durationMinutes.toString(),
                            hasUnsavedChanges = false
                        )
                    } else {
                        current.copy(
                            savedSettings = clean,
                            hasUnsavedChanges = computeHasUnsavedChanges(
                                saved = clean,
                                draft = current.draftSettings,
                                durationText = current.durationInputText
                            )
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
        viewModelScope.launch {
            gateway.evaluateNow(TriggerSource.MANUAL_REFRESH)
        }
    }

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

    fun onPreWarningSelected(minutes: Int) {
        val safeMinutes = if (minutes in 0..SleepSettings.MAX_PRE_WARNING_MINUTES) {
            minutes
        } else {
            SleepSettings.DEFAULT_PRE_WARNING_MINUTES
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
        const val MSG_CANNOT_TEST_DURING_SCHEDULED_LOCK =
            "目前正處於正式睡眠鎖定時段中，無法啟動測試模式"
        const val MSG_MELODY_PREVIEW_BLOCKED_IN_CALL =
            "目前正在通話或來電中，暫停播放試聽音樂"

        fun factory(
            coordinator: SleepEngineCoordinator,
            updateCoordinator: UpdateCoordinator? = null
        ): ViewModelProvider.Factory {
            return object : ViewModelProvider.Factory {
                @Suppress("UNCHECKED_CAST")
                override fun <T : ViewModel> create(modelClass: Class<T>): T {
                    return MainViewModel(
                        gateway = CoordinatorSleepEngineGateway(coordinator),
                        updateGateway = updateCoordinator?.let { CoordinatorUpdateGateway(it) }
                    ) as T
                }
            }
        }
    }
}
