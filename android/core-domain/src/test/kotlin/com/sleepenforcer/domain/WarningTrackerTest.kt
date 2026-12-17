package com.sleepenforcer.domain

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test
import java.time.LocalDateTime

class WarningTrackerTest {

    @Test
    fun emitsPrimaryOnceAndFinalOneMinuteOncePerSession() {
        val settings = SleepSettings(startHour = 1, startMinute = 30, preWarningMinutes = 5)
        val policy = settings.toSchedulePolicy()
        val tracker = WarningTracker()
        val targetStart = LocalDateTime.of(2026, 12, 17, 1, 30, 0)

        // 6 minutes before -> outside warning window
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 24, 0)))

        // 5 minutes before -> PRIMARY fires once
        val primary = tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 25, 0))
        assertNotNull(primary)
        assertEquals(WarningKind.PRIMARY, primary!!.kind)
        assertEquals(targetStart, primary.targetLockStart)
        assertEquals(5, primary.remainingMinutes)

        // Repeated ticks inside primary window -> deduplicated
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 26, 0)))
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 28, 59)))

        // 60 seconds before -> FINAL_ONE_MINUTE fires once
        val finalOne = tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 29, 0))
        assertNotNull(finalOne)
        assertEquals(WarningKind.FINAL_ONE_MINUTE, finalOne!!.kind)
        assertEquals(targetStart, finalOne.targetLockStart)
        assertEquals(1, finalOne.remainingMinutes)

        // Repeated ticks inside last minute -> deduplicated
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 29, 30)))
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 29, 58)))

        // Inside lock window -> null
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 30, 0)))
    }

    @Test
    fun disabledPreWarningSilencesBothPrimaryAndFinalOneMinute() {
        val settings = SleepSettings(startHour = 1, startMinute = 30, preWarningMinutes = 0)
        val policy = settings.toSchedulePolicy()
        val tracker = WarningTracker()

        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 25, 0)))
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 29, 0)))
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 29, 30)))
    }

    @Test
    fun doesNotEmitFinalOneMinuteWhenWithinLastFiveSeconds() {
        val settings = SleepSettings(startHour = 1, startMinute = 30, preWarningMinutes = 5)
        val policy = settings.toSchedulePolicy()
        val tracker = WarningTracker()

        // Exactly 5 seconds before lock -> too late to bother with 1-minute warning
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 29, 55)))
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 29, 59)))
    }

    @Test
    fun firesAgainForNextDaySessionAndAfterReset() {
        val settings = SleepSettings(startHour = 1, startMinute = 30, preWarningMinutes = 10)
        val policy = settings.toSchedulePolicy()
        val tracker = WarningTracker()

        // Day 1
        val day1Primary = tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 22, 0))
        assertNotNull(day1Primary)
        assertEquals(8, day1Primary!!.remainingMinutes)
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 23, 0)))

        // Reset allows re-emitting on same session (e.g., user saved new settings)
        tracker.reset()
        val afterReset = tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 23, 30))
        assertNotNull(afterReset)
        assertEquals(WarningKind.PRIMARY, afterReset!!.kind)
        assertEquals(7, afterReset.remainingMinutes)

        // Day 2 next session
        val day2Primary = tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 18, 1, 20, 0))
        assertNotNull(day2Primary)
        assertEquals(LocalDateTime.of(2026, 12, 18, 1, 30, 0), day2Primary!!.targetLockStart)
    }

    @Test
    fun pausedScheduleNeverEmitsWarnings() {
        val settings = SleepSettings(scheduleEnabled = false, preWarningMinutes = 15)
        val policy = settings.toSchedulePolicy()
        val tracker = WarningTracker()

        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 20, 0)))
        assertNull(tracker.evaluate(settings, policy, LocalDateTime.of(2026, 12, 17, 1, 29, 30)))
    }
}
