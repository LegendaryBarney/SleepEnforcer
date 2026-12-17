package com.sleepenforcer.domain

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.DayOfWeek
import java.time.Duration
import java.time.LocalDateTime
import java.time.LocalTime

class SchedulePolicyTest {

    @Test(expected = IllegalArgumentException::class)
    fun constructorRejectsZeroDuration() {
        SchedulePolicy(lockDuration = Duration.ZERO)
    }

    @Test(expected = IllegalArgumentException::class)
    fun constructorRejectsNegativeDuration() {
        SchedulePolicy(lockDuration = Duration.ofMinutes(-10))
    }

    @Test(expected = IllegalArgumentException::class)
    fun constructorRejects24HourDuration() {
        SchedulePolicy(lockDuration = Duration.ofHours(24))
    }

    @Test
    fun standardWindowExactBoundariesAndMidWindowRebootRecovery() {
        val policy = SchedulePolicy() // 01:30 for 60 min, every day

        val before = LocalDateTime.of(2026, 12, 17, 1, 29, 59)
        assertFalse(policy.isWithinLockWindow(before))
        assertEquals(Duration.ZERO, policy.getRemainingLockDuration(before))
        assertNull(policy.getActiveWindowEnd(before))

        val exactStart = LocalDateTime.of(2026, 12, 17, 1, 30, 0)
        assertTrue(policy.isWithinLockWindow(exactStart))
        assertEquals(Duration.ofSeconds(3600), policy.getRemainingLockDuration(exactStart))
        assertEquals(LocalDateTime.of(2026, 12, 17, 2, 30, 0), policy.getActiveWindowEnd(exactStart))

        val midReboot = LocalDateTime.of(2026, 12, 17, 2, 0, 0)
        assertTrue(policy.isWithinLockWindow(midReboot))
        assertEquals(Duration.ofMinutes(30), policy.getRemainingLockDuration(midReboot))

        val oneMillisBeforeEnd = LocalDateTime.of(2026, 12, 17, 2, 29, 59, 999_000_000)
        assertTrue(policy.isWithinLockWindow(oneMillisBeforeEnd))
        assertEquals(Duration.ofMillis(1), policy.getRemainingLockDuration(oneMillisBeforeEnd))

        val exactEnd = LocalDateTime.of(2026, 12, 17, 2, 30, 0)
        assertFalse(policy.isWithinLockWindow(exactEnd))
        assertEquals(Duration.ZERO, policy.getRemainingLockDuration(exactEnd))
        assertNull(policy.getActiveWindowEnd(exactEnd))
    }

    @Test
    fun midnightCrossingFollowsStartDayOfWeek() {
        // 2026-12-18 is Friday, 2026-12-19 is Saturday
        val fridayOnlyPolicy = SchedulePolicy(
            lockStartTime = LocalTime.of(23, 30),
            lockDuration = Duration.ofMinutes(90), // ends at 01:00 next day
            enabledDays = setOf(DayOfWeek.FRIDAY),
            isEnabled = true
        )

        val fridayNight = LocalDateTime.of(2026, 12, 18, 23, 45, 0)
        assertTrue(fridayOnlyPolicy.isWithinLockWindow(fridayNight))
        assertEquals(Duration.ofMinutes(75), fridayOnlyPolicy.getRemainingLockDuration(fridayNight))
        assertEquals(LocalDateTime.of(2026, 12, 19, 1, 0, 0), fridayOnlyPolicy.getActiveWindowEnd(fridayNight))

        val saturdayEarlyMorning = LocalDateTime.of(2026, 12, 19, 0, 30, 0)
        assertTrue(fridayOnlyPolicy.isWithinLockWindow(saturdayEarlyMorning))
        assertEquals(Duration.ofMinutes(30), fridayOnlyPolicy.getRemainingLockDuration(saturdayEarlyMorning))

        val saturdayAfterEnd = LocalDateTime.of(2026, 12, 19, 1, 0, 0)
        assertFalse(fridayOnlyPolicy.isWithinLockWindow(saturdayAfterEnd))

        // Saturday itself is NOT enabled, so Saturday 23:45 and Sunday 00:30 must NOT lock
        val saturdayNight = LocalDateTime.of(2026, 12, 19, 23, 45, 0)
        assertFalse(fridayOnlyPolicy.isWithinLockWindow(saturdayNight))

        val sundayEarlyMorning = LocalDateTime.of(2026, 12, 20, 0, 30, 0)
        assertFalse(fridayOnlyPolicy.isWithinLockWindow(sundayEarlyMorning))
    }

    @Test
    fun nextLockStartSkipsDisabledDaysAndWrapsAcrossMidnight() {
        // 2026-12-18 is Friday
        val mondayOnly = SchedulePolicy(
            lockStartTime = LocalTime.of(1, 30),
            lockDuration = Duration.ofMinutes(60),
            enabledDays = setOf(DayOfWeek.MONDAY),
            isEnabled = true
        )

        val fridayNoon = LocalDateTime.of(2026, 12, 18, 12, 0, 0)
        val expectedMonday = LocalDateTime.of(2026, 12, 21, 1, 30, 0)
        assertEquals(expectedMonday, mondayOnly.getNextLockStart(fridayNoon))
        assertEquals(Duration.between(fridayNoon, expectedMonday), mondayOnly.getTimeUntilNextLock(fridayNoon))

        // Wrapping across midnight on daily schedule
        val daily = SchedulePolicy()
        val afterWindow = LocalDateTime.of(2026, 12, 17, 23, 0, 0)
        assertEquals(LocalDateTime.of(2026, 12, 18, 1, 30, 0), daily.getNextLockStart(afterWindow))
        assertEquals(Duration.ofMinutes(150), daily.getTimeUntilNextLock(afterWindow))
    }

    @Test
    fun disabledOrNoDaysPolicyNeverLocksAndReturnsNullNext() {
        val now = LocalDateTime.of(2026, 12, 17, 1, 45, 0)

        val disabled = SchedulePolicy(isEnabled = false)
        assertFalse(disabled.isWithinLockWindow(now))
        assertEquals(Duration.ZERO, disabled.getRemainingLockDuration(now))
        assertNull(disabled.getNextLockStart(now))
        assertNull(disabled.getTimeUntilNextLock(now))

        val noDays = SchedulePolicy(enabledDays = emptySet(), isEnabled = true)
        assertFalse(noDays.hasAnyEnabledDay())
        assertFalse(noDays.isWithinLockWindow(now))
        assertEquals(Duration.ZERO, noDays.getRemainingLockDuration(now))
        assertNull(noDays.getNextLockStart(now))
        assertNull(noDays.getTimeUntilNextLock(now))
    }

    @Test
    fun insideLockWindowNextLockStartIsNowAndTimeUntilNextIsZero() {
        val policy = SchedulePolicy()
        val inside = LocalDateTime.of(2026, 12, 17, 1, 45, 0)
        assertEquals(inside, policy.getNextLockStart(inside))
        assertEquals(Duration.ZERO, policy.getTimeUntilNextLock(inside))
    }
}
