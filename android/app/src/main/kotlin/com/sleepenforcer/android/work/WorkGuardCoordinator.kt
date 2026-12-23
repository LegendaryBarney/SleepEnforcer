package com.sleepenforcer.android.work

import android.app.KeyguardManager
import android.content.Context
import android.os.PowerManager
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.android.data.WorkGuardSettingsStore
import com.sleepenforcer.android.platform.NotificationHelper
import com.sleepenforcer.android.platform.PermissionChecker
import com.sleepenforcer.domain.CountdownFormatter
import com.sleepenforcer.domain.sync.ActivityResetReason
import com.sleepenforcer.domain.work.WorkGuardSettings
import com.sleepenforcer.domain.work.WorkGuardSnapshot
import com.sleepenforcer.domain.work.WorkGuardState
import com.sleepenforcer.domain.work.WorkGuardStateMachine
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.time.Duration
import java.time.Instant
import java.time.LocalDateTime

/**
 * Android 亮屏護眼與工作久坐守護協調中樞（design.md §7.2 B & C）。
 *
 * 職責：
 * - 由 `SleepGuardAccessibilityService` 動態廣播驅動亮屏／關屏／解鎖事件，絕不濫用 `LockEnforcerService`。
 * - 關屏立即停止 1Hz 協程與全部感測器，重新亮屏時由 `WorkGuardStateMachine` 精準計算關屏時長決定重置。
 * - 夜間睡眠鎖優先權永遠最高（進入夜間鎖立即撤下護眼懸浮條、大休息覆蓋與所有感測器）。
 */
class WorkGuardCoordinator(
    context: Context,
    private val settingsStore: WorkGuardSettingsStore,
    private val notificationHelper: NotificationHelper,
    private val permissionChecker: PermissionChecker,
    private val sensorsOverride: WorkGuardSensors? = null,
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.Default),
    private val localNowProvider: () -> LocalDateTime = { LocalDateTime.now() },
    private val nowInstantProvider: () -> Instant = { Instant.now() },
    private val overlayLauncher: (Context) -> Boolean = { SedentaryBreakOverlayActivity.launchSafely(it) }
) {
    private val appContext: Context = context.applicationContext
    private val lock = Any()

    private val stateMachine = WorkGuardStateMachine(
        initialSettings = WorkGuardSettings(),
        localNow = localNowProvider(),
        nowInstant = nowInstantProvider()
    )

    private val bannerController = EyeCareBannerController(
        context = appContext,
        notificationHelper = notificationHelper,
        onDismissClicked = { dismissCurrentBanner() }
    )

    @Volatile
    private var currentSettings: WorkGuardSettings = WorkGuardSettings()

    @Volatile
    private var isInteractive: Boolean = true

    @Volatile
    private var isKeyguardLocked: Boolean = false

    @Volatile
    private var isNightLockActive: Boolean = false

    @Volatile
    private var onLocalSettingsChangedListener: (suspend () -> Unit)? = null

    @Volatile
    private var onLocalActivityMoveListener: (suspend (ActivityResetReason) -> Unit)? = null

    private var tickJob: Job? = null

    private val sensors: WorkGuardSensors = sensorsOverride ?: WorkGuardSensors(
        stepBackend = AndroidStepSensorBackend(appContext),
        locationBackend = AndroidCoarseLocationBackend(appContext),
        activityPermissionProvider = { permissionChecker.isActivityRecognitionGranted() },
        coarseLocationPermissionProvider = { permissionChecker.isCoarseLocationGranted() },
        nowMsProvider = { nowInstantProvider().toEpochMilli() },
        onActiveMoveDetected = { reason -> handleLocalActiveMove(reason) }
    )

    val workSettingsFlow: Flow<WorkGuardSettings>
        get() = settingsStore.workGuardSettingsFlow

    private val _snapshot = MutableStateFlow(buildInitialSnapshot())
    val snapshot: StateFlow<WorkGuardSnapshot> = _snapshot.asStateFlow()

    private val _sensorStatus = MutableStateFlow(WorkSensorStatus())
    val sensorStatus: StateFlow<WorkSensorStatus> = _sensorStatus.asStateFlow()

    fun setSyncListeners(
        onLocalSettingsChanged: (suspend () -> Unit)?,
        onLocalActivityMove: (suspend (ActivityResetReason) -> Unit)?
    ) {
        onLocalSettingsChangedListener = onLocalSettingsChanged
        onLocalActivityMoveListener = onLocalActivityMove
    }

    suspend fun initialize() {
        notificationHelper.ensureChannelsCreated()
        val loaded = settingsStore.getWorkGuardSettings()
        val interactive = readSystemInteractiveState()
        val keyguardLocked = readSystemKeyguardLockedState()
        val snap = synchronized(lock) {
            currentSettings = loaded
            isInteractive = interactive
            isKeyguardLocked = keyguardLocked
            stateMachine.updateSettings(loaded, localNowProvider(), nowInstantProvider())
            tickLocked()
        }
        applySideEffects(snap)
        updateTickerAndSensors()
    }

    suspend fun getCurrentSettings(): WorkGuardSettings = settingsStore.getWorkGuardSettings()

    suspend fun saveSettings(
        settings: WorkGuardSettings,
        notifySync: Boolean = true
    ): WorkGuardSettings {
        val clean = settingsStore.saveWorkGuardSettings(settings)
        val snap = synchronized(lock) {
            currentSettings = clean
            stateMachine.updateSettings(clean, localNowProvider(), nowInstantProvider())
            tickLocked()
        }
        applySideEffects(snap)
        updateTickerAndSensors()
        if (notifySync) {
            onLocalSettingsChangedListener?.invoke()
        }
        return clean
    }

    /**
     * 套用來自同區網配對電腦同步過來的工作／護眼參數（絕不再回播 SyncDelta）。
     */
    suspend fun applySyncedSettings(settings: WorkGuardSettings): WorkGuardSettings {
        return saveSettings(settings, notifySync = false)
    }

    fun startEyeCarePreview(
        durationSeconds: Int = WorkGuardSettings.DEFAULT_EYE_CARE_PREVIEW_SECONDS
    ): Boolean {
        val snap = synchronized(lock) {
            val started = stateMachine.startEyeCarePreview(nowInstantProvider(), durationSeconds)
            if (!started) return false
            tickLocked()
        }
        applySideEffects(snap)
        updateTickerAndSensors()
        return true
    }

    fun startSedentaryBreakTest(
        durationSeconds: Int = WorkGuardSettings.DEFAULT_SEDENTARY_TEST_SECONDS
    ): Boolean {
        val snap = synchronized(lock) {
            val started = stateMachine.startSedentaryBreakTest(nowInstantProvider(), durationSeconds)
            if (!started) return false
            tickLocked()
        }
        applySideEffects(snap)
        updateTickerAndSensors()
        return true
    }

    fun dismissCurrentBanner() {
        val snap = synchronized(lock) {
            stateMachine.dismissCurrentBanner(nowInstantProvider())
            tickLocked()
        }
        applySideEffects(snap)
        updateTickerAndSensors()
    }

    fun completeEmergencyUnlock() {
        val snap = synchronized(lock) {
            stateMachine.completeEmergencyUnlock(nowInstantProvider())
            tickLocked()
        }
        applySideEffects(snap)
        updateTickerAndSensors()
    }

    fun applyRemoteActivityReset(reason: ActivityResetReason = ActivityResetReason.PcIdle): Boolean {
        val snap = synchronized(lock) {
            val applied = stateMachine.applyRemoteActivityReset(nowInstantProvider())
            if (!applied) return false
            tickLocked()
        }
        notificationHelper.cancelSedentaryPreBreakNotification()
        applySideEffects(snap)
        updateTickerAndSensors()
        return true
    }

    fun onScreenStateChanged(isInteractive: Boolean, isKeyguardLocked: Boolean) {
        val snap = synchronized(lock) {
            this.isInteractive = isInteractive
            this.isKeyguardLocked = isKeyguardLocked
            tickLocked()
        }
        applySideEffects(snap)
        updateTickerAndSensors()
    }

    fun onNightLockStateChanged(nightLockActive: Boolean) {
        val snap = synchronized(lock) {
            this.isNightLockActive = nightLockActive
            tickLocked()
        }
        applySideEffects(snap)
        updateTickerAndSensors()
    }

    fun attachAccessibilityOverlayContext(context: Context?) {
        bannerController.attachAccessibilityContext(context)
        if (context != null) {
            val interactive = readSystemInteractiveState()
            val keyguardLocked = readSystemKeyguardLockedState()
            onScreenStateChanged(interactive, keyguardLocked)
        }
    }

    fun refreshPermissionAndSensorState() {
        updateTickerAndSensors()
    }

    private fun handleLocalActiveMove(reason: ActivityResetReason) {
        val snap = synchronized(lock) {
            val applied = stateMachine.applyLocalActivityReset(nowInstantProvider())
            if (!applied) return
            tickLocked()
        }
        notificationHelper.cancelSedentaryPreBreakNotification()
        applySideEffects(snap)
        updateTickerAndSensors()
        scope.launch {
            runCatching { onLocalActivityMoveListener?.invoke(reason) }
        }
    }

    private fun tickLocked(): WorkGuardSnapshot {
        val next = stateMachine.tick(
            localNow = localNowProvider(),
            nowInstant = nowInstantProvider(),
            isInteractive = isInteractive,
            isKeyguardLocked = isKeyguardLocked,
            isNightLockActive = isNightLockActive
        )
        _snapshot.value = next
        return next
    }

    private fun applySideEffects(snap: WorkGuardSnapshot) {
        if (snap.state == WorkGuardState.YieldedToNightLock) {
            bannerController.hide()
            notificationHelper.cancelSedentaryPreBreakNotification()
            notificationHelper.cancelEyeCareFallbackNotification()
            return
        }

        if (snap.shouldEmitPreBreakWarningEvent) {
            notificationHelper.showSedentaryPreBreakNotification(snap.sedentaryBreakMinutes)
        }
        if (snap.state != WorkGuardState.PreBreakWarning) {
            notificationHelper.cancelSedentaryPreBreakNotification()
        }

        if (snap.shouldShowBanner) {
            val remainingSec = snap.phaseRemaining.seconds.toInt().coerceAtLeast(
                if (snap.phaseRemaining.nano > 0) 1 else 0
            )
            val title = when (snap.state) {
                WorkGuardState.PreBreakWarning -> "久坐大休息預告"
                WorkGuardState.PreviewEyeCare -> "護眼提示條預覽"
                else -> "護眼微休息 · 望向 6 公尺遠方"
            }
            val countdown = when (snap.state) {
                WorkGuardState.PreBreakWarning -> "${remainingSec} 秒後進入 ${snap.sedentaryBreakMinutes} 分鐘大休息"
                else -> "剩餘 ${CountdownFormatter.formatHms(snap.phaseRemaining)}"
            }
            bannerController.showOrUpdate(
                EyeCareBannerModel(
                    title = title,
                    countdownText = countdown,
                    isPreBreakWarning = snap.state == WorkGuardState.PreBreakWarning,
                    isPreview = snap.state == WorkGuardState.PreviewEyeCare,
                    remainingSeconds = remainingSec
                )
            )
        } else {
            bannerController.hide()
        }

        val enteredOverlay = snap.shouldShowOverlay &&
            snap.previousState != WorkGuardState.SedentaryBreakLock &&
            snap.previousState != WorkGuardState.TestSedentaryBreak
        if (enteredOverlay) {
            overlayLauncher(appContext)
        }
    }

    private fun syncSensorsForSnapshot(snap: WorkGuardSnapshot) {
        val screenActive = isInteractive && !isKeyguardLocked
        val shouldMonitorSensors = !isNightLockActive &&
            screenActive &&
            (snap.state == WorkGuardState.Working ||
                snap.state == WorkGuardState.EyeCareBanner ||
                snap.state == WorkGuardState.PreBreakWarning) &&
            !snap.isAllDayEyeCareOnlyMode

        _sensorStatus.value = sensors.syncWithState(currentSettings, shouldMonitorSensors)
    }

    private fun shouldKeepTicking(snap: WorkGuardSnapshot): Boolean {
        // 關屏立即停止 1Hz 協程（僅於真實/測試久坐霸屏維持牆鐘到期檢查）
        return !isNightLockActive && (
            snap.state == WorkGuardState.SedentaryBreakLock ||
                snap.state == WorkGuardState.TestSedentaryBreak ||
                ((isInteractive && !isKeyguardLocked) && (
                    currentSettings.enabled ||
                        currentSettings.allDayEyeCare ||
                        snap.state == WorkGuardState.PreviewEyeCare
                    ))
            )
    }

    private fun updateTickerAndSensors() {
        val snap = synchronized(lock) { _snapshot.value }
        syncSensorsForSnapshot(snap)

        synchronized(lock) {
            if (!shouldKeepTicking(snap)) {
                tickJob?.cancel()
                tickJob = null
                return
            }
            if (tickJob?.isActive == true) {
                return
            }
            tickJob = scope.launch {
                val myJob = coroutineContext[Job]
                while (isActive) {
                    delay(TICK_INTERVAL_MS)
                    val next = synchronized(lock) {
                        if (!isActive || tickJob !== myJob) return@synchronized null
                        tickLocked()
                    } ?: break
                    applySideEffects(next)
                    val stillMine = synchronized(lock) { isActive && tickJob === myJob }
                    if (!stillMine) break
                    syncSensorsForSnapshot(next)
                    val stopNow = synchronized(lock) {
                        if (tickJob !== myJob) {
                            return@synchronized false
                        }
                        if (!shouldKeepTicking(next)) {
                            tickJob = null
                            true
                        } else {
                            false
                        }
                    }
                    if (stopNow) {
                        _sensorStatus.value = sensors.stopAll()
                        break
                    }
                }
            }
        }
    }

    private fun readSystemInteractiveState(): Boolean {
        return runCatching {
            appContext.getSystemService(PowerManager::class.java)?.isInteractive ?: true
        }.getOrDefault(true)
    }

    private fun readSystemKeyguardLockedState(): Boolean {
        return runCatching {
            appContext.getSystemService(KeyguardManager::class.java)?.isKeyguardLocked ?: false
        }.getOrDefault(false)
    }

    private fun buildInitialSnapshot(): WorkGuardSnapshot = WorkGuardSnapshot(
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

    companion object {
        private const val TICK_INTERVAL_MS = 1_000L

        @Volatile
        private var instance: WorkGuardCoordinator? = null

        fun getInstance(context: Context): WorkGuardCoordinator {
            return instance ?: synchronized(this) {
                instance ?: run {
                    val appContext = context.applicationContext
                    val repo = SettingsRepository(appContext)
                    val notificationHelper = NotificationHelper(appContext)
                    val permissionChecker = PermissionChecker(appContext)
                    WorkGuardCoordinator(
                        context = appContext,
                        settingsStore = repo,
                        notificationHelper = notificationHelper,
                        permissionChecker = permissionChecker
                    ).also { instance = it }
                }
            }
        }
    }
}
