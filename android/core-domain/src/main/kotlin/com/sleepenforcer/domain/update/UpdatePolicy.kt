package com.sleepenforcer.domain.update

import java.net.URI
import java.security.MessageDigest
import java.util.Locale

/**
 * 跨平台統一自動更新規則引擎（純 Kotlin，零 Android Framework 依賴）。
 * 所有規則與 Windows 版 `UpdatePolicy.cs` 及 `design.md` §3 100% 對齊。
 */
object UpdatePolicy {
    const val REPOSITORY_OWNER = "LegendaryBarney"
    const val REPOSITORY_NAME = "SleepEnforcer"
    const val RELEASES_API_URL =
        "https://api.github.com/repos/$REPOSITORY_OWNER/$REPOSITORY_NAME/releases?per_page=20"
    const val RELEASES_PAGE_URL =
        "https://github.com/$REPOSITORY_OWNER/$REPOSITORY_NAME/releases"

    const val MAX_REDIRECT_HOPS = 5
    const val STARTUP_CHECK_DELAY_MS = 30_000L
    const val CHECK_INTERVAL_MS = 12L * 60L * 60L * 1000L
    const val SNOOZE_DURATION_MS = 24L * 60L * 60L * 1000L

    const val API_CONNECT_TIMEOUT_MS = 15_000
    const val API_READ_TIMEOUT_MS = 15_000
    const val DOWNLOAD_CONNECT_TIMEOUT_MS = 15_000
    const val DOWNLOAD_READ_TIMEOUT_MS = 30_000

    const val MAX_API_RESPONSE_BYTES = 2L * 1024L * 1024L
    const val MAX_JSON_LENGTH_CHARS = 2 * 1024 * 1024
    const val MAX_JSON_DEPTH = 32
    const val MAX_CHECKSUM_FILE_BYTES = 64L * 1024L
    const val MAX_WINDOWS_EXE_BYTES = 50L * 1024L * 1024L
    const val MAX_ANDROID_APK_BYTES = 150L * 1024L * 1024L

    const val WINDOWS_ASSET_FILE_NAME = "SleepEnforcer.exe"
    const val SHA256_SUMS_FILE_NAME = "SHA256SUMS.txt"
    const val DEFAULT_SUMMARY_MAX_LENGTH = 160
    const val DEFAULT_SUMMARY_MAX_LINES = 4

    val ALLOWED_HOSTS: Set<String> = setOf(
        "api.github.com",
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com"
    )

    val ALLOWED_REDIRECT_STATUS_CODES: Set<Int> = setOf(301, 302, 303, 307, 308)

    private val WINDOWS_TAG_REGEX = Regex("^v(\\d+)\\.(\\d+)\\.(\\d+)\\z")
    private val ANDROID_TAG_REGEX = Regex("^android-v(\\d+)\\.(\\d+)\\.(\\d+)\\z")
    private val DIGEST_REGEX = Regex("^sha256:([0-9a-fA-F]{64})\\z")
    private val CHECKSUM_LINE_REGEX = Regex("^([0-9a-fA-F]{64})\\s+\\*?(.+)\\z")
    private val HEX_64_REGEX = Regex("\\b([0-9a-fA-F]{64})\\b")

    private val HTML_COMMENT_REGEX = Regex("<!--.*?-->", RegexOption.DOT_MATCHES_ALL)
    private val CODE_FENCE_REGEX = Regex("```.*?```", RegexOption.DOT_MATCHES_ALL)
    private val MARKDOWN_IMAGE_REGEX = Regex("!\\[([^\\]]*)\\]\\([^)]*\\)")
    private val MARKDOWN_LINK_REGEX = Regex("\\[([^\\]]+)\\]\\([^)]*\\)")
    private val MARKDOWN_HEADING_PREFIX_REGEX = Regex("^#{1,6}\\s+")
    private val MARKDOWN_QUOTE_PREFIX_REGEX = Regex("^>\\s?")
    private val MARKDOWN_LIST_PREFIX_REGEX = Regex("^(?:[-*+]|\\d+\\.)\\s+")
    private val MARKDOWN_HORIZONTAL_RULE_REGEX = Regex("^\\s*(?:[-*_]\\s*){3,}\\z")
    private val MARKDOWN_TABLE_SEPARATOR_REGEX = Regex("^\\|?[\\s:|-]+\\|?\\z")
    private val PURE_HASH_LINE_REGEX = Regex("^(?:sha-?256\\s*[:：]?\\s*)?[0-9a-fA-F]{64}\\z", RegexOption.IGNORE_CASE)
    private val INLINE_CODE_REGEX = Regex("`([^`]*)`")
    private val BOLD_ASTERISK_REGEX = Regex("\\*\\*(.+?)\\*\\*")
    private val BOLD_UNDERSCORE_REGEX = Regex("__(.+?)__")
    private val STRIKE_REGEX = Regex("~~(.+?)~~")
    private val ITALIC_ASTERISK_REGEX = Regex("(?<!\\*)\\*([^*\\s][^*]*?)\\*(?!\\*)")
    private val MULTI_SPACE_REGEX = Regex("[\\t ]{2,}")

    fun userAgent(channel: UpdateChannel, currentVersion: SemanticVersion): String =
        when (channel) {
            UpdateChannel.WINDOWS -> "SleepEnforcer/${currentVersion.toPlainString()}"
            UpdateChannel.ANDROID -> "SleepEnforcer-Android/${currentVersion.toPlainString()}"
        }

    fun maxAssetBytes(channel: UpdateChannel): Long =
        when (channel) {
            UpdateChannel.WINDOWS -> MAX_WINDOWS_EXE_BYTES
            UpdateChannel.ANDROID -> MAX_ANDROID_APK_BYTES
        }

    /**
     * 依通道精確解析穩定版 GitHub Release Tag（區分大小寫、拒絕前綴／後綴／換行與溢位）。
     */
    fun parseReleaseTag(tagName: String?, channel: UpdateChannel): SemanticVersion? {
        if (tagName.isNullOrEmpty()) return null
        val regex = when (channel) {
            UpdateChannel.WINDOWS -> WINDOWS_TAG_REGEX
            UpdateChannel.ANDROID -> ANDROID_TAG_REGEX
        }
        val match = regex.matchEntire(tagName) ?: return null
        val major = match.groupValues[1].toIntOrNull() ?: return null
        val minor = match.groupValues[2].toIntOrNull() ?: return null
        val patch = match.groupValues[3].toIntOrNull() ?: return null
        return SemanticVersion(major, minor, patch)
    }

    fun isNewerVersion(remote: SemanticVersion, current: SemanticVersion): Boolean =
        remote > current

    /**
     * 驗證 URL 是否嚴格符合 HTTPS 四網域精確白名單（無 userInfo、預設埠 443、無反斜線或控制字元）。
     */
    fun isAllowedHttpsUrl(rawUrl: String?): Boolean {
        if (rawUrl.isNullOrBlank()) return false
        if (rawUrl != rawUrl.trim()) return false
        if (containsControlOrBackslash(rawUrl)) return false

        val uri = try {
            URI(rawUrl)
        } catch (_: Exception) {
            return false
        }

        val scheme = uri.scheme ?: return false
        if (!scheme.equals("https", ignoreCase = true)) return false

        // 同時檢查 rawUserInfo / userInfo / rawAuthority，防禦 `https://@api.github.com` 與 parser differential
        if (uri.rawUserInfo != null || uri.userInfo != null) return false
        val rawAuthority = uri.rawAuthority ?: return false
        if (rawAuthority.contains('@')) return false

        val port = uri.port
        if (port != -1 && port != 443) return false

        val host = uri.host?.lowercase(Locale.ROOT) ?: return false
        return host in ALLOWED_HOSTS
    }

    fun isAllowedRedirectStatus(statusCode: Int): Boolean =
        statusCode in ALLOWED_REDIRECT_STATUS_CODES

    /**
     * 手動逐跳 Redirect 安全驗證。
     * @param hopCount 目前已完成的跳轉次數（0-based；允許最多 [MAX_REDIRECT_HOPS] 次跳轉）。
     */
    fun resolveAndValidateRedirect(
        currentUrl: String,
        statusCode: Int,
        locationHeader: String?,
        hopCount: Int
    ): RedirectDecision {
        if (!isAllowedRedirectStatus(statusCode)) {
            return RedirectDecision.Blocked("Unsupported redirect status code: $statusCode")
        }
        if (hopCount < 0 || hopCount >= MAX_REDIRECT_HOPS) {
            return RedirectDecision.Blocked("Redirect hop limit exceeded ($MAX_REDIRECT_HOPS)")
        }
        if (!isAllowedHttpsUrl(currentUrl)) {
            return RedirectDecision.Blocked("Current URL is outside the HTTPS allowlist")
        }
        if (locationHeader.isNullOrBlank()) {
            return RedirectDecision.Blocked("Redirect Location header is missing or blank")
        }
        val cleanLocation = locationHeader.trim()
        if (containsControlOrBackslash(cleanLocation)) {
            return RedirectDecision.Blocked("Redirect Location contains forbidden characters")
        }

        val resolvedUrl = try {
            URI(currentUrl).resolve(cleanLocation).toASCIIString()
        } catch (_: Exception) {
            return RedirectDecision.Blocked("Redirect Location could not be resolved as a valid URI")
        }

        if (!isAllowedHttpsUrl(resolvedUrl)) {
            return RedirectDecision.Blocked("Redirect target is outside the HTTPS allowlist")
        }

        return RedirectDecision.Follow(nextUrl = resolvedUrl, nextHopCount = hopCount + 1)
    }

    /**
     * 依平台通道規則匹配目標安裝資產。
     * - Windows：精確匹配 `SleepEnforcer.exe`（忽略大小寫）。
     * - Android：優先精確匹配 `SleepEnforcer-Android-v<major>.<minor>.<patch>.apk`（忽略大小寫）；
     *   否則僅在 `.apk` 結尾資產**恰為 1 個**時採用。
     */
    fun findTargetAsset(
        release: ReleaseInfo,
        version: SemanticVersion,
        channel: UpdateChannel
    ): ReleaseAssetInfo? {
        return when (channel) {
            UpdateChannel.WINDOWS ->
                release.assets.firstOrNull { it.name.equals(WINDOWS_ASSET_FILE_NAME, ignoreCase = true) }

            UpdateChannel.ANDROID -> {
                val expectedName = "SleepEnforcer-Android-v${version.toPlainString()}.apk"
                val exact = release.assets.firstOrNull { it.name.equals(expectedName, ignoreCase = true) }
                if (exact != null) return exact
                val apkAssets = release.assets.filter { it.name.endsWith(".apk", ignoreCase = true) }
                if (apkAssets.size == 1) apkAssets.single() else null
            }
        }
    }

    /**
     * 尋找同 Release 內通過 HTTPS 白名單且大小未超標之 `SHA256SUMS.txt` 資產。
     */
    fun findChecksumAsset(release: ReleaseInfo): ReleaseAssetInfo? {
        val asset = release.assets.firstOrNull {
            it.name.equals(SHA256_SUMS_FILE_NAME, ignoreCase = true)
        } ?: return null
        if (!isAllowedHttpsUrl(asset.browserDownloadUrl)) return null
        if (asset.size < 0L || asset.size > MAX_CHECKSUM_FILE_BYTES) return null
        return asset
    }

    /**
     * 從 Releases 清單選出最高版本之合格候選更新。
     * - 自動忽略 draft、prerelease、他平台 tag、同版／舊版、資產缺失或歧義之 Release。
     * - 最高合格版本若 URL 非白名單或大小異常，安全拒絕（不靜默放行亦不降版繞過）。
     */
    fun selectBestCandidate(
        releases: List<ReleaseInfo>,
        currentVersion: SemanticVersion,
        channel: UpdateChannel
    ): CandidateSelectionResult {
        val eligible = releases.mapNotNull { release ->
            if (release.draft || release.prerelease) return@mapNotNull null
            val version = parseReleaseTag(release.tagName, channel) ?: return@mapNotNull null
            if (!isNewerVersion(version, currentVersion)) return@mapNotNull null
            val asset = findTargetAsset(release, version, channel) ?: return@mapNotNull null
            version to (release to asset)
        }.sortedByDescending { it.first }

        if (eligible.isEmpty()) {
            return CandidateSelectionResult.UpToDate
        }

        val (bestVersion, releaseAndAsset) = eligible.first()
        val (release, asset) = releaseAndAsset

        if (!isAllowedHttpsUrl(asset.browserDownloadUrl)) {
            return CandidateSelectionResult.Rejected(UpdateErrorKind.RedirectBlocked)
        }
        val maxBytes = maxAssetBytes(channel)
        if (asset.size <= 0L || asset.size > maxBytes) {
            return CandidateSelectionResult.Rejected(UpdateErrorKind.SizeMismatch)
        }

        val layer1Sha256 = parseAssetDigest(asset.digest)
        val checksumAsset = if (layer1Sha256 == null) findChecksumAsset(release) else null
        // 僅在無需下載 SHA256SUMS.txt（第二層不存在）時立即套用第三層；否則保留待呼叫端取得檔案後按優先序決定
        val resolvedSha256 = layer1Sha256 ?: if (checksumAsset == null) {
            parseSha256FromReleaseBody(release.body, asset.name)
        } else {
            null
        }

        val safeHtmlUrl = if (isAllowedHttpsUrl(release.htmlUrl)) {
            release.htmlUrl
        } else {
            RELEASES_PAGE_URL
        }

        val candidate = UpdateCandidate(
            channel = channel,
            version = bestVersion,
            tagName = release.tagName,
            releaseTitle = release.name.trim().ifEmpty { release.tagName },
            releaseNotes = release.body,
            summary = extractReleaseSummary(release.body),
            htmlUrl = safeHtmlUrl,
            asset = asset,
            expectedSha256 = resolvedSha256,
            checksumAsset = checksumAsset
        )
        return CandidateSelectionResult.Selected(candidate)
    }

    /**
     * 完成候選版本之三層 SHA-256 校驗值確認；若三層皆無有效雜湊，回傳 [UpdateErrorKind.MissingChecksum]。
     */
    fun finalizeCandidateChecksum(
        candidate: UpdateCandidate,
        sha256SumsContent: String? = null
    ): UpdateCheckResult {
        val resolved = resolveExpectedSha256(candidate, sha256SumsContent)
            ?: return UpdateCheckResult.Failure(UpdateErrorKind.MissingChecksum)
        return UpdateCheckResult.UpdateAvailable(candidate.copy(expectedSha256 = resolved))
    }

    /**
     * 三層 SHA-256 解析（嚴格優先序）：
     * 1. `asset.digest`（`sha256:<64hex>`）
     * 2. `SHA256SUMS.txt` 內容精確檔名映射
     * 3. `release.body` 同行／相鄰行關聯，或全文唯一 64-hex（多雜湊無關聯一律回傳 null）
     */
    fun resolveExpectedSha256(
        candidate: UpdateCandidate,
        sha256SumsContent: String? = null
    ): String? = resolveExpectedSha256(
        asset = candidate.asset,
        releaseBody = candidate.releaseNotes,
        sha256SumsContent = sha256SumsContent
    )

    fun resolveExpectedSha256(
        asset: ReleaseAssetInfo,
        releaseBody: String?,
        sha256SumsContent: String? = null
    ): String? {
        parseAssetDigest(asset.digest)?.let { return it }
        parseSha256Sums(sha256SumsContent, asset.name)?.let { return it }
        return parseSha256FromReleaseBody(releaseBody, asset.name)
    }

    /**
     * 第一層：解析 GitHub API asset `digest` 欄位（`^sha256:([0-9a-fA-F]{64})$`）。
     */
    fun parseAssetDigest(digest: String?): String? {
        if (digest.isNullOrBlank()) return null
        val match = DIGEST_REGEX.matchEntire(digest.trim()) ?: return null
        return match.groupValues[1].lowercase(Locale.ROOT)
    }

    /**
     * 第二層：解析 GNU `SHA256SUMS.txt`，支援 `*` 二進位標記與 `./` 前導路徑。
     * 若同一檔名出現多個互相衝突的雜湊值，採 fail-closed 回傳 null。
     */
    fun parseSha256Sums(content: String?, targetAssetName: String): String? {
        if (content.isNullOrBlank() || targetAssetName.isBlank()) return null
        val normalizedTarget = targetAssetName.trim()
        val matches = LinkedHashSet<String>()

        val lines = normalizeLineEndings(content).split('\n')
        for (rawLine in lines) {
            val line = rawLine.trim()
            if (line.isEmpty() || line.startsWith("#")) continue
            val match = CHECKSUM_LINE_REGEX.matchEntire(line) ?: continue
            val hash = match.groupValues[1].lowercase(Locale.ROOT)
            var fileName = match.groupValues[2].trim()
            while (fileName.startsWith("./")) {
                fileName = fileName.substring(2)
            }
            if (fileName.equals(normalizedTarget, ignoreCase = true)) {
                matches.add(hash)
            }
        }
        return if (matches.size == 1) matches.first() else null
    }

    /**
     * 第三層：解析 Release Notes (`body`) 內標註之 SHA-256。
     * - 優先匹配同行同時包含目標檔名與 64 位 hex（若歧義則回傳 null）。
     * - 次之匹配相鄰一行（`i-1` / `i+1`）的 64 位 hex，但忽略明確屬於其他 `.exe`/`.apk` 資產之鄰行；若歧義則回傳 null。
     * - 最後僅在全文去重後恰有唯一 1 個 64 位 hex 時採用。
     */
    fun parseSha256FromReleaseBody(body: String?, targetAssetName: String): String? {
        if (body.isNullOrBlank() || targetAssetName.isBlank()) return null
        val target = targetAssetName.trim()
        val lines = normalizeLineEndings(body).split('\n')

        val sameLineMatches = LinkedHashSet<String>()
        val targetLineIndices = ArrayList<Int>()
        for (i in lines.indices) {
            val line = lines[i]
            if (line.contains(target, ignoreCase = true)) {
                targetLineIndices.add(i)
                extractHex64(line, sameLineMatches)
            }
        }
        if (sameLineMatches.size == 1) return sameLineMatches.first()
        if (sameLineMatches.size > 1) return null

        if (targetLineIndices.isNotEmpty()) {
            val adjacentMatches = LinkedHashSet<String>()
            val otherExt = when {
                target.endsWith(".apk", ignoreCase = true) -> ".exe"
                target.endsWith(".exe", ignoreCase = true) -> ".apk"
                else -> null
            }
            for (idx in targetLineIndices) {
                for (neighborIdx in intArrayOf(idx - 1, idx + 1)) {
                    if (neighborIdx !in lines.indices) continue
                    val neighbor = lines[neighborIdx]
                    if (neighbor.contains(target, ignoreCase = true)) continue
                    if (otherExt != null && neighbor.contains(otherExt, ignoreCase = true)) continue
                    extractHex64(neighbor, adjacentMatches)
                }
            }
            if (adjacentMatches.size == 1) return adjacentMatches.first()
            if (adjacentMatches.size > 1) return null
        }

        val allMatches = LinkedHashSet<String>()
        for (line in lines) {
            extractHex64(line, allMatches)
        }
        return if (allMatches.size == 1) allMatches.first() else null
    }

    fun isValidSha256Hex(hex: String?): Boolean {
        if (hex == null || hex.length != 64) return false
        return hex.all { it in '0'..'9' || it in 'a'..'f' || it in 'A'..'F' }
    }

    /**
     * 使用標準常數時間比較（`MessageDigest.isEqual`）比對兩組 64 位十六進位 SHA-256（忽略大小寫）。
     */
    fun verifySha256ConstantTime(expectedHex: String?, actualHex: String?): Boolean {
        val expected = expectedHex?.trim()?.lowercase(Locale.ROOT) ?: return false
        val actual = actualHex?.trim()?.lowercase(Locale.ROOT) ?: return false
        if (!isValidSha256Hex(expected) || !isValidSha256Hex(actual)) return false
        return MessageDigest.isEqual(
            expected.toByteArray(Charsets.US_ASCII),
            actual.toByteArray(Charsets.US_ASCII)
        )
    }

    /**
     * 判斷背景自動檢查是否到期（含時鐘回撥防呆）。
     */
    fun isCheckDue(settings: UpdateSettings, nowEpochMs: Long): Boolean {
        val clean = settings.sanitized()
        if (!clean.autoCheckUpdates) return false
        if (clean.lastUpdateCheckEpochMs <= 0L) return true
        if (nowEpochMs < clean.lastUpdateCheckEpochMs) return true
        return (nowEpochMs - clean.lastUpdateCheckEpochMs) >= CHECK_INTERVAL_MS
    }

    fun isVersionSkipped(settings: UpdateSettings, remoteVersion: SemanticVersion): Boolean {
        val clean = settings.sanitized()
        val skipped = SemanticVersion.parse(clean.skippedUpdateVersion) ?: return false
        return skipped == remoteVersion
    }

    /**
     * 判斷該版本是否處於「稍後提醒」24 小時冷卻期（綁定目標版號，並防禦時鐘大幅回撥）。
     */
    fun isVersionSnoozed(
        settings: UpdateSettings,
        remoteVersion: SemanticVersion,
        nowEpochMs: Long
    ): Boolean {
        val clean = settings.sanitized()
        val snoozed = SemanticVersion.parse(clean.snoozedUpdateVersion) ?: return false
        if (snoozed != remoteVersion) return false
        if (clean.snoozedUntilEpochMs <= 0L) return false
        if (nowEpochMs >= clean.snoozedUntilEpochMs) return false
        // 若剩餘冷卻超過 24 小時，代表系統時鐘曾回撥，視為過期避免無限靜默
        return (clean.snoozedUntilEpochMs - nowEpochMs) <= SNOOZE_DURATION_MS
    }

    /**
     * 判斷是否應主動彈出更新提醒。
     * - 鎖屏／霸屏期間一律回傳 false。
     * - 手動檢查（非鎖屏）不受略過與稍後冷卻限制。
     */
    fun shouldShowProactiveReminder(
        settings: UpdateSettings,
        remoteVersion: SemanticVersion,
        nowEpochMs: Long,
        isLocked: Boolean,
        isManualCheck: Boolean = false
    ): Boolean {
        if (isLocked) return false
        if (isManualCheck) return true
        if (isVersionSkipped(settings, remoteVersion)) return false
        if (isVersionSnoozed(settings, remoteVersion, nowEpochMs)) return false
        return true
    }

    fun withSnooze(
        settings: UpdateSettings,
        targetVersion: SemanticVersion,
        nowEpochMs: Long
    ): UpdateSettings {
        val base = nowEpochMs.coerceAtLeast(0L)
        return settings.sanitized().copy(
            snoozedUpdateVersion = targetVersion.toPlainString(),
            snoozedUntilEpochMs = base + SNOOZE_DURATION_MS
        )
    }

    fun withSkip(
        settings: UpdateSettings,
        targetVersion: SemanticVersion
    ): UpdateSettings = settings.sanitized().copy(
        skippedUpdateVersion = targetVersion.toPlainString()
    )

    /**
     * 將 HTTP 非 2xx 狀態碼映射至統一錯誤分類（2xx 回傳 null）。
     */
    fun classifyHttpStatus(
        statusCode: Int,
        rateLimitRemainingHeader: String? = null
    ): UpdateErrorKind? = when {
        statusCode in 200..299 -> null
        statusCode == 429 -> UpdateErrorKind.RateLimited
        statusCode == 403 -> {
            if (rateLimitRemainingHeader?.trim() == "0") {
                UpdateErrorKind.RateLimited
            } else {
                UpdateErrorKind.RateLimited
            }
        }
        statusCode in 500..599 -> UpdateErrorKind.ServerError
        else -> UpdateErrorKind.InvalidResponse
    }

    /**
     * 錯誤分類對應友善繁體中文訊息（與 `design.md` §3.7 一字不差）。
     */
    fun friendlyErrorMessage(errorKind: UpdateErrorKind): String = when (errorKind) {
        UpdateErrorKind.Offline ->
            "目前無法連線至更新伺服器，請確認網路後再試"
        UpdateErrorKind.Timeout ->
            "連線更新伺服器逾時，請稍後再試"
        UpdateErrorKind.RateLimited ->
            "更新查詢次數已達暫時上限，請稍後再試"
        UpdateErrorKind.ServerError ->
            "更新伺服器目前暫時忙碌，請稍後再試"
        UpdateErrorKind.InvalidResponse ->
            "收到的版本資訊格式異常，請稍後再試"
        UpdateErrorKind.MissingChecksum ->
            "此版本未提供完整的安全校驗碼，為確保安全已取消自動安裝，請改由網頁查看"
        UpdateErrorKind.ChecksumMismatch ->
            "下載檔案安全校驗失敗，已自動刪除暫存檔，請重新下載或改由網頁查看"
        UpdateErrorKind.SizeMismatch ->
            "下載檔案大小異常或已損毀，已自動刪除，請稍後再試"
        UpdateErrorKind.RedirectBlocked ->
            "已攔截不安全的重新導向來源，更新已中止"
        UpdateErrorKind.DiskError ->
            "無法儲存更新檔案，請確認剩餘儲存空間後再試"
        UpdateErrorKind.PermissionDenied ->
            "沒有足夠權限覆蓋目前程式目錄，原程式已保留；請開啟下載資料夾手動替換或以管理員權限重試"
        UpdateErrorKind.Cancelled ->
            "已取消更新下載"
        UpdateErrorKind.ApplyFailed ->
            "套用更新失敗，已保留並恢復原本版本；請稍後再試或改由下載資料夾手動替換"
    }

    /**
     * 清理 Release Notes Markdown 為適合手機卡片與通知顯示的精簡純文字：
     * - 去除 HTML 註解、程式碼區塊、Markdown 符號、連結網址、純雜湊行、表格分隔線
     * - 去除非 BMP Emoji（supplementary code points）與控制字元／零寬字元／Variation Selectors
     * - 限制最多 [maxLines] 行且總長度不超過 [maxLength] 字元
     */
    fun extractReleaseSummary(
        markdown: String?,
        maxLength: Int = DEFAULT_SUMMARY_MAX_LENGTH,
        maxLines: Int = DEFAULT_SUMMARY_MAX_LINES
    ): String {
        if (markdown.isNullOrBlank() || maxLength <= 0 || maxLines <= 0) return ""

        var text = normalizeLineEndings(markdown)
        text = HTML_COMMENT_REGEX.replace(text, " ")
        text = CODE_FENCE_REGEX.replace(text, " ")

        val cleanedLines = ArrayList<String>(maxLines)
        var truncated = false
        for (rawLine in text.split('\n')) {
            var line = rawLine.trim()
            if (line.isEmpty()) continue
            if (MARKDOWN_HORIZONTAL_RULE_REGEX.matches(line)) continue
            if (MARKDOWN_TABLE_SEPARATOR_REGEX.matches(line) && line.contains('-')) continue
            if (PURE_HASH_LINE_REGEX.matches(line)) continue

            line = MARKDOWN_IMAGE_REGEX.replace(line, "$1")
            line = MARKDOWN_LINK_REGEX.replace(line, "$1")
            line = MARKDOWN_HEADING_PREFIX_REGEX.replace(line, "")
            line = MARKDOWN_QUOTE_PREFIX_REGEX.replace(line, "")
            line = MARKDOWN_LIST_PREFIX_REGEX.replace(line, "")
            line = INLINE_CODE_REGEX.replace(line, "$1")
            line = BOLD_ASTERISK_REGEX.replace(line, "$1")
            line = BOLD_UNDERSCORE_REGEX.replace(line, "$1")
            line = STRIKE_REGEX.replace(line, "$1")
            line = ITALIC_ASTERISK_REGEX.replace(line, "$1")
            line = stripUnsafeChars(line)
            line = MULTI_SPACE_REGEX.replace(line, " ").trim()

            if (line.isEmpty() || PURE_HASH_LINE_REGEX.matches(line)) continue

            if (cleanedLines.size >= maxLines) {
                truncated = true
                break
            }
            cleanedLines.add(line)
        }

        if (cleanedLines.isEmpty()) return ""
        val joined = cleanedLines.joinToString("\n")
        if (joined.length <= maxLength) {
            return if (truncated) {
                appendEllipsis(joined, maxLength)
            } else {
                joined
            }
        }
        return if (maxLength == 1) {
            "…"
        } else {
            joined.substring(0, maxLength - 1).trimEnd() + "…"
        }
    }

    private fun appendEllipsis(text: String, maxLength: Int): String {
        if (maxLength <= 0) return ""
        if (maxLength == 1) return "…"
        return if (text.length + 1 <= maxLength) {
            text + "…"
        } else {
            text.substring(0, maxLength - 1).trimEnd() + "…"
        }
    }

    private fun stripUnsafeChars(input: String): String {
        val sb = StringBuilder(input.length)
        var i = 0
        while (i < input.length) {
            val cp = input.codePointAt(i)
            val charCount = Character.charCount(cp)
            val isSupplementary = cp > 0xFFFF
            val isLoneSurrogate = cp in 0xD800..0xDFFF
            val isControl = cp < 0x20 || cp in 0x7F..0x9F
            val isFormatOrSelector =
                cp == 0x200B || cp == 0x200C || cp == 0x200D ||
                    cp == 0xFE0E || cp == 0xFE0F || cp == 0xFEFF
            if (!isSupplementary && !isLoneSurrogate && !isControl && !isFormatOrSelector) {
                sb.appendCodePoint(cp)
            }
            i += charCount
        }
        return sb.toString()
    }

    private fun extractHex64(line: String, out: MutableSet<String>) {
        for (match in HEX_64_REGEX.findAll(line)) {
            out.add(match.groupValues[1].lowercase(Locale.ROOT))
        }
    }

    private fun normalizeLineEndings(input: String): String =
        input.replace("\r\n", "\n").replace('\r', '\n')

    private fun containsControlOrBackslash(input: String): Boolean {
        for (ch in input) {
            val code = ch.code
            if (code <= 0x1F || code == 0x7F || ch == '\\') return true
        }
        return false
    }
}
