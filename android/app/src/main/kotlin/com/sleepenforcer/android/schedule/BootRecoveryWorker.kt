package com.sleepenforcer.android.schedule

import android.content.Context
import android.content.Intent
import androidx.work.CoroutineWorker
import androidx.work.WorkerParameters
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.update.ApkInstaller
import com.sleepenforcer.android.update.UpdateCoordinator

/**
 * 重開機與系統時間異動後的安全背景恢復任務。
 * 讀取最新 DataStore 設定 -> 重建 AlarmManager 精準鬧鐘 -> 同步協調中樞評估並恢復或釋放鎖屏。
 * 若為覆蓋更新（MY_PACKAGE_REPLACED），額外清除舊 APK 快取並同步背景更新檢查排程。
 */
class BootRecoveryWorker(
    appContext: Context,
    params: WorkerParameters
) : CoroutineWorker(appContext, params) {

    override suspend fun doWork(): Result {
        val triggerAction = inputData.getString(KEY_TRIGGER_ACTION)
        return try {
            val coordinator = SleepEngineCoordinator.getInstance(applicationContext)
            coordinator.recoverAfterBootOrTimeChange(triggerAction)
            if (triggerAction == Intent.ACTION_MY_PACKAGE_REPLACED) {
                runCatching { ApkInstaller.cleanupAllUpdatesDir(applicationContext) }
                runCatching { UpdateCoordinator.getInstance(applicationContext).syncBackgroundSchedule() }
            }
            Result.success()
        } catch (_: Exception) {
            if (runAttemptCount < MAX_RETRY_ATTEMPTS) {
                Result.retry()
            } else {
                Result.failure()
            }
        }
    }

    companion object {
        const val UNIQUE_WORK_NAME = "sleep_enforcer_boot_recovery"
        const val KEY_TRIGGER_ACTION = "trigger_action"
        private const val MAX_RETRY_ATTEMPTS = 3
    }
}
