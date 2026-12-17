package com.sleepenforcer.domain

import java.time.DayOfWeek
import java.time.Duration
import java.time.LocalDateTime
import java.time.LocalTime

/**
 * 純排程判定策略（對齊 Windows 版 SchedulePolicy.cs）。
 * 全程依 wall-clock LocalDateTime 計算，天然支援跨午夜、依起始日星期判定與重開機恢復。
 */
class SchedulePolicy(
    val lockStartTime: LocalTime = LocalTime.of(
        SleepSettings.DEFAULT_START_HOUR,
        SleepSettings.DEFAULT_START_MINUTE
    ),
    val lockDuration: Duration = Duration.ofMinutes(SleepSettings.DEFAULT_DURATION_MINUTES.toLong()),
    enabledDays: Set<DayOfWeek> = SleepSettings.EVERY_DAY,
    val isEnabled: Boolean = true
) {
    val enabledDays: Set<DayOfWeek> = enabledDays.toSet()

    init {
        require(!lockDuration.isZero && !lockDuration.isNegative && lockDuration < Duration.ofHours(24)) {
            "lockDuration must be greater than 0 and strictly less than 24 hours, got $lockDuration"
        }
    }

    fun isDayEnabled(dayOfWeek: DayOfWeek): Boolean = dayOfWeek in enabledDays

    fun hasAnyEnabledDay(): Boolean = enabledDays.isNotEmpty()

    fun isWithinLockWindow(localNow: LocalDateTime): Boolean = getActiveWindowEnd(localNow) != null

    /**
     * 回傳目前生效中鎖定時段的結束時間；若當前不在有效鎖定窗內則回傳 null。
     * 邊界規則：[windowStart, windowEnd) —— 開始瞬間鎖定，結束瞬間即刻釋放。
     */
    fun getActiveWindowEnd(localNow: LocalDateTime): LocalDateTime? {
        if (!isEnabled) {
            return null
        }

        val todayStart = localNow.toLocalDate().atTime(lockStartTime)
        val todayEnd = todayStart.plus(lockDuration)
        if (isDayEnabled(todayStart.dayOfWeek) && !localNow.isBefore(todayStart) && localNow.isBefore(todayEnd)) {
            return todayEnd
        }

        // 檢查昨日起始且跨午夜延伸至今日的鎖定窗（依起始日星期判定）
        val yesterdayStart = todayStart.minusDays(1)
        val yesterdayEnd = yesterdayStart.plus(lockDuration)
        if (isDayEnabled(yesterdayStart.dayOfWeek) && !localNow.isBefore(yesterdayStart) && localNow.isBefore(yesterdayEnd)) {
            return yesterdayEnd
        }

        return null
    }

    /**
     * 回傳距離當前鎖定結束之精確剩餘時間；若目前未鎖定回傳 Duration.ZERO。
     */
    fun getRemainingLockDuration(localNow: LocalDateTime): Duration {
        val activeEnd = getActiveWindowEnd(localNow) ?: return Duration.ZERO
        return Duration.between(localNow, activeEnd)
    }

    /**
     * 回傳下一次排程鎖定開始時間；若排程停用或未勾選任何星期則回傳 null；
     * 若當下已在鎖定窗內則回傳 localNow。
     */
    fun getNextLockStart(localNow: LocalDateTime): LocalDateTime? {
        if (!isEnabled || !hasAnyEnabledDay()) {
            return null
        }

        if (isWithinLockWindow(localNow)) {
            return localNow
        }

        val base = localNow.toLocalDate().atTime(lockStartTime)
        for (dayOffset in 0L..7L) {
            val candidate = base.plusDays(dayOffset)
            if (candidate.isAfter(localNow) && isDayEnabled(candidate.dayOfWeek)) {
                return candidate
            }
        }

        return null
    }

    /**
     * 回傳距離下次鎖定的剩餘時間；若目前已在鎖定窗內回傳 Duration.ZERO；停用或無星期時回傳 null。
     */
    fun getTimeUntilNextLock(localNow: LocalDateTime): Duration? {
        if (!isEnabled || !hasAnyEnabledDay()) {
            return null
        }

        if (isWithinLockWindow(localNow)) {
            return Duration.ZERO
        }

        val nextStart = getNextLockStart(localNow) ?: return null
        return Duration.between(localNow, nextStart)
    }
}
