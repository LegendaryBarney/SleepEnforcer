package com.sleepenforcer.domain.work

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Instant

class HoldToUnlockAndMotionTrackersTest {

    // ------------------------------------------------------------------
    // HoldToUnlockTracker
    // ------------------------------------------------------------------

    @Test
    fun holdToUnlockRequiresExact3000msAndResetsOnCancel() {
        val tracker = HoldToUnlockTracker()
        val t0 = Instant.parse("2026-12-21T03:00:00Z")

        tracker.beginHold(t0)
        assertTrue(tracker.isHolding)
        assertFalse(tracker.isUnlocked)
        assertEquals(0.0, tracker.progress, 0.0001)

        // 1500ms -> 50%
        assertFalse(tracker.update(t0.plusMillis(1500)))
        assertEquals(0.5, tracker.progress, 0.0001)
        assertEquals(1.5, tracker.remainingSeconds, 0.0001)

        // Backward clock jump clamps to 0
        assertFalse(tracker.update(t0.minusMillis(500)))
        assertEquals(0.0, tracker.progress, 0.0001)

        // Cancel at 2999ms -> resets cleanly
        assertFalse(tracker.update(t0.plusMillis(2999)))
        tracker.cancelHold()
        assertFalse(tracker.isHolding)
        assertFalse(tracker.isUnlocked)
        assertEquals(0.0, tracker.progress, 0.0001)
        assertEquals(0L, tracker.holdElapsedMs)

        // Restart and hold full 3000ms -> unlocked
        val t1 = t0.plusSeconds(10)
        tracker.beginHold(t1)
        assertTrue(tracker.update(t1.plusMillis(3000)))
        assertTrue(tracker.isUnlocked)
        assertFalse(tracker.isHolding)
        assertEquals(1.0, tracker.progress, 0.0001)
        assertEquals(0.0, tracker.remainingSeconds, 0.0001)

        // Subsequent update returns false once released
        assertFalse(tracker.update(t1.plusMillis(4000)))
    }

    // ------------------------------------------------------------------
    // StepMotionTracker
    // ------------------------------------------------------------------

    @Test
    fun stepTrackerTriggersWithin120sSlidingWindowAndEnforcesCooldown() {
        val tracker = StepMotionTracker()

        // First reading establishes baseline
        assertFalse(tracker.onReading(cumulativeSteps = 1000, timestampMs = 0L, threshold = 30))
        assertEquals(0L, tracker.currentWindowSteps)

        // 15 steps at 60s
        assertFalse(tracker.onReading(cumulativeSteps = 1015, timestampMs = 60_000L, threshold = 30))
        assertEquals(15L, tracker.currentWindowSteps)

        // +15 steps at 110s -> 30 steps total in window -> TRIGGER!
        assertTrue(tracker.onReading(cumulativeSteps = 1030, timestampMs = 110_000L, threshold = 30))
        assertEquals(0L, tracker.currentWindowSteps)

        // +40 steps at 140s (within 60s cooldown) -> suppressed
        assertFalse(tracker.onReading(cumulativeSteps = 1070, timestampMs = 140_000L, threshold = 30))

        // At 171s (after cooldown), old steps during cooldown don't carry over
        assertFalse(tracker.onReading(cumulativeSteps = 1070, timestampMs = 171_000L, threshold = 30))

        // Fresh 30 steps at 180s -> triggers again
        assertTrue(tracker.onReading(cumulativeSteps = 1100, timestampMs = 180_000L, threshold = 30))
    }

    @Test
    fun stepTrackerExpiresSamplesOutside120sWindow() {
        val tracker = StepMotionTracker()
        assertFalse(tracker.onReading(500, 0L, threshold = 30))
        assertFalse(tracker.onReading(520, 10_000L, threshold = 30)) // +20 at t=10s
        // t=140s: sample at t=10s expired (cutoff=20s), only +20 remains
        assertFalse(tracker.onReading(540, 140_000L, threshold = 30))
        assertEquals(20L, tracker.currentWindowSteps)
        // +10 more within window -> triggers
        assertTrue(tracker.onReading(550, 150_000L, threshold = 30))
    }

    @Test
    fun stepTrackerHandlesRebootResetSafelyWithoutFalsePositive() {
        val tracker = StepMotionTracker()
        assertFalse(tracker.onReading(50_000L, 0L, threshold = 30))
        assertFalse(tracker.onReading(50_010L, 10_000L, threshold = 30))

        // Device rebooted: hardware counter reset from 50,010 -> 12
        assertFalse(tracker.onReading(12L, 20_000L, threshold = 30))
        assertEquals(0L, tracker.currentWindowSteps)

        // +29 steps after reboot -> not enough
        assertFalse(tracker.onReading(41L, 30_000L, threshold = 30))
        // +1 more -> 30 steps -> trigger!
        assertTrue(tracker.onReading(42L, 40_000L, threshold = 30))
    }

    @Test
    fun stepTrackerClampsThresholdAndIgnoresBackwardTimestamps() {
        val tracker = StepMotionTracker()
        assertFalse(tracker.onReading(100, 10_000L, threshold = 1)) // clamped to 15
        assertFalse(tracker.onReading(200, 5_000L, threshold = 1)) // backward ts ignored
        assertFalse(tracker.onReading(114, 11_000L, threshold = 1)) // +14 < 15
        assertTrue(tracker.onReading(115, 12_000L, threshold = 1)) // +15 == 15
    }

    // ------------------------------------------------------------------
    // LocationMoveTracker
    // ------------------------------------------------------------------

    @Test
    fun haversineCalculatesKnownDistancesAccurately() {
        // ~111.195m per 0.001 degree latitude
        val d = LocationMoveTracker.haversineMeters(25.0330, 121.5654, 25.0340, 121.5654)
        assertTrue("Expected ~111m, got $d", d in 110.0..112.5)
        assertEquals(0.0, LocationMoveTracker.haversineMeters(25.0, 121.5, 25.0, 121.5), 0.001)
    }

    @Test
    fun locationTrackerTriggersAt50mAndDiscardsOldAnchorImmediately() {
        val tracker = LocationMoveTracker(cooldownMs = 60_000L)
        assertFalse(tracker.hasAnchor)

        // Initial point (Taipei 101 area)
        assertFalse(tracker.onLocationUpdate(25.033000, 121.565400, 0L))
        assertTrue(tracker.hasAnchor)
        // Ensure toString() never leaks coordinates
        assertFalse(tracker.toString().contains("25.033"))
        assertFalse(tracker.toString().contains("121.565"))

        // Move ~33m north -> below 50m threshold
        assertFalse(tracker.onLocationUpdate(25.033300, 121.565400, 10_000L))

        // Move another ~22m north (~55m cumulative from anchor) -> TRIGGER & overwrite anchor
        assertTrue(tracker.onLocationUpdate(25.033500, 121.565400, 20_000L))

        // After cooldown, jumping back to old anchor (~55m south) triggers, confirming anchor was replaced
        assertFalse(tracker.onLocationUpdate(25.033550, 121.565400, 90_000L)) // ~5m from new anchor
        assertTrue(tracker.onLocationUpdate(25.033000, 121.565400, 100_000L)) // ~55m from new anchor

        // Invalid coordinates are ignored
        assertFalse(tracker.onLocationUpdate(Double.NaN, 121.565400, 110_000L))
        assertFalse(tracker.onLocationUpdate(95.0, 121.565400, 110_000L))
        assertFalse(tracker.onLocationUpdate(25.0, -181.0, 110_000L))

        // Clear wipes anchor completely
        tracker.clear()
        assertFalse(tracker.hasAnchor)
    }

    @Test
    fun locationTrackerEnforcesMinimum50mThresholdAndCooldown() {
        val tracker = LocationMoveTracker(cooldownMs = 60_000L)
        assertFalse(tracker.onLocationUpdate(25.033000, 121.565400, 0L, minDistanceMeters = 5.0))
        // ~22m should NOT trigger even if caller passed 5.0m
        assertFalse(tracker.onLocationUpdate(25.033200, 121.565400, 10_000L, minDistanceMeters = 5.0))
        // ~66m triggers
        assertTrue(tracker.onLocationUpdate(25.033600, 121.565400, 20_000L, minDistanceMeters = 5.0))
        // Another ~111m inside cooldown does NOT trigger, but anchor is overwritten
        assertFalse(tracker.onLocationUpdate(25.034600, 121.565400, 30_000L, minDistanceMeters = 50.0))
        // 5m from overwritten anchor after cooldown does NOT trigger
        assertFalse(tracker.onLocationUpdate(25.034640, 121.565400, 95_000L, minDistanceMeters = 50.0))
    }
}
