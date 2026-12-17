package com.sleepenforcer.domain

import java.time.Duration
import java.time.LocalDateTime

enum class WarningKind {
    PRIMARY,
    FINAL_ONE_MINUTE
}

data class WarningEvent(
    val kind: WarningKind,
    val targetLockStart: LocalDateTime,
    val remainingMinutes: Int
)

/**
 * 睡前預警判定與去重追蹤器。
 * 同一場次（同一個 targetLockStart）最多發出 1 次主預警與 1 次最後 1 分鐘二次提醒，絕不重複轟炸。
 */
class WarningTracker {

    private var lastPrimarySentFor: LocalDateTime? = null
    private var lastOneMinuteSentFor: LocalDateTime? = null

    fun evaluate(
        settings: SleepSettings,
        policy: SchedulePolicy,
        localNow: LocalDateTime
    ): WarningEvent? {
        val clean = settings.sanitized()
        if (!clean.scheduleEnabled || clean.preWarningMinutes <= 0) {
            return null
        }

        if (policy.isWithinLockWindow(localNow)) {
            return null
        }

        val nextStart = policy.getNextLockStart(localNow) ?: return null
        val until = Duration.between(localNow, nextStart)
        if (until.isZero || until.isNegative) {
            return null
        }

        val primaryWindow = Duration.ofMinutes(clean.preWarningMinutes.toLong())
        val oneMinute = Duration.ofMinutes(1)
        val fiveSeconds = Duration.ofSeconds(5)

        if (until <= primaryWindow && until > oneMinute && lastPrimarySentFor != nextStart) {
            lastPrimarySentFor = nextStart
            val ceilingSeconds = until.seconds + if (until.nano > 0) 1L else 0L
            val remainingMinutes = ((ceilingSeconds + 59L) / 60L).toInt().coerceAtLeast(1)
            return WarningEvent(
                kind = WarningKind.PRIMARY,
                targetLockStart = nextStart,
                remainingMinutes = remainingMinutes
            )
        }

        if (until <= oneMinute && until > fiveSeconds && lastOneMinuteSentFor != nextStart) {
            lastOneMinuteSentFor = nextStart
            return WarningEvent(
                kind = WarningKind.FINAL_ONE_MINUTE,
                targetLockStart = nextStart,
                remainingMinutes = 1
            )
        }

        return null
    }

    /**
     * 使用者修改排程設定時呼叫，清除舊場次發送紀錄。
     */
    fun reset() {
        lastPrimarySentFor = null
        lastOneMinuteSentFor = null
    }
}
