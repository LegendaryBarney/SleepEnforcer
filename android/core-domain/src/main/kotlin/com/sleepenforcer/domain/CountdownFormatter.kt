package com.sleepenforcer.domain

import java.time.Duration
import java.util.Locale

/**
 * 鎖屏倒數與待機剩餘時間格式化工具。
 */
object CountdownFormatter {

    /**
     * 將剩餘時間格式化為 HH:MM:SS。
     * - <= 0 回傳 "00:00:00"
     * - 大於 0 時對不足 1 秒的部分向上進位（例如 200ms -> "00:00:01"），避免提前歸零造成錯覺。
     */
    fun formatHms(remaining: Duration): String {
        if (remaining.isZero || remaining.isNegative) {
            return "00:00:00"
        }

        val totalSeconds = remaining.seconds + if (remaining.nano > 0) 1L else 0L
        val hours = totalSeconds / 3600L
        val minutes = (totalSeconds % 3600L) / 60L
        val seconds = totalSeconds % 60L

        return String.format(Locale.US, "%02d:%02d:%02d", hours, minutes, seconds)
    }

    /**
     * 將距離下次鎖定的時間格式化為繁體中文易讀字串。
     * - < 1 分鐘 -> "不到 1 分鐘"
     * - < 1 小時 -> "X 分鐘"
     * - >= 1 小時 -> "X 小時 Y 分"
     */
    fun formatUntilNext(until: Duration): String {
        if (until < Duration.ofMinutes(1)) {
            return "不到 1 分鐘"
        }

        val totalMinutes = until.toMinutes()
        val hours = totalMinutes / 60L
        val minutes = totalMinutes % 60L

        return if (hours == 0L) {
            "$minutes 分鐘"
        } else {
            "$hours 小時 $minutes 分"
        }
    }
}
