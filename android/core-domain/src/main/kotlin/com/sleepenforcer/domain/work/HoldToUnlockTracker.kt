package com.sleepenforcer.domain.work

import java.time.Instant

/**
 * 久坐大休息「長按 3 秒緊急解鎖」純領域追蹤器（對齊 Windows HoldToUnlockTracker.cs）。
 */
class HoldToUnlockTracker {
    companion object {
        const val REQUIRED_HOLD_MS = 3_000L
        const val REQUIRED_HOLD_SECONDS = 3.0
    }

    private var holdStartMs: Long = Long.MIN_VALUE

    var isHolding: Boolean = false
        private set

    var isUnlocked: Boolean = false
        private set

    var holdElapsedMs: Long = 0L
        private set

    val holdElapsedSeconds: Double
        get() = holdElapsedMs / 1000.0

    var progress: Double = 0.0
        private set

    val remainingSeconds: Double
        get() = (REQUIRED_HOLD_SECONDS - holdElapsedSeconds).coerceAtLeast(0.0)

    fun beginHold(nowMs: Long) {
        holdStartMs = nowMs
        isHolding = true
        isUnlocked = false
        holdElapsedMs = 0L
        progress = 0.0
    }

    fun beginHold(now: Instant) {
        beginHold(now.toEpochMilli())
    }

    fun update(nowMs: Long): Boolean {
        if (!isHolding) {
            return false
        }

        val elapsed = (nowMs - holdStartMs).coerceAtLeast(0L)
        if (elapsed >= REQUIRED_HOLD_MS) {
            holdElapsedMs = REQUIRED_HOLD_MS
            progress = 1.0
            isHolding = false
            isUnlocked = true
            return true
        }

        holdElapsedMs = elapsed
        progress = (elapsed.toDouble() / REQUIRED_HOLD_MS.toDouble()).coerceIn(0.0, 1.0)
        return false
    }

    fun update(now: Instant): Boolean {
        return update(now.toEpochMilli())
    }

    fun cancelHold() {
        isHolding = false
        holdElapsedMs = 0L
        progress = 0.0
        isUnlocked = false
    }

    fun reset() {
        holdStartMs = Long.MIN_VALUE
        isHolding = false
        isUnlocked = false
        holdElapsedMs = 0L
        progress = 0.0
    }
}
