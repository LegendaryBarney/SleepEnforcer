package com.sleepenforcer.android.platform

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import com.sleepenforcer.android.R
import com.sleepenforcer.domain.MelodyKind
import com.sleepenforcer.domain.WarningEvent
import com.sleepenforcer.domain.WarningKind

/**
 * 集中管理睡前預警與鎖定前景常駐通知通道與發送。
 * 全程檢查 POST_NOTIFICATIONS 權限並防禦 SecurityException，確保不因使用者拒權而閃退。
 */
class NotificationHelper(context: Context) {

    private val appContext: Context = context.applicationContext
    private val notificationManager: NotificationManager =
        appContext.getSystemService(NotificationManager::class.java)

    fun ensureChannelsCreated() {
        val preWarningChannel = NotificationChannel(
            CHANNEL_PRE_WARNING,
            appContext.getString(R.string.notification_channel_pre_warning_name),
            NotificationManager.IMPORTANCE_HIGH
        ).apply {
            description = appContext.getString(R.string.notification_channel_pre_warning_desc)
            enableVibration(true)
        }

        val lockGuardChannel = NotificationChannel(
            CHANNEL_LOCK_GUARD,
            appContext.getString(R.string.notification_channel_lock_guard_name),
            NotificationManager.IMPORTANCE_LOW
        ).apply {
            description = appContext.getString(R.string.notification_channel_lock_guard_desc)
            setSound(null, null)
            enableVibration(false)
            setShowBadge(false)
        }

        val appUpdateChannel = NotificationChannel(
            CHANNEL_APP_UPDATE,
            appContext.getString(R.string.notification_channel_update_name),
            NotificationManager.IMPORTANCE_LOW
        ).apply {
            description = appContext.getString(R.string.notification_channel_update_desc)
            setSound(null, null)
            enableVibration(false)
            setShowBadge(false)
        }

        val workCareChannel = NotificationChannel(
            CHANNEL_WORK_CARE,
            appContext.getString(R.string.notification_channel_work_care_name),
            NotificationManager.IMPORTANCE_DEFAULT
        ).apply {
            description = appContext.getString(R.string.notification_channel_work_care_desc)
            enableVibration(false)
            setShowBadge(false)
        }

        notificationManager.createNotificationChannel(preWarningChannel)
        notificationManager.createNotificationChannel(lockGuardChannel)
        notificationManager.createNotificationChannel(appUpdateChannel)
        notificationManager.createNotificationChannel(workCareChannel)
    }

    /**
     * 發送低打擾（靜音、不震動、無圓點徽章）之新版本提醒通知。
     * 點擊後附帶 [EXTRA_OPEN_UPDATE_SECTION] 開啟 App 並直達首頁更新區。
     */
    fun showUpdateAvailableNotification(versionTag: String, summary: String): Boolean {
        ensureChannelsCreated()
        if (!hasPostNotificationPermission()) {
            return false
        }

        val content = summary.ifBlank { "點此查看更新重點並一鍵升級。" }
        val builder = NotificationCompat.Builder(appContext, CHANNEL_APP_UPDATE)
            .setSmallIcon(R.drawable.ic_stat_sleep)
            .setContentTitle("SleepEnforcer 發現新版本 $versionTag")
            .setContentText(content)
            .setStyle(NotificationCompat.BigTextStyle().bigText(content))
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .setCategory(NotificationCompat.CATEGORY_STATUS)
            .setSilent(true)
            .setOnlyAlertOnce(true)
            .setAutoCancel(true)

        createLaunchPendingIntent(
            requestCode = REQ_LAUNCH_UPDATE,
            openUpdateSection = true
        )?.let { builder.setContentIntent(it) }

        return try {
            NotificationManagerCompat.from(appContext).notify(NOTIF_ID_UPDATE_AVAILABLE, builder.build())
            true
        } catch (_: SecurityException) {
            false
        }
    }

    fun cancelUpdateNotification() {
        notificationManager.cancel(NOTIF_ID_UPDATE_AVAILABLE)
    }

    /**
     * 久坐大休息開始前 30 秒低干擾預告通知（design.md §7.2 C）。
     */
    fun showSedentaryPreBreakNotification(breakMinutes: Int): Boolean {
        ensureChannelsCreated()
        if (!hasPostNotificationPermission()) {
            return false
        }

        val content = "30 秒後進入 $breakMinutes 分鐘久坐大休息，請準備起身走動與喝水。"
        val builder = NotificationCompat.Builder(appContext, CHANNEL_WORK_CARE)
            .setSmallIcon(R.drawable.ic_stat_sleep)
            .setContentTitle("SleepEnforcer 久坐大休息預告")
            .setContentText(content)
            .setStyle(NotificationCompat.BigTextStyle().bigText(content))
            .setPriority(NotificationCompat.PRIORITY_DEFAULT)
            .setCategory(NotificationCompat.CATEGORY_REMINDER)
            .setOnlyAlertOnce(true)
            .setAutoCancel(true)

        createLaunchPendingIntent()?.let { builder.setContentIntent(it) }

        return try {
            NotificationManagerCompat.from(appContext).notify(NOTIF_ID_SEDENTARY_PRE_BREAK, builder.build())
            true
        } catch (_: SecurityException) {
            false
        }
    }

    fun cancelSedentaryPreBreakNotification() {
        notificationManager.cancel(NOTIF_ID_SEDENTARY_PRE_BREAK)
    }

    /**
     * 無覆蓋權限時之護眼微休息備援低干擾通知（design.md §7.2 C）。
     */
    fun showEyeCareFallbackNotification(remainingSeconds: Int): Boolean {
        ensureChannelsCreated()
        if (!hasPostNotificationPermission()) {
            return false
        }

        val safeSeconds = remainingSeconds.coerceAtLeast(1)
        val content = "請望向 6 公尺以上遠方放鬆雙眼，剩餘約 $safeSeconds 秒。"
        val builder = NotificationCompat.Builder(appContext, CHANNEL_WORK_CARE)
            .setSmallIcon(R.drawable.ic_stat_sleep)
            .setContentTitle("SleepEnforcer 護眼微休息")
            .setContentText(content)
            .setStyle(NotificationCompat.BigTextStyle().bigText(content))
            .setPriority(NotificationCompat.PRIORITY_DEFAULT)
            .setCategory(NotificationCompat.CATEGORY_REMINDER)
            .setSilent(true)
            .setOnlyAlertOnce(true)
            .setAutoCancel(true)

        createLaunchPendingIntent()?.let { builder.setContentIntent(it) }

        return try {
            NotificationManagerCompat.from(appContext).notify(NOTIF_ID_EYE_CARE_FALLBACK, builder.build())
            true
        } catch (_: SecurityException) {
            false
        }
    }

    fun cancelEyeCareFallbackNotification() {
        notificationManager.cancel(NOTIF_ID_EYE_CARE_FALLBACK)
    }

    fun showPreWarningNotification(event: WarningEvent): Boolean {
        ensureChannelsCreated()
        if (!hasPostNotificationPermission()) {
            return false
        }

        val (notifId, title, content) = when (event.kind) {
            WarningKind.PRIMARY -> Triple(
                NOTIF_ID_PRIMARY_WARNING,
                "SleepEnforcer 睡前提醒",
                "距離強制睡眠鎖定還有約 ${event.remainingMinutes} 分鐘，請收尾手邊事項準備放下手機。"
            )
            WarningKind.FINAL_ONE_MINUTE -> Triple(
                NOTIF_ID_FINAL_WARNING,
                "SleepEnforcer 最後 1 分鐘提醒",
                "即將在 1 分鐘內進入全螢幕睡眠鎖定，請立即完成收尾！"
            )
        }

        val builder = NotificationCompat.Builder(appContext, CHANNEL_PRE_WARNING)
            .setSmallIcon(R.drawable.ic_stat_sleep)
            .setContentTitle(title)
            .setContentText(content)
            .setStyle(NotificationCompat.BigTextStyle().bigText(content))
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setCategory(NotificationCompat.CATEGORY_REMINDER)
            .setAutoCancel(true)

        createLaunchPendingIntent()?.let { builder.setContentIntent(it) }

        return try {
            NotificationManagerCompat.from(appContext).notify(notifId, builder.build())
            true
        } catch (_: SecurityException) {
            false
        }
    }

    fun buildLockGuardNotification(
        countdownHms: String,
        isTestMode: Boolean,
        windowRange: String
    ): Notification {
        ensureChannelsCreated()

        val title = if (isTestMode) {
            "SleepEnforcer 測試霸屏中（剩餘 $countdownHms）"
        } else {
            "SleepEnforcer 守護中（剩餘 $countdownHms）"
        }
        val content = if (isTestMode) {
            "安全測試倒數中，倒數歸零後自動歸還手機控制權"
        } else {
            "鎖定時段 $windowRange・來電、緊急撥號與系統鬧鐘可正常使用"
        }

        return NotificationCompat.Builder(appContext, CHANNEL_LOCK_GUARD)
            .setSmallIcon(R.drawable.ic_stat_sleep)
            .setContentTitle(title)
            .setContentText(content)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setSilent(true)
            .setCategory(NotificationCompat.CATEGORY_SERVICE)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .build()
    }

    fun buildBedtimeMelodyNotification(kind: MelodyKind): Notification {
        ensureChannelsCreated()

        val content = when (kind) {
            MelodyKind.PRIMARY -> "正在播放睡前舒眠旋律，請準備收尾就寢"
            MelodyKind.FINAL_ONE_MINUTE -> "最後 1 分鐘舒眠收尾提醒，即將進入睡眠鎖定"
        }

        return NotificationCompat.Builder(appContext, CHANNEL_LOCK_GUARD)
            .setSmallIcon(R.drawable.ic_stat_sleep)
            .setContentTitle("SleepEnforcer 睡前舒眠提醒播放中")
            .setContentText(content)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setSilent(true)
            .setCategory(NotificationCompat.CATEGORY_SERVICE)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .build()
    }

    fun updateLockGuardNotification(
        countdownHms: String,
        isTestMode: Boolean,
        windowRange: String
    ) {
        if (!hasPostNotificationPermission()) {
            return
        }
        val notification = buildLockGuardNotification(countdownHms, isTestMode, windowRange)
        try {
            NotificationManagerCompat.from(appContext).notify(NOTIF_ID_LOCK_ACTIVE, notification)
        } catch (_: SecurityException) {
            // 忽略無權限例外，絕不中斷鎖定守護
        }
    }

    fun cancelPreWarningNotifications() {
        notificationManager.cancel(NOTIF_ID_PRIMARY_WARNING)
        notificationManager.cancel(NOTIF_ID_FINAL_WARNING)
    }

    private fun hasPostNotificationPermission(): Boolean {
        return ContextCompat.checkSelfPermission(
            appContext,
            Manifest.permission.POST_NOTIFICATIONS
        ) == PackageManager.PERMISSION_GRANTED
    }

    private fun createLaunchPendingIntent(
        requestCode: Int = REQ_LAUNCH_APP,
        openUpdateSection: Boolean = false
    ): PendingIntent? {
        val launchIntent = appContext.packageManager.getLaunchIntentForPackage(appContext.packageName)
            ?.apply {
                addFlags(
                    Intent.FLAG_ACTIVITY_NEW_TASK or
                        Intent.FLAG_ACTIVITY_SINGLE_TOP or
                        Intent.FLAG_ACTIVITY_CLEAR_TOP
                )
                if (openUpdateSection) {
                    putExtra(EXTRA_OPEN_UPDATE_SECTION, true)
                }
            } ?: return null

        return PendingIntent.getActivity(
            appContext,
            requestCode,
            launchIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
    }

    companion object {
        const val CHANNEL_PRE_WARNING = "sleep_pre_warning"
        const val CHANNEL_LOCK_GUARD = "sleep_lock_guard"
        const val CHANNEL_APP_UPDATE = "app_update"
        const val CHANNEL_WORK_CARE = "work_care_reminders"

        const val NOTIF_ID_PRIMARY_WARNING = 2001
        const val NOTIF_ID_FINAL_WARNING = 2002
        const val NOTIF_ID_LOCK_ACTIVE = 2003
        const val NOTIF_ID_UPDATE_AVAILABLE = 2004
        const val NOTIF_ID_EYE_CARE_FALLBACK = 2005
        const val NOTIF_ID_SEDENTARY_PRE_BREAK = 2006

        const val EXTRA_OPEN_UPDATE_SECTION = "extra_open_update_section"

        private const val REQ_LAUNCH_APP = 2100
        private const val REQ_LAUNCH_UPDATE = 2101
    }
}
