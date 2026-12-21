package com.sleepenforcer.domain.work

import com.sleepenforcer.domain.SleepSettings
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.DayOfWeek
import java.time.Duration
import java.time.LocalDateTime
import java.time.LocalTime

class WorkGuardSettingsAndScheduleTest {

    @Test
    fun defaultsMatchSpecAndWindowsBaseline() {
        val defaults = WorkGuardSettings()
        assertFalse(defaults.enabled)
        assertFalse(defaults.allDayEyeCare)
        assertEquals(9, defaults.workStartHour)
        assertEquals(0, defaults.workStartMinute)
        assertEquals(18, defaults.workEndHour)
        assertEquals(0, defaults.workEndMinute)
        assertEquals(SleepSettings.WEEKDAYS, defaults.workDays)
        assertEquals(25, defaults.eyeIntervalMinutes)
        assertEquals(40, defaults.eyeDurationSeconds)
        assertEquals(2, defaults.sedentaryMultiplier)
        assertEquals(5, defaults.sedentaryBreakMinutes)
        assertEquals(50, defaults.sedentaryIntervalMinutes())
        assertTrue(defaults.stepDetectionEnabled)
        assertEquals(30, defaults.stepThreshold)
        assertFalse(defaults.locationMoveEnabled)
        assertEquals("09:00 – 18:00", defaults.formatWorkWindowRange())
    }

    @Test
    fun sanitizedClampsOutOfRangeFieldsAndPreservesEmptyDays() {
        val raw = WorkGuardSettings(
            enabled = true,
            workStartHour = 99,
            workStartMinute = -1,
            workEndHour = 24,
            workEndMinute = 60,
            workDays = emptySet(),
            eyeIntervalMinutes = 1,
            eyeDurationSeconds = 999,
            sedentaryMultiplier = 0,
            sedentaryBreakMinutes = 99,
            stepThreshold = 5
        )
        val clean = raw.sanitized()
        assertEquals(9, clean.workStartHour)
        assertEquals(0, clean.workStartMinute)
        assertEquals(18, clean.workEndHour)
        assertEquals(0, clean.workEndMinute)
        assertTrue(clean.workDays.isEmpty())
        assertEquals(10, clean.eyeIntervalMinutes)
        assertEquals(180, clean.eyeDurationSeconds)
        assertEquals(1, clean.sedentaryMultiplier)
        assertEquals(30, clean.sedentaryBreakMinutes)
        assertEquals(15, clean.stepThreshold)

        val upper = WorkGuardSettings(
            eyeIntervalMinutes = 999,
            eyeDurationSeconds = 1,
            sedentaryMultiplier = 99,
            sedentaryBreakMinutes = 0,
            stepThreshold = 500
        ).sanitized()
        assertEquals(120, upper.eyeIntervalMinutes)
        assertEquals(15, upper.eyeDurationSeconds)
        assertEquals(6, upper.sedentaryMultiplier)
        assertEquals(1, upper.sedentaryBreakMinutes)
        assertEquals(100, upper.stepThreshold)
    }

    @Test
    fun presetsMatchWindowsValues() {
        val base = WorkGuardSettings()
        val strict = base.applyPreset(SedentaryPreset.StrictHealth)
        assertEquals(20, strict.eyeIntervalMinutes)
        assertEquals(40, strict.eyeDurationSeconds)
        assertEquals(3, strict.sedentaryMultiplier)
        assertEquals(5, strict.sedentaryBreakMinutes)
        assertEquals(60, strict.sedentaryIntervalMinutes())

        val deep = base.applyPreset(SedentaryPreset.DeepFlow)
        assertEquals(50, deep.eyeIntervalMinutes)
        assertEquals(40, deep.eyeDurationSeconds)
        assertEquals(1, deep.sedentaryMultiplier)
        assertEquals(5, deep.sedentaryBreakMinutes)
        assertEquals(50, deep.sedentaryIntervalMinutes())

        val balanced = deep.applyPreset(SedentaryPreset.FlowBalanced)
        assertEquals(25, balanced.eyeIntervalMinutes)
        assertEquals(40, balanced.eyeDurationSeconds)
        assertEquals(2, balanced.sedentaryMultiplier)
        assertEquals(5, balanced.sedentaryBreakMinutes)
    }

    @Test
    fun sameDayWorkWindowUsesHalfOpenBoundary() {
        val policy = WorkSchedulePolicy(
            workStartTime = LocalTime.of(9, 0),
            workEndTime = LocalTime.of(18, 0),
            enabledDays = SleepSettings.WEEKDAYS,
            isEnabled = true
        )
        assertFalse(policy.isCrossMidnight)
        assertTrue(policy.isValidWindow)
        assertEquals(Duration.ofHours(9), policy.windowDuration)

        // 2026-12-21 is Monday
        assertFalse(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 21, 8, 59, 59)))
        assertTrue(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 21, 9, 0, 0)))
        assertTrue(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 21, 17, 59, 59)))
        assertFalse(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 21, 18, 0, 0)))

        // Saturday disabled
        assertFalse(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 26, 10, 0, 0)))
        assertEquals(
            LocalDateTime.of(2026, 12, 28, 9, 0, 0),
            policy.getNextWorkStart(LocalDateTime.of(2026, 12, 26, 10, 0, 0))
        )
    }

    @Test
    fun crossMidnightShiftAttributesToStartDayOfWeek() {
        // Friday only, 22:00 - 06:00
        val policy = WorkSchedulePolicy(
            workStartTime = LocalTime.of(22, 0),
            workEndTime = LocalTime.of(6, 0),
            enabledDays = setOf(DayOfWeek.FRIDAY),
            isEnabled = true
        )
        assertTrue(policy.isCrossMidnight)
        assertEquals(Duration.ofHours(8), policy.windowDuration)

        // Friday 2026-12-25 22:00 -> Saturday 2026-12-26 06:00
        assertFalse(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 25, 21, 59, 59)))
        assertTrue(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 25, 22, 0, 0)))
        assertTrue(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 26, 5, 59, 59)))
        assertFalse(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 26, 6, 0, 0)))
        // Saturday night 22:00 is NOT enabled
        assertFalse(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 26, 22, 30, 0)))
        // Sunday morning is NOT continuation of Saturday
        assertFalse(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 27, 2, 0, 0)))
    }

    @Test
    fun equalStartAndEndProducesSafeEmptyWindow() {
        val policy = WorkSchedulePolicy(
            workStartTime = LocalTime.of(9, 0),
            workEndTime = LocalTime.of(9, 0),
            enabledDays = SleepSettings.EVERY_DAY,
            isEnabled = true
        )
        assertFalse(policy.isValidWindow)
        assertEquals(Duration.ZERO, policy.windowDuration)
        assertFalse(policy.isWithinWorkWindow(LocalDateTime.of(2026, 12, 21, 9, 0, 0)))
        assertNull(policy.getNextWorkStart(LocalDateTime.of(2026, 12, 21, 8, 0, 0)))
    }
}
