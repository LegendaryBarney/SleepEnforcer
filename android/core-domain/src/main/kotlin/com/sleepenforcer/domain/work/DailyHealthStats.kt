package com.sleepenforcer.domain.work

import java.time.LocalDate

/**
 * 護眼／久坐單邊緣獎勵事件（對齊 design.md §6.2）。
 * 僅在真實休息自然完成或使用者主動略過／緊急解鎖的單一狀態轉移發出。
 */
enum class HealthRewardEvent {
    None,
    EyeCareCompleted,
    EyeCareSkipped,
    SedentaryCompleted,
    SedentarySkipped
}

/**
 * 雙遊戲血條（HP）五級視覺回饋階級（對齊 design.md §6.3）。
 */
enum class HpFeedbackTier {
    Critical, // 0..39
    Steady,   // 40..69
    Good,     // 70..84
    Great,    // 85..94
    Perfect   // 95..100
}

/**
 * 本機獨立之每日護眼與久坐遊戲血條（HP）統計（純領域層，零 Android 依賴，絕不跨裝置同步）。
 */
data class DailyHealthStats(
    val dateIso: String,
    val eyeRemindedCount: Int = 0,
    val eyeCompletedCount: Int = 0,
    val eyeHp: Int = INITIAL_HP,
    val sedentaryRemindedCount: Int = 0,
    val sedentaryCompletedCount: Int = 0,
    val sedentaryHp: Int = INITIAL_HP
) {
    companion object {
        const val INITIAL_HP = 60
        const val MIN_HP = 0
        const val MAX_HP = 100

        const val EYE_COMPLETED_HP_DELTA = 10
        const val EYE_SKIPPED_HP_DELTA = -15
        const val SEDENTARY_COMPLETED_HP_DELTA = 15
        const val SEDENTARY_SKIPPED_HP_DELTA = -20

        fun initialFor(todayLocalDate: LocalDate): DailyHealthStats =
            DailyHealthStats(dateIso = todayLocalDate.toString())

        fun tierForHp(hp: Int): HpFeedbackTier {
            val clean = hp.coerceIn(MIN_HP, MAX_HP)
            return when {
                clean <= 39 -> HpFeedbackTier.Critical
                clean <= 69 -> HpFeedbackTier.Steady
                clean <= 84 -> HpFeedbackTier.Good
                clean <= 94 -> HpFeedbackTier.Great
                else -> HpFeedbackTier.Perfect
            }
        }

        fun feedbackMessageFor(hp: Int, remindedCount: Int, isEyeCare: Boolean): String {
            return when (tierForHp(hp)) {
                HpFeedbackTier.Critical -> if (isEyeCare) {
                    "不要太辛苦了，還是要顧一下眼睛"
                } else {
                    "不要太辛苦了，記得起來走一走"
                }
                HpFeedbackTier.Steady -> if (remindedCount <= 0) {
                    "今天剛起步，保持好節奏"
                } else {
                    "還不錯，再多休息一下會更穩"
                }
                HpFeedbackTier.Good -> "很棒！"
                HpFeedbackTier.Great -> "超棒！"
                HpFeedbackTier.Perfect -> "超完美！"
            }
        }
    }

    fun sanitized(): DailyHealthStats = copy(
        eyeRemindedCount = eyeRemindedCount.coerceAtLeast(0),
        eyeCompletedCount = eyeCompletedCount.coerceAtLeast(0),
        eyeHp = eyeHp.coerceIn(MIN_HP, MAX_HP),
        sedentaryRemindedCount = sedentaryRemindedCount.coerceAtLeast(0),
        sedentaryCompletedCount = sedentaryCompletedCount.coerceAtLeast(0),
        sedentaryHp = sedentaryHp.coerceIn(MIN_HP, MAX_HP)
    )

    fun rolloverIfNewDay(todayLocalDate: LocalDate): DailyHealthStats {
        val todayIso = todayLocalDate.toString()
        return if (dateIso != todayIso) initialFor(todayLocalDate) else sanitized()
    }

    fun applyEvent(event: HealthRewardEvent, todayLocalDate: LocalDate): DailyHealthStats {
        val base = rolloverIfNewDay(todayLocalDate)
        return when (event) {
            HealthRewardEvent.None -> base
            HealthRewardEvent.EyeCareCompleted -> base.copy(
                eyeRemindedCount = base.eyeRemindedCount + 1,
                eyeCompletedCount = base.eyeCompletedCount + 1,
                eyeHp = (base.eyeHp + EYE_COMPLETED_HP_DELTA).coerceIn(MIN_HP, MAX_HP)
            )
            HealthRewardEvent.EyeCareSkipped -> base.copy(
                eyeRemindedCount = base.eyeRemindedCount + 1,
                eyeHp = (base.eyeHp + EYE_SKIPPED_HP_DELTA).coerceIn(MIN_HP, MAX_HP)
            )
            HealthRewardEvent.SedentaryCompleted -> base.copy(
                sedentaryRemindedCount = base.sedentaryRemindedCount + 1,
                sedentaryCompletedCount = base.sedentaryCompletedCount + 1,
                sedentaryHp = (base.sedentaryHp + SEDENTARY_COMPLETED_HP_DELTA).coerceIn(MIN_HP, MAX_HP)
            )
            HealthRewardEvent.SedentarySkipped -> base.copy(
                sedentaryRemindedCount = base.sedentaryRemindedCount + 1,
                sedentaryHp = (base.sedentaryHp + SEDENTARY_SKIPPED_HP_DELTA).coerceIn(MIN_HP, MAX_HP)
            )
        }
    }

    fun eyeFeedbackTier(): HpFeedbackTier = tierForHp(eyeHp)

    fun sedentaryFeedbackTier(): HpFeedbackTier = tierForHp(sedentaryHp)

    fun eyeFeedbackMessage(): String =
        feedbackMessageFor(hp = eyeHp, remindedCount = eyeRemindedCount, isEyeCare = true)

    fun sedentaryFeedbackMessage(): String =
        feedbackMessageFor(hp = sedentaryHp, remindedCount = sedentaryRemindedCount, isEyeCare = false)
}
