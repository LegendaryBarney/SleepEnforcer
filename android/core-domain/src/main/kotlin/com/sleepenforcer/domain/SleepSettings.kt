package com.sleepenforcer.domain

import java.time.DayOfWeek
import java.time.Duration
import java.time.LocalTime
import java.util.Locale

/**
 * 使用者睡眠排程設定值模型（純領域層，零 Android 依賴）。
 * 所有預設值與正規化規則完全對齊 Windows 版 AppSettings.cs。
 */
data class SleepSettings(
    val scheduleEnabled: Boolean = true,
    val startHour: Int = DEFAULT_START_HOUR,
    val startMinute: Int = DEFAULT_START_MINUTE,
    val durationMinutes: Int = DEFAULT_DURATION_MINUTES,
    val enabledDays: Set<DayOfWeek> = EVERY_DAY,
    val preWarningMinutes: Int = DEFAULT_PRE_WARNING_MINUTES,
    val reminderMessage: String = DEFAULT_REMINDER_MESSAGE,
    val reminderMode: ReminderMode = ReminderMode.AudioOnly,
    val musicVolumePercent: Int = DEFAULT_MUSIC_VOLUME_PERCENT,
    val autoMuteOnLock: Boolean = true
) {
    companion object {
        const val DEFAULT_START_HOUR = 1
        const val DEFAULT_START_MINUTE = 30
        const val DEFAULT_DURATION_MINUTES = 60
        const val MIN_DURATION_MINUTES = 5
        const val MAX_DURATION_MINUTES = 480
        const val DEFAULT_PRE_WARNING_MINUTES = 5
        const val MAX_PRE_WARNING_MINUTES = 60
        const val MAX_REMINDER_LENGTH = 40
        const val DEFAULT_REMINDER_MESSAGE = "該去睡覺了"
        const val MIN_MUSIC_VOLUME_PERCENT = 10
        const val MAX_MUSIC_VOLUME_PERCENT = 100
        const val DEFAULT_MUSIC_VOLUME_PERCENT = 60

        val DURATION_PRESETS: List<Int> = listOf(30, 60, 90, 120)
        val PRE_WARNING_OPTIONS: List<Int> = listOf(0, 5, 10, 15)
        val TEST_DURATION_OPTIONS_SECONDS: List<Int> = listOf(10, 15, 30)

        const val MIN_TEST_SECONDS = 5
        const val MAX_TEST_SECONDS = 60

        val WEEKDAYS: Set<DayOfWeek> = setOf(
            DayOfWeek.MONDAY,
            DayOfWeek.TUESDAY,
            DayOfWeek.WEDNESDAY,
            DayOfWeek.THURSDAY,
            DayOfWeek.FRIDAY
        )

        val EVERY_DAY: Set<DayOfWeek> = DayOfWeek.entries.toSet()
    }

    /**
     * 依規格正規化各項欄位，確保絕不因非法輸入導致崩潰或錯誤鎖定。
     * 注意：enabledDays 刻意保留空集合，不自動補滿，以便清楚提示「尚未勾選任何星期」。
     */
    fun sanitized(): SleepSettings {
        val cleanHour = if (startHour in 0..23) startHour else DEFAULT_START_HOUR
        val cleanMinute = if (startMinute in 0..59) startMinute else DEFAULT_START_MINUTE
        val cleanDuration = durationMinutes.coerceIn(MIN_DURATION_MINUTES, MAX_DURATION_MINUTES)
        val cleanPreWarning = if (preWarningMinutes in 0..MAX_PRE_WARNING_MINUTES) {
            preWarningMinutes
        } else {
            DEFAULT_PRE_WARNING_MINUTES
        }
        val cleanMessage = if (reminderMessage.isBlank()) {
            DEFAULT_REMINDER_MESSAGE
        } else {
            reminderMessage.trim().take(MAX_REMINDER_LENGTH)
        }
        val cleanVolume = if (musicVolumePercent in MIN_MUSIC_VOLUME_PERCENT..MAX_MUSIC_VOLUME_PERCENT) {
            musicVolumePercent
        } else {
            DEFAULT_MUSIC_VOLUME_PERCENT
        }

        return copy(
            startHour = cleanHour,
            startMinute = cleanMinute,
            durationMinutes = cleanDuration,
            enabledDays = enabledDays.toSet(),
            preWarningMinutes = cleanPreWarning,
            reminderMessage = cleanMessage,
            reminderMode = reminderMode,
            musicVolumePercent = cleanVolume,
            autoMuteOnLock = autoMuteOnLock
        )
    }

    fun toSchedulePolicy(): SchedulePolicy {
        val clean = sanitized()
        return SchedulePolicy(
            lockStartTime = LocalTime.of(clean.startHour, clean.startMinute),
            lockDuration = Duration.ofMinutes(clean.durationMinutes.toLong()),
            enabledDays = clean.enabledDays,
            isEnabled = clean.scheduleEnabled
        )
    }

    /**
     * 格式化預計鎖定區間，例如 "01:30 – 02:30" 或跨午夜 "23:30 – 01:00"。
     */
    fun formatWindowRange(): String {
        val clean = sanitized()
        val start = LocalTime.of(clean.startHour, clean.startMinute)
        val end = start.plusMinutes(clean.durationMinutes.toLong())
        return String.format(
            Locale.US,
            "%02d:%02d – %02d:%02d",
            start.hour,
            start.minute,
            end.hour,
            end.minute
        )
    }
}
