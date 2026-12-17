package com.sleepenforcer.domain

import java.time.Duration
import java.time.Instant
import java.time.LocalDateTime

/**
 * 睡眠守護核心運行狀態密封介面。
 */
sealed interface SleepGuardState {
    val settings: SleepSettings
    val isLocked: Boolean
    val isTestMode: Boolean

    data class Paused(
        override val settings: SleepSettings
    ) : SleepGuardState {
        override val isLocked: Boolean = false
        override val isTestMode: Boolean = false
    }

    data class NoDaysSelected(
        override val settings: SleepSettings
    ) : SleepGuardState {
        override val isLocked: Boolean = false
        override val isTestMode: Boolean = false
    }

    data class Standby(
        override val settings: SleepSettings,
        val nextLockStart: LocalDateTime,
        val timeUntilNext: Duration,
        val inPreWarningWindow: Boolean
    ) : SleepGuardState {
        override val isLocked: Boolean = false
        override val isTestMode: Boolean = false
    }

    data class ScheduledLock(
        override val settings: SleepSettings,
        val windowEnd: LocalDateTime,
        val remaining: Duration
    ) : SleepGuardState {
        override val isLocked: Boolean = true
        override val isTestMode: Boolean = false
    }

    data class TestLock(
        override val settings: SleepSettings,
        val endInstant: Instant,
        val remaining: Duration
    ) : SleepGuardState {
        override val isLocked: Boolean = true
        override val isTestMode: Boolean = true
    }
}

data class EvaluationResult(
    val state: SleepGuardState,
    val warningToEmit: WarningEvent? = null,
    val testJustCompleted: Boolean = false
)

/**
 * 睡眠守護純領域狀態機。
 * - 測試鎖定僅存於記憶體、硬性夾限 5..60 秒，絕不持久化至磁碟。
 * - 若目前已在正式排程鎖定中，拒絕啟動測試模式（避免用短測試覆蓋正式鎖屏）。
 */
class SleepStateMachine(
    private val warningTracker: WarningTracker = WarningTracker()
) {
    private var testEndInstant: Instant? = null
    private var lastState: SleepGuardState? = null

    val activeTestEndInstant: Instant?
        get() = testEndInstant

    /**
     * 啟動安全一鍵測試鎖定；若目前已知處於正式鎖定則回傳 false。
     */
    fun startTestLock(durationSeconds: Int, nowInstant: Instant): Boolean {
        if (lastState is SleepGuardState.ScheduledLock) {
            return false
        }
        val clampedSeconds = durationSeconds.coerceIn(
            SleepSettings.MIN_TEST_SECONDS,
            SleepSettings.MAX_TEST_SECONDS
        )
        testEndInstant = nowInstant.plusSeconds(clampedSeconds.toLong())
        return true
    }

    /**
     * 啟動安全一鍵測試鎖定（含即時排程檢查，即使尚未呼叫過 evaluate 也能阻止覆蓋正式鎖定）。
     */
    fun startTestLock(
        durationSeconds: Int,
        nowInstant: Instant,
        settings: SleepSettings,
        localNow: LocalDateTime
    ): Boolean {
        val clean = settings.sanitized()
        if (clean.toSchedulePolicy().isWithinLockWindow(localNow)) {
            return false
        }
        return startTestLock(durationSeconds, nowInstant)
    }

    fun evaluate(
        settings: SleepSettings,
        localNow: LocalDateTime,
        nowInstant: Instant
    ): EvaluationResult {
        val clean = settings.sanitized()
        val policy = clean.toSchedulePolicy()

        var testJustCompleted = false
        val currentTestEnd = testEndInstant
        if (currentTestEnd != null) {
            if (nowInstant.isBefore(currentTestEnd)) {
                val remaining = Duration.between(nowInstant, currentTestEnd)
                val state = SleepGuardState.TestLock(
                    settings = clean,
                    endInstant = currentTestEnd,
                    remaining = remaining
                )
                lastState = state
                return EvaluationResult(
                    state = state,
                    warningToEmit = null,
                    testJustCompleted = false
                )
            } else {
                testEndInstant = null
                testJustCompleted = true
            }
        }

        val result = evaluateScheduledState(
            clean = clean,
            policy = policy,
            localNow = localNow,
            testJustCompleted = testJustCompleted
        )
        lastState = result.state
        return result
    }

    private fun evaluateScheduledState(
        clean: SleepSettings,
        policy: SchedulePolicy,
        localNow: LocalDateTime,
        testJustCompleted: Boolean
    ): EvaluationResult {
        if (!clean.scheduleEnabled) {
            return EvaluationResult(
                state = SleepGuardState.Paused(clean),
                warningToEmit = null,
                testJustCompleted = testJustCompleted
            )
        }

        if (!policy.hasAnyEnabledDay()) {
            return EvaluationResult(
                state = SleepGuardState.NoDaysSelected(clean),
                warningToEmit = null,
                testJustCompleted = testJustCompleted
            )
        }

        val activeWindowEnd = policy.getActiveWindowEnd(localNow)
        if (activeWindowEnd != null) {
            val remaining = Duration.between(localNow, activeWindowEnd)
            return EvaluationResult(
                state = SleepGuardState.ScheduledLock(
                    settings = clean,
                    windowEnd = activeWindowEnd,
                    remaining = remaining
                ),
                warningToEmit = null,
                testJustCompleted = testJustCompleted
            )
        }

        val nextStart = policy.getNextLockStart(localNow)
            ?: return EvaluationResult(
                state = SleepGuardState.NoDaysSelected(clean),
                warningToEmit = null,
                testJustCompleted = testJustCompleted
            )

        val timeUntilNext = Duration.between(localNow, nextStart)
        val inPreWarningWindow = clean.preWarningMinutes > 0 &&
            timeUntilNext <= Duration.ofMinutes(clean.preWarningMinutes.toLong())

        val warning = warningTracker.evaluate(clean, policy, localNow)

        return EvaluationResult(
            state = SleepGuardState.Standby(
                settings = clean,
                nextLockStart = nextStart,
                timeUntilNext = timeUntilNext,
                inPreWarningWindow = inPreWarningWindow
            ),
            warningToEmit = warning,
            testJustCompleted = testJustCompleted
        )
    }

    fun resetWarnings() {
        warningTracker.reset()
    }

    fun clearTestLock() {
        testEndInstant = null
    }

    fun cancelTestLockIfExpired(nowInstant: Instant): Boolean {
        val end = testEndInstant ?: return false
        return if (!nowInstant.isBefore(end)) {
            testEndInstant = null
            true
        } else {
            false
        }
    }
}
