package com.sleepenforcer.domain

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.DayOfWeek

class SleepSettingsTest {

    @Test
    fun defaultsMatchWindowsAppSettings() {
        val settings = SleepSettings()
        assertTrue(settings.scheduleEnabled)
        assertEquals(1, settings.startHour)
        assertEquals(30, settings.startMinute)
        assertEquals(60, settings.durationMinutes)
        assertEquals(SleepSettings.EVERY_DAY, settings.enabledDays)
        assertEquals(5, settings.preWarningMinutes)
        assertEquals("該去睡覺了", settings.reminderMessage)
    }

    @Test
    fun sanitizedClampsOutOfRangeValuesAndNormalizesMessage() {
        val dirty = SleepSettings(
            scheduleEnabled = true,
            startHour = 25,
            startMinute = -3,
            durationMinutes = 2,
            enabledDays = SleepSettings.WEEKDAYS,
            preWarningMinutes = 99,
            reminderMessage = "   "
        )

        val clean = dirty.sanitized()
        assertEquals(1, clean.startHour)
        assertEquals(30, clean.startMinute)
        assertEquals(5, clean.durationMinutes)
        assertEquals(SleepSettings.WEEKDAYS, clean.enabledDays)
        assertEquals(5, clean.preWarningMinutes)
        assertEquals("該去睡覺了", clean.reminderMessage)
    }

    @Test
    fun sanitizedClampsMaxDurationAndTruncatesLongMessage() {
        val longMsg = "  " + "睡".repeat(45) + "  "
        val clean = SleepSettings(
            startHour = -1,
            startMinute = 60,
            durationMinutes = 999,
            preWarningMinutes = -5,
            reminderMessage = longMsg
        ).sanitized()

        assertEquals(1, clean.startHour)
        assertEquals(30, clean.startMinute)
        assertEquals(480, clean.durationMinutes)
        assertEquals(5, clean.preWarningMinutes)
        assertEquals(40, clean.reminderMessage.length)
        assertEquals("睡".repeat(40), clean.reminderMessage)
    }

    @Test
    fun sanitizedPreservesEmptyEnabledDaysAndZeroPreWarning() {
        val settings = SleepSettings(
            enabledDays = emptySet(),
            preWarningMinutes = 0,
            reminderMessage = "  早點休息明天更有精神  "
        ).sanitized()

        assertTrue(settings.enabledDays.isEmpty())
        assertEquals(0, settings.preWarningMinutes)
        assertEquals("早點休息明天更有精神", settings.reminderMessage)
    }

    @Test
    fun sanitizedPreservesBoundaryValidValues() {
        val settings = SleepSettings(
            startHour = 0,
            startMinute = 0,
            durationMinutes = 5,
            preWarningMinutes = 60,
            reminderMessage = "A".repeat(40)
        ).sanitized()

        assertEquals(0, settings.startHour)
        assertEquals(0, settings.startMinute)
        assertEquals(5, settings.durationMinutes)
        assertEquals(60, settings.preWarningMinutes)
        assertEquals(40, settings.reminderMessage.length)
    }

    @Test
    fun formatWindowRangeHandlesSameDayAndMidnightCrossing() {
        val standard = SleepSettings(startHour = 1, startMinute = 30, durationMinutes = 60)
        assertEquals("01:30 – 02:30", standard.formatWindowRange())

        val crossing = SleepSettings(startHour = 23, startMinute = 30, durationMinutes = 90)
        assertEquals("23:30 – 01:00", crossing.formatWindowRange())

        val exactMidnight = SleepSettings(startHour = 23, startMinute = 0, durationMinutes = 60)
        assertEquals("23:00 – 00:00", exactMidnight.formatWindowRange())
    }

    @Test
    fun toSchedulePolicySanitizesBeforeCreatingPolicy() {
        val policy = SleepSettings(
            scheduleEnabled = false,
            startHour = 23,
            startMinute = 45,
            durationMinutes = 1000,
            enabledDays = setOf(DayOfWeek.MONDAY, DayOfWeek.FRIDAY)
        ).toSchedulePolicy()

        assertEquals(false, policy.isEnabled)
        assertEquals(23, policy.lockStartTime.hour)
        assertEquals(45, policy.lockStartTime.minute)
        assertEquals(480L, policy.lockDuration.toMinutes())
        assertTrue(policy.isDayEnabled(DayOfWeek.MONDAY))
        assertTrue(policy.isDayEnabled(DayOfWeek.FRIDAY))
        assertEquals(false, policy.isDayEnabled(DayOfWeek.SUNDAY))
    }
}
