package com.sleepenforcer.android

import com.sleepenforcer.android.update.ApkInstaller
import com.sleepenforcer.android.update.ApkInstallerGateway
import com.sleepenforcer.android.update.HttpDownloadResult
import com.sleepenforcer.android.update.HttpTextResult
import com.sleepenforcer.android.update.HttpUrlConnectionUpdateHttpClient
import com.sleepenforcer.android.update.UpdateCoordinator
import com.sleepenforcer.android.update.UpdateHttpClient
import com.sleepenforcer.android.update.UpdateNotifier
import com.sleepenforcer.android.update.UpdateScheduleManager
import com.sleepenforcer.android.update.UpdateSettingsStore
import com.sleepenforcer.domain.update.SemanticVersion
import com.sleepenforcer.domain.update.UpdateCheckResult
import com.sleepenforcer.domain.update.UpdateErrorKind
import com.sleepenforcer.domain.update.UpdatePolicy
import com.sleepenforcer.domain.update.UpdateSettings
import com.sleepenforcer.domain.update.UpdateState
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.ByteArrayInputStream
import java.io.File
import java.io.InputStream
import java.net.SocketTimeoutException
import java.net.URL
import java.net.UnknownHostException
import java.security.MessageDigest
import java.security.cert.Certificate
import javax.net.ssl.HttpsURLConnection

class UpdateCoordinatorAndClientTest {

    @get:Rule
    val tempFolder = TemporaryFolder()

    // =========================================================================
    // 1. HttpUrlConnectionUpdateHttpClient 串流校驗、Redirect 與錯誤分類
    // =========================================================================

    @Test
    fun streamAndVerifyToFileSucceedsWithValidSha256AndCleansPartFile() {
        val dir = tempFolder.newFolder("updates-ok")
        val target = File(dir, "SleepEnforcer-Android-v1.3.0.apk")
        val payload = "SleepEnforcer fake apk payload bytes 1234567890".toByteArray(Charsets.UTF_8)
        val expectedHash = sha256Hex(payload)
        val progressList = mutableListOf<Pair<Long, Long>>()

        val result = HttpUrlConnectionUpdateHttpClient.streamAndVerifyToFile(
            inputStream = ByteArrayInputStream(payload),
            contentLength = payload.size.toLong(),
            destinationFile = target,
            expectedSize = payload.size.toLong(),
            expectedSha256 = expectedHash,
            maxBytes = UpdatePolicy.MAX_ANDROID_APK_BYTES,
            onProgress = { dl, total -> progressList += (dl to total) }
        )

        assertTrue(result is HttpDownloadResult.Success)
        result as HttpDownloadResult.Success
        assertEquals(payload.size.toLong(), result.actualBytes)
        assertEquals(expectedHash, result.actualSha256)
        assertTrue(target.exists())
        assertEquals(payload.toList(), target.readBytes().toList())
        assertFalse(HttpUrlConnectionUpdateHttpClient.partFileFor(target).exists())
        assertTrue(progressList.isNotEmpty())
        assertEquals(payload.size.toLong(), progressList.last().first)
    }

    @Test
    fun streamAndVerifyDeletesPartFileOnChecksumMismatchSizeMismatchAndCancel() {
        val dir = tempFolder.newFolder("updates-fail")
        val payload = "corrupted-or-short-payload".toByteArray(Charsets.UTF_8)
        val wrongHash = "0".repeat(64)

        // SHA-256 不符
        val targetMismatch = File(dir, "mismatch.apk")
        val mismatchRes = HttpUrlConnectionUpdateHttpClient.streamAndVerifyToFile(
            inputStream = ByteArrayInputStream(payload),
            contentLength = payload.size.toLong(),
            destinationFile = targetMismatch,
            expectedSize = payload.size.toLong(),
            expectedSha256 = wrongHash,
            maxBytes = 1024L
        )
        assertEquals(UpdateErrorKind.ChecksumMismatch, (mismatchRes as HttpDownloadResult.Failure).errorKind)
        assertFalse(targetMismatch.exists())
        assertFalse(HttpUrlConnectionUpdateHttpClient.partFileFor(targetMismatch).exists())

        // 實際長度短於預期
        val targetShort = File(dir, "short.apk")
        val shortRes = HttpUrlConnectionUpdateHttpClient.streamAndVerifyToFile(
            inputStream = ByteArrayInputStream(payload),
            contentLength = -1L,
            destinationFile = targetShort,
            expectedSize = payload.size.toLong() + 10L,
            expectedSha256 = sha256Hex(payload),
            maxBytes = 1024L
        )
        assertEquals(UpdateErrorKind.SizeMismatch, (shortRes as HttpDownloadResult.Failure).errorKind)
        assertFalse(targetShort.exists())
        assertFalse(HttpUrlConnectionUpdateHttpClient.partFileFor(targetShort).exists())

        // 串流超標
        val targetOver = File(dir, "over.apk")
        val overRes = HttpUrlConnectionUpdateHttpClient.streamAndVerifyToFile(
            inputStream = ByteArrayInputStream(payload),
            contentLength = -1L,
            destinationFile = targetOver,
            expectedSize = 5L,
            expectedSha256 = sha256Hex(payload),
            maxBytes = 1024L
        )
        assertEquals(UpdateErrorKind.SizeMismatch, (overRes as HttpDownloadResult.Failure).errorKind)
        assertFalse(targetOver.exists())
        assertFalse(HttpUrlConnectionUpdateHttpClient.partFileFor(targetOver).exists())

        // 使用者取消
        val targetCancel = File(dir, "cancel.apk")
        val cancelRes = HttpUrlConnectionUpdateHttpClient.streamAndVerifyToFile(
            inputStream = ByteArrayInputStream(payload),
            contentLength = payload.size.toLong(),
            destinationFile = targetCancel,
            expectedSize = payload.size.toLong(),
            expectedSha256 = sha256Hex(payload),
            maxBytes = 1024L,
            isCancelled = { true }
        )
        assertEquals(UpdateErrorKind.Cancelled, (cancelRes as HttpDownloadResult.Failure).errorKind)
        assertFalse(targetCancel.exists())
        assertFalse(HttpUrlConnectionUpdateHttpClient.partFileFor(targetCancel).exists())

        // Text limit
        assertNull(HttpUrlConnectionUpdateHttpClient.readUtf8TextWithLimit(ByteArrayInputStream(payload), 5L))
        assertEquals(
            "corrupted-or-short-payload",
            HttpUrlConnectionUpdateHttpClient.readUtf8TextWithLimit(ByteArrayInputStream(payload), 100L)
        )
    }

    @Test
    fun httpClientHandlesManualRedirectStripsAcceptHeaderAndClassifiesErrors() = runTest {
        val connections = ArrayDeque<FakeHttpsUrlConnection>()
        val requestedAcceptHeaders = mutableListOf<String?>()

        val client = HttpUrlConnectionUpdateHttpClient(
            networkAvailableProvider = { true },
            connectionFactory = { rawUrl ->
                val conn = connections.removeFirst()
                conn.boundUrl = rawUrl
                conn
            }
        )

        // 1. 合法跨網域 Redirect：Accept 僅留在原 api.github.com，跳到 github.com 後被移除
        val hop1 = FakeHttpsUrlConnection(
            statusCode = 302,
            headers = mapOf("Location" to "https://github.com/LegendaryBarney/SleepEnforcer/releases"),
            onConnectCapture = { requestedAcceptHeaders += it.getRequestProperty("Accept") }
        )
        val hop2 = FakeHttpsUrlConnection(
            statusCode = 200,
            body = "[]".toByteArray(Charsets.UTF_8),
            onConnectCapture = { requestedAcceptHeaders += it.getRequestProperty("Accept") }
        )
        connections.addLast(hop1)
        connections.addLast(hop2)

        val ok = client.fetchText(
            url = UpdatePolicy.RELEASES_API_URL,
            maxBytes = 1024L,
            userAgent = "SleepEnforcer-Android/1.2.0",
            acceptHeader = UpdateCoordinator.GITHUB_ACCEPT_HEADER
        )
        assertTrue(ok is HttpTextResult.Success)
        assertEquals("[]", (ok as HttpTextResult.Success).body)
        assertEquals(listOf(UpdateCoordinator.GITHUB_ACCEPT_HEADER, null), requestedAcceptHeaders)
        assertFalse(hop1.instanceFollowRedirects)
        assertFalse(hop2.instanceFollowRedirects)

        // 2. 非白名單 Redirect -> 立即阻擋
        connections.addLast(
            FakeHttpsUrlConnection(
                statusCode = 302,
                headers = mapOf("Location" to "https://evil.example/payload.apk")
            )
        )
        val blocked = client.fetchText(UpdatePolicy.RELEASES_API_URL, 1024L, "UA")
        assertEquals(UpdateErrorKind.RedirectBlocked, (blocked as HttpTextResult.Failure).errorKind)

        // 3. HTTP 403 / 429 / 503
        connections.addLast(FakeHttpsUrlConnection(statusCode = 403, headers = mapOf("X-RateLimit-Remaining" to "0")))
        assertEquals(
            UpdateErrorKind.RateLimited,
            (client.fetchText(UpdatePolicy.RELEASES_API_URL, 1024L, "UA") as HttpTextResult.Failure).errorKind
        )
        connections.addLast(FakeHttpsUrlConnection(statusCode = 429))
        assertEquals(
            UpdateErrorKind.RateLimited,
            (client.fetchText(UpdatePolicy.RELEASES_API_URL, 1024L, "UA") as HttpTextResult.Failure).errorKind
        )
        connections.addLast(FakeHttpsUrlConnection(statusCode = 503))
        assertEquals(
            UpdateErrorKind.ServerError,
            (client.fetchText(UpdatePolicy.RELEASES_API_URL, 1024L, "UA") as HttpTextResult.Failure).errorKind
        )

        // 4. Timeout & Offline
        connections.addLast(FakeHttpsUrlConnection(throwOnResponseCode = SocketTimeoutException("timeout")))
        assertEquals(
            UpdateErrorKind.Timeout,
            (client.fetchText(UpdatePolicy.RELEASES_API_URL, 1024L, "UA") as HttpTextResult.Failure).errorKind
        )
        connections.addLast(FakeHttpsUrlConnection(throwOnResponseCode = UnknownHostException("no dns")))
        assertEquals(
            UpdateErrorKind.Offline,
            (client.fetchText(UpdatePolicy.RELEASES_API_URL, 1024L, "UA") as HttpTextResult.Failure).errorKind
        )
    }

    // =========================================================================
    // 2. ApkInstaller 快取清理規則
    // =========================================================================

    @Test
    fun apkCleanupPreservesNewerVerifiedApkOnStartupAndWipesAllOnPackageReplaced() {
        val dir = tempFolder.newFolder("cache-updates")
        val part = File(dir, "SleepEnforcer-Android-v1.3.0.apk.part").apply { writeText("partial") }
        val older = File(dir, "SleepEnforcer-Android-v1.1.0.apk").apply { writeText("old") }
        val current = File(dir, "SleepEnforcer-Android-v1.2.0.apk").apply { writeText("cur") }
        val newer = File(dir, "SleepEnforcer-Android-v1.3.0.apk").apply { writeText("new") }
        val junk = File(dir, "unknown.tmp").apply { writeText("junk") }

        ApkInstaller.cleanupStaleFilesInDir(dir, SemanticVersion(1, 2, 0))
        assertFalse(part.exists())
        assertFalse(older.exists())
        assertFalse(current.exists())
        assertFalse(junk.exists())
        assertTrue("Newer verified APK must survive startup cleanup", newer.exists())

        ApkInstaller.cleanupAllInDir(dir)
        assertFalse(newer.exists())
    }

    // =========================================================================
    // 3. UpdateCoordinator 狀態機、單一執行、鎖屏讓位、冷卻略過與授權續接
    // =========================================================================

    @Test
    fun singleFlightPreventsConcurrentChecks() = runTest {
        val gate = CompletableDeferred<HttpTextResult>()
        val http = FakeUpdateHttpClient(fetchTextHandler = { _, _ -> gate.await() })
        val harness = createHarness(httpClient = http)

        val job1 = async { harness.coordinator.checkForUpdates(isManual = true) }
        testScheduler.runCurrent()
        val overlapping = harness.coordinator.checkForUpdates(isManual = true)
        assertNull("Overlapping check must be ignored by single-flight mutex", overlapping)
        assertEquals(1, http.fetchCalls)

        gate.complete(HttpTextResult.Success("[]"))
        val res1 = job1.await()
        assertEquals(UpdateCheckResult.UpToDate, res1)
        assertEquals(UpdateState.UpToDate, harness.coordinator.snapshot.value.state)
    }

    @Test
    fun backgroundCheckStaysSilentOnErrorsWhileManualCheckShowsFriendlyMessages() = runTest {
        val errors = listOf(
            HttpTextResult.Failure(UpdateErrorKind.Offline),
            HttpTextResult.Failure(UpdateErrorKind.RateLimited),
            HttpTextResult.Success("{broken json")
        )
        for (response in errors) {
            val harness = createHarness(httpClient = FakeUpdateHttpClient(fetchTextHandler = { _, _ -> response }))

            val bg = harness.coordinator.checkForUpdates(isManual = false)
            assertTrue(bg is UpdateCheckResult.Failure)
            assertEquals(UpdateState.Idle, harness.coordinator.snapshot.value.state)
            assertNull(harness.coordinator.snapshot.value.errorMessage)

            val manual = harness.coordinator.checkForUpdates(isManual = true)
            assertTrue(manual is UpdateCheckResult.Failure)
            assertEquals(UpdateState.Error, harness.coordinator.snapshot.value.state)
            assertNotNull(harness.coordinator.snapshot.value.errorMessage)
            assertTrue(harness.coordinator.snapshot.value.errorMessage!!.isNotBlank())
        }

        // 缺 SHA-256（三層皆無）
        val missingHashJson = releaseJson(
            tag = "android-v1.3.0",
            apkName = "SleepEnforcer-Android-v1.3.0.apk",
            size = 1024L,
            digest = null,
            body = "無校驗碼說明"
        )
        val missingHarness = createHarness(
            httpClient = FakeUpdateHttpClient(fetchTextHandler = { _, _ -> HttpTextResult.Success(missingHashJson) })
        )
        val bgMissing = missingHarness.coordinator.checkForUpdates(isManual = false)
        assertEquals(UpdateErrorKind.MissingChecksum, (bgMissing as UpdateCheckResult.Failure).errorKind)
        assertEquals(UpdateState.Idle, missingHarness.coordinator.snapshot.value.state)

        val manualMissing = missingHarness.coordinator.checkForUpdates(isManual = true)
        assertEquals(UpdateErrorKind.MissingChecksum, (manualMissing as UpdateCheckResult.Failure).errorKind)
        assertEquals(UpdateState.Error, missingHarness.coordinator.snapshot.value.state)
    }

    @Test
    fun lockYieldSuppressesNotificationAndDeliversPendingReminderOnUnlock() = runTest {
        val hash = "d".repeat(64)
        val json = releaseJson(
            tag = "android-v1.3.0",
            apkName = "SleepEnforcer-Android-v1.3.0.apk",
            size = 1000L,
            digest = "sha256:$hash"
        )
        val harness = createHarness(
            httpClient = FakeUpdateHttpClient(fetchTextHandler = { _, _ -> HttpTextResult.Success(json) }),
            initiallyLocked = true
        )

        val res = harness.coordinator.checkForUpdates(isManual = false)
        assertTrue(res is UpdateCheckResult.UpdateAvailable)
        assertTrue("Must never notify while locked", harness.notifier.shown.isEmpty())
        assertEquals("1.3.0", harness.coordinator.snapshot.value.pendingReminderVersion)
        assertFalse("Must never launch download while locked", harness.coordinator.startDownloadAndVerify())

        // 解鎖後補提醒一次
        harness.isLocked = false
        harness.coordinator.onLockStateChanged(false)
        assertEquals(1, harness.notifier.shown.size)
        assertEquals("android-v1.3.0", harness.notifier.shown.first().first)
        assertNull(harness.coordinator.snapshot.value.pendingReminderVersion)

        // 再次觸發解鎖不可重複通知
        harness.coordinator.onLockStateChanged(false)
        assertEquals(1, harness.notifier.shown.size)
    }

    @Test
    fun snoozeAndSkipSuppressBackgroundRemindersButManualStillShowsAndPermissionResumes() = runTest {
        val hash = "e".repeat(64)
        val v130Json = releaseJson("android-v1.3.0", "SleepEnforcer-Android-v1.3.0.apk", 1000L, "sha256:$hash")
        val v140Json = releaseJson("android-v1.4.0", "SleepEnforcer-Android-v1.4.0.apk", 1000L, "sha256:$hash")
        var activeJson = v130Json
        val payloadBytes = ByteArray(1000) { 1 }
        val payloadHash = sha256Hex(payloadBytes)
        val v130MatchingJson = releaseJson("android-v1.3.0", "SleepEnforcer-Android-v1.3.0.apk", 1000L, "sha256:$payloadHash")

        val harness = createHarness(
            httpClient = FakeUpdateHttpClient(
                fetchTextHandler = { _, _ -> HttpTextResult.Success(activeJson) },
                downloadHandler = { dest ->
                    dest.parentFile?.mkdirs()
                    dest.writeBytes(payloadBytes)
                    HttpDownloadResult.Success(dest, payloadBytes.size.toLong(), payloadHash)
                }
            ),
            canInstallInitially = false
        )

        // 發現 v1.3.0（背景通知 1 次）
        harness.coordinator.checkForUpdates(isManual = false)
        assertEquals(1, harness.notifier.shown.size)

        // 稍後提醒 24h：同版不重複通知，但新版 v1.4.0 仍通知
        harness.coordinator.snoozeCurrentUpdate()
        harness.coordinator.checkForUpdates(isManual = false)
        assertEquals(1, harness.notifier.shown.size)

        activeJson = v140Json
        harness.coordinator.checkForUpdates(isManual = false)
        assertEquals(2, harness.notifier.shown.size)

        // 略過 v1.4.0：背景不再通知，手動仍回傳 UpdateAvailable
        harness.coordinator.skipCurrentUpdate()
        harness.coordinator.checkForUpdates(isManual = false)
        assertEquals(2, harness.notifier.shown.size)
        val manualV140 = harness.coordinator.checkForUpdates(isManual = true)
        assertTrue(manualV140 is UpdateCheckResult.UpdateAvailable)

        // 切回 v1.3.0 並測試未授權安裝權限 -> 設定 pending 旗標 -> 授權後 onPermissionResumeCheck 回傳 true
        activeJson = v130MatchingJson
        harness.coordinator.checkForUpdates(isManual = true)
        assertFalse(harness.coordinator.startDownloadAndVerify())
        assertTrue(harness.coordinator.snapshot.value.needsInstallPermission)
        assertTrue(harness.coordinator.snapshot.value.pendingInstallAfterPermissionGrant)
        assertFalse(harness.coordinator.onPermissionResumeCheck())

        harness.installer.canInstall = true
        assertTrue(harness.coordinator.onPermissionResumeCheck())
        assertFalse(harness.coordinator.snapshot.value.pendingInstallAfterPermissionGrant)

        // 授權完成後下載成功並拉起安裝
        assertTrue(harness.coordinator.startDownloadAndVerify())
        assertEquals(UpdateState.ReadyToInstall, harness.coordinator.snapshot.value.state)
        assertEquals(1, harness.installer.launchedFiles.size)

        // 關閉自動檢查即時取消排程
        harness.coordinator.setAutoCheckUpdates(false)
        assertEquals(false, harness.scheduler.lastEnabled)
    }

    @Test
    fun sha256SumsLayer2DownloadBeatsBodyAndRedirectBlockedAborts() = runTest {
        val hashSums = "1".repeat(64)
        val hashBody = "2".repeat(64)
        val sumsUrl = "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.3.0/SHA256SUMS.txt"
        val json = """
            [
              {
                "tag_name": "android-v1.3.0",
                "name": "v1.3.0",
                "draft": false,
                "prerelease": false,
                "body": "SleepEnforcer-Android-v1.3.0.apk: $hashBody",
                "assets": [
                  {
                    "name": "SleepEnforcer-Android-v1.3.0.apk",
                    "browser_download_url": "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.3.0/SleepEnforcer-Android-v1.3.0.apk",
                    "size": 1000
                  },
                  {
                    "name": "SHA256SUMS.txt",
                    "browser_download_url": "$sumsUrl",
                    "size": 120
                  }
                ]
              }
            ]
        """.trimIndent()

        val harness = createHarness(
            httpClient = FakeUpdateHttpClient(
                fetchTextHandler = { url, _ ->
                    if (url == sumsUrl) {
                        HttpTextResult.Success("$hashSums *./SleepEnforcer-Android-v1.3.0.apk\n")
                    } else {
                        HttpTextResult.Success(json)
                    }
                }
            )
        )
        val res = harness.coordinator.checkForUpdates(isManual = true) as UpdateCheckResult.UpdateAvailable
        assertEquals(hashSums, res.candidate.expectedSha256)

        // 若 SHA256SUMS.txt 發生 RedirectBlocked，不可忽略並降級採用 body hash
        val blockedHarness = createHarness(
            httpClient = FakeUpdateHttpClient(
                fetchTextHandler = { url, _ ->
                    if (url == sumsUrl) {
                        HttpTextResult.Failure(UpdateErrorKind.RedirectBlocked)
                    } else {
                        HttpTextResult.Success(json)
                    }
                }
            )
        )
        val blockedRes = blockedHarness.coordinator.checkForUpdates(isManual = true)
        assertEquals(UpdateErrorKind.RedirectBlocked, (blockedRes as UpdateCheckResult.Failure).errorKind)
    }

    // =========================================================================
    // Helpers & Fakes
    // =========================================================================

    private fun createHarness(
        httpClient: UpdateHttpClient,
        initiallyLocked: Boolean = false,
        canInstallInitially: Boolean = true
    ): TestHarness {
        val dir = tempFolder.newFolder()
        val store = FakeUpdateSettingsStore()
        val installer = FakeApkInstaller(dir, canInstallInitially)
        val notifier = FakeUpdateNotifier()
        val scheduler = FakeUpdateScheduleManager()
        val harness = TestHarness(store, installer, notifier, scheduler, initiallyLocked)
        harness.coordinator = UpdateCoordinator(
            currentVersion = SemanticVersion(1, 2, 0),
            settingsStore = store,
            httpClient = httpClient,
            apkInstaller = installer,
            notifier = notifier,
            scheduleManager = scheduler,
            isLockedProvider = { harness.isLocked },
            nowEpochMsProvider = { harness.nowEpochMs }
        )
        return harness
    }

    private class TestHarness(
        val store: FakeUpdateSettingsStore,
        val installer: FakeApkInstaller,
        val notifier: FakeUpdateNotifier,
        val scheduler: FakeUpdateScheduleManager,
        var isLocked: Boolean,
        var nowEpochMs: Long = 1_760_000_000_000L
    ) {
        lateinit var coordinator: UpdateCoordinator
    }

    private class FakeUpdateSettingsStore : UpdateSettingsStore {
        private val state = MutableStateFlow(UpdateSettings())
        override val updateSettingsFlow: Flow<UpdateSettings> = state

        override suspend fun getUpdateSettings(): UpdateSettings = state.value

        override suspend fun saveUpdateSettings(settings: UpdateSettings): UpdateSettings {
            val clean = settings.sanitized()
            state.value = clean
            return clean
        }

        override suspend fun setAutoCheckUpdates(enabled: Boolean): UpdateSettings =
            saveUpdateSettings(state.value.copy(autoCheckUpdates = enabled))

        override suspend fun updateLastCheckTimestamp(epochMs: Long): UpdateSettings =
            saveUpdateSettings(state.value.copy(lastUpdateCheckEpochMs = epochMs))

        override suspend fun skipUpdateVersion(version: SemanticVersion): UpdateSettings =
            saveUpdateSettings(UpdatePolicy.withSkip(state.value, version))

        override suspend fun snoozeUpdateVersion(version: SemanticVersion, nowEpochMs: Long): UpdateSettings =
            saveUpdateSettings(UpdatePolicy.withSnooze(state.value, version, nowEpochMs))
    }

    private class FakeUpdateHttpClient(
        private val fetchTextHandler: suspend (url: String, maxBytes: Long) -> HttpTextResult,
        private val downloadHandler: suspend (dest: File) -> HttpDownloadResult = {
            HttpDownloadResult.Failure(UpdateErrorKind.Offline)
        }
    ) : UpdateHttpClient {
        var fetchCalls = 0
        var downloadCalls = 0

        override suspend fun fetchText(
            url: String,
            maxBytes: Long,
            userAgent: String,
            acceptHeader: String?,
            connectTimeoutMs: Int,
            readTimeoutMs: Int
        ): HttpTextResult {
            fetchCalls++
            return fetchTextHandler(url, maxBytes)
        }

        override suspend fun downloadAndVerify(
            url: String,
            destinationFile: File,
            expectedSize: Long,
            expectedSha256: String,
            maxBytes: Long,
            userAgent: String,
            isCancelled: () -> Boolean,
            onProgress: (downloadedBytes: Long, totalBytes: Long) -> Unit
        ): HttpDownloadResult {
            downloadCalls++
            return downloadHandler(destinationFile)
        }
    }

    private class FakeApkInstaller(
        private val dir: File,
        var canInstall: Boolean
    ) : ApkInstallerGateway {
        val launchedFiles = mutableListOf<File>()
        override fun canRequestPackageInstalls(): Boolean = canInstall
        override fun updatesDir(): File = dir
        override fun targetApkFile(version: SemanticVersion): File = File(dir, ApkInstaller.apkFileName(version))
        override fun launchApkInstall(apkFile: File): Boolean {
            launchedFiles += apkFile
            return true
        }
        override fun openUnknownAppSourcesSettings(): Boolean = true
        override fun cleanupStaleFiles(currentVersion: SemanticVersion) = Unit
        override fun cleanupAllUpdatesDir() = Unit
    }

    private class FakeUpdateNotifier : UpdateNotifier {
        val shown = mutableListOf<Pair<String, String>>()
        var cancelCalls = 0
        override fun showUpdateAvailable(versionTag: String, summary: String): Boolean {
            shown += (versionTag to summary)
            return true
        }
        override fun cancelUpdateNotification() {
            cancelCalls++
        }
    }

    private class FakeUpdateScheduleManager : UpdateScheduleManager {
        var lastEnabled: Boolean? = null
        override fun syncSchedule(autoCheckEnabled: Boolean, lastCheckEpochMs: Long, nowEpochMs: Long) {
            lastEnabled = autoCheckEnabled
        }
    }

    private class FakeHttpsUrlConnection(
        private val statusCode: Int = 200,
        private val headers: Map<String, String> = emptyMap(),
        private val body: ByteArray = ByteArray(0),
        private val throwOnResponseCode: Exception? = null,
        private val onConnectCapture: ((FakeHttpsUrlConnection) -> Unit)? = null
    ) : HttpsURLConnection(URL("https://api.github.com/")) {
        var boundUrl: String = ""
        private val reqHeaders = mutableMapOf<String, String>()

        override fun setRequestProperty(key: String?, value: String?) {
            if (key != null && value != null) reqHeaders[key] = value
        }

        override fun getRequestProperty(key: String?): String? =
            if (key != null) reqHeaders[key] else null

        override fun getResponseCode(): Int {
            onConnectCapture?.invoke(this)
            throwOnResponseCode?.let { throw it }
            return statusCode
        }

        override fun getHeaderField(name: String?): String? {
            if (name == null) return null
            return headers.entries.firstOrNull { it.key.equals(name, ignoreCase = true) }?.value
        }

        override fun getContentLengthLong(): Long = body.size.toLong()
        override fun getInputStream(): InputStream = ByteArrayInputStream(body)
        override fun connect() = Unit
        override fun disconnect() = Unit
        override fun usingProxy(): Boolean = false
        override fun getCipherSuite(): String = "TLS_AES_128_GCM_SHA256"
        override fun getLocalCertificates(): Array<Certificate>? = null
        override fun getServerCertificates(): Array<Certificate> = emptyArray()
    }

    private fun releaseJson(
        tag: String,
        apkName: String,
        size: Long,
        digest: String?,
        body: String = "更新重點"
    ): String {
        val digestJson = if (digest != null) "\"$digest\"" else "null"
        return """
            [
              {
                "tag_name": "$tag",
                "name": "SleepEnforcer $tag",
                "draft": false,
                "prerelease": false,
                "body": "$body",
                "assets": [
                  {
                    "name": "$apkName",
                    "browser_download_url": "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/$tag/$apkName",
                    "size": $size,
                    "digest": $digestJson
                  }
                ]
              }
            ]
        """.trimIndent()
    }

    private fun sha256Hex(bytes: ByteArray): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(bytes)
        return digest.joinToString("") { "%02x".format(it) }
    }
}
