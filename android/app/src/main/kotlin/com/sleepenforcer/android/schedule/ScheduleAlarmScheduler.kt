package com.sleepenforcer.android.schedule

import android.app.AlarmManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import com.sleepenforcer.domain.SleepSettings
import java.time.LocalDateTime
import java.time.ZoneId

/**
 * 基於 AlarmManager 的精準排程器。
 * 維護 4 種固定 Request Code（主預警、最後 1 分鐘、鎖定開始、鎖定結束）；
 * 具精準鬧鐘權限時於鎖定開始使用 setAlarmClock 提升 Doze 喚醒準確率，
 * 未授權或拋出 SecurityException 時自動降級 setAndAllowWhileIdle 不崩潰。
 */
class ScheduleAlarmScheduler(context: Context) {

    private val appContext: Context = context.applicationContext
    private val alarmManager: AlarmManager =
        appContext.getSystemService(AlarmManager::class.java)

    fun cancelAll() {
        alarmManager.cancel(createPendingIntent(REQ_PRIMARY_WARNING, ACTION_PRIMARY_WARNING))
        alarmManager.cancel(createPendingIntent(REQ_FINAL_WARNING, ACTION_FINAL_WARNING))
        alarmManager.cancel(createPendingIntent(REQ_LOCK_START, ACTION_LOCK_START))
        alarmManager.cancel(createPendingIntent(REQ_LOCK_END, ACTION_LOCK_END))
    }

    fun reschedule(
        settings: SleepSettings,
        localNow: LocalDateTime = LocalDateTime.now(),
        zoneId: ZoneId = ZoneId.systemDefault()
    ) {
        cancelAll()

        val clean = settings.sanitized()
        val policy = clean.toSchedulePolicy()
        if (!clean.scheduleEnabled || !policy.hasAnyEnabledDay()) {
            return
        }

        // 若已在鎖定窗內，精準排程結束時刻以於 1 秒內確保喚醒釋放
        val activeEnd = policy.getActiveWindowEnd(localNow)
        if (activeEnd != null) {
            scheduleAt(
                requestCode = REQ_LOCK_END,
                action = ACTION_LOCK_END,
                triggerAtMillis = activeEnd.atZone(zoneId).toInstant().toEpochMilli(),
                useAlarmClock = false
            )
            return
        }

        val nextStart = policy.getNextLockStart(localNow) ?: return
        val lockStartMillis = nextStart.atZone(zoneId).toInstant().toEpochMilli()
        scheduleAt(
            requestCode = REQ_LOCK_START,
            action = ACTION_LOCK_START,
            triggerAtMillis = lockStartMillis,
            useAlarmClock = true
        )

        if (clean.preWarningMinutes > 0) {
            val primaryTime = nextStart.minusMinutes(clean.preWarningMinutes.toLong())
            if (primaryTime.isAfter(localNow)) {
                scheduleAt(
                    requestCode = REQ_PRIMARY_WARNING,
                    action = ACTION_PRIMARY_WARNING,
                    triggerAtMillis = primaryTime.atZone(zoneId).toInstant().toEpochMilli(),
                    useAlarmClock = false
                )
            }

            val finalTime = nextStart.minusMinutes(1)
            if (finalTime.isAfter(localNow)) {
                scheduleAt(
                    requestCode = REQ_FINAL_WARNING,
                    action = ACTION_FINAL_WARNING,
                    triggerAtMillis = finalTime.atZone(zoneId).toInstant().toEpochMilli(),
                    useAlarmClock = false
                )
            }
        }
    }

    private fun scheduleAt(
        requestCode: Int,
        action: String,
        triggerAtMillis: Long,
        useAlarmClock: Boolean
    ) {
        val pendingIntent = createPendingIntent(requestCode, action)
        val canExact = runCatching { alarmManager.canScheduleExactAlarms() }.getOrDefault(false)

        if (canExact) {
            try {
                if (useAlarmClock) {
                    val showIntent = createLaunchAppPendingIntent()
                    val clockInfo = AlarmManager.AlarmClockInfo(triggerAtMillis, showIntent)
                    alarmManager.setAlarmClock(clockInfo, pendingIntent)
                } else {
                    alarmManager.setExactAndAllowWhileIdle(
                        AlarmManager.RTC_WAKEUP,
                        triggerAtMillis,
                        pendingIntent
                    )
                }
                return
            } catch (_: SecurityException) {
                // 權限在排程瞬間被收回時安全降級
            }
        }

        alarmManager.setAndAllowWhileIdle(
            AlarmManager.RTC_WAKEUP,
            triggerAtMillis,
            pendingIntent
        )
    }

    private fun createPendingIntent(requestCode: Int, action: String): PendingIntent {
        val intent = Intent(appContext, ScheduleAlarmReceiver::class.java).apply {
            this.action = action
        }
        return PendingIntent.getBroadcast(
            appContext,
            requestCode,
            intent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
    }

    private fun createLaunchAppPendingIntent(): PendingIntent? {
        val launchIntent = appContext.packageManager.getLaunchIntentForPackage(appContext.packageName)
            ?.apply {
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP)
            } ?: return null

        return PendingIntent.getActivity(
            appContext,
            REQ_SHOW_APP,
            launchIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
    }

    companion object {
        const val REQ_PRIMARY_WARNING = 1001
        const val REQ_FINAL_WARNING = 1002
        const val REQ_LOCK_START = 1003
        const val REQ_LOCK_END = 1004
        private const val REQ_SHOW_APP = 1099

        const val ACTION_PRIMARY_WARNING = "com.sleepenforcer.android.action.PRIMARY_WARNING"
        const val ACTION_FINAL_WARNING = "com.sleepenforcer.android.action.FINAL_WARNING"
        const val ACTION_LOCK_START = "com.sleepenforcer.android.action.LOCK_START"
        const val ACTION_LOCK_END = "com.sleepenforcer.android.action.LOCK_END"
    }
}
