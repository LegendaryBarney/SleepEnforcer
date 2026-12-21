package com.sleepenforcer.domain.update

/**
 * 更新通道。各通道僅認對應格式之正式版 GitHub Release tag。
 */
enum class UpdateChannel(val tagPrefix: String) {
    WINDOWS("v"),
    ANDROID("android-v")
}

/**
 * 更新流程狀態機狀態（與 Windows / 設計書 §3.6 完全對齊）。
 */
enum class UpdateState {
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    Downloading,
    Verifying,
    ReadyToInstall,
    Applying,
    Error
}

/**
 * 更新錯誤分類（與 Windows / 設計書 §3.7 完全對齊）。
 */
enum class UpdateErrorKind {
    Offline,
    Timeout,
    RateLimited,
    ServerError,
    InvalidResponse,
    MissingChecksum,
    ChecksumMismatch,
    SizeMismatch,
    RedirectBlocked,
    DiskError,
    PermissionDenied,
    Cancelled,
    ApplyFailed
}

/**
 * 語意化版本（major.minor.patch，皆為非負 Int 且防溢位）。
 */
data class SemanticVersion(
    val major: Int,
    val minor: Int,
    val patch: Int
) : Comparable<SemanticVersion> {

    init {
        require(major >= 0) { "major must be non-negative: $major" }
        require(minor >= 0) { "minor must be non-negative: $minor" }
        require(patch >= 0) { "patch must be non-negative: $patch" }
    }

    override fun compareTo(other: SemanticVersion): Int {
        val majorCmp = major.compareTo(other.major)
        if (majorCmp != 0) return majorCmp
        val minorCmp = minor.compareTo(other.minor)
        if (minorCmp != 0) return minorCmp
        return patch.compareTo(other.patch)
    }

    fun toPlainString(): String = "$major.$minor.$patch"

    fun toDisplayTag(channel: UpdateChannel = UpdateChannel.ANDROID): String =
        "${channel.tagPrefix}$major.$minor.$patch"

    override fun toString(): String = toPlainString()

    companion object {
        private val PLAIN_VERSION_REGEX = Regex("^(\\d+)\\.(\\d+)\\.(\\d+)\\z")

        /**
         * 解析純 `major.minor.patch` 版號（不接受 `v` 前綴、prerelease 後綴或整數溢位）。
         */
        fun parse(raw: String?): SemanticVersion? {
            if (raw.isNullOrBlank()) return null
            val trimmed = raw.trim()
            val match = PLAIN_VERSION_REGEX.matchEntire(trimmed) ?: return null
            val major = match.groupValues[1].toIntOrNull() ?: return null
            val minor = match.groupValues[2].toIntOrNull() ?: return null
            val patch = match.groupValues[3].toIntOrNull() ?: return null
            return SemanticVersion(major, minor, patch)
        }
    }
}

/**
 * GitHub Release 單一資產資訊。
 */
data class ReleaseAssetInfo(
    val name: String,
    val browserDownloadUrl: String,
    val size: Long,
    val digest: String? = null
)

/**
 * GitHub Release 資訊。
 */
data class ReleaseInfo(
    val tagName: String,
    val name: String = "",
    val body: String = "",
    val draft: Boolean = false,
    val prerelease: Boolean = false,
    val htmlUrl: String = "",
    val assets: List<ReleaseAssetInfo> = emptyList()
)

/**
 * 篩選後符合通道與安全規則之更新候選版本。
 *
 * - 若第一層（`asset.digest`）已取得 SHA-256，[expectedSha256] 會直接有值且 [needsChecksumDownload] 為 false。
 * - 若第一層缺失且存在有效之 `SHA256SUMS.txt` 資產，[checksumAsset] 會有值供呼叫端下載後呼叫
 *   [UpdatePolicy.finalizeCandidateChecksum] 依序完成第二層與第三層解析。
 * - 若第一層與第二層資產皆不存在，[UpdatePolicy.selectBestCandidate] 會直接完成第三層（Release Notes）解析。
 */
data class UpdateCandidate(
    val channel: UpdateChannel,
    val version: SemanticVersion,
    val tagName: String,
    val releaseTitle: String,
    val releaseNotes: String,
    val summary: String,
    val htmlUrl: String,
    val asset: ReleaseAssetInfo,
    val expectedSha256: String? = null,
    val checksumAsset: ReleaseAssetInfo? = null
) {
    val needsChecksumDownload: Boolean
        get() = expectedSha256 == null && checksumAsset != null
}

/**
 * Android 更新偏好設定（獨立於 SleepSettings，確保 v1.1.0 DataStore 無損升級）。
 */
data class UpdateSettings(
    val autoCheckUpdates: Boolean = true,
    val lastUpdateCheckEpochMs: Long = 0L,
    val skippedUpdateVersion: String = "",
    val snoozedUpdateVersion: String = "",
    val snoozedUntilEpochMs: Long = 0L
) {
    fun sanitized(): UpdateSettings {
        val cleanLastCheck = if (lastUpdateCheckEpochMs >= 0L) lastUpdateCheckEpochMs else 0L
        val cleanSkipped = SemanticVersion.parse(skippedUpdateVersion)?.toPlainString() ?: ""
        val parsedSnoozedVersion = SemanticVersion.parse(snoozedUpdateVersion)?.toPlainString() ?: ""
        val hasValidSnooze = parsedSnoozedVersion.isNotEmpty() && snoozedUntilEpochMs > 0L

        return copy(
            autoCheckUpdates = autoCheckUpdates,
            lastUpdateCheckEpochMs = cleanLastCheck,
            skippedUpdateVersion = cleanSkipped,
            snoozedUpdateVersion = if (hasValidSnooze) parsedSnoozedVersion else "",
            snoozedUntilEpochMs = if (hasValidSnooze) snoozedUntilEpochMs else 0L
        )
    }
}

/**
 * 從 GitHub Releases 清單篩選目標更新候選版本的中間結果。
 */
sealed interface CandidateSelectionResult {
    data object UpToDate : CandidateSelectionResult
    data class Selected(val candidate: UpdateCandidate) : CandidateSelectionResult
    data class Rejected(
        val errorKind: UpdateErrorKind,
        val message: String = UpdatePolicy.friendlyErrorMessage(errorKind)
    ) : CandidateSelectionResult
}

/**
 * 更新檢查最終結果。
 */
sealed interface UpdateCheckResult {
    data object UpToDate : UpdateCheckResult
    data class UpdateAvailable(val candidate: UpdateCandidate) : UpdateCheckResult
    data class Failure(
        val errorKind: UpdateErrorKind,
        val message: String = UpdatePolicy.friendlyErrorMessage(errorKind)
    ) : UpdateCheckResult
}

/**
 * Redirect 驗證結果。
 */
sealed interface RedirectDecision {
    data class Follow(val nextUrl: String, val nextHopCount: Int) : RedirectDecision
    data class Blocked(
        val reason: String,
        val errorKind: UpdateErrorKind = UpdateErrorKind.RedirectBlocked
    ) : RedirectDecision
}

/**
 * GitHub Releases API JSON 解析結果（零未捕捉例外）。
 */
sealed interface ReleaseParseResult {
    data class Success(val releases: List<ReleaseInfo>) : ReleaseParseResult
    data class Failure(val errorKind: UpdateErrorKind, val detail: String) : ReleaseParseResult
}
