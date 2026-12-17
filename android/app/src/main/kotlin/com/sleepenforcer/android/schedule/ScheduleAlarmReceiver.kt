package com.sleepenforcer.android.schedule

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch

/**
 * 接收 AlarmManager 排程觸發事件（主預警、最後 1 分鐘、鎖定開始、鎖定結束）。
 * 使用 goAsync() 委派至 SleepEngineCoordinator 非同步評估並重建下個時間點，結束時必定 finish()。
 */
class ScheduleAlarmReceiver : BroadcastReceiver() {

    override fun onReceive(context: Context, intent: Intent?) {
        val action = intent?.action ?: return
        if (action !in SUPPORTED_ACTIONS) {
            return
        }

        val pendingResult = goAsync()
        val appContext = context.applicationContext
        receiverScope.launch {
            try {
                SleepEngineCoordinator.getInstance(appContext).onAlarmTriggered(action)
            } finally {
                pendingResult.finish()
            }
        }
    }

    companion object {
        private val receiverScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

        private val SUPPORTED_ACTIONS = setOf(
            ScheduleAlarmScheduler.ACTION_PRIMARY_WARNING,
            ScheduleAlarmScheduler.ACTION_FINAL_WARNING,
            ScheduleAlarmScheduler.ACTION_LOCK_START,
            ScheduleAlarmScheduler.ACTION_LOCK_END
        )
    }
}
