package com.sleepenforcer.android.work

import android.app.KeyguardManager
import android.content.Context
import android.os.PowerManager
import com.sleepenforcer.android.data.HealthStatsStore
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.android.data.WorkGuardSettingsStore
import com.sleepenforcer.android.platform.NotificationHelper
import com.sleepenforcer.android.platform.PermissionChecker
import com.sleepenforcer.domain.CountdownFormatter
import com.sleepenforcer.domain.sync.ActivityResetReason
import com.sleepenforcer.domain.work.DailyHealthStats
import com.sleepenforcer.domain.work.HealthRewardEvent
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
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.time.Duration
import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.util.concurrent.atomic.AtomicInteger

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
    private val overlayLauncher: (Context) -> Boolean = { SedentaryBreakOverlayActivity.launchSafely(it) },
    private val healthStatsStore: HealthStatsStore? = null
) {
    private val appContext: Context = context.applicationContext
    private val lock = Any()
    private val healthStatsMutex = Mutex()
    private val pendingHealthWrites = AtomicInteger(0)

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

    private val _healthStats = MutableStateFlow(DailyHealthStats.initialFor(localNowProvider().toLocalDate()))
    val healthStats: StateFlow<DailyHealthStats> = _healthStats.asStateFlow()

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
        val initLocal = localNowProvider()
        val today = initLocal.toLocalDate()
        val loadedStats = healthStatsStore?.getHealthStats(today) ?: DailyHealthStats.initialFor(today)
        val interactive = readSystemInteractiveState()
        val keyguardLocked = readSystemKeyguardLockedState()
        val (snap, edgeDate) = synchronized(lock) {
            currentSettings = loaded
            isInteractive = interactive
            isKeyguardLocked = keyguardLocked
            _healthStats.value = loadedStats.rolloverIfNewDay(today)
            val nowLocal = localNowProvider()
            val nowInstant = nowInstantProvider()
            stateMachine.updateSettings(loaded, nowLocal, nowInstant)
            tickLocked(nowLocal, nowInstant) to nowLocal.toLocalDate()
        }
        handleHealthStatsOnEdge(snap.healthRewardEvent, edgeDate)
        applySideEffects(snap)
        updateTickerAndSensors()
    }

    suspend fun getCurrentSettings(): WorkGuardSettings = settingsStore.getWorkGuardSettings()

    suspend fun saveSettings(
        settings: WorkGuardSettings,
        notifySync: Boolean = true
    ): WorkGuardSettings {
        val clean = settingsStore.saveWorkGuardSettings(settings)
        val (snap, edgeDate) = synchronized(lock) {
            currentSettings = clean
            val nowLocal = localNowProvider()
            val nowInstant = nowInstantProvider()
            stateMachine.updateSettings(clean, nowLocal, nowInstant)
            tickLocked(nowLocal, nowInstant) to nowLocal.toLocalDate()
        }
        handleHealthStatsOnEdge(snap.healthRewardEvent, edgeDate)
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
        val (snap, edgeDate) = synchronized(lock) {
            val nowLocal = localNowProvider()
            val nowInstant = nowInstantProvider()
            val started = stateMachine.startEyeCarePreview(nowInstant, durationSeconds)
            if (!started) return false
            tickLocked(nowLocal, nowInstant) to nowLocal.toLocalDate()
        }
        handleHealthStatsOnEdge(snap.healthRewardEvent, edgeDate)
        applySideEffects(snap)
        updateTickerAndSensors()
        return true
    }

    fun startSedentaryBreakTest(
        durationSeconds: Int = WorkGuardSettings.DEFAULT_SEDENTARY_TEST_SECONDS
    ): Boolean {
        val (snap, edgeDate) = synchronized(lock) {
            val nowLocal = localNowProvider()
            val nowInstant = nowInstantProvider()
            val started = stateMachine.startSedentaryBreakTest(nowInstant, durationSeconds)
            if (!started) return false
            tickLocked(nowLocal, nowInstant) to nowLocal.toLocalDate()
        }
        handleHealthStatsOnEdge(snap.healthRewardEvent, edgeDate)
        applySideEffects(snap)
        updateTickerAndSensors()
        return true
    }

    fun dismissCurrentBanner() {
        val (event, snap, edgeDate) = synchronized(lock) {
            val nowLocal = localNowProvider()
            val nowInstant = nowInstantProvider()
            val dismissEvent = stateMachine.dismissCurrentBanner(nowInstant)
            val nextSnap = tickLocked(nowLocal, nowInstant)
            val effectiveEvent = if (dismissEvent != HealthRewardEvent.None) dismissEvent else nextSnap.healthRewardEvent
            Triple(effectiveEvent, nextSnap, nowLocal.toLocalDate())
        }
        handleHealthStatsOnEdge(event, edgeDate)
        applySideEffects(snap)
        updateTickerAndSensors()
    }

    fun completeEmergencyUnlock() {
        val (event, snap, edgeDate) = synchronized(lock) {
            val nowLocal = localNowProvider()
            val nowInstant = nowInstantProvider()
            val unlockEvent = stateMachine.completeEmergencyUnlock(nowInstant)
            val nextSnap = tickLocked(nowLocal, nowInstant)
            val effectiveEvent = if (unlockEvent != HealthRewardEvent.None) unlockEvent else nextSnap.healthRewardEvent
            Triple(effectiveEvent, nextSnap, nowLocal.toLocalDate())
        }
        handleHealthStatsOnEdge(event, edgeDate)
        applySideEffects(snap)
        updateTickerAndSensors()
    }

    fun applyRemoteActivityReset(reason: ActivityResetReason = ActivityResetReason.PcIdle): Boolean {
        val (snap, edgeDate) = synchronized(lock) {
            val nowLocal = localNowProvider()
            val nowInstant = nowInstantProvider()
            val applied = stateMachine.applyRemoteActivityReset(nowInstant)
            if (!applied) return false
            tickLocked(nowLocal, nowInstant) to nowLocal.toLocalDate()
        }
        notificationHelper.cancelSedentaryPreBreakNotification()
        handleHealthStatsOnEdge(snap.healthRewardEvent, edgeDate)
        applySideEffects(snap)
        updateTickerAndSensors()
        return true
    }

    fun onScreenStateChanged(isInteractive: Boolean, isKeyguardLocked: Boolean) {
        val (snap, edgeDate) = synchronized(lock) {
            this.isInteractive = isInteractive
            this.isKeyguardLocked = isKeyguardLocked
            val nowLocal = localNowProvider()
            tickLocked(nowLocal, nowInstantProvider()) to nowLocal.toLocalDate()
        }
        handleHealthStatsOnEdge(snap.healthRewardEvent, edgeDate)
        applySideEffects(snap)
        updateTickerAndSensors()
    }

    fun onNightLockStateChanged(nightLockActive: Boolean) {
        val (snap, edgeDate) = synchronized(lock) {
            this.isNightLockActive = nightLockActive
            val nowLocal = localNowProvider()
            tickLocked(nowLocal, nowInstantProvider()) to nowLocal.toLocalDate()
        }
        handleHealthStatsOnEdge(snap.healthRewardEvent, edgeDate)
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
        val (snap, edgeDate) = synchronized(lock) {
            val nowLocal = localNowProvider()
            val nowInstant = nowInstantProvider()
            val applied = stateMachine.applyLocalActivityReset(nowInstant)
            if (!applied) return
            tickLocked(nowLocal, nowInstant) to nowLocal.toLocalDate()
        }
        notificationHelper.cancelSedentaryPreBreakNotification()
        handleHealthStatsOnEdge(snap.healthRewardEvent, edgeDate)
        applySideEffects(snap)
        updateTickerAndSensors()
        scope.launch {
            runCatching { onLocalActivityMoveListener?.invoke(reason) }
        }
    }

    private fun tickLocked(
        localNow: LocalDateTime = localNowProvider(),
        nowInstant: Instant = nowInstantProvider()
    ): WorkGuardSnapshot {
        val next = stateMachine.tick(
            localNow = localNow,
            nowInstant = nowInstant,
            isInteractive = isInteractive,
            isKeyguardLocked = isKeyguardLocked,
            isNightLockActive = isNightLockActive
        )
        _snapshot.value = next
        return next
    }

    private fun handleHealthStatsOnEdge(event: HealthRewardEvent, eventDate: LocalDate) {
        if (event != HealthRewardEvent.None) {
            val updated = synchronized(lock) {
                val next = _healthStats.value.rolloverIfNewDay(eventDate).applyEvent(event, eventDate)
                _healthStats.value = next
                next
            }
            val store = healthStatsStore ?: return
            pendingHealthWrites.incrementAndGet()
            scope.launch {
                healthStatsMutex.withLock {
                    val persisted = runCatching {
                        store.applyHealthRewardEvent(event, eventDate)
                    }.getOrNull()
                    synchronized(lock) {
                        val remaining = pendingHealthWrites.decrementAndGet()
                        if (remaining == 0) {
                            _healthStats.value = (persisted ?: updated).rolloverIfNewDay(localNowProvider().toLocalDate())
                        }
                    }
                }
            }
            return
        }

        val rolledStats = synchronized(lock) {
            val current = _healthStats.value
            val rolled = current.rolloverIfNewDay(eventDate)
            if (rolled != current) {
                _healthStats.value = rolled
                rolled
            } else {
                null
            }
        } ?: return

        val store = healthStatsStore ?: return
        pendingHealthWrites.incrementAndGet()
        scope.launch {
            healthStatsMutex.withLock {
                val persisted = runCatching {
                    store.saveHealthStats(rolledStats)
                }.getOrNull()
                synchronized(lock) {
                    val remaining = pendingHealthWrites.decrementAndGet()
                    if (remaining == 0 && persisted != null) {
                        _healthStats.value = persisted.rolloverIfNewDay(localNowProvider().toLocalDate())
                    }
                }
            }
        }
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
        val shouldMonitorSensors = currentSettings.enabled &&
            !isNightLockActive &&
            screenActive &&
            (snap.state == WorkGuardState.Working ||
                snap.state == WorkGuardState.EyeCareBanner ||
                snap.state == WorkGuardState.PreBreakWarning)

        _sensorStatus.value = sensors.syncWithState(currentSettings, shouldMonitorSensors)
    }

    private fun shouldKeepTicking(snap: WorkGuardSnapshot): Boolean {
        // 關屏立即停止 1Hz 協程（僅於真實/測試久坐霸屏維持牆鐘到期檢查）；不再依賴工作時段或 allDayEyeCare
        val screenActive = isInteractive && !isKeyguardLocked
        return !isNightLockActive && (
            snap.state == WorkGuardState.SedentaryBreakLock ||
                snap.state == WorkGuardState.TestSedentaryBreak ||
                (screenActive && (
                    currentSettings.enabled ||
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
                    val tickResult = synchronized(lock) {
                        if (!isActive || tickJob !== myJob) return@synchronized null
                        val nowLocal = localNowProvider()
                        tickLocked(nowLocal, nowInstantProvider()) to nowLocal.toLocalDate()
                    } ?: break
                    val (next, edgeDate) = tickResult
                    handleHealthStatsOnEdge(next.healthRewardEvent, edgeDate)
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
                        permissionChecker = permissionChecker,
                        healthStatsStore = repo
                    ).also { instance = it }
                }
            }
        }
    }
}
