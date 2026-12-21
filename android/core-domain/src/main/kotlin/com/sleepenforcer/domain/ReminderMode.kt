package com.sleepenforcer.domain

/**
 * 跨平台睡前提醒方式（純領域層，零 Android 依賴）。
 * 與 Windows 版 ReminderMode.cs 維持完全對稱語意與字串名稱。
 */
enum class ReminderMode(
    val playsAudio: Boolean,
    val showsNotification: Boolean
) {
    /** 僅播放舒眠旋律，不彈系統畫面通知（預設）。 */
    AudioOnly(playsAudio = true, showsNotification = false),

    /** 同時播放舒眠旋律並發送系統畫面通知。 */
    AudioAndNotification(playsAudio = true, showsNotification = true),

    /** 僅發送系統畫面通知，完全不出聲。 */
    NotificationOnly(playsAudio = false, showsNotification = true);

    /**
     * 依排程開關、預警分鐘數與目前提醒方式判定是否應播放舒眠音樂。
     * 當排程關閉或預警設為 0 分鐘時一律不播放。
     */
    fun shouldPlayAudio(scheduleEnabled: Boolean, preWarningMinutes: Int): Boolean {
        return scheduleEnabled && preWarningMinutes > 0 && playsAudio
    }

    /**
     * 依排程開關、預警分鐘數與目前提醒方式判定是否應發送系統通知。
     * 當排程關閉或預警設為 0 分鐘時一律不發送。
     */
    fun shouldShowNotification(scheduleEnabled: Boolean, preWarningMinutes: Int): Boolean {
        return scheduleEnabled && preWarningMinutes > 0 && showsNotification
    }

    companion object {
        val DEFAULT: ReminderMode = AudioOnly

        /**
         * 大小寫不敏感解析提醒方式名稱；null、空白或任何未知字串皆安全降級為 [AudioOnly]。
         */
        fun fromNameOrDefault(raw: String?): ReminderMode {
            val normalized = raw?.trim()
            if (normalized.isNullOrEmpty()) {
                return DEFAULT
            }
            return entries.firstOrNull { it.name.equals(normalized, ignoreCase = true) } ?: DEFAULT
        }
    }
}
