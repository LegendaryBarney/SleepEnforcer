package com.sleepenforcer.android.update

import android.content.Context
import androidx.work.Constraints
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import com.sleepenforcer.android.BuildConfig
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.android.platform.NotificationHelper
import com.sleepenforcer.domain.update.CandidateSelectionResult
import com.sleepenforcer.domain.update.GitHubReleaseJsonParser
import com.sleepenforcer.domain.update.ReleaseParseResult
import com.sleepenforcer.domain.update.SemanticVersion
import com.sleepenforcer.domain.update.UpdateCandidate
import com.sleepenforcer.domain.update.UpdateChannel
import com.sleepenforcer.domain.update.UpdateCheckResult
import com.sleepenforcer.domain.update.UpdateErrorKind
import com.sleepenforcer.domain.update.UpdatePolicy
import com.sleepenforcer.domain.update.UpdateSettings
import com.sleepenforcer.domain.update.UpdateState
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Mutex
import java.io.File
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

/**
 * 更新偏好設定儲存庫介面（與 SleepSettings 獨立）。
 */
interface UpdateSettingsStore {
    val updateSettingsFlow: Flow<UpdateSettings>
    suspend fun getUpdateSettings(): UpdateSettings
    suspend fun saveUpdateSettings(settings: UpdateSettings): UpdateSettings
    suspend fun setAutoCheckUpdates(enabled: Boolean): UpdateSettings
    suspend fun updateLastCheckTimestamp(epochMs: Long): UpdateSettings
    suspend fun skipUpdateVersion(version: SemanticVersion): UpdateSettings
    suspend fun snoozeUpdateVersion(version: SemanticVersion, nowEpochMs: Long): UpdateSettings
}

/**
 * 背景排程管理抽象（WorkManager 實作，測試可注入 Fake）。
 */
interface UpdateScheduleManager {
    fun syncSchedule(autoCheckEnabled: Boolean, lastCheckEpochMs: Long, nowEpochMs: Long)
}

/**
 * 更新通知抽象（測試可注入 Fake 驗證鎖屏禁通知與解鎖補提醒）。
 */
interface UpdateNotifier {
    fun showUpdateAvailable(versionTag: String, summary: String): Boolean
    fun cancelUpdateNotification()
}

/**
 * Android 更新狀態不可變快照（供 T5 UpdateCard / MainViewModel 訂閱）。
 */
data class UpdateUiSnapshot(
    val state: UpdateState = UpdateState.Idle,
    val currentVersionName: String = "0.0.0",
    val autoCheckUpdates: Boolean = true,
    val lastCheckEpochMs: Long = 0L,
    val candidate: UpdateCandidate? = null,
    val downloadedBytes: Long = 0L,
    val totalBytes: Long = 0L,
    val progressPercent: Int = 0,
    val verifiedApkPath: String? = null,
    val statusMessage: String? = null,
    val errorKind: UpdateErrorKind? = null,
    val errorMessage: String? = null,
    val needsInstallPermission: Boolean = false,
    val pendingInstallAfterPermissionGrant: Boolean = false,
    val isLocked: Boolean = false,
    val pendingReminderVersion: String? = null,
    val updateNotificationTriggerCount: Long = 0L
) {
    val isBusy: Boolean
        get() = state == UpdateState.Checking ||
            state == UpdateState.Downloading ||
            state == UpdateState.Verifying ||
            state == UpdateState.Applying
}

/**
 * Android 自動更新協調中樞：
 * - `Mutex.tryLock()` 單一執行保護，避免連點與背景 WorkManager 併發衝突。
 * - 嚴格落實鎖屏零打擾（禁通知、禁下載、禁拉起安裝）與解鎖後補提醒。
 * - 對齊 Windows / 設計書 §3.5～§3.7 所有狀態機、冷卻、略過與錯誤分類規則。
 */
class UpdateCoordinator(
    private val currentVersion: SemanticVersion,
    private val settingsStore: UpdateSettingsStore,
    private val httpClient: UpdateHttpClient,
    private val apkInstaller: ApkInstallerGateway,
    private val notifier: UpdateNotifier,
    private val scheduleManager: UpdateScheduleManager,
    @Volatile private var isLockedProvider: () -> Boolean = { false },
    private val nowEpochMsProvider: () -> Long = { System.currentTimeMillis() }
) {
    private val operationMutex = Mutex()
    private val cancelRequested = AtomicBoolean(false)

    @Volatile
    private var pendingReminderCandidate: UpdateCandidate? = null

    private val _snapshot = MutableStateFlow(
        UpdateUiSnapshot(
            currentVersionName = currentVersion.toPlainString()
        )
    )
    val snapshot: StateFlow<UpdateUiSnapshot> = _snapshot.asStateFlow()

    val updateSettingsFlow: Flow<UpdateSettings>
        get() = settingsStore.updateSettingsFlow

    fun setIsLockedProvider(provider: () -> Boolean) {
        isLockedProvider = provider
        _snapshot.update { it.copy(isLocked = provider()) }
    }

    /**
     * 依最新 DataStore 偏好同步 WorkManager 排程（30s 啟動延遲 ＋ 12h 定期）。
     */
    suspend fun syncBackgroundSchedule() {
        val settings = settingsStore.getUpdateSettings().sanitized()
        val now = nowEpochMsProvider()
        _snapshot.update {
            it.copy(
                autoCheckUpdates = settings.autoCheckUpdates,
                lastCheckEpochMs = settings.lastUpdateCheckEpochMs,
                isLocked = isLockedProvider()
            )
        }
        scheduleManager.syncSchedule(
            autoCheckEnabled = settings.autoCheckUpdates,
            lastCheckEpochMs = settings.lastUpdateCheckEpochMs,
            nowEpochMs = now
        )
    }

    /**
     * 由應用程式觀察鎖屏狀態變化後回呼：
     * - 進入鎖屏：只更新快照，絕不做打擾性操作。
     * - 解除鎖屏：若先前背景發現合格新版被暫緩提醒，重新核對略過／冷卻後補發一次溫和通知。
     */
    suspend fun onLockStateChanged(isLocked: Boolean) {
        _snapshot.update { it.copy(isLocked = isLocked) }
        if (isLocked) return

        val pending = pendingReminderCandidate ?: return
        val settings = settingsStore.getUpdateSettings().sanitized()
        val now = nowEpochMsProvider()
        pendingReminderCandidate = null
        _snapshot.update { it.copy(pendingReminderVersion = null) }

        if (UpdatePolicy.shouldShowProactiveReminder(
                settings = settings,
                remoteVersion = pending.version,
                nowEpochMs = now,
                isLocked = false,
                isManualCheck = false
            )
        ) {
            notifier.showUpdateAvailable(pending.tagName, pending.summary)
            _snapshot.update {
                it.copy(updateNotificationTriggerCount = it.updateNotificationTriggerCount + 1L)
            }
        }
    }

    /**
     * 執行更新檢查。
     * - 若已有其他檢查／下載／驗證任務進行中，立即忽略並回傳 null（單一執行保護）。
     * - 背景模式（`isManual = false`）遇離線／限流／5xx／損壞 JSON／缺 SHA-256 皆靜默處理，不顯示錯誤狀態。
     */
    suspend fun checkForUpdates(isManual: Boolean): UpdateCheckResult? {
        if (!operationMutex.tryLock()) {
            return null
        }

        val previousSnapshot = _snapshot.value
        try {
            val settings = settingsStore.getUpdateSettings().sanitized()
            val now = nowEpochMsProvider()
            val lockedAtStart = isLockedProvider()

            _snapshot.update {
                it.copy(
                    autoCheckUpdates = settings.autoCheckUpdates,
                    lastCheckEpochMs = settings.lastUpdateCheckEpochMs,
                    isLocked = lockedAtStart
                )
            }

            if (!isManual && !settings.autoCheckUpdates) {
                return null
            }

            _snapshot.update {
                it.copy(
                    state = UpdateState.Checking,
                    statusMessage = "正在檢查更新…",
                    errorKind = null,
                    errorMessage = null
                )
            }

            val userAgent = UpdatePolicy.userAgent(UpdateChannel.ANDROID, currentVersion)
            val apiResult = httpClient.fetchText(
                url = UpdatePolicy.RELEASES_API_URL,
                maxBytes = UpdatePolicy.MAX_API_RESPONSE_BYTES,
                userAgent = userAgent,
                acceptHeader = GITHUB_ACCEPT_HEADER,
                connectTimeoutMs = UpdatePolicy.API_CONNECT_TIMEOUT_MS,
                readTimeoutMs = UpdatePolicy.API_READ_TIMEOUT_MS
            )

            if (apiResult is HttpTextResult.Failure) {
                if (apiResult.errorKind == UpdateErrorKind.RateLimited) {
                    val updated = settingsStore.updateLastCheckTimestamp(now)
                    _snapshot.update { it.copy(lastCheckEpochMs = updated.lastUpdateCheckEpochMs) }
                }
                return handleCheckFailure(isManual, previousSnapshot, apiResult.errorKind)
            }

            val parseResult = GitHubReleaseJsonParser.parseReleases(
                (apiResult as HttpTextResult.Success).body
            )
            if (parseResult is ReleaseParseResult.Failure) {
                return handleCheckFailure(isManual, previousSnapshot, parseResult.errorKind)
            }

            val updatedSettings = settingsStore.updateLastCheckTimestamp(now)
            val selection = UpdatePolicy.selectBestCandidate(
                releases = (parseResult as ReleaseParseResult.Success).releases,
                currentVersion = currentVersion,
                channel = UpdateChannel.ANDROID
            )

            when (selection) {
                CandidateSelectionResult.UpToDate -> {
                    pendingReminderCandidate = null
                    notifier.cancelUpdateNotification()
                    _snapshot.update {
                        it.copy(
                            state = UpdateState.UpToDate,
                            lastCheckEpochMs = updatedSettings.lastUpdateCheckEpochMs,
                            candidate = null,
                            verifiedApkPath = null,
                            downloadedBytes = 0L,
                            totalBytes = 0L,
                            progressPercent = 0,
                            statusMessage = "目前已是最新版本",
                            errorKind = null,
                            errorMessage = null,
                            pendingReminderVersion = null
                        )
                    }
                    return UpdateCheckResult.UpToDate
                }

                is CandidateSelectionResult.Rejected -> {
                    return handleCheckFailure(
                        isManual = isManual,
                        previousSnapshot = previousSnapshot.copy(
                            lastCheckEpochMs = updatedSettings.lastUpdateCheckEpochMs
                        ),
                        errorKind = selection.errorKind
                    )
                }

                is CandidateSelectionResult.Selected -> {
                    val candidate = selection.candidate
                    var sumsContent: String? = null
                    if (candidate.needsChecksumDownload) {
                        val checksumAsset = candidate.checksumAsset!!
                        val sumsResult = httpClient.fetchText(
                            url = checksumAsset.browserDownloadUrl,
                            maxBytes = UpdatePolicy.MAX_CHECKSUM_FILE_BYTES,
                            userAgent = userAgent,
                            acceptHeader = null,
                            connectTimeoutMs = UpdatePolicy.API_CONNECT_TIMEOUT_MS,
                            readTimeoutMs = UpdatePolicy.API_READ_TIMEOUT_MS
                        )
                        when (sumsResult) {
                            is HttpTextResult.Success -> sumsContent = sumsResult.body
                            is HttpTextResult.Failure -> {
                                if (sumsResult.errorKind == UpdateErrorKind.RedirectBlocked) {
                                    return handleCheckFailure(
                                        isManual = isManual,
                                        previousSnapshot = previousSnapshot.copy(
                                            lastCheckEpochMs = updatedSettings.lastUpdateCheckEpochMs
                                        ),
                                        errorKind = UpdateErrorKind.RedirectBlocked
                                    )
                                }
                                sumsContent = null
                            }
                        }
                    }

                    val finalized = UpdatePolicy.finalizeCandidateChecksum(candidate, sumsContent)
                    if (finalized is UpdateCheckResult.Failure) {
                        return handleCheckFailure(
                            isManual = isManual,
                            previousSnapshot = previousSnapshot.copy(
                                lastCheckEpochMs = updatedSettings.lastUpdateCheckEpochMs
                            ),
                            errorKind = finalized.errorKind
                        )
                    }

                    val finalCandidate = (finalized as UpdateCheckResult.UpdateAvailable).candidate
                    val isLockedNow = isLockedProvider()
                    val shouldProactivelyNotify = !isManual && UpdatePolicy.shouldShowProactiveReminder(
                        settings = updatedSettings,
                        remoteVersion = finalCandidate.version,
                        nowEpochMs = now,
                        isLocked = false,
                        isManualCheck = false
                    )

                    val keptVerifiedPath = previousSnapshot.verifiedApkPath
                        ?.takeIf { path ->
                            previousSnapshot.candidate?.version == finalCandidate.version &&
                                File(path).isFile
                        }
                    val nextState = if (keptVerifiedPath != null) {
                        UpdateState.ReadyToInstall
                    } else {
                        UpdateState.UpdateAvailable
                    }

                    _snapshot.update {
                        it.copy(
                            state = nextState,
                            lastCheckEpochMs = updatedSettings.lastUpdateCheckEpochMs,
                            candidate = finalCandidate,
                            verifiedApkPath = keptVerifiedPath,
                            downloadedBytes = if (keptVerifiedPath != null) finalCandidate.asset.size else 0L,
                            totalBytes = finalCandidate.asset.size,
                            progressPercent = if (keptVerifiedPath != null) 100 else 0,
                            statusMessage = if (keptVerifiedPath != null) {
                                "檔案已通過 SHA-256 安全校驗"
                            } else {
                                "發現新版本 ${finalCandidate.tagName}"
                            },
                            errorKind = null,
                            errorMessage = null,
                            isLocked = isLockedNow
                        )
                    }

                    if (isLockedNow && shouldProactivelyNotify) {
                        pendingReminderCandidate = finalCandidate
                        _snapshot.update {
                            it.copy(pendingReminderVersion = finalCandidate.version.toPlainString())
                        }
                    } else if (!isLockedNow && shouldProactivelyNotify) {
                        pendingReminderCandidate = null
                        notifier.showUpdateAvailable(finalCandidate.tagName, finalCandidate.summary)
                        _snapshot.update {
                            it.copy(
                                pendingReminderVersion = null,
                                updateNotificationTriggerCount = it.updateNotificationTriggerCount + 1L
                            )
                        }
                    }

                    return UpdateCheckResult.UpdateAvailable(finalCandidate)
                }
            }
        } finally {
            operationMutex.unlock()
        }
    }

    /**
     * 下載候選版本 APK、驗證大小與 SHA-256，並於非鎖屏狀態下立即拉起系統安裝畫面。
     */
    suspend fun startDownloadAndVerify(): Boolean {
        if (isLockedProvider()) {
            _snapshot.update { it.copy(isLocked = true) }
            return false
        }
        if (!operationMutex.tryLock()) {
            return false
        }

        try {
            val current = _snapshot.value
            val candidate = current.candidate
            val expectedSha256 = candidate?.expectedSha256
            if (candidate == null || expectedSha256.isNullOrBlank()) {
                val msg = UpdatePolicy.friendlyErrorMessage(UpdateErrorKind.MissingChecksum)
                _snapshot.update {
                    it.copy(
                        state = UpdateState.Error,
                        errorKind = UpdateErrorKind.MissingChecksum,
                        errorMessage = msg,
                        statusMessage = msg
                    )
                }
                return false
            }

            if (!apkInstaller.canRequestPackageInstalls()) {
                _snapshot.update {
                    it.copy(
                        needsInstallPermission = true,
                        pendingInstallAfterPermissionGrant = true
                    )
                }
                return false
            }

            cancelRequested.set(false)
            val targetFile = apkInstaller.targetApkFile(candidate.version)
            _snapshot.update {
                it.copy(
                    state = UpdateState.Downloading,
                    needsInstallPermission = false,
                    pendingInstallAfterPermissionGrant = false,
                    verifiedApkPath = null,
                    downloadedBytes = 0L,
                    totalBytes = candidate.asset.size,
                    progressPercent = 0,
                    statusMessage = "正在下載 ${candidate.tagName}…",
                    errorKind = null,
                    errorMessage = null
                )
            }

            val result = httpClient.downloadAndVerify(
                url = candidate.asset.browserDownloadUrl,
                destinationFile = targetFile,
                expectedSize = candidate.asset.size,
                expectedSha256 = expectedSha256,
                maxBytes = UpdatePolicy.MAX_ANDROID_APK_BYTES,
                userAgent = UpdatePolicy.userAgent(UpdateChannel.ANDROID, currentVersion),
                isCancelled = { cancelRequested.get() },
                onProgress = { downloaded, total ->
                    val percent = if (total > 0L) {
                        ((downloaded * 100L) / total).toInt().coerceIn(0, 100)
                    } else {
                        0
                    }
                    _snapshot.update {
                        val isVerifying = total > 0L && downloaded >= total
                        it.copy(
                            state = if (isVerifying) UpdateState.Verifying else UpdateState.Downloading,
                            downloadedBytes = downloaded,
                            totalBytes = total,
                            progressPercent = percent,
                            statusMessage = if (isVerifying) {
                                "正在驗證檔案安全指紋…"
                            } else {
                                "正在下載 ${candidate.tagName}（$percent%）"
                            }
                        )
                    }
                }
            )

            return when (result) {
                is HttpDownloadResult.Success -> {
                    notifier.cancelUpdateNotification()
                    pendingReminderCandidate = null
                    _snapshot.update {
                        it.copy(
                            state = UpdateState.ReadyToInstall,
                            verifiedApkPath = result.file.absolutePath,
                            downloadedBytes = result.actualBytes,
                            totalBytes = candidate.asset.size,
                            progressPercent = 100,
                            statusMessage = "檔案已通過 SHA-256 安全校驗",
                            errorKind = null,
                            errorMessage = null,
                            pendingReminderVersion = null
                        )
                    }
                    // 下載驗證完成後再次確認鎖屏狀態，鎖屏中絕不拉起安裝頁面
                    if (!isLockedProvider()) {
                        apkInstaller.launchApkInstall(result.file)
                    }
                    true
                }

                is HttpDownloadResult.Failure -> {
                    if (result.errorKind == UpdateErrorKind.Cancelled) {
                        _snapshot.update {
                            it.copy(
                                state = UpdateState.UpdateAvailable,
                                downloadedBytes = 0L,
                                progressPercent = 0,
                                verifiedApkPath = null,
                                errorKind = null,
                                errorMessage = null,
                                statusMessage = UpdatePolicy.friendlyErrorMessage(UpdateErrorKind.Cancelled)
                            )
                        }
                    } else {
                        val msg = UpdatePolicy.friendlyErrorMessage(result.errorKind)
                        _snapshot.update {
                            it.copy(
                                state = UpdateState.Error,
                                downloadedBytes = 0L,
                                progressPercent = 0,
                                verifiedApkPath = null,
                                errorKind = result.errorKind,
                                errorMessage = msg,
                                statusMessage = msg
                            )
                        }
                    }
                    false
                }
            }
        } finally {
            operationMutex.unlock()
        }
    }

    fun cancelDownload() {
        cancelRequested.set(true)
    }

    /**
     * 拉起已通過 SHA-256 校驗之 APK 系統安裝畫面。
     */
    fun launchVerifiedInstall(): Boolean {
        if (isLockedProvider()) {
            _snapshot.update { it.copy(isLocked = true) }
            return false
        }
        if (!apkInstaller.canRequestPackageInstalls()) {
            _snapshot.update {
                it.copy(
                    needsInstallPermission = true,
                    pendingInstallAfterPermissionGrant = true
                )
            }
            return false
        }
        val path = _snapshot.value.verifiedApkPath
        val file = path?.let(::File)
        if (file == null || !file.isFile) {
            _snapshot.update {
                it.copy(
                    state = if (it.candidate != null) UpdateState.UpdateAvailable else UpdateState.Idle,
                    verifiedApkPath = null
                )
            }
            return false
        }
        return apkInstaller.launchApkInstall(file)
    }

    fun openUnknownAppSourcesSettings(): Boolean =
        apkInstaller.openUnknownAppSourcesSettings()

    /**
     * 供 `MainActivity.ON_RESUME` 檢查使用者是否剛完成「允許安裝未知應用程式」授權。
     * 回傳 true 代表授權已補齊且非鎖屏，應接續下載或拉起安裝。
     */
    fun onPermissionResumeCheck(): Boolean {
        val canInstall = apkInstaller.canRequestPackageInstalls()
        val locked = isLockedProvider()
        val shouldContinue = _snapshot.value.pendingInstallAfterPermissionGrant && canInstall && !locked
        _snapshot.update {
            it.copy(
                needsInstallPermission = !canInstall,
                pendingInstallAfterPermissionGrant = if (shouldContinue) false else it.pendingInstallAfterPermissionGrant,
                isLocked = locked
            )
        }
        return shouldContinue
    }

    suspend fun snoozeCurrentUpdate() {
        val candidate = _snapshot.value.candidate ?: return
        val now = nowEpochMsProvider()
        settingsStore.snoozeUpdateVersion(candidate.version, now)
        pendingReminderCandidate = null
        notifier.cancelUpdateNotification()
        _snapshot.update {
            it.copy(
                pendingReminderVersion = null,
                statusMessage = "已設定稍後提醒（24 小時內不再主動通知）"
            )
        }
    }

    suspend fun skipCurrentUpdate() {
        val candidate = _snapshot.value.candidate ?: return
        settingsStore.skipUpdateVersion(candidate.version)
        pendingReminderCandidate = null
        notifier.cancelUpdateNotification()
        _snapshot.update {
            it.copy(
                pendingReminderVersion = null,
                statusMessage = "已略過 ${candidate.tagName} 背景提醒"
            )
        }
    }

    suspend fun setAutoCheckUpdates(enabled: Boolean) {
        val updated = settingsStore.setAutoCheckUpdates(enabled)
        val now = nowEpochMsProvider()
        _snapshot.update {
            it.copy(
                autoCheckUpdates = updated.autoCheckUpdates,
                lastCheckEpochMs = updated.lastUpdateCheckEpochMs
            )
        }
        scheduleManager.syncSchedule(
            autoCheckEnabled = updated.autoCheckUpdates,
            lastCheckEpochMs = updated.lastUpdateCheckEpochMs,
            nowEpochMs = now
        )
    }

    private fun handleCheckFailure(
        isManual: Boolean,
        previousSnapshot: UpdateUiSnapshot,
        errorKind: UpdateErrorKind
    ): UpdateCheckResult.Failure {
        val message = UpdatePolicy.friendlyErrorMessage(errorKind)
        if (isManual) {
            _snapshot.update {
                it.copy(
                    state = UpdateState.Error,
                    lastCheckEpochMs = previousSnapshot.lastCheckEpochMs,
                    errorKind = errorKind,
                    errorMessage = message,
                    statusMessage = message
                )
            }
        } else {
            val restoredState = if (previousSnapshot.state == UpdateState.Checking) {
                UpdateState.Idle
            } else {
                previousSnapshot.state
            }
            _snapshot.update {
                it.copy(
                    state = restoredState,
                    lastCheckEpochMs = previousSnapshot.lastCheckEpochMs,
                    statusMessage = previousSnapshot.statusMessage,
                    errorKind = previousSnapshot.errorKind,
                    errorMessage = previousSnapshot.errorMessage
                )
            }
        }
        return UpdateCheckResult.Failure(errorKind, message)
    }

    companion object {
        const val GITHUB_ACCEPT_HEADER = "application/vnd.github+json"
        const val UNIQUE_PERIODIC_WORK_NAME = "sleep_enforcer_periodic_update_check"
        const val UNIQUE_STARTUP_WORK_NAME = "sleep_enforcer_startup_update_check"

        @Volatile
        private var instance: UpdateCoordinator? = null

        fun getInstance(context: Context): UpdateCoordinator {
            return instance ?: synchronized(this) {
                instance ?: createProductionInstance(context.applicationContext).also {
                    instance = it
                }
            }
        }

        private fun createProductionInstance(appContext: Context): UpdateCoordinator {
            val version = SemanticVersion.parse(BuildConfig.VERSION_NAME) ?: SemanticVersion(1, 2, 0)
            val notificationHelper = NotificationHelper(appContext)
            return UpdateCoordinator(
                currentVersion = version,
                settingsStore = SettingsRepository(appContext),
                httpClient = HttpUrlConnectionUpdateHttpClient(appContext),
                apkInstaller = ApkInstaller(appContext),
                notifier = object : UpdateNotifier {
                    override fun showUpdateAvailable(versionTag: String, summary: String): Boolean =
                        notificationHelper.showUpdateAvailableNotification(versionTag, summary)

                    override fun cancelUpdateNotification() =
                        notificationHelper.cancelUpdateNotification()
                },
                scheduleManager = WorkManagerUpdateScheduleManager(appContext),
                isLockedProvider = { false }
            )
        }
    }
}

/**
 * WorkManager 排程實作：
 * - 關閉自動檢查時即時取消啟動與定期任務。
 * - 開啟時註冊 `12h` 定期任務（`NetworkType.CONNECTED`、`KEEP`），
 *   且僅於距上次檢查 `>= 12h`（或尚未檢查過）時排入 `30s` 啟動延遲檢查，避免頻繁開關 App 觸發 API 限流。
 */
class WorkManagerUpdateScheduleManager(context: Context) : UpdateScheduleManager {

    private val appContext: Context = context.applicationContext

    override fun syncSchedule(
        autoCheckEnabled: Boolean,
        lastCheckEpochMs: Long,
        nowEpochMs: Long
    ) {
        try {
            val workManager = WorkManager.getInstance(appContext)
            if (!autoCheckEnabled) {
                workManager.cancelUniqueWork(UpdateCoordinator.UNIQUE_PERIODIC_WORK_NAME)
                workManager.cancelUniqueWork(UpdateCoordinator.UNIQUE_STARTUP_WORK_NAME)
                return
            }

            val constraints = Constraints.Builder()
                .setRequiredNetworkType(NetworkType.CONNECTED)
                .build()

            val periodicRequest = PeriodicWorkRequestBuilder<UpdateCheckWorker>(
                12,
                TimeUnit.HOURS
            )
                .setConstraints(constraints)
                .build()

            workManager.enqueueUniquePeriodicWork(
                UpdateCoordinator.UNIQUE_PERIODIC_WORK_NAME,
                ExistingPeriodicWorkPolicy.KEEP,
                periodicRequest
            )

            val shouldEnqueueStartup = UpdatePolicy.isCheckDue(
                settings = UpdateSettings(
                    autoCheckUpdates = true,
                    lastUpdateCheckEpochMs = lastCheckEpochMs
                ),
                nowEpochMs = nowEpochMs
            )
            if (shouldEnqueueStartup) {
                val startupRequest = OneTimeWorkRequestBuilder<UpdateCheckWorker>()
                    .setInitialDelay(UpdatePolicy.STARTUP_CHECK_DELAY_MS, TimeUnit.MILLISECONDS)
                    .setConstraints(constraints)
                    .build()
                workManager.enqueueUniqueWork(
                    UpdateCoordinator.UNIQUE_STARTUP_WORK_NAME,
                    ExistingWorkPolicy.KEEP,
                    startupRequest
                )
            }
        } catch (_: Exception) {
            // 絕不因 WorkManager 異常影響核心睡眠守護功能
        }
    }
}
