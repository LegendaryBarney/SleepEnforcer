package com.sleepenforcer.domain

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Duration
import java.time.Instant
import java.time.LocalDateTime

class SleepStateMachineTest {

    private val baseInstant: Instant = Instant.parse("2026-12-17T00:00:00Z")

    @Test
    fun evaluatesPausedNoDaysStandbyAndScheduledLockStates() {
        val sm = SleepStateMachine()
        val now = LocalDateTime.of(2026, 12, 17, 0, 30, 0)

        val pausedRes = sm.evaluate(SleepSettings(scheduleEnabled = false), now, baseInstant)
        assertTrue(pausedRes.state is SleepGuardState.Paused)
        assertFalse(pausedRes.state.isLocked)

        val noDaysRes = sm.evaluate(SleepSettings(enabledDays = emptySet()), now, baseInstant)
        assertTrue(noDaysRes.state is SleepGuardState.NoDaysSelected)
        assertFalse(noDaysRes.state.isLocked)

        val standbyRes = sm.evaluate(SleepSettings(), now, baseInstant)
        val standby = standbyRes.state as SleepGuardState.Standby
        assertFalse(standby.isLocked)
        assertFalse(standby.inPreWarningWindow)
        assertEquals(Duration.ofMinutes(60), standby.timeUntilNext)
        assertNull(standbyRes.warningToEmit)

        // Enter pre-warning window
        val preWarnNow = LocalDateTime.of(2026, 12, 17, 1, 26, 0)
        val preWarnRes = sm.evaluate(SleepSettings(), preWarnNow, baseInstant.plusSeconds(3360))
        val preStandby = preWarnRes.state as SleepGuardState.Standby
        assertTrue(preStandby.inPreWarningWindow)
        assertNotNull(preWarnRes.warningToEmit)
        assertEquals(WarningKind.PRIMARY, preWarnRes.warningToEmit!!.kind)

        // Enter scheduled lock window
        val lockNow = LocalDateTime.of(2026, 12, 17, 1, 30, 0)
        val lockRes = sm.evaluate(SleepSettings(), lockNow, baseInstant.plusSeconds(3600))
        val locked = lockRes.state as SleepGuardState.ScheduledLock
        assertTrue(locked.isLocked)
        assertFalse(locked.isTestMode)
        assertEquals(Duration.ofMinutes(60), locked.remaining)

        // Exact end -> cleanly returns to Standby
        val endNow = LocalDateTime.of(2026, 12, 17, 2, 30, 0)
        val endRes = sm.evaluate(SleepSettings(), endNow, baseInstant.plusSeconds(7200))
        assertTrue(endRes.state is SleepGuardState.Standby)
        assertFalse(endRes.state.isLocked)
    }

    @Test
    fun testLockClampsDurationBetween5And60SecondsAndCompletesCleanly() {
        val sm = SleepStateMachine()
        val settings = SleepSettings()
        val localNow = LocalDateTime.of(2026, 12, 17, 12, 0, 0)

        // Too short -> clamped to 5s
        assertTrue(sm.startTestLock(1, baseInstant))
        assertEquals(baseInstant.plusSeconds(5), sm.activeTestEndInstant)
        val duringShort = sm.evaluate(settings, localNow, baseInstant.plusSeconds(2))
        val testState = duringShort.state as SleepGuardState.TestLock
        assertTrue(testState.isLocked)
        assertTrue(testState.isTestMode)
        assertEquals(Duration.ofSeconds(3), testState.remaining)
        assertFalse(duringShort.testJustCompleted)

        // Expired -> completes cleanly and unlocks
        val afterShort = sm.evaluate(settings, localNow.plusSeconds(5), baseInstant.plusSeconds(5))
        assertTrue(afterShort.state is SleepGuardState.Standby)
        assertFalse(afterShort.state.isLocked)
        assertTrue(afterShort.testJustCompleted)
        assertNull(sm.activeTestEndInstant)

        // Subsequent evaluation does NOT re-trigger testJustCompleted
        val followUp = sm.evaluate(settings, localNow.plusSeconds(6), baseInstant.plusSeconds(6))
        assertFalse(followUp.testJustCompleted)

        // Too long (999s) -> hard-capped to 60s
        assertTrue(sm.startTestLock(999, baseInstant.plusSeconds(10)))
        assertEquals(baseInstant.plusSeconds(70), sm.activeTestEndInstant)
    }

    @Test
    fun testLockWorksWhenPausedOrNoDaysSelected() {
        val sm = SleepStateMachine()
        val pausedSettings = SleepSettings(scheduleEnabled = false)
        val localNow = LocalDateTime.of(2026, 12, 17, 15, 0, 0)

        assertTrue(sm.startTestLock(15, baseInstant))
        val active = sm.evaluate(pausedSettings, localNow, baseInstant.plusSeconds(5))
        assertTrue(active.state is SleepGuardState.TestLock)
        assertEquals(Duration.ofSeconds(10), (active.state as SleepGuardState.TestLock).remaining)

        val done = sm.evaluate(pausedSettings, localNow.plusSeconds(15), baseInstant.plusSeconds(15))
        assertTrue(done.state is SleepGuardState.Paused)
        assertTrue(done.testJustCompleted)
    }

    @Test
    fun testLockCompletingInsideScheduledWindowTransitionsDirectlyToScheduledLock() {
        val sm = SleepStateMachine()
        val settings = SleepSettings(startHour = 1, startMinute = 30, durationMinutes = 60)

        // Start 10s test at 01:29:55 -> ends at 01:30:05 (inside scheduled window)
        assertTrue(sm.startTestLock(10, baseInstant))
        val endEval = sm.evaluate(
            settings = settings,
            localNow = LocalDateTime.of(2026, 12, 17, 1, 30, 5),
            nowInstant = baseInstant.plusSeconds(10)
        )
        assertTrue(endEval.testJustCompleted)
        assertTrue(endEval.state is SleepGuardState.ScheduledLock)
        assertTrue(endEval.state.isLocked)
        assertFalse(endEval.state.isTestMode)
    }

    @Test
    fun startTestLockIsRejectedWhenAlreadyInScheduledLock() {
        val sm = SleepStateMachine()
        val settings = SleepSettings(startHour = 1, startMinute = 30, durationMinutes = 60)
        val insideWindow = LocalDateTime.of(2026, 12, 17, 1, 45, 0)

        // Overload with live schedule check rejects even before first evaluate()
        assertFalse(sm.startTestLock(10, baseInstant, settings, insideWindow))
        assertNull(sm.activeTestEndInstant)

        // Evaluate into ScheduledLock, then 2-arg overload also rejects
        val eval = sm.evaluate(settings, insideWindow, baseInstant)
        assertTrue(eval.state is SleepGuardState.ScheduledLock)
        assertFalse(sm.startTestLock(10, baseInstant.plusSeconds(1)))
        assertNull(sm.activeTestEndInstant)
    }

    @Test
    fun cancelTestLockIfExpiredAndClearTestLockWorkAsExpected() {
        val sm = SleepStateMachine()
        assertFalse(sm.cancelTestLockIfExpired(baseInstant))

        assertTrue(sm.startTestLock(10, baseInstant))
        assertFalse(sm.cancelTestLockIfExpired(baseInstant.plusSeconds(9)))
        assertNotNull(sm.activeTestEndInstant)
        assertTrue(sm.cancelTestLockIfExpired(baseInstant.plusSeconds(10)))
        assertNull(sm.activeTestEndInstant)

        assertTrue(sm.startTestLock(30, baseInstant))
        sm.clearTestLock()
        assertNull(sm.activeTestEndInstant)
    }
}
