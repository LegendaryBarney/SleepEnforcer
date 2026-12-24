package com.sleepenforcer.domain.work

import com.sleepenforcer.domain.SleepSettings
import java.time.DayOfWeek
import java.time.LocalTime
import java.util.Locale

/**
 * 內建工作時段護眼與久坐節奏預設（對齊 Windows AppSettings.SedentaryPreset）。
 */
enum class SedentaryPreset(
    val eyeIntervalMinutes: Int,
    val eyeDurationSeconds: Int,
    val sedentaryMultiplier: Int,
    val sedentaryBreakMinutes: Int
) {
    /** 均衡預設：護眼 25 分休 40 秒 × 2 ＝ 久坐 50 分休 5 分鐘。 */
    FlowBalanced(
        eyeIntervalMinutes = WorkGuardSettings.DEFAULT_EYE_INTERVAL_MINUTES,
        eyeDurationSeconds = WorkGuardSettings.DEFAULT_EYE_DURATION_SECONDS,
        sedentaryMultiplier = WorkGuardSettings.DEFAULT_SEDENTARY_MULTIPLIER,
        sedentaryBreakMinutes = WorkGuardSettings.DEFAULT_SEDENTARY_BREAK_MINUTES
    ),

    /** 嚴格健康：護眼 20 分休 40 秒 × 3 ＝ 久坐 60 分休 5 分鐘。 */
    StrictHealth(
        eyeIntervalMinutes = 20,
        eyeDurationSeconds = 40,
        sedentaryMultiplier = 3,
        sedentaryBreakMinutes = 5
    ),

    /** 深度專注：護眼 50 分休 40 秒 × 1 ＝ 久坐 50 分休 5 分鐘。 */
    DeepFlow(
        eyeIntervalMinutes = 50,
        eyeDurationSeconds = 40,
        sedentaryMultiplier = 1,
        sedentaryBreakMinutes = 5
    )
}

/**
 * Android 亮屏護眼、久坐守護與低耗電移動偵測設定值模型（純領域層，零 Android 依賴）。
 * 自 v1.4.0 起移除工作時間區間限制，改由 [enabled] 作為唯一總開關並於亮屏解鎖期間全自動偵測；
 * 舊版工作時段欄位與 `allDayEyeCare` 僅保留無害預設值供向下相容。
 */
data class WorkGuardSettings(
    val enabled: Boolean = false,
    /** @deprecated 自動偵測模式不再區分全天護眼與工作時段；保留供舊版 DataStore 相容。 */
    val allDayEyeCare: Boolean = false,
    /** @deprecated 自動偵測模式不再使用工作時段；保留供舊版 DataStore 相容。 */
    val workStartHour: Int = DEFAULT_WORK_START_HOUR,
    /** @deprecated 自動偵測模式不再使用工作時段；保留供舊版 DataStore 相容。 */
    val workStartMinute: Int = DEFAULT_WORK_START_MINUTE,
    /** @deprecated 自動偵測模式不再使用工作時段；保留供舊版 DataStore 相容。 */
    val workEndHour: Int = DEFAULT_WORK_END_HOUR,
    /** @deprecated 自動偵測模式不再使用工作時段；保留供舊版 DataStore 相容。 */
    val workEndMinute: Int = DEFAULT_WORK_END_MINUTE,
    /** @deprecated 自動偵測模式不再使用工作時段；保留供舊版 DataStore 相容。 */
    val workDays: Set<DayOfWeek> = SleepSettings.WEEKDAYS,
    val eyeIntervalMinutes: Int = DEFAULT_EYE_INTERVAL_MINUTES,
    val eyeDurationSeconds: Int = DEFAULT_EYE_DURATION_SECONDS,
    val sedentaryMultiplier: Int = DEFAULT_SEDENTARY_MULTIPLIER,
    val sedentaryBreakMinutes: Int = DEFAULT_SEDENTARY_BREAK_MINUTES,
    val stepDetectionEnabled: Boolean = true,
    val stepThreshold: Int = DEFAULT_STEP_THRESHOLD,
    val locationMoveEnabled: Boolean = false
) {
    companion object {
        const val DEFAULT_WORK_START_HOUR = 9
        const val DEFAULT_WORK_START_MINUTE = 0
        const val DEFAULT_WORK_END_HOUR = 18
        const val DEFAULT_WORK_END_MINUTE = 0

        const val DEFAULT_EYE_INTERVAL_MINUTES = 25
        const val MIN_EYE_INTERVAL_MINUTES = 10
        const val MAX_EYE_INTERVAL_MINUTES = 120

        const val DEFAULT_EYE_DURATION_SECONDS = 40
        const val MIN_EYE_DURATION_SECONDS = 15
        const val MAX_EYE_DURATION_SECONDS = 180

        const val DEFAULT_SEDENTARY_MULTIPLIER = 2
        const val MIN_SEDENTARY_MULTIPLIER = 1
        const val MAX_SEDENTARY_MULTIPLIER = 6

        const val DEFAULT_SEDENTARY_BREAK_MINUTES = 5
        const val MIN_SEDENTARY_BREAK_MINUTES = 1
        const val MAX_SEDENTARY_BREAK_MINUTES = 30

        const val DEFAULT_STEP_THRESHOLD = 30
        const val MIN_STEP_THRESHOLD = 15
        const val MAX_STEP_THRESHOLD = 100

        const val PRE_BREAK_WARNING_SECONDS = 30
        const val REMOTE_RESET_BANNER_SECONDS = 60
        const val MIN_LOCATION_MOVE_METERS = 50.0

        const val MIN_PREVIEW_OR_TEST_SECONDS = 5
        const val MAX_PREVIEW_OR_TEST_SECONDS = 60
        const val DEFAULT_EYE_CARE_PREVIEW_SECONDS = 10
        const val DEFAULT_SEDENTARY_TEST_SECONDS = 15
    }

    /**
     * 依規格鉗制與修正異常欄位。
     * 注意：workDays 保留空集合，避免覆寫使用者明確全部取消勾選的狀態。
     */
    fun sanitized(): WorkGuardSettings {
        val cleanStartHour = if (workStartHour in 0..23) workStartHour else DEFAULT_WORK_START_HOUR
        val cleanStartMinute = if (workStartMinute in 0..59) workStartMinute else DEFAULT_WORK_START_MINUTE
        val cleanEndHour = if (workEndHour in 0..23) workEndHour else DEFAULT_WORK_END_HOUR
        val cleanEndMinute = if (workEndMinute in 0..59) workEndMinute else DEFAULT_WORK_END_MINUTE

        return copy(
            workStartHour = cleanStartHour,
            workStartMinute = cleanStartMinute,
            workEndHour = cleanEndHour,
            workEndMinute = cleanEndMinute,
            workDays = workDays.toSet(),
            eyeIntervalMinutes = eyeIntervalMinutes.coerceIn(MIN_EYE_INTERVAL_MINUTES, MAX_EYE_INTERVAL_MINUTES),
            eyeDurationSeconds = eyeDurationSeconds.coerceIn(MIN_EYE_DURATION_SECONDS, MAX_EYE_DURATION_SECONDS),
            sedentaryMultiplier = sedentaryMultiplier.coerceIn(MIN_SEDENTARY_MULTIPLIER, MAX_SEDENTARY_MULTIPLIER),
            sedentaryBreakMinutes = sedentaryBreakMinutes.coerceIn(MIN_SEDENTARY_BREAK_MINUTES, MAX_SEDENTARY_BREAK_MINUTES),
            stepThreshold = stepThreshold.coerceIn(MIN_STEP_THRESHOLD, MAX_STEP_THRESHOLD)
        )
    }

    fun applyPreset(preset: SedentaryPreset): WorkGuardSettings {
        return copy(
            eyeIntervalMinutes = preset.eyeIntervalMinutes,
            eyeDurationSeconds = preset.eyeDurationSeconds,
            sedentaryMultiplier = preset.sedentaryMultiplier,
            sedentaryBreakMinutes = preset.sedentaryBreakMinutes
        ).sanitized()
    }

    fun sedentaryIntervalMinutes(): Int {
        val clean = sanitized()
        return clean.eyeIntervalMinutes * clean.sedentaryMultiplier
    }

    fun toWorkSchedulePolicy(): WorkSchedulePolicy {
        val clean = sanitized()
        return WorkSchedulePolicy(
            workStartTime = LocalTime.of(clean.workStartHour, clean.workStartMinute),
            workEndTime = LocalTime.of(clean.workEndHour, clean.workEndMinute),
            enabledDays = clean.workDays,
            isEnabled = clean.enabled
        )
    }

    fun formatWorkWindowRange(): String {
        val clean = sanitized()
        return String.format(
            Locale.US,
            "%02d:%02d – %02d:%02d",
            clean.workStartHour,
            clean.workStartMinute,
            clean.workEndHour,
            clean.workEndMinute
        )
    }

    fun formatRhythmSummary(): String {
        val clean = sanitized()
        val sedentaryMinutes = clean.eyeIntervalMinutes * clean.sedentaryMultiplier
        return "護眼每 ${clean.eyeIntervalMinutes} 分休 ${clean.eyeDurationSeconds} 秒 · " +
            "久坐每 ${sedentaryMinutes} 分休 ${clean.sedentaryBreakMinutes} 分鐘"
    }
}
