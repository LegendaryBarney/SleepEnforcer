package com.sleepenforcer.domain.work

import com.sleepenforcer.domain.SleepSettings
import java.time.DayOfWeek
import java.time.Duration
import java.time.LocalDateTime
import java.time.LocalTime

/**
 * 工作時段排程判定策略（對齊 Windows 版 WorkSchedulePolicy.cs）。
 * 支援一般日間區間（如 09:00–18:00）、跨午夜班表（如 22:00–06:00，依起始日星期判定）
 * 與起訖相同時的安全空區間處理。
 */
class WorkSchedulePolicy(
    val workStartTime: LocalTime = LocalTime.of(
        WorkGuardSettings.DEFAULT_WORK_START_HOUR,
        WorkGuardSettings.DEFAULT_WORK_START_MINUTE
    ),
    val workEndTime: LocalTime = LocalTime.of(
        WorkGuardSettings.DEFAULT_WORK_END_HOUR,
        WorkGuardSettings.DEFAULT_WORK_END_MINUTE
    ),
    enabledDays: Set<DayOfWeek> = SleepSettings.WEEKDAYS,
    val isEnabled: Boolean = false
) {
    val enabledDays: Set<DayOfWeek> = enabledDays.toSet()

    val isCrossMidnight: Boolean
        get() = workEndTime.isBefore(workStartTime)

    val isValidWindow: Boolean
        get() = workStartTime != workEndTime && enabledDays.isNotEmpty()

    val windowDuration: Duration
        get() = when {
            workStartTime == workEndTime -> Duration.ZERO
            workEndTime.isAfter(workStartTime) -> Duration.between(workStartTime, workEndTime)
            else -> Duration.ofHours(24)
                .minus(Duration.between(LocalTime.MIDNIGHT, workStartTime))
                .plus(Duration.between(LocalTime.MIDNIGHT, workEndTime))
        }

    fun isDayEnabled(dayOfWeek: DayOfWeek): Boolean = dayOfWeek in enabledDays

    fun hasAnyEnabledDay(): Boolean = enabledDays.isNotEmpty()

    /**
     * 回傳包含 localNow 之生效中工作區間結束時間；若停用、區間無效或非工作時間則回傳 null。
     * 邊界規則：[shiftStart, shiftEnd)。
     */
    fun getCurrentWorkWindowEnd(localNow: LocalDateTime): LocalDateTime? {
        val duration = windowDuration
        if (!isEnabled || duration.isZero || duration.isNegative) {
            return null
        }

        val todayStart = localNow.toLocalDate().atTime(workStartTime)
        val todayEnd = todayStart.plus(duration)
        if (isDayEnabled(todayStart.dayOfWeek) && !localNow.isBefore(todayStart) && localNow.isBefore(todayEnd)) {
            return todayEnd
        }

        if (isCrossMidnight) {
            val yesterdayStart = todayStart.minusDays(1)
            val yesterdayEnd = yesterdayStart.plus(duration)
            if (isDayEnabled(yesterdayStart.dayOfWeek) && !localNow.isBefore(yesterdayStart) && localNow.isBefore(yesterdayEnd)) {
                return yesterdayEnd
            }
        }

        return null
    }

    fun isWithinWorkWindow(localNow: LocalDateTime): Boolean = getCurrentWorkWindowEnd(localNow) != null

    /**
     * 回傳下一次工作班次開始時間；若當下已處於工作區間內則回傳 localNow；停用或無效回傳 null。
     */
    fun getNextWorkStart(localNow: LocalDateTime): LocalDateTime? {
        if (!isEnabled || !isValidWindow) {
            return null
        }
        if (isWithinWorkWindow(localNow)) {
            return localNow
        }

        val base = localNow.toLocalDate().atTime(workStartTime)
        for (dayOffset in 0L..7L) {
            val candidate = base.plusDays(dayOffset)
            if (candidate.isAfter(localNow) && isDayEnabled(candidate.dayOfWeek)) {
                return candidate
            }
        }
        return null
    }
}
