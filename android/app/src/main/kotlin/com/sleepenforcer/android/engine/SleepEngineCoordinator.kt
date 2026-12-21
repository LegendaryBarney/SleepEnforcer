package com.sleepenforcer.android.engine

import android.content.Context
import com.sleepenforcer.android.audio.AndroidMediaAudioBackend
import com.sleepenforcer.android.audio.AndroidSleepMelodyPlayer
import com.sleepenforcer.android.audio.AudioAlertDispatcher
import com.sleepenforcer.android.audio.MediaMuteGuard
import com.sleepenforcer.android.audio.SleepMelodyPlayer
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.android.guard.LockEnforcerService
import com.sleepenforcer.android.platform.NotificationHelper
import com.sleepenforcer.android.platform.PermissionChecker
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.schedule.ScheduleAlarmScheduler
import com.sleepenforcer.domain.MelodyKind
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.SleepStateMachine
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong

/**
 * SleepEnforcer Android 全域單例協調中樞。
 * 統一串接 SettingsRepository、SleepStateMachine、ScheduleAlarmScheduler、NotificationHelper、
 * PermissionChecker、SleepMelodyPlayer、MediaMuteGuard 與守護引擎委派（LockEnforcementDelegate），
 * 確保所有狀態轉移與音訊副作用執行緒安全且無競態。
 */
class SleepEngineCoordinator private constructor(
    context: Context,
    melodyPlayerOverride: SleepMelodyPlayer? = null,
    mediaMuteGuardOverride: MediaMuteGuard? = null
) {
    private val appContext: Context = context.applicationContext
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val stateMutex = Mutex()

    val settingsRepository = SettingsRepository(appContext)
    val notificationHelper = NotificationHelper(appContext)
    val alarmScheduler = ScheduleAlarmScheduler(appContext)
    private val stateMachine = SleepStateMachine()

    private val melodyPlayer: SleepMelodyPlayer =
        melodyPlayerOverride ?: AndroidSleepMelodyPlayer(appContext)
    private val mediaMuteGuard: MediaMuteGuard =
        mediaMuteGuardOverride ?: MediaMuteGuard(
            backend = AndroidMediaAudioBackend(appContext),
            store = settingsRepository
        )
    private val alertDispatcher = AudioAlertDispatcher(
        melodyPlayer = melodyPlayer,
        startForegroundMelodyService = { kind, volumePercent ->
            LockEnforcerService.startForBedtimeMelodySafely(appContext, kind, volumePercent)
        },
        showPreWarningNotification = { warning ->
            notificationHelper.showPreWarningNotification(warning)
        }
    )

    val isMelodyPreviewPlaying: StateFlow<Boolean>
        get() = melodyPlayer.isPlaying

    private val accessibilityConnectedFlag = AtomicBoolean(false)
    private val testEventCounter = AtomicLong(0L)

    val permissionChecker = PermissionChecker(
        context = appContext,
        accessibilityRunningProvider = { accessibilityConnectedFlag.get() }
    )

    @Volatile
    private var enforcementDelegate: LockEnforcementDelegate? = null

    @Volatile
    private var cachedSettings: SleepSettings? = null

    private val _runtimeSnapshot = MutableStateFlow(
        LockRuntimeSnapshot(
            guardState = SleepGuardState.Paused(SleepSettings()),
            settings = SleepSettings(),
            accessibilityServiceConnected = false,
            lastUpdatedEpochMs = System.currentTimeMillis(),
            testCompletedEventId = 0L
        )
    )
    val runtimeSnapshot: StateFlow<LockRuntimeSnapshot> = _runtimeSnapshot.asStateFlow()

    fun initializeOnAppStart() {
        notificationHelper.ensureChannelsCreated()
        scope.launch {
            refreshAndEnforce(
                triggerSource = TriggerSource.APP_START,
                forceReloadSettings = true,
                rescheduleAlarms = true
            )
        }
    }

    fun setEnforcementDelegate(delegate: LockEnforcementDelegate?) {
        enforcementDelegate = delegate
    }

    fun currentPermissionSnapshot(): PermissionSnapshot = permissionChecker.inspect()

    suspend fun saveSettings(settings: SleepSettings): LockRuntimeSnapshot {
        val clean = settingsRepository.saveSettings(settings)
        return stateMutex.withLock {
            cachedSettings = clean
            stateMachine.resetWarnings()
            notificationHelper.cancelPreWarningNotifications()
            val localNow = LocalDateTime.now()
            val nowInstant = Instant.now()
            alarmScheduler.reschedule(clean, localNow)
            evaluateLocked(
                settings = clean,
                localNow = localNow,
                nowInstant = nowInstant,
                triggerSource = TriggerSource.SETTINGS_SAVED,
                rescheduleOnBoundary = false
            )
        }
    }

    /**
     * 啟動安全一鍵測試鎖定（10/15/30 秒，硬上限 60 秒）。
     * 若目前已在正式排程鎖定中則拒絕並回傳 false。
     */
    suspend fun startTestLock(durationSeconds: Int): Boolean {
        val currentSettings = loadLatestSettings(forceReload = false)
        return stateMutex.withLock {
            val localNow = LocalDateTime.now()
            val nowInstant = Instant.now()
            val started = stateMachine.startTestLock(
                durationSeconds = durationSeconds,
                nowInstant = nowInstant,
                settings = currentSettings,
                localNow = localNow
            )
            if (!started) {
                return@withLock false
            }
            evaluateLocked(
                settings = currentSettings,
                localNow = localNow,
                nowInstant = nowInstant,
                triggerSource = TriggerSource.TEST_STARTED,
                rescheduleOnBoundary = false
            )
            true
        }
    }

    suspend fun evaluateNow(triggerSource: TriggerSource = TriggerSource.MANUAL_REFRESH): LockRuntimeSnapshot {
        return refreshAndEnforce(
            triggerSource = triggerSource,
            forceReloadSettings = false,
            rescheduleAlarms = false
        )
    }

    suspend fun refreshAndEnforce(
        triggerSource: TriggerSource,
        forceReloadSettings: Boolean = false,
        rescheduleAlarms: Boolean = false
    ): LockRuntimeSnapshot {
        val latest = loadLatestSettings(forceReload = forceReloadSettings)
        return stateMutex.withLock {
            val localNow = LocalDateTime.now()
            val nowInstant = Instant.now()
            if (rescheduleAlarms) {
                alarmScheduler.reschedule(latest, localNow)
            }
            evaluateLocked(
                settings = latest,
                localNow = localNow,
                nowInstant = nowInstant,
                triggerSource = triggerSource,
                rescheduleOnBoundary = !rescheduleAlarms
            )
        }
    }

    suspend fun onAlarmTriggered(action: String?): LockRuntimeSnapshot {
        return refreshAndEnforce(
            triggerSource = TriggerSource.ALARM_TRIGGERED,
            forceReloadSettings = true,
            rescheduleAlarms = true
        )
    }

    suspend fun recoverAfterBootOrTimeChange(triggerAction: String?): LockRuntimeSnapshot {
        val latest = loadLatestSettings(forceReload = true)
        return stateMutex.withLock {
            stateMachine.resetWarnings()
            val localNow = LocalDateTime.now()
            val nowInstant = Instant.now()
            alarmScheduler.reschedule(latest, localNow)
            evaluateLocked(
                settings = latest,
                localNow = localNow,
                nowInstant = nowInstant,
                triggerSource = TriggerSource.BOOT_RECOVERY,
                rescheduleOnBoundary = false
            )
        }
    }

    fun markAccessibilityConnected(connected: Boolean) {
        accessibilityConnectedFlag.set(connected)
        val current = _runtimeSnapshot.value
        _runtimeSnapshot.value = current.copy(
            accessibilityServiceConnected = connected,
            lastUpdatedEpochMs = System.currentTimeMillis()
        )
        if (connected) {
            scope.launch {
                refreshAndEnforce(
                    triggerSource = TriggerSource.ACCESSIBILITY_CONNECTED,
                    forceReloadSettings = true,
                    rescheduleAlarms = true
                )
            }
        }
    }

    fun consumeTestCompletedEvent(consumedEventId: Long) {
        if (consumedEventId <= 0L) return
        val current = _runtimeSnapshot.value
        if (current.testCompletedEventId == consumedEventId) {
            _runtimeSnapshot.value = current.copy(testCompletedEventId = 0L)
        }
    }

    /**
     * 試聽完整舒眠主旋律；鎖定期間或通話／響鈴中回傳 false。
     */
    fun startMelodyPreview(volumePercent: Int): Boolean {
        if (_runtimeSnapshot.value.isLocked) {
            return false
        }
        return melodyPlayer.play(
            kind = MelodyKind.PRIMARY,
            volumePercent = volumePercent,
            skipIfInCall = true
        )
    }

    fun stopMelodyPreview() {
        melodyPlayer.stop()
    }

    /**
     * 由 LockEnforcerService 前景承載播放鎖前舒眠旋律（Android 17 Background Audio Hardening）。
     */
    internal fun playBedtimeMelodyFromForegroundService(
        kind: MelodyKind,
        volumePercent: Int,
        onFinished: () -> Unit
    ): Boolean {
        if (_runtimeSnapshot.value.isLocked) {
            return false
        }
        return melodyPlayer.play(
            kind = kind,
            volumePercent = volumePercent,
            skipIfInCall = true,
            onFinished = onFinished
        )
    }

    /**
     * 供 LockOverlayActivity / LockEnforcerService 於前景建立時補呼保底，確保鎖屏靜音已生效。
     */
    fun ensureLockMuteAppliedIfNeeded() {
        scope.launch {
            stateMutex.withLock {
                val current = _runtimeSnapshot.value
                if (current.isLocked && current.settings.autoMuteOnLock) {
                    mediaMuteGuard.ensureLockMuteApplied()
                }
            }
        }
    }

    private suspend fun loadLatestSettings(forceReload: Boolean): SleepSettings {
        val existing = cachedSettings
        if (!forceReload && existing != null) {
            return existing
        }
        val loaded = settingsRepository.getCurrentSettings()
        cachedSettings = loaded
        return loaded
    }

    private suspend fun evaluateLocked(
        settings: SleepSettings,
        localNow: LocalDateTime,
        nowInstant: Instant,
        triggerSource: TriggerSource,
        rescheduleOnBoundary: Boolean
    ): LockRuntimeSnapshot {
        val previous = _runtimeSnapshot.value
        val result = stateMachine.evaluate(
            settings = settings,
            localNow = localNow,
            nowInstant = nowInstant
        )

        val nextEventId = if (result.testJustCompleted) {
            testEventCounter.incrementAndGet()
        } else {
            previous.testCompletedEventId
        }

        val snapshot = LockRuntimeSnapshot(
            guardState = result.state,
            settings = result.state.settings,
            accessibilityServiceConnected = accessibilityConnectedFlag.get(),
            lastUpdatedEpochMs = nowInstant.toEpochMilli(),
            testCompletedEventId = nextEventId
        )
        _runtimeSnapshot.value = snapshot

        val crossedLockBoundary = previous.isLocked != snapshot.isLocked
        if (rescheduleOnBoundary && crossedLockBoundary && !snapshot.isTestMode) {
            alarmScheduler.reschedule(snapshot.settings, localNow)
        }

        val delegate = enforcementDelegate
        if (snapshot.isLocked) {
            // §5.4 嚴格順序：① 立即中斷任何播放中的舒眠音樂／試聽 → ② 啟動前景守護 → ③ 執行媒體聲道靜音
            alertDispatcher.onEnterLock()
            delegate?.onLockActive(snapshot, triggerSource)
            if (snapshot.settings.autoMuteOnLock) {
                val lockEndEpochMs = resolveLockEndEpochMs(snapshot.guardState, nowInstant)
                mediaMuteGuard.onEnterLock(
                    lockEndEpochMs = lockEndEpochMs,
                    isTestMode = snapshot.isTestMode
                )
            }
        } else {
            // §5.4 嚴格順序：① 趁前景服務與鎖屏仍在前景時先還原媒體音量 → ② 再停止前景守護服務
            mediaMuteGuard.restoreIfNeeded()
            if (previous.isLocked || triggerSource == TriggerSource.BOOT_RECOVERY || triggerSource == TriggerSource.ALARM_TRIGGERED) {
                delegate?.onLockReleased(snapshot)
            }
            result.warningToEmit?.let { warning ->
                alertDispatcher.dispatchPreWarning(
                    settings = snapshot.settings,
                    warning = warning,
                    triggerSource = triggerSource
                )
            }
        }

        return snapshot
    }

    private fun resolveLockEndEpochMs(
        guardState: SleepGuardState,
        fallbackInstant: Instant
    ): Long {
        return when (guardState) {
            is SleepGuardState.ScheduledLock ->
                guardState.windowEnd.atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()
            is SleepGuardState.TestLock ->
                guardState.endInstant.toEpochMilli()
            else -> fallbackInstant.toEpochMilli()
        }
    }

    companion object {
        @Volatile
        private var instance: SleepEngineCoordinator? = null

        fun getInstance(context: Context): SleepEngineCoordinator {
            return instance ?: synchronized(this) {
                instance ?: SleepEngineCoordinator(context.applicationContext).also {
                    instance = it
                }
            }
        }
    }
}
