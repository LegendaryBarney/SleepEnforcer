using System;
using System.Globalization;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace SleepEnforcer
{
    public enum UpdateChannel
    {
        Windows = 0,
        Android = 1
    }

    public enum UpdateState
    {
        Idle = 0,
        Checking = 1,
        UpToDate = 2,
        UpdateAvailable = 3,
        Downloading = 4,
        Verifying = 5,
        ReadyToInstall = 6,
        Applying = 7,
        Error = 8
    }

    public enum UpdateErrorKind
    {
        None = 0,
        Offline = 1,
        Timeout = 2,
        RateLimited = 3,
        ServerError = 4,
        InvalidResponse = 5,
        MissingChecksum = 6,
        ChecksumMismatch = 7,
        SizeMismatch = 8,
        RedirectBlocked = 9,
        DiskError = 10,
        PermissionDenied = 11,
        Cancelled = 12,
        ApplyFailed = 13
    }

    public sealed class SemanticVersion : IComparable<SemanticVersion>, IEquatable<SemanticVersion>
    {
        private static readonly Regex StrictVersionRegex = new Regex(
            @"\A([0-9]+)\.([0-9]+)\.([0-9]+)\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public int Major { get; private set; }
        public int Minor { get; private set; }
        public int Patch { get; private set; }

        public SemanticVersion(int major, int minor, int patch)
        {
            if (major < 0) throw new ArgumentOutOfRangeException("major");
            if (minor < 0) throw new ArgumentOutOfRangeException("minor");
            if (patch < 0) throw new ArgumentOutOfRangeException("patch");

            Major = major;
            Minor = minor;
            Patch = patch;
        }

        public static bool TryParse(string text, out SemanticVersion version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string trimmed = text.Trim();
            Match match = StrictVersionRegex.Match(trimmed);
            if (!match.Success)
            {
                return false;
            }

            int major;
            int minor;
            int patch;
            if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out major) ||
                !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out minor) ||
                !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out patch))
            {
                return false;
            }

            version = new SemanticVersion(major, minor, patch);
            return true;
        }

        public int CompareTo(SemanticVersion other)
        {
            if (other == null) return 1;
            int c = Major.CompareTo(other.Major);
            if (c != 0) return c;
            c = Minor.CompareTo(other.Minor);
            if (c != 0) return c;
            return Patch.CompareTo(other.Patch);
        }

        public bool Equals(SemanticVersion other)
        {
            if (other == null) return false;
            return Major == other.Major && Minor == other.Minor && Patch == other.Patch;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as SemanticVersion);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + Major;
                hash = hash * 31 + Minor;
                hash = hash * 31 + Patch;
                return hash;
            }
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}", Major, Minor, Patch);
        }

        public string ToDisplayTag(UpdateChannel channel)
        {
            return channel == UpdateChannel.Android
                ? "android-v" + ToString()
                : "v" + ToString();
        }

        public static bool operator ==(SemanticVersion left, SemanticVersion right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (ReferenceEquals(left, null) || ReferenceEquals(right, null)) return false;
            return left.Equals(right);
        }

        public static bool operator !=(SemanticVersion left, SemanticVersion right)
        {
            return !(left == right);
        }

        public static bool operator <(SemanticVersion left, SemanticVersion right)
        {
            if (ReferenceEquals(left, null)) return !ReferenceEquals(right, null);
            return left.CompareTo(right) < 0;
        }

        public static bool operator >(SemanticVersion left, SemanticVersion right)
        {
            if (ReferenceEquals(left, null)) return false;
            return left.CompareTo(right) > 0;
        }

        public static bool operator <=(SemanticVersion left, SemanticVersion right)
        {
            return !(left > right);
        }

        public static bool operator >=(SemanticVersion left, SemanticVersion right)
        {
            return !(left < right);
        }
    }

    [DataContract]
    public sealed class GitHubReleaseDto
    {
        [DataMember(Name = "tag_name")]
        public string TagName { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "body")]
        public string Body { get; set; }

        [DataMember(Name = "html_url")]
        public string HtmlUrl { get; set; }

        [DataMember(Name = "draft")]
        public bool Draft { get; set; }

        [DataMember(Name = "prerelease")]
        public bool Prerelease { get; set; }

        [DataMember(Name = "published_at")]
        public string PublishedAt { get; set; }

        [DataMember(Name = "assets")]
        public GitHubAssetDto[] Assets { get; set; }
    }

    [DataContract]
    public sealed class GitHubAssetDto
    {
        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "size")]
        public long Size { get; set; }

        [DataMember(Name = "browser_download_url")]
        public string BrowserDownloadUrl { get; set; }

        [DataMember(Name = "digest")]
        public string Digest { get; set; }

        [DataMember(Name = "content_type")]
        public string ContentType { get; set; }
    }

    public sealed class UpdateCandidate
    {
        public UpdateChannel Channel { get; private set; }
        public SemanticVersion Version { get; private set; }
        public string TagName { get; private set; }
        public string ReleaseName { get; private set; }
        public string ReleasePageUrl { get; private set; }
        public string ReleaseNotesRaw { get; private set; }
        public string ReleaseSummary { get; private set; }
        public string AssetName { get; private set; }
        public string AssetDownloadUrl { get; private set; }
        public long ExpectedSize { get; private set; }
        public string ExpectedSha256 { get; private set; }
        public string ChecksumAssetUrl { get; private set; }
        public string ChecksumSource { get; private set; }
        public string PublishedAt { get; private set; }

        public UpdateCandidate(
            UpdateChannel channel,
            SemanticVersion version,
            string tagName,
            string releaseName,
            string releasePageUrl,
            string releaseNotesRaw,
            string releaseSummary,
            string assetName,
            string assetDownloadUrl,
            long expectedSize,
            string expectedSha256,
            string checksumAssetUrl,
            string checksumSource,
            string publishedAt)
        {
            Channel = channel;
            Version = version;
            TagName = tagName ?? "";
            ReleaseName = releaseName ?? "";
            ReleasePageUrl = releasePageUrl ?? "";
            ReleaseNotesRaw = releaseNotesRaw ?? "";
            ReleaseSummary = releaseSummary ?? "";
            AssetName = assetName ?? "";
            AssetDownloadUrl = assetDownloadUrl ?? "";
            ExpectedSize = expectedSize;
            ExpectedSha256 = expectedSha256 ?? "";
            ChecksumAssetUrl = checksumAssetUrl ?? "";
            ChecksumSource = checksumSource ?? "";
            PublishedAt = publishedAt ?? "";
        }

        public UpdateCandidate WithChecksum(string sha256Lower, string source)
        {
            return new UpdateCandidate(
                Channel,
                Version,
                TagName,
                ReleaseName,
                ReleasePageUrl,
                ReleaseNotesRaw,
                ReleaseSummary,
                AssetName,
                AssetDownloadUrl,
                ExpectedSize,
                sha256Lower,
                ChecksumAssetUrl,
                source,
                PublishedAt);
        }
    }

    public sealed class UpdateCheckResult
    {
        public bool HasUpdate { get; private set; }
        public UpdateCandidate Candidate { get; private set; }
        public UpdateErrorKind ErrorKind { get; private set; }
        public string ErrorMessage { get; private set; }
        public string FallbackReleaseUrl { get; private set; }

        private UpdateCheckResult(
            bool hasUpdate,
            UpdateCandidate candidate,
            UpdateErrorKind errorKind,
            string errorMessage,
            string fallbackReleaseUrl)
        {
            HasUpdate = hasUpdate;
            Candidate = candidate;
            ErrorKind = errorKind;
            ErrorMessage = errorMessage ?? "";
            FallbackReleaseUrl = fallbackReleaseUrl ?? "";
        }

        public static UpdateCheckResult UpToDate()
        {
            return new UpdateCheckResult(false, null, UpdateErrorKind.None, "", "");
        }

        public static UpdateCheckResult Available(UpdateCandidate candidate)
        {
            string fallback = candidate != null ? candidate.ReleasePageUrl : "";
            return new UpdateCheckResult(true, candidate, UpdateErrorKind.None, "", fallback);
        }

        public static UpdateCheckResult Failed(UpdateErrorKind errorKind, string errorMessage, string fallbackReleaseUrl)
        {
            return new UpdateCheckResult(false, null, errorKind, errorMessage, fallbackReleaseUrl);
        }
    }

    public sealed class UpdateStatusSnapshot
    {
        public UpdateState State { get; private set; }
        public string CurrentVersion { get; private set; }
        public UpdateCandidate Candidate { get; private set; }
        public string StatusMessage { get; private set; }
        public UpdateErrorKind ErrorKind { get; private set; }
        public string ErrorMessage { get; private set; }
        public long BytesReceived { get; private set; }
        public long TotalBytes { get; private set; }
        public int ProgressPercent { get; private set; }
        public string VerifiedFilePath { get; private set; }
        public string FallbackReleaseUrl { get; private set; }
        public bool IsBackgroundCheck { get; private set; }
        public bool ShouldPromptBanner { get; private set; }
        public string LastCheckedUtc { get; private set; }

        public UpdateStatusSnapshot(
            UpdateState state,
            string currentVersion,
            UpdateCandidate candidate,
            string statusMessage,
            UpdateErrorKind errorKind,
            string errorMessage,
            long bytesReceived,
            long totalBytes,
            int progressPercent,
            string verifiedFilePath,
            string fallbackReleaseUrl,
            bool isBackgroundCheck,
            bool shouldPromptBanner,
            string lastCheckedUtc)
        {
            State = state;
            CurrentVersion = currentVersion ?? "";
            Candidate = candidate;
            StatusMessage = statusMessage ?? "";
            ErrorKind = errorKind;
            ErrorMessage = errorMessage ?? "";
            BytesReceived = bytesReceived;
            TotalBytes = totalBytes;
            ProgressPercent = progressPercent;
            VerifiedFilePath = verifiedFilePath ?? "";
            FallbackReleaseUrl = fallbackReleaseUrl ?? "";
            IsBackgroundCheck = isBackgroundCheck;
            ShouldPromptBanner = shouldPromptBanner;
            LastCheckedUtc = lastCheckedUtc ?? "";
        }
    }

    public interface IFileReplacer
    {
        void CopyFile(string sourcePath, string destinationPath, bool overwrite);
        void MoveFile(string sourcePath, string destinationPath);
        void DeleteFile(string path);
        bool FileExists(string path);
    }

    public sealed class UpdateApplyOptions
    {
        public string TargetPath { get; set; }
        public string SourcePath { get; set; }
        public string AllowedSourceDirectory { get; set; }
        public int WaitPid { get; set; }
        public string ExpectedSha256 { get; set; }
        public long ExpectedSize { get; set; }
        public string UpdatedFromVersion { get; set; }
        public bool RelaunchAfterApply { get; set; }
        public int WaitTimeoutMs { get; set; }
        public int WaitPollIntervalMs { get; set; }
        public int ReplaceMaxAttempts { get; set; }
        public int ReplaceRetryDelayMs { get; set; }
        public IFileReplacer FileReplacer { get; set; }
        public Func<string, string, bool> ProcessStarter { get; set; }
        public Func<int, int, int, bool> ProcessWaiter { get; set; }

        public UpdateApplyOptions()
        {
            TargetPath = "";
            SourcePath = "";
            AllowedSourceDirectory = "";
            UpdatedFromVersion = "";
            ExpectedSha256 = "";
            RelaunchAfterApply = true;
            WaitTimeoutMs = 15000;
            WaitPollIntervalMs = 100;
            ReplaceMaxAttempts = 10;
            ReplaceRetryDelayMs = 300;
        }
    }

    public sealed class UpdateApplyResult
    {
        public bool Success { get; private set; }
        public UpdateErrorKind ErrorKind { get; private set; }
        public string Message { get; private set; }
        public bool RolledBack { get; private set; }
        public string BackupPath { get; private set; }
        public bool Relaunched { get; private set; }

        public UpdateApplyResult(
            bool success,
            UpdateErrorKind errorKind,
            string message,
            bool rolledBack,
            string backupPath,
            bool relaunched)
        {
            Success = success;
            ErrorKind = errorKind;
            Message = message ?? "";
            RolledBack = rolledBack;
            BackupPath = backupPath ?? "";
            Relaunched = relaunched;
        }
    }

    public sealed class UpdateException : Exception
    {
        public UpdateErrorKind ErrorKind { get; private set; }

        public UpdateException(UpdateErrorKind errorKind, string message)
            : base(message)
        {
            ErrorKind = errorKind;
        }

        public UpdateException(UpdateErrorKind errorKind, string message, Exception innerException)
            : base(message, innerException)
        {
            ErrorKind = errorKind;
        }
    }
}
