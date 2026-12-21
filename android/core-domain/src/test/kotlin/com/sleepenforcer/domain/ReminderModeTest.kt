package com.sleepenforcer.domain

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ReminderModeTest {

    @Test
    fun defaultIsAudioOnlyAndCapabilitiesMatchSpec() {
        assertEquals(ReminderMode.AudioOnly, ReminderMode.DEFAULT)

        assertTrue(ReminderMode.AudioOnly.playsAudio)
        assertFalse(ReminderMode.AudioOnly.showsNotification)

        assertTrue(ReminderMode.AudioAndNotification.playsAudio)
        assertTrue(ReminderMode.AudioAndNotification.showsNotification)

        assertFalse(ReminderMode.NotificationOnly.playsAudio)
        assertTrue(ReminderMode.NotificationOnly.showsNotification)
    }

    @Test
    fun fromNameOrDefaultParsesCaseInsensitivelyWithTrim() {
        assertEquals(ReminderMode.AudioOnly, ReminderMode.fromNameOrDefault("AudioOnly"))
        assertEquals(ReminderMode.AudioOnly, ReminderMode.fromNameOrDefault("  audioonly  "))
        assertEquals(ReminderMode.AudioAndNotification, ReminderMode.fromNameOrDefault("AudioAndNotification"))
        assertEquals(ReminderMode.AudioAndNotification, ReminderMode.fromNameOrDefault("AUDIOANDNOTIFICATION"))
        assertEquals(ReminderMode.NotificationOnly, ReminderMode.fromNameOrDefault("NotificationOnly"))
        assertEquals(ReminderMode.NotificationOnly, ReminderMode.fromNameOrDefault(" notificationOnly "))
    }

    @Test
    fun fromNameOrDefaultFallsBackToAudioOnlyForInvalidInputs() {
        assertEquals(ReminderMode.AudioOnly, ReminderMode.fromNameOrDefault(null))
        assertEquals(ReminderMode.AudioOnly, ReminderMode.fromNameOrDefault(""))
        assertEquals(ReminderMode.AudioOnly, ReminderMode.fromNameOrDefault("   "))
        assertEquals(ReminderMode.AudioOnly, ReminderMode.fromNameOrDefault("UnknownMode"))
        assertEquals(ReminderMode.AudioOnly, ReminderMode.fromNameOrDefault("Audio_Only"))
    }

    @Test
    fun dispatchMatrixRespectsScheduleEnabledAndPreWarningMinutes() {
        // 排程開啟且預警 > 0：依各模式能力分派
        assertTrue(ReminderMode.AudioOnly.shouldPlayAudio(scheduleEnabled = true, preWarningMinutes = 5))
        assertFalse(ReminderMode.AudioOnly.shouldShowNotification(scheduleEnabled = true, preWarningMinutes = 5))

        assertTrue(ReminderMode.AudioAndNotification.shouldPlayAudio(scheduleEnabled = true, preWarningMinutes = 10))
        assertTrue(ReminderMode.AudioAndNotification.shouldShowNotification(scheduleEnabled = true, preWarningMinutes = 10))

        assertFalse(ReminderMode.NotificationOnly.shouldPlayAudio(scheduleEnabled = true, preWarningMinutes = 15))
        assertTrue(ReminderMode.NotificationOnly.shouldShowNotification(scheduleEnabled = true, preWarningMinutes = 15))

        // 排程關閉或預警 <= 0：所有模式一律不播音也不發通知
        for (mode in ReminderMode.entries) {
            assertFalse(mode.shouldPlayAudio(scheduleEnabled = false, preWarningMinutes = 5))
            assertFalse(mode.shouldShowNotification(scheduleEnabled = false, preWarningMinutes = 5))

            assertFalse(mode.shouldPlayAudio(scheduleEnabled = true, preWarningMinutes = 0))
            assertFalse(mode.shouldShowNotification(scheduleEnabled = true, preWarningMinutes = 0))

            assertFalse(mode.shouldPlayAudio(scheduleEnabled = true, preWarningMinutes = -1))
            assertFalse(mode.shouldShowNotification(scheduleEnabled = true, preWarningMinutes = -1))
        }
    }
}
