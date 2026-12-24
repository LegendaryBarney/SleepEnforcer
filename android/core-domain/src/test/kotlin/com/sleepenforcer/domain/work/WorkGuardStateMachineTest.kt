package com.sleepenforcer.domain.work

import com.sleepenforcer.domain.SleepSettings
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Duration
import java.time.Instant
import java.time.LocalDateTime

class WorkGuardStateMachineTest {

    private val baseLocal = LocalDateTime.of(2026, 12, 21, 10, 0, 0) // Monday 10:00
    private val baseInstant = Instant.parse("2026-12-21T02:00:00Z")

    private fun enabledWorkSettings(
        allDayEyeCare: Boolean = false,
        eyeIntervalMinutes: Int = 25,
        eyeDurationSeconds: Int = 40,
        multiplier: Int = 2,
        breakMinutes: Int = 5
    ) = WorkGuardSettings(
        enabled = true,
        allDayEyeCare = allDayEyeCare,
        workStartHour = 9,
        workStartMinute = 0,
        workEndHour = 18,
        workEndMinute = 0,
        workDays = SleepSettings.WEEKDAYS,
        eyeIntervalMinutes = eyeIntervalMinutes,
        eyeDurationSeconds = eyeDurationSeconds,
        sedentaryMultiplier = multiplier,
        sedentaryBreakMinutes = breakMinutes
    )

    @Test
    fun fullTwoCycleFlowTriggersEyeCareThen30sWarningThenSedentaryBreak() {
        val sm = WorkGuardStateMachine(enabledWorkSettings(), baseLocal, baseInstant)
        assertEquals(WorkGuardState.Working, sm.state)

        // Advance 25m -> EyeCareBanner (40s)
        var snap = sm.tick(baseLocal.plusMinutes(25), baseInstant.plusSeconds(25 * 60), true, false, false)
        assertEquals(WorkGuardState.EyeCareBanner, snap.state)
        assertTrue(snap.shouldShowBanner)
        assertFalse(snap.shouldShowOverlay)
        assertTrue(snap.shouldEmitEyeCareStartEvent)
        assertEquals(Duration.ofSeconds(40), snap.phaseRemaining)

        // Next tick inside banner does not re-emit edge event
        snap = sm.tick(baseLocal.plusMinutes(25).plusSeconds(10), baseInstant.plusSeconds(25 * 60 + 10), true, false, false)
        assertEquals(WorkGuardState.EyeCareBanner, snap.state)
        assertFalse(snap.shouldEmitEyeCareStartEvent)
        assertEquals(Duration.ofSeconds(30), snap.phaseRemaining)

        // Banner ends -> back to Working, completedEyeCycles = 1, single-edge EyeCareCompleted
        val afterBanner = baseInstant.plusSeconds(25 * 60 + 40)
        val afterBannerLocal = baseLocal.plusMinutes(25).plusSeconds(40)
        snap = sm.tick(afterBannerLocal, afterBanner, true, false, false)
        assertEquals(WorkGuardState.Working, snap.state)
        assertEquals(1, snap.completedEyeCycles)
        assertTrue(snap.isNextCycleSedentaryBreak)
        assertEquals(HealthRewardEvent.EyeCareCompleted, snap.healthRewardEvent)

        // Next tick does NOT re-emit EyeCareCompleted
        snap = sm.tick(afterBannerLocal.plusSeconds(1), afterBanner.plusSeconds(1), true, false, false)
        assertEquals(HealthRewardEvent.None, snap.healthRewardEvent)

        // 24m30s later -> PreBreakWarning (30s left before big break)
        snap = sm.tick(
            afterBannerLocal.plusSeconds(24 * 60 + 30),
            afterBanner.plusSeconds(24 * 60 + 30),
            true, false, false
        )
        assertEquals(WorkGuardState.PreBreakWarning, snap.state)
        assertTrue(snap.shouldEmitPreBreakWarningEvent)
        assertTrue(snap.shouldShowBanner)
        assertEquals(Duration.ofSeconds(30), snap.phaseRemaining)
        assertEquals(HealthRewardEvent.None, snap.healthRewardEvent)

        // Dismissing 30s warning hides banner, emits ZERO HP penalty, and NEVER skips the big break
        val preBreakDismissEvent = sm.dismissCurrentBanner(afterBanner.plusSeconds(24 * 60 + 35))
        assertEquals(HealthRewardEvent.None, preBreakDismissEvent)
        snap = sm.tick(
            afterBannerLocal.plusSeconds(24 * 60 + 40),
            afterBanner.plusSeconds(24 * 60 + 40),
            true, false, false
        )
        assertEquals(WorkGuardState.PreBreakWarning, snap.state)
        assertFalse(snap.shouldShowBanner)
        assertFalse(snap.shouldEmitPreBreakWarningEvent)
        assertEquals(HealthRewardEvent.None, snap.healthRewardEvent)

        // 20s later -> SedentaryBreakLock (5m)
        val lockStart = afterBanner.plusSeconds(25 * 60)
        snap = sm.tick(afterBannerLocal.plusMinutes(25), lockStart, true, false, false)
        assertEquals(WorkGuardState.SedentaryBreakLock, snap.state)
        assertTrue(snap.shouldShowOverlay)
        assertEquals(Duration.ofMinutes(5), snap.phaseRemaining)
        assertEquals(HealthRewardEvent.None, snap.healthRewardEvent)

        // Screen off during SedentaryBreakLock does NOT freeze wall-clock break; emits SedentaryCompleted
        snap = sm.tick(afterBannerLocal.plusMinutes(30), lockStart.plusSeconds(5 * 60), false, true, false)
        assertEquals(WorkGuardState.Working, snap.state)
        assertEquals(0, snap.completedEyeCycles)
        assertEquals(HealthRewardEvent.SedentaryCompleted, snap.healthRewardEvent)

        // Following tick emits None (single-edge)
        snap = sm.tick(afterBannerLocal.plusMinutes(30).plusSeconds(1), lockStart.plusSeconds(5 * 60 + 1), true, false, false)
        assertEquals(HealthRewardEvent.None, snap.healthRewardEvent)
    }

    @Test
    fun screenOffShorterThanEyeDurationPausesAndLongerResetsEyeCareOnly() {
        val sm = WorkGuardStateMachine(enabledWorkSettings(), baseLocal, baseInstant)

        // Work 20 minutes
        var snap = sm.tick(baseLocal.plusMinutes(20), baseInstant.plusSeconds(20 * 60), true, false, false)
        assertEquals(Duration.ofMinutes(5), snap.timeUntilNextCycle)

        // Screen turns off for 39 seconds (< 40s) -> does NOT reset, does NOT add elapsed
        val offAt = baseInstant.plusSeconds(20 * 60)
        snap = sm.tick(baseLocal.plusMinutes(20), offAt, false, false, false)
        assertTrue(snap.isScreenOffResting)
        snap = sm.tick(baseLocal.plusMinutes(20).plusSeconds(39), offAt.plusSeconds(39), true, false, false)
        assertEquals(WorkGuardState.Working, snap.state)
        assertEquals(Duration.ofMinutes(5), snap.timeUntilNextCycle)

        // Screen turns off for 40 seconds (>= 40s) -> resets eye-care elapsed to 0!
        val offAt2 = offAt.plusSeconds(39)
        sm.tick(baseLocal.plusMinutes(20).plusSeconds(39), offAt2, false, false, false)
        snap = sm.tick(baseLocal.plusMinutes(21).plusSeconds(19), offAt2.plusSeconds(40), true, false, false)
        assertEquals(WorkGuardState.Working, snap.state)
        assertEquals(Duration.ofMinutes(25), snap.timeUntilNextCycle)
    }

    @Test
    fun keyguardLockedCountsAsInactiveAnd5MinOffResetsSedentaryCycles() {
        val sm = WorkGuardStateMachine(enabledWorkSettings(), baseLocal, baseInstant)
        // Complete cycle 1 via dismiss
        sm.tick(baseLocal.plusMinutes(25), baseInstant.plusSeconds(25 * 60), true, false, false)
        sm.dismissCurrentBanner(baseInstant.plusSeconds(25 * 60))
        val c2Start = baseInstant.plusSeconds(25 * 60)

        // Keyguard locked for 60s (>= 40s, < 5m): eye-care resets, completedEyeCycles preserved
        sm.tick(baseLocal.plusMinutes(30), c2Start.plusSeconds(300), true, true, false)
        var snap = sm.tick(baseLocal.plusMinutes(31), c2Start.plusSeconds(360), true, false, false)
        assertEquals(1, snap.completedEyeCycles)
        assertEquals(Duration.ofMinutes(25), snap.timeUntilNextCycle)

        // Keyguard locked for 5m -> resets completedEyeCycles to 0 too!
        sm.tick(baseLocal.plusMinutes(32), c2Start.plusSeconds(420), false, true, false)
        snap = sm.tick(baseLocal.plusMinutes(37), c2Start.plusSeconds(720), true, false, false)
        assertEquals(0, snap.completedEyeCycles)
        assertEquals(Duration.ofMinutes(25), snap.timeUntilNextCycle)
    }

    @Test
    fun autoDetectRunsFullGuard24x7IncludingWeekendsAndLateNights() {
        val sundayMidnight = LocalDateTime.of(2026, 12, 20, 23, 30, 0) // Sunday outside old 09:00-18:00
        val settings = enabledWorkSettings(allDayEyeCare = false, multiplier = 1)
        val sm = WorkGuardStateMachine(settings, sundayMidnight, baseInstant)

        var snap = sm.tick(sundayMidnight, baseInstant, true, false, false)
        assertEquals(WorkGuardState.Working, snap.state)
        assertFalse(snap.isAllDayEyeCareOnlyMode)
        assertTrue(snap.isNextCycleSedentaryBreak)

        // Triggers full SedentaryBreakLock even on Sunday night without work window
        snap = sm.tick(sundayMidnight.plusMinutes(25), baseInstant.plusSeconds(25 * 60), true, false, false)
        assertEquals(WorkGuardState.SedentaryBreakLock, snap.state)
        assertTrue(snap.shouldShowOverlay)
    }

    @Test
    fun masterToggleDisabledOverridesLegacyAllDayEyeCareFlag() {
        val settings = WorkGuardSettings(enabled = false, allDayEyeCare = true)
        val sm = WorkGuardStateMachine(settings, baseLocal, baseInstant)
        assertEquals(WorkGuardState.Disabled, sm.state)

        val snap = sm.tick(baseLocal.plusMinutes(25), baseInstant.plusSeconds(25 * 60), true, false, false)
        assertEquals(WorkGuardState.Disabled, snap.state)
        assertFalse(snap.shouldShowBanner)
        assertEquals(HealthRewardEvent.None, snap.healthRewardEvent)
    }

    @Test
    fun screenOffDuringEyeCareBannerResetsGentlyWithZeroHpPenaltyAndPreservesCycles() {
        val sm = WorkGuardStateMachine(enabledWorkSettings(multiplier = 3), baseLocal, baseInstant)
        // Complete cycle 1 naturally -> completedEyeCycles = 1
        sm.tick(baseLocal.plusMinutes(25), baseInstant.plusSeconds(25 * 60), true, false, false)
        val c1Done = sm.tick(baseLocal.plusMinutes(25).plusSeconds(40), baseInstant.plusSeconds(25 * 60 + 40), true, false, false)
        assertEquals(1, c1Done.completedEyeCycles)
        assertEquals(HealthRewardEvent.EyeCareCompleted, c1Done.healthRewardEvent)

        // Cycle 2 reaches EyeCareBanner
        val c2Start = baseInstant.plusSeconds(25 * 60 + 40)
        val c2StartLocal = baseLocal.plusMinutes(25).plusSeconds(40)
        var snap = sm.tick(c2StartLocal.plusMinutes(25), c2Start.plusSeconds(25 * 60), true, false, false)
        assertEquals(WorkGuardState.EyeCareBanner, snap.state)

        // User turns screen off for 40s during banner -> gentle return to Working, ZERO HP event, keeps cycle 1
        val offAt = c2Start.plusSeconds(25 * 60)
        sm.tick(c2StartLocal.plusMinutes(25), offAt, false, false, false)
        snap = sm.tick(c2StartLocal.plusMinutes(25).plusSeconds(40), offAt.plusSeconds(40), true, false, false)
        assertEquals(WorkGuardState.Working, snap.state)
        assertEquals(1, snap.completedEyeCycles)
        assertEquals(Duration.ofMinutes(25), snap.timeUntilNextCycle)
        assertEquals(HealthRewardEvent.None, snap.healthRewardEvent)
    }

    @Test
    fun dismissAndEmergencyUnlockEmitSkipEventsOnlyForRealSessions() {
        val sm = WorkGuardStateMachine(enabledWorkSettings(multiplier = 2), baseLocal, baseInstant)

        // PreviewEyeCare dismiss -> None
        assertTrue(sm.startEyeCarePreview(baseInstant, 10))
        assertEquals(HealthRewardEvent.None, sm.dismissCurrentBanner(baseInstant.plusSeconds(2)))
        assertEquals(WorkGuardState.Working, sm.state)

        // TestSedentaryBreak emergency unlock -> None
        assertTrue(sm.startSedentaryBreakTest(baseInstant.plusSeconds(5), 15))
        assertEquals(HealthRewardEvent.None, sm.completeEmergencyUnlock(baseInstant.plusSeconds(7)))
        assertEquals(WorkGuardState.Working, sm.state)

        // Real EyeCareBanner dismiss -> EyeCareSkipped
        val t1 = baseInstant.plusSeconds(7)
        sm.tick(baseLocal.plusMinutes(25), t1.plusSeconds(25 * 60), true, false, false)
        assertEquals(WorkGuardState.EyeCareBanner, sm.state)
        assertEquals(HealthRewardEvent.EyeCareSkipped, sm.dismissCurrentBanner(t1.plusSeconds(25 * 60 + 3)))
        assertEquals(WorkGuardState.Working, sm.state)
        // Double-dismiss in Working -> None
        assertEquals(HealthRewardEvent.None, sm.dismissCurrentBanner(t1.plusSeconds(25 * 60 + 4)))

        // Real SedentaryBreakLock emergency unlock -> SedentarySkipped
        val t2 = t1.plusSeconds(25 * 60 + 3)
        sm.tick(baseLocal.plusMinutes(50), t2.plusSeconds(25 * 60), true, false, false)
        assertEquals(WorkGuardState.SedentaryBreakLock, sm.state)
        assertEquals(HealthRewardEvent.SedentarySkipped, sm.completeEmergencyUnlock(t2.plusSeconds(25 * 60 + 5)))
        assertEquals(WorkGuardState.Working, sm.state)
        assertEquals(0, sm.tick(baseLocal.plusMinutes(51), t2.plusSeconds(25 * 60 + 6), true, false, false).completedEyeCycles)
    }

    @Test
    fun previewAndTestNaturalTimeoutEmitNoHealthRewardEvent() {
        val sm = WorkGuardStateMachine(WorkGuardSettings(enabled = false), baseLocal, baseInstant)
        assertTrue(sm.startEyeCarePreview(baseInstant, 10))
        assertEquals(HealthRewardEvent.None, sm.tick(baseLocal.plusSeconds(10), baseInstant.plusSeconds(10), true, false, false).healthRewardEvent)

        assertTrue(sm.startSedentaryBreakTest(baseInstant.plusSeconds(12), 15))
        assertEquals(HealthRewardEvent.None, sm.tick(baseLocal.plusSeconds(27), baseInstant.plusSeconds(27), true, false, false).healthRewardEvent)
    }

    @Test
    fun nightLockAlwaysOverridesAndPreventsPreviewsAndTests() {
        val sm = WorkGuardStateMachine(enabledWorkSettings(multiplier = 1), baseLocal, baseInstant)
        // Enter SedentaryBreakLock
        sm.tick(baseLocal.plusMinutes(25), baseInstant.plusSeconds(25 * 60), true, false, false)
        assertEquals(WorkGuardState.SedentaryBreakLock, sm.state)

        // Night lock engages -> immediately yields with ZERO HP penalty
        var snap = sm.tick(baseLocal.plusMinutes(26), baseInstant.plusSeconds(26 * 60), true, false, true)
        assertEquals(WorkGuardState.YieldedToNightLock, snap.state)
        assertEquals(HealthRewardEvent.None, snap.healthRewardEvent)
        assertFalse(snap.shouldShowBanner)
        assertFalse(snap.shouldShowOverlay)
        assertFalse(sm.startEyeCarePreview(baseInstant.plusSeconds(26 * 60)))
        assertFalse(sm.startSedentaryBreakTest(baseInstant.plusSeconds(26 * 60)))
        assertFalse(sm.applyRemoteActivityReset(baseInstant.plusSeconds(26 * 60)))

        // Night lock ends -> resets cleanly to Working from full interval
        snap = sm.tick(baseLocal.plusMinutes(86), baseInstant.plusSeconds(86 * 60), true, false, false)
        assertEquals(WorkGuardState.Working, snap.state)
        assertEquals(HealthRewardEvent.None, snap.healthRewardEvent)
        assertEquals(Duration.ofMinutes(25), snap.timeUntilNextCycle)

        // Night lock interrupting EyeCareBanner also yields with ZERO HP penalty
        val eyeSm = WorkGuardStateMachine(enabledWorkSettings(multiplier = 2), baseLocal, baseInstant)
        eyeSm.tick(baseLocal.plusMinutes(25), baseInstant.plusSeconds(25 * 60), true, false, false)
        assertEquals(WorkGuardState.EyeCareBanner, eyeSm.state)
        val interrupted = eyeSm.tick(baseLocal.plusMinutes(25).plusSeconds(10), baseInstant.plusSeconds(25 * 60 + 10), true, false, true)
        assertEquals(WorkGuardState.YieldedToNightLock, interrupted.state)
        assertEquals(HealthRewardEvent.None, interrupted.healthRewardEvent)
    }

    @Test
    fun remoteActivityResetCancelsPreBreakWarningAndShows60sStatus() {
        val sm = WorkGuardStateMachine(enabledWorkSettings(multiplier = 1), baseLocal, baseInstant)
        // Enter PreBreakWarning at 24m30s
        var snap = sm.tick(baseLocal.plusSeconds(24 * 60 + 30), baseInstant.plusSeconds(24 * 60 + 30), true, false, false)
        assertEquals(WorkGuardState.PreBreakWarning, snap.state)

        val resetAt = baseInstant.plusSeconds(24 * 60 + 35)
        assertTrue(sm.applyRemoteActivityReset(resetAt))

        snap = sm.tick(baseLocal.plusSeconds(24 * 60 + 36), resetAt.plusSeconds(1), true, false, false)
        assertEquals(WorkGuardState.Working, snap.state)
        assertEquals(0, snap.completedEyeCycles)
        assertTrue(snap.isRecentlyResetByRemote)
        assertEquals("已由電腦活動重置", snap.remoteResetStatusText)

        // After 61s banner clears
        snap = sm.tick(baseLocal.plusSeconds(24 * 60 + 96), resetAt.plusSeconds(61), true, false, false)
        assertFalse(snap.isRecentlyResetByRemote)
        assertNull(snap.remoteResetStatusText)
    }

    @Test
    fun remoteAndLocalResetDoNotBypassActiveSedentaryBreakLock() {
        val sm = WorkGuardStateMachine(enabledWorkSettings(multiplier = 1), baseLocal, baseInstant)
        sm.tick(baseLocal.plusMinutes(25), baseInstant.plusSeconds(25 * 60), true, false, false)
        assertEquals(WorkGuardState.SedentaryBreakLock, sm.state)

        assertFalse(sm.applyRemoteActivityReset(baseInstant.plusSeconds(25 * 60 + 5)))
        assertFalse(sm.applyLocalActivityReset(baseInstant.plusSeconds(25 * 60 + 5)))
        assertEquals(WorkGuardState.SedentaryBreakLock, sm.state)

        // Emergency unlock releases break and emits SedentarySkipped
        assertEquals(HealthRewardEvent.SedentarySkipped, sm.completeEmergencyUnlock(baseInstant.plusSeconds(25 * 60 + 10)))
        assertEquals(WorkGuardState.Working, sm.state)
    }

    @Test
    fun testBreakRecordsNaturalTimeoutAndEmergencyUnlockOutcomes() {
        val sm = WorkGuardStateMachine(WorkGuardSettings(enabled = false), baseLocal, baseInstant)
        assertTrue(sm.startSedentaryBreakTest(baseInstant, 15))
        assertEquals(WorkGuardState.TestSedentaryBreak, sm.state)

        var snap = sm.tick(baseLocal.plusSeconds(15), baseInstant.plusSeconds(15), true, false, false)
        assertEquals(WorkGuardState.Disabled, snap.state)
        assertEquals(WorkTestOutcome.NaturalTimeout, sm.lastCompletedTestOutcome)

        // Clamped upper bound 60s
        assertTrue(sm.startSedentaryBreakTest(baseInstant.plusSeconds(20), 999))
        snap = sm.tick(baseLocal.plusSeconds(25), baseInstant.plusSeconds(25), true, false, false)
        assertEquals(Duration.ofSeconds(55), snap.phaseRemaining)
        sm.completeEmergencyUnlock(baseInstant.plusSeconds(26))
        assertEquals(WorkGuardState.Disabled, sm.state)
        assertEquals(WorkTestOutcome.EmergencyUnlocked, sm.lastCompletedTestOutcome)
    }

    @Test
    fun backwardClockJumpDoesNotBreakStateOrProduceNegativeDelta() {
        val sm = WorkGuardStateMachine(enabledWorkSettings(), baseLocal, baseInstant)
        sm.tick(baseLocal.plusMinutes(10), baseInstant.plusSeconds(600), true, false, false)
        val snap = sm.tick(baseLocal.plusMinutes(5), baseInstant.plusSeconds(300), true, false, false)
        assertEquals(WorkGuardState.Working, snap.state)
        assertEquals(Duration.ofMinutes(15), snap.timeUntilNextCycle)
    }
}
