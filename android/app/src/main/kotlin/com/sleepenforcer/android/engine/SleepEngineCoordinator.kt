package com.sleepenforcer.android.engine

import android.content.Context
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.android.platform.NotificationHelper
import com.sleepenforcer.android.platform.PermissionChecker
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.schedule.ScheduleAlarmScheduler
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
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong

/**
 * SleepEnforcer Android 全域單例協調中樞。
 * 統一串接 SettingsRepository、SleepStateMachine、ScheduleAlarmScheduler、NotificationHelper、
 * PermissionChecker 與守護引擎委派（LockEnforcementDelegate），確保所有狀態轉移執行緒安全且無競態。
 */
class SleepEngineCoordinator private constructor(
    context: Context
) {
    private val appContext: Context = context.applicationContext
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val stateMutex = Mutex()

    val settingsRepository = SettingsRepository(appContext)
    val notificationHelper = NotificationHelper(appContext)
    val alarmScheduler = ScheduleAlarmScheduler(appContext)
    private val stateMachine = SleepStateMachine()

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

    private suspend fun loadLatestSettings(forceReload: Boolean): SleepSettings {
        val existing = cachedSettings
        if (!forceReload && existing != null) {
            return existing
        }
        val loaded = settingsRepository.getCurrentSettings()
        cachedSettings = loaded
        return loaded
    }

    private fun evaluateLocked(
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

        result.warningToEmit?.let { warning ->
            notificationHelper.showPreWarningNotification(warning)
        }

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
            delegate?.onLockActive(snapshot, triggerSource)
        } else if (previous.isLocked || triggerSource == TriggerSource.BOOT_RECOVERY || triggerSource == TriggerSource.ALARM_TRIGGERED) {
            delegate?.onLockReleased(snapshot)
        }

        return snapshot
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
