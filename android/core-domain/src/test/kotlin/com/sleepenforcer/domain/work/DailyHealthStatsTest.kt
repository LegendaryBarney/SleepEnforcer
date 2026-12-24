package com.sleepenforcer.domain.work

import org.junit.Assert.assertEquals
import org.junit.Test
import java.time.LocalDate

class DailyHealthStatsTest {

    private val day1 = LocalDate.of(2026, 12, 24)
    private val day2 = LocalDate.of(2026, 12, 25)

    @Test
    fun initialStatsStartAt60HpAndZeroCounts() {
        val stats = DailyHealthStats.initialFor(day1)
        assertEquals("2026-12-24", stats.dateIso)
        assertEquals(0, stats.eyeRemindedCount)
        assertEquals(0, stats.eyeCompletedCount)
        assertEquals(60, stats.eyeHp)
        assertEquals(0, stats.sedentaryRemindedCount)
        assertEquals(0, stats.sedentaryCompletedCount)
        assertEquals(60, stats.sedentaryHp)
        assertEquals("今天剛起步，保持好節奏", stats.eyeFeedbackMessage())
        assertEquals("今天剛起步，保持好節奏", stats.sedentaryFeedbackMessage())
    }

    @Test
    fun allFourRewardEventsAndNoneUpdateExactDeltasAndCounts() {
        var stats = DailyHealthStats.initialFor(day1)

        stats = stats.applyEvent(HealthRewardEvent.None, day1)
        assertEquals(60, stats.eyeHp)
        assertEquals(60, stats.sedentaryHp)
        assertEquals(0, stats.eyeRemindedCount)
        assertEquals(0, stats.sedentaryRemindedCount)

        stats = stats.applyEvent(HealthRewardEvent.EyeCareCompleted, day1)
        assertEquals(70, stats.eyeHp)
        assertEquals(1, stats.eyeRemindedCount)
        assertEquals(1, stats.eyeCompletedCount)
        assertEquals(60, stats.sedentaryHp)

        stats = stats.applyEvent(HealthRewardEvent.EyeCareSkipped, day1)
        assertEquals(55, stats.eyeHp)
        assertEquals(2, stats.eyeRemindedCount)
        assertEquals(1, stats.eyeCompletedCount)
        assertEquals("還不錯，再多休息一下會更穩", stats.eyeFeedbackMessage())

        stats = stats.applyEvent(HealthRewardEvent.SedentaryCompleted, day1)
        assertEquals(75, stats.sedentaryHp)
        assertEquals(1, stats.sedentaryRemindedCount)
        assertEquals(1, stats.sedentaryCompletedCount)
        assertEquals(55, stats.eyeHp)

        stats = stats.applyEvent(HealthRewardEvent.SedentarySkipped, day1)
        assertEquals(55, stats.sedentaryHp)
        assertEquals(2, stats.sedentaryRemindedCount)
        assertEquals(1, stats.sedentaryCompletedCount)
        assertEquals("還不錯，再多休息一下會更穩", stats.sedentaryFeedbackMessage())
    }

    @Test
    fun hpClampsBetween0And100AndSanitizesNegativeCounts() {
        var stats = DailyHealthStats(
            dateIso = "2026-12-24",
            eyeRemindedCount = -3,
            eyeCompletedCount = -1,
            eyeHp = 95,
            sedentaryRemindedCount = -2,
            sedentaryCompletedCount = -5,
            sedentaryHp = 10
        ).sanitized()

        assertEquals(0, stats.eyeRemindedCount)
        assertEquals(0, stats.eyeCompletedCount)
        assertEquals(0, stats.sedentaryRemindedCount)
        assertEquals(0, stats.sedentaryCompletedCount)

        stats = stats.applyEvent(HealthRewardEvent.EyeCareCompleted, day1)
        assertEquals(100, stats.eyeHp)
        stats = stats.applyEvent(HealthRewardEvent.EyeCareCompleted, day1)
        assertEquals(100, stats.eyeHp)

        stats = stats.applyEvent(HealthRewardEvent.SedentarySkipped, day1)
        assertEquals(0, stats.sedentaryHp)
        stats = stats.applyEvent(HealthRewardEvent.SedentarySkipped, day1)
        assertEquals(0, stats.sedentaryHp)
    }

    @Test
    fun midnightRolloverResetsTo60AndZeroCountsOnlyWhenDateChanges() {
        val active = DailyHealthStats(
            dateIso = "2026-12-24",
            eyeRemindedCount = 5,
            eyeCompletedCount = 4,
            eyeHp = 90,
            sedentaryRemindedCount = 3,
            sedentaryCompletedCount = 1,
            sedentaryHp = 35
        )
        assertEquals(active, active.rolloverIfNewDay(day1))

        val rolled = active.rolloverIfNewDay(day2)
        assertEquals(DailyHealthStats.initialFor(day2), rolled)

        val appliedOnNewDay = active.applyEvent(HealthRewardEvent.EyeCareCompleted, day2)
        assertEquals("2026-12-25", appliedOnNewDay.dateIso)
        assertEquals(1, appliedOnNewDay.eyeRemindedCount)
        assertEquals(1, appliedOnNewDay.eyeCompletedCount)
        assertEquals(70, appliedOnNewDay.eyeHp)
        assertEquals(0, appliedOnNewDay.sedentaryRemindedCount)
        assertEquals(0, appliedOnNewDay.sedentaryCompletedCount)
        assertEquals(60, appliedOnNewDay.sedentaryHp)
    }

    @Test
    fun allFiveFeedbackTiersAndExactMessagesMatchDesignSpec() {
        assertEquals(HpFeedbackTier.Critical, DailyHealthStats.tierForHp(0))
        assertEquals(HpFeedbackTier.Critical, DailyHealthStats.tierForHp(39))
        assertEquals("不要太辛苦了，還是要顧一下眼睛", DailyHealthStats.feedbackMessageFor(39, 1, isEyeCare = true))
        assertEquals("不要太辛苦了，記得起來走一走", DailyHealthStats.feedbackMessageFor(0, 1, isEyeCare = false))

        assertEquals(HpFeedbackTier.Steady, DailyHealthStats.tierForHp(40))
        assertEquals(HpFeedbackTier.Steady, DailyHealthStats.tierForHp(69))
        assertEquals("今天剛起步，保持好節奏", DailyHealthStats.feedbackMessageFor(60, 0, isEyeCare = true))
        assertEquals("今天剛起步，保持好節奏", DailyHealthStats.feedbackMessageFor(60, 0, isEyeCare = false))
        assertEquals("還不錯，再多休息一下會更穩", DailyHealthStats.feedbackMessageFor(69, 1, isEyeCare = true))
        assertEquals("還不錯，再多休息一下會更穩", DailyHealthStats.feedbackMessageFor(40, 2, isEyeCare = false))

        assertEquals(HpFeedbackTier.Good, DailyHealthStats.tierForHp(70))
        assertEquals(HpFeedbackTier.Good, DailyHealthStats.tierForHp(84))
        assertEquals("很棒！", DailyHealthStats.feedbackMessageFor(70, 1, isEyeCare = true))
        assertEquals("很棒！", DailyHealthStats.feedbackMessageFor(84, 1, isEyeCare = false))

        assertEquals(HpFeedbackTier.Great, DailyHealthStats.tierForHp(85))
        assertEquals(HpFeedbackTier.Great, DailyHealthStats.tierForHp(94))
        assertEquals("超棒！", DailyHealthStats.feedbackMessageFor(85, 2, isEyeCare = true))
        assertEquals("超棒！", DailyHealthStats.feedbackMessageFor(94, 2, isEyeCare = false))

        assertEquals(HpFeedbackTier.Perfect, DailyHealthStats.tierForHp(95))
        assertEquals(HpFeedbackTier.Perfect, DailyHealthStats.tierForHp(100))
        assertEquals("超完美！", DailyHealthStats.feedbackMessageFor(95, 3, isEyeCare = true))
        assertEquals("超完美！", DailyHealthStats.feedbackMessageFor(100, 3, isEyeCare = false))
    }
}
