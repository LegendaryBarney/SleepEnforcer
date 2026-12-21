package com.sleepenforcer.domain.work

/**
 * 低耗電硬體計步（TYPE_STEP_COUNTER）滑動視窗追蹤器（純 Kotlin，零 Android 依賴）。
 *
 * 規則（design.md §7.2 B）：
 * - 預設 120 秒滑動視窗內增量步數 >= threshold（預設 30，範圍 15..100）觸發重置。
 * - 觸發後進入 60 秒冷卻並清空視窗，避免同批步數重複連發。
 * - 重開機或感測器歸零（current < baseline）時安全重設基準值，絕不誤報大量步數。
 */
class StepMotionTracker(
    private val windowMs: Long = DEFAULT_WINDOW_MS,
    private val cooldownMs: Long = DEFAULT_COOLDOWN_MS,
    private val defaultThreshold: Int = WorkGuardSettings.DEFAULT_STEP_THRESHOLD
) {
    companion object {
        const val DEFAULT_WINDOW_MS = 120_000L
        const val DEFAULT_COOLDOWN_MS = 60_000L
    }

    private data class StepDeltaSample(val timestampMs: Long, val deltaSteps: Long)

    private val samples = ArrayDeque<StepDeltaSample>()
    private var hasBaseline = false
    private var lastCumulativeSteps = 0L
    private var lastTimestampMs = Long.MIN_VALUE
    private var lastTriggerMs = Long.MIN_VALUE
    private var windowStepSum = 0L

    val currentWindowSteps: Long
        get() = windowStepSum

    /**
     * 輸入最新硬體累計步數讀值；若本拍達門檻且非冷卻中則回傳 true。
     */
    fun onReading(
        cumulativeSteps: Long,
        timestampMs: Long,
        threshold: Int = defaultThreshold
    ): Boolean {
        if (cumulativeSteps < 0L) {
            // 非法負讀值直接重置基準，避免溢位與誤觸發
            resetBaselineOnly()
            return false
        }

        if (lastTimestampMs != Long.MIN_VALUE && timestampMs < lastTimestampMs) {
            return false
        }

        val effectiveThreshold = threshold.coerceIn(
            WorkGuardSettings.MIN_STEP_THRESHOLD,
            WorkGuardSettings.MAX_STEP_THRESHOLD
        ).toLong()

        if (!hasBaseline) {
            hasBaseline = true
            lastCumulativeSteps = cumulativeSteps
            lastTimestampMs = timestampMs
            return false
        }

        // 重開機或感測器重置保護：累計值小於基準值時靜默重建基準
        if (cumulativeSteps < lastCumulativeSteps) {
            samples.clear()
            windowStepSum = 0L
            lastCumulativeSteps = cumulativeSteps
            lastTimestampMs = timestampMs
            return false
        }

        val stepDelta = cumulativeSteps - lastCumulativeSteps
        lastCumulativeSteps = cumulativeSteps
        lastTimestampMs = timestampMs

        pruneExpired(timestampMs)

        val inCooldown = lastTriggerMs != Long.MIN_VALUE && (timestampMs - lastTriggerMs) < cooldownMs
        if (inCooldown) {
            return false
        }

        if (stepDelta > 0L) {
            samples.addLast(StepDeltaSample(timestampMs, stepDelta))
            windowStepSum += stepDelta
        }

        if (windowStepSum >= effectiveThreshold) {
            samples.clear()
            windowStepSum = 0L
            lastTriggerMs = timestampMs
            return true
        }

        return false
    }

    /**
     * 清空基準、滑動視窗與冷卻狀態（關屏／停用／夜間鎖定時呼叫）。
     */
    fun reset() {
        resetBaselineOnly()
        lastTimestampMs = Long.MIN_VALUE
        lastTriggerMs = Long.MIN_VALUE
    }

    private fun resetBaselineOnly() {
        samples.clear()
        windowStepSum = 0L
        hasBaseline = false
        lastCumulativeSteps = 0L
    }

    private fun pruneExpired(nowMs: Long) {
        val cutoff = nowMs - windowMs
        while (samples.isNotEmpty() && samples.first().timestampMs < cutoff) {
            val removed = samples.removeFirst()
            windowStepSum = (windowStepSum - removed.deltaSteps).coerceAtLeast(0L)
        }
    }
}
