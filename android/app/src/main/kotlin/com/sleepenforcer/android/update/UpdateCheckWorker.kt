package com.sleepenforcer.android.update

import android.content.Context
import androidx.work.CoroutineWorker
import androidx.work.WorkerParameters
import com.sleepenforcer.android.data.SettingsRepository
import kotlinx.coroutines.CancellationException

/**
 * 背景靜默更新檢查 Worker（僅於有網路連線時由 WorkManager 觸發）。
 * - 入口雙重檢查 `autoCheckUpdates`，若已關閉立即結束不連線。
 * - 所有網路、逾時、限流、解析與 IO 異常皆回傳 `Result.success()`，絕不瘋狂重試耗電或觸發 API 限流。
 */
class UpdateCheckWorker(
    appContext: Context,
    params: WorkerParameters
) : CoroutineWorker(appContext, params) {

    override suspend fun doWork(): Result {
        return try {
            val settings = SettingsRepository(applicationContext).getUpdateSettings()
            if (!settings.autoCheckUpdates) {
                return Result.success()
            }
            UpdateCoordinator.getInstance(applicationContext).checkForUpdates(isManual = false)
            Result.success()
        } catch (e: CancellationException) {
            throw e
        } catch (_: Exception) {
            Result.success()
        }
    }
}
