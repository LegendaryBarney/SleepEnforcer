package com.sleepenforcer.android.update

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import com.sleepenforcer.domain.update.RedirectDecision
import com.sleepenforcer.domain.update.UpdateErrorKind
import com.sleepenforcer.domain.update.UpdatePolicy
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.net.ConnectException
import java.net.HttpURLConnection
import java.net.NoRouteToHostException
import java.net.SocketTimeoutException
import java.net.URL
import java.net.UnknownHostException
import java.security.MessageDigest
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLException

sealed interface HttpTextResult {
    data class Success(val body: String) : HttpTextResult
    data class Failure(val errorKind: UpdateErrorKind, val detail: String = "") : HttpTextResult
}

sealed interface HttpDownloadResult {
    data class Success(
        val file: File,
        val actualBytes: Long,
        val actualSha256: String
    ) : HttpDownloadResult

    data class Failure(
        val errorKind: UpdateErrorKind,
        val detail: String = ""
    ) : HttpDownloadResult
}

/**
 * 最小單向 HTTPS 更新客戶端抽象（供 UpdateCoordinator 進行純 JVM 單元測試）。
 */
interface UpdateHttpClient {
    suspend fun fetchText(
        url: String,
        maxBytes: Long,
        userAgent: String,
        acceptHeader: String? = null,
        connectTimeoutMs: Int = UpdatePolicy.API_CONNECT_TIMEOUT_MS,
        readTimeoutMs: Int = UpdatePolicy.API_READ_TIMEOUT_MS
    ): HttpTextResult

    suspend fun downloadAndVerify(
        url: String,
        destinationFile: File,
        expectedSize: Long,
        expectedSha256: String,
        maxBytes: Long,
        userAgent: String,
        isCancelled: () -> Boolean = { false },
        onProgress: (downloadedBytes: Long, totalBytes: Long) -> Unit = { _, _ -> }
    ): HttpDownloadResult
}

/**
 * 零第三方依賴之 JDK `HttpURLConnection` 實作：
 * - 嚴格禁用自動 Redirect，逐跳驗證 HTTPS 四網域白名單與最大 5 跳。
 * - 強制 `Accept-Encoding: identity` 防止透明壓縮破壞大小計算。
 * - 串流強制 byte 上限、串流計算 SHA-256 並以常數時間比對；任何失敗立即刪除 `.part` 暫存檔。
 * - 絕不附加 Cookie、Authorization 或任何裝置／使用者識別標頭。
 */
class HttpUrlConnectionUpdateHttpClient(
    private val networkAvailableProvider: () -> Boolean = { true },
    private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
    private val connectionFactory: (String) -> HttpURLConnection = { rawUrl ->
        URL(rawUrl).openConnection() as HttpURLConnection
    }
) : UpdateHttpClient {

    constructor(context: Context) : this(
        networkAvailableProvider = { isNetworkConnectedSafely(context.applicationContext) }
    )

    override suspend fun fetchText(
        url: String,
        maxBytes: Long,
        userAgent: String,
        acceptHeader: String?,
        connectTimeoutMs: Int,
        readTimeoutMs: Int
    ): HttpTextResult = withContext(ioDispatcher) {
        if (!UpdatePolicy.isAllowedHttpsUrl(url)) {
            return@withContext HttpTextResult.Failure(
                UpdateErrorKind.RedirectBlocked,
                "Initial URL is outside the HTTPS allowlist"
            )
        }
        if (maxBytes <= 0L) {
            return@withContext HttpTextResult.Failure(
                UpdateErrorKind.SizeMismatch,
                "Invalid maxBytes: $maxBytes"
            )
        }
        if (!networkAvailableProvider()) {
            return@withContext HttpTextResult.Failure(
                UpdateErrorKind.Offline,
                "No active network connection"
            )
        }

        val initialHost = runCatching { URL(url).host }.getOrNull()
        var currentUrl = url
        var hopCount = 0

        while (true) {
            currentCoroutineContext().ensureActive()
            var connection: HttpURLConnection? = null
            try {
                val conn = connectionFactory(currentUrl)
                connection = conn
                if (conn !is HttpsURLConnection) {
                    return@withContext HttpTextResult.Failure(
                        UpdateErrorKind.RedirectBlocked,
                        "Non-HTTPS connection rejected"
                    )
                }
                val currentHost = runCatching { URL(currentUrl).host }.getOrNull()
                configureConnection(
                    conn = conn,
                    userAgent = userAgent,
                    acceptHeader = if (currentHost.equals(initialHost, ignoreCase = true)) {
                        acceptHeader
                    } else {
                        null
                    },
                    connectTimeoutMs = connectTimeoutMs,
                    readTimeoutMs = readTimeoutMs
                )

                val statusCode = conn.responseCode
                if (UpdatePolicy.isAllowedRedirectStatus(statusCode)) {
                    val location = conn.getHeaderField("Location")
                    val decision = UpdatePolicy.resolveAndValidateRedirect(
                        currentUrl = currentUrl,
                        statusCode = statusCode,
                        locationHeader = location,
                        hopCount = hopCount
                    )
                    when (decision) {
                        is RedirectDecision.Follow -> {
                            currentUrl = decision.nextUrl
                            hopCount = decision.nextHopCount
                            continue
                        }
                        is RedirectDecision.Blocked -> {
                            return@withContext HttpTextResult.Failure(
                                UpdateErrorKind.RedirectBlocked,
                                decision.reason
                            )
                        }
                    }
                }

                val rateLimitRemaining = conn.getHeaderField("X-RateLimit-Remaining")
                val statusError = UpdatePolicy.classifyHttpStatus(statusCode, rateLimitRemaining)
                if (statusError != null) {
                    return@withContext HttpTextResult.Failure(statusError, "HTTP $statusCode")
                }

                val contentLength = conn.contentLengthLong
                if (contentLength > maxBytes) {
                    return@withContext HttpTextResult.Failure(
                        UpdateErrorKind.SizeMismatch,
                        "Content-Length exceeds limit ($maxBytes)"
                    )
                }

                val text = conn.inputStream.use { stream ->
                    readUtf8TextWithLimit(stream, maxBytes)
                } ?: return@withContext HttpTextResult.Failure(
                    UpdateErrorKind.SizeMismatch,
                    "Response body exceeded limit ($maxBytes)"
                )

                return@withContext HttpTextResult.Success(text)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                return@withContext HttpTextResult.Failure(
                    classifyException(e),
                    e.message ?: e::class.java.simpleName
                )
            } finally {
                connection?.disconnect()
            }
        }
        @Suppress("UNREACHABLE_CODE")
        HttpTextResult.Failure(UpdateErrorKind.InvalidResponse)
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
    ): HttpDownloadResult = withContext(ioDispatcher) {
        if (!UpdatePolicy.isAllowedHttpsUrl(url)) {
            return@withContext HttpDownloadResult.Failure(
                UpdateErrorKind.RedirectBlocked,
                "Initial download URL is outside the HTTPS allowlist"
            )
        }
        if (expectedSize <= 0L || maxBytes <= 0L || expectedSize > maxBytes) {
            return@withContext HttpDownloadResult.Failure(
                UpdateErrorKind.SizeMismatch,
                "Expected size ($expectedSize) is invalid or exceeds limit ($maxBytes)"
            )
        }
        if (!UpdatePolicy.isValidSha256Hex(expectedSha256)) {
            return@withContext HttpDownloadResult.Failure(
                UpdateErrorKind.MissingChecksum,
                "Expected SHA-256 checksum is missing or malformed"
            )
        }
        if (isCancelled()) {
            return@withContext HttpDownloadResult.Failure(UpdateErrorKind.Cancelled, "Cancelled before start")
        }
        if (!networkAvailableProvider()) {
            return@withContext HttpDownloadResult.Failure(
                UpdateErrorKind.Offline,
                "No active network connection"
            )
        }

        var currentUrl = url
        var hopCount = 0

        while (true) {
            currentCoroutineContext().ensureActive()
            if (isCancelled()) {
                return@withContext HttpDownloadResult.Failure(UpdateErrorKind.Cancelled, "Cancelled")
            }

            var connection: HttpURLConnection? = null
            try {
                val conn = connectionFactory(currentUrl)
                connection = conn
                if (conn !is HttpsURLConnection) {
                    return@withContext HttpDownloadResult.Failure(
                        UpdateErrorKind.RedirectBlocked,
                        "Non-HTTPS connection rejected"
                    )
                }
                configureConnection(
                    conn = conn,
                    userAgent = userAgent,
                    acceptHeader = null,
                    connectTimeoutMs = UpdatePolicy.DOWNLOAD_CONNECT_TIMEOUT_MS,
                    readTimeoutMs = UpdatePolicy.DOWNLOAD_READ_TIMEOUT_MS
                )

                val statusCode = conn.responseCode
                if (UpdatePolicy.isAllowedRedirectStatus(statusCode)) {
                    val location = conn.getHeaderField("Location")
                    val decision = UpdatePolicy.resolveAndValidateRedirect(
                        currentUrl = currentUrl,
                        statusCode = statusCode,
                        locationHeader = location,
                        hopCount = hopCount
                    )
                    when (decision) {
                        is RedirectDecision.Follow -> {
                            currentUrl = decision.nextUrl
                            hopCount = decision.nextHopCount
                            continue
                        }
                        is RedirectDecision.Blocked -> {
                            return@withContext HttpDownloadResult.Failure(
                                UpdateErrorKind.RedirectBlocked,
                                decision.reason
                            )
                        }
                    }
                }

                val rateLimitRemaining = conn.getHeaderField("X-RateLimit-Remaining")
                val statusError = UpdatePolicy.classifyHttpStatus(statusCode, rateLimitRemaining)
                if (statusError != null) {
                    return@withContext HttpDownloadResult.Failure(statusError, "HTTP $statusCode")
                }

                val contentLength = conn.contentLengthLong
                return@withContext conn.inputStream.use { stream ->
                    streamAndVerifyToFile(
                        inputStream = stream,
                        contentLength = contentLength,
                        destinationFile = destinationFile,
                        expectedSize = expectedSize,
                        expectedSha256 = expectedSha256,
                        maxBytes = maxBytes,
                        isCancelled = isCancelled,
                        onProgress = onProgress
                    )
                }
            } catch (e: CancellationException) {
                deleteQuietly(partFileFor(destinationFile))
                throw e
            } catch (e: Exception) {
                deleteQuietly(partFileFor(destinationFile))
                return@withContext HttpDownloadResult.Failure(
                    classifyException(e),
                    e.message ?: e::class.java.simpleName
                )
            } finally {
                connection?.disconnect()
            }
        }
        @Suppress("UNREACHABLE_CODE")
        HttpDownloadResult.Failure(UpdateErrorKind.InvalidResponse)
    }

    private fun configureConnection(
        conn: HttpURLConnection,
        userAgent: String,
        acceptHeader: String?,
        connectTimeoutMs: Int,
        readTimeoutMs: Int
    ) {
        conn.requestMethod = "GET"
        conn.instanceFollowRedirects = false
        conn.useCaches = false
        conn.doInput = true
        conn.doOutput = false
        conn.connectTimeout = connectTimeoutMs
        conn.readTimeout = readTimeoutMs
        conn.setRequestProperty("User-Agent", userAgent)
        conn.setRequestProperty("Accept-Encoding", "identity")
        if (!acceptHeader.isNullOrBlank()) {
            conn.setRequestProperty("Accept", acceptHeader)
        }
    }

    private class DiskWriteException(message: String, cause: Throwable? = null) : IOException(message, cause)

    companion object {
        private const val TEXT_BUFFER_BYTES = 8 * 1024
        private const val DOWNLOAD_BUFFER_BYTES = 16 * 1024
        private const val PROGRESS_EMIT_INTERVAL_MS = 100L

        internal fun partFileFor(destinationFile: File): File =
            File(destinationFile.parentFile, "${destinationFile.name}.part")

        /**
         * 從串流讀取 UTF-8 文字並強制限制最大位元組數；若超過 [maxBytes] 立即回傳 null。
         */
        internal fun readUtf8TextWithLimit(inputStream: InputStream, maxBytes: Long): String? {
            val out = ByteArrayOutputStream()
            val buffer = ByteArray(TEXT_BUFFER_BYTES)
            var totalRead = 0L
            while (true) {
                val read = inputStream.read(buffer)
                if (read == -1) break
                if (read == 0) continue
                totalRead += read.toLong()
                if (totalRead > maxBytes) {
                    return null
                }
                out.write(buffer, 0, read)
            }
            return out.toString(Charsets.UTF_8.name())
        }

        /**
         * 串流寫入 `.part` 暫存檔並同步計算 SHA-256，驗證大小與常數時間雜湊通過後才置換至 [destinationFile]。
         * 任何失敗、超標、校驗不符或取消都會立即刪除 `.part` 暫存檔。
         */
        internal fun streamAndVerifyToFile(
            inputStream: InputStream,
            contentLength: Long,
            destinationFile: File,
            expectedSize: Long,
            expectedSha256: String,
            maxBytes: Long,
            isCancelled: () -> Boolean = { false },
            onProgress: (downloadedBytes: Long, totalBytes: Long) -> Unit = { _, _ -> }
        ): HttpDownloadResult {
            if (expectedSize <= 0L || maxBytes <= 0L || expectedSize > maxBytes) {
                return HttpDownloadResult.Failure(
                    UpdateErrorKind.SizeMismatch,
                    "Expected size ($expectedSize) is invalid or exceeds limit ($maxBytes)"
                )
            }
            if (!UpdatePolicy.isValidSha256Hex(expectedSha256)) {
                return HttpDownloadResult.Failure(
                    UpdateErrorKind.MissingChecksum,
                    "Expected SHA-256 checksum is invalid"
                )
            }
            if (contentLength > maxBytes || (contentLength > 0L && contentLength != expectedSize)) {
                return HttpDownloadResult.Failure(
                    UpdateErrorKind.SizeMismatch,
                    "Content-Length ($contentLength) does not match expected size ($expectedSize)"
                )
            }

            val partFile = partFileFor(destinationFile)
            var movedToDestination = false
            try {
                val parentDir = destinationFile.parentFile
                if (parentDir != null && !parentDir.exists() && !parentDir.mkdirs()) {
                    throw DiskWriteException("Failed to create updates directory")
                }
                deleteQuietly(partFile)

                val digest = MessageDigest.getInstance("SHA-256")
                val buffer = ByteArray(DOWNLOAD_BUFFER_BYTES)
                var totalRead = 0L
                var lastProgressPercent = -1
                var lastEmitTimeMs = 0L

                onProgress(0L, expectedSize)

                FileOutputStream(partFile).use { output ->
                    while (true) {
                        if (isCancelled()) {
                            return HttpDownloadResult.Failure(
                                UpdateErrorKind.Cancelled,
                                "Download cancelled by user"
                            )
                        }
                        val read = inputStream.read(buffer)
                        if (read == -1) break
                        if (read == 0) continue

                        if (isCancelled()) {
                            return HttpDownloadResult.Failure(
                                UpdateErrorKind.Cancelled,
                                "Download cancelled by user"
                            )
                        }

                        totalRead += read.toLong()
                        if (totalRead > maxBytes || totalRead > expectedSize) {
                            return HttpDownloadResult.Failure(
                                UpdateErrorKind.SizeMismatch,
                                "Downloaded stream exceeded expected size ($expectedSize)"
                            )
                        }

                        digest.update(buffer, 0, read)
                        try {
                            output.write(buffer, 0, read)
                        } catch (e: IOException) {
                            throw DiskWriteException("Failed writing update temp file", e)
                        }

                        val percent = ((totalRead * 100L) / expectedSize).toInt().coerceIn(0, 100)
                        val nowMs = System.currentTimeMillis()
                        if (percent != lastProgressPercent &&
                            (nowMs - lastEmitTimeMs >= PROGRESS_EMIT_INTERVAL_MS || percent == 100)
                        ) {
                            lastProgressPercent = percent
                            lastEmitTimeMs = nowMs
                            onProgress(totalRead, expectedSize)
                        }
                    }
                    try {
                        output.flush()
                    } catch (e: IOException) {
                        throw DiskWriteException("Failed flushing update temp file", e)
                    }
                }

                if (isCancelled()) {
                    return HttpDownloadResult.Failure(UpdateErrorKind.Cancelled, "Download cancelled by user")
                }

                if (totalRead != expectedSize) {
                    return HttpDownloadResult.Failure(
                        UpdateErrorKind.SizeMismatch,
                        "Downloaded size ($totalRead) does not match expected size ($expectedSize)"
                    )
                }

                val actualSha256 = digest.digest().toHexLower()
                if (!UpdatePolicy.verifySha256ConstantTime(expectedSha256, actualSha256)) {
                    return HttpDownloadResult.Failure(
                        UpdateErrorKind.ChecksumMismatch,
                        "SHA-256 checksum verification failed"
                    )
                }

                if (!moveAtomically(partFile, destinationFile)) {
                    throw DiskWriteException("Failed moving verified APK to destination")
                }
                movedToDestination = true
                return HttpDownloadResult.Success(
                    file = destinationFile,
                    actualBytes = totalRead,
                    actualSha256 = actualSha256
                )
            } catch (e: DiskWriteException) {
                return HttpDownloadResult.Failure(
                    UpdateErrorKind.DiskError,
                    e.message ?: "Disk write failure"
                )
            } catch (e: IOException) {
                return HttpDownloadResult.Failure(
                    classifyException(e),
                    e.message ?: "I/O failure"
                )
            } finally {
                if (!movedToDestination) {
                    deleteQuietly(partFile)
                }
            }
        }

        internal fun classifyException(e: Exception): UpdateErrorKind = when (e) {
            is DiskWriteException -> UpdateErrorKind.DiskError
            is SocketTimeoutException -> UpdateErrorKind.Timeout
            is UnknownHostException,
            is ConnectException,
            is NoRouteToHostException,
            is SSLException -> UpdateErrorKind.Offline
            is SecurityException -> UpdateErrorKind.Offline
            is IOException -> UpdateErrorKind.Offline
            else -> UpdateErrorKind.InvalidResponse
        }

        private fun moveAtomically(source: File, target: File): Boolean {
            if (source.renameTo(target)) return true
            if (target.exists() && !target.delete()) return false
            return source.renameTo(target)
        }

        private fun deleteQuietly(file: File) {
            runCatching {
                if (file.exists()) {
                    file.delete()
                }
            }
        }

        private fun ByteArray.toHexLower(): String {
            val hexChars = "0123456789abcdef"
            val result = CharArray(size * 2)
            for (i in indices) {
                val v = this[i].toInt() and 0xFF
                result[i * 2] = hexChars[v ushr 4]
                result[i * 2 + 1] = hexChars[v and 0x0F]
            }
            return String(result)
        }

        private fun isNetworkConnectedSafely(context: Context): Boolean {
            return try {
                val cm = context.getSystemService(ConnectivityManager::class.java) ?: return true
                val activeNetwork = cm.activeNetwork ?: return false
                val capabilities = cm.getNetworkCapabilities(activeNetwork) ?: return false
                capabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            } catch (_: SecurityException) {
                false
            } catch (_: Exception) {
                true
            }
        }
    }
}
