package com.sleepenforcer.android.schedule

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.OutOfQuotaPolicy
import androidx.work.WorkManager
import androidx.work.workDataOf

/**
 * 跨重開機、App 更新與系統時間/時區異動恢復接收器。
 * Android 16/17 強制合規：絕不在此直接呼叫 startForegroundService()，
 * 一律派發 Expedited WorkManager（BootRecoveryWorker）安全重建排程並交由協調中樞恢復狀態。
 */
class BootCompletedReceiver : BroadcastReceiver() {

    override fun onReceive(context: Context, intent: Intent?) {
        val action = intent?.action ?: return
        if (action !in SUPPORTED_ACTIONS) {
            return
        }

        val request = OneTimeWorkRequestBuilder<BootRecoveryWorker>()
            .setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST)
            .setInputData(workDataOf(BootRecoveryWorker.KEY_TRIGGER_ACTION to action))
            .build()

        WorkManager.getInstance(context.applicationContext).enqueueUniqueWork(
            BootRecoveryWorker.UNIQUE_WORK_NAME,
            ExistingWorkPolicy.REPLACE,
            request
        )
    }

    companion object {
        private val SUPPORTED_ACTIONS = setOf(
            Intent.ACTION_BOOT_COMPLETED,
            Intent.ACTION_MY_PACKAGE_REPLACED,
            Intent.ACTION_TIME_CHANGED,
            Intent.ACTION_TIMEZONE_CHANGED
        )
    }
}
