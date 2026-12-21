using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace SleepEnforcer
{
    public static class UpdatePolicy
    {
        public const string ReleasesApiUrl = "https://api.github.com/repos/LegendaryBarney/SleepEnforcer/releases?per_page=20";
        public const string ReleasesPageUrl = "https://github.com/LegendaryBarney/SleepEnforcer/releases";
        public const string WindowsAssetFileName = "SleepEnforcer.exe";
        public const string Sha256SumsFileName = "SHA256SUMS.txt";

        public const int MaxRedirects = 5;
        public const int ApiTimeoutMs = 15000;
        public const int DownloadConnectTimeoutMs = 15000;
        public const int DownloadReadTimeoutMs = 30000;

        public const int MaxApiResponseBytes = 2 * 1024 * 1024;
        public const int MaxSha256SumsBytes = 64 * 1024;
        public const long MaxWindowsAssetBytes = 50L * 1024L * 1024L;
        public const long MaxAndroidAssetBytes = 150L * 1024L * 1024L;

        public const int StartupCheckDelaySeconds = 30;
        public static readonly TimeSpan PeriodicCheckInterval = TimeSpan.FromHours(12);
        public static readonly TimeSpan SnoozeDuration = TimeSpan.FromHours(24);

        private static readonly HashSet<string> AllowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "api.github.com",
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com"
        };

        private static readonly Regex WindowsTagRegex = new Regex(
            @"\Av([0-9]+)\.([0-9]+)\.([0-9]+)\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex AndroidTagRegex = new Regex(
            @"\Aandroid-v([0-9]+)\.([0-9]+)\.([0-9]+)\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DigestRegex = new Regex(
            @"\Asha256:([0-9a-fA-F]{64})\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex Sha256HexStrictRegex = new Regex(
            @"\A[0-9a-fA-F]{64}\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex Sha256SumsLineRegex = new Regex(
            @"\A([0-9a-fA-F]{64})[ \t]+\*?(.+)\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex Sha256TokenRegex = new Regex(
            @"(?<![0-9a-fA-F])([0-9a-fA-F]{64})(?![0-9a-fA-F])",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex IsoUtcRegex = new Regex(
            @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex MarkdownLinkRegex = new Regex(
            @"\[([^\]]+)\]\([^)]*\)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex MarkdownImageRegex = new Regex(
            @"!\[[^\]]*\]\([^)]*\)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex TableSeparatorRegex = new Regex(
            @"\A[\s|:-]+\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly string[] IsoUtcFormats = new string[]
        {
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
            "yyyy-MM-dd'T'HH:mm:sszzz",
            "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"
        };

        public static string BuildUserAgent(UpdateChannel channel, string version)
        {
            string safeVersion = string.IsNullOrWhiteSpace(version) ? "0.0.0" : version.Trim();
            return channel == UpdateChannel.Android
                ? "SleepEnforcer-Android/" + safeVersion
                : "SleepEnforcer/" + safeVersion;
        }

        public static long GetMaxAssetBytes(UpdateChannel channel)
        {
            return channel == UpdateChannel.Android ? MaxAndroidAssetBytes : MaxWindowsAssetBytes;
        }

        public static bool ValidateHttpsWhitelistUri(string url, out Uri validatedUri)
        {
            validatedUri = null;
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            string trimmed = url.Trim();
            if (ContainsBackslashOrControlChar(trimmed) || RawAuthorityContainsDisallowedChars(trimmed))
            {
                return false;
            }

            Uri parsed;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out parsed))
            {
                return false;
            }

            return ValidateParsedWhitelistUri(parsed, out validatedUri);
        }

        public static bool ValidateHttpsWhitelistUri(Uri baseUri, string location, out Uri validatedUri)
        {
            validatedUri = null;
            if (baseUri == null || string.IsNullOrWhiteSpace(location))
            {
                return false;
            }

            string trimmed = location.Trim();
            if (ContainsBackslashOrControlChar(trimmed) || RawAuthorityContainsDisallowedChars(trimmed))
            {
                return false;
            }

            Uri resolved;
            if (!Uri.TryCreate(baseUri, trimmed, out resolved))
            {
                return false;
            }

            return ValidateParsedWhitelistUri(resolved, out validatedUri);
        }

        private static bool ContainsBackslashOrControlChar(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\' || c <= 0x1F || c == 0x7F)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool RawAuthorityContainsDisallowedChars(string rawUrl)
        {
            int schemeIdx = rawUrl.IndexOf("://", StringComparison.Ordinal);
            int authorityStart;
            if (schemeIdx >= 0)
            {
                authorityStart = schemeIdx + 3;
            }
            else if (rawUrl.StartsWith("//", StringComparison.Ordinal))
            {
                authorityStart = 2;
            }
            else
            {
                return false;
            }

            int authorityEnd = rawUrl.Length;
            for (int i = authorityStart; i < rawUrl.Length; i++)
            {
                char c = rawUrl[i];
                if (c == '/' || c == '?' || c == '#')
                {
                    authorityEnd = i;
                    break;
                }
                if (c == '@' || c == '\\')
                {
                    return true;
                }
            }

            return authorityEnd <= authorityStart;
        }

        private static bool ValidateParsedWhitelistUri(Uri uri, out Uri validatedUri)
        {
            validatedUri = null;
            if (uri == null || !uri.IsAbsoluteUri)
            {
                return false;
            }

            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                return false;
            }

            string authority = uri.GetLeftPart(UriPartial.Authority);
            if (authority.IndexOf('@') >= 0 || authority.IndexOf('\\') >= 0)
            {
                return false;
            }

            if (uri.Port != -1 && uri.Port != 443)
            {
                return false;
            }

            if (uri.HostNameType != UriHostNameType.Dns)
            {
                return false;
            }

            string host = uri.Host;
            if (string.IsNullOrEmpty(host) || !AllowedHosts.Contains(host))
            {
                return false;
            }

            validatedUri = uri;
            return true;
        }

        public static bool IsRedirectStatusCode(int statusCode)
        {
            return statusCode == 301 ||
                   statusCode == 302 ||
                   statusCode == 303 ||
                   statusCode == 307 ||
                   statusCode == 308;
        }

        public static bool TryParseChannelTag(string tagName, UpdateChannel channel, out SemanticVersion version)
        {
            version = null;
            if (string.IsNullOrEmpty(tagName))
            {
                return false;
            }

            Regex regex = channel == UpdateChannel.Android ? AndroidTagRegex : WindowsTagRegex;
            Match match = regex.Match(tagName);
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

        public static GitHubReleaseDto[] ParseReleasesJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new UpdateException(UpdateErrorKind.InvalidResponse, GetFriendlyErrorMessage(UpdateErrorKind.InvalidResponse));
            }

            byte[] bytes = Encoding.UTF8.GetBytes(json);
            if (bytes.Length > MaxApiResponseBytes)
            {
                throw new UpdateException(UpdateErrorKind.InvalidResponse, GetFriendlyErrorMessage(UpdateErrorKind.InvalidResponse));
            }

            string trimmed = json.Trim();
            if (!trimmed.StartsWith("[", StringComparison.Ordinal) || !trimmed.EndsWith("]", StringComparison.Ordinal))
            {
                throw new UpdateException(UpdateErrorKind.InvalidResponse, GetFriendlyErrorMessage(UpdateErrorKind.InvalidResponse));
            }

            try
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(GitHubReleaseDto[]));
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    GitHubReleaseDto[] parsed = serializer.ReadObject(ms) as GitHubReleaseDto[];
                    if (parsed == null)
                    {
                        throw new UpdateException(UpdateErrorKind.InvalidResponse, GetFriendlyErrorMessage(UpdateErrorKind.InvalidResponse));
                    }
                    return parsed;
                }
            }
            catch (UpdateException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new UpdateException(UpdateErrorKind.InvalidResponse, GetFriendlyErrorMessage(UpdateErrorKind.InvalidResponse), ex);
            }
        }

        public static GitHubAssetDto SelectAssetForChannel(GitHubAssetDto[] assets, UpdateChannel channel, SemanticVersion version)
        {
            if (assets == null || assets.Length == 0 || version == null)
            {
                return null;
            }

            if (channel == UpdateChannel.Windows)
            {
                GitHubAssetDto matched = null;
                int count = 0;
                for (int i = 0; i < assets.Length; i++)
                {
                    GitHubAssetDto asset = assets[i];
                    if (asset == null || string.IsNullOrWhiteSpace(asset.Name)) continue;
                    if (string.Equals(asset.Name.Trim(), WindowsAssetFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = asset;
                        count++;
                    }
                }
                return count == 1 ? matched : null;
            }

            string expectedApkName = "SleepEnforcer-Android-v" + version.ToString() + ".apk";
            GitHubAssetDto exactApk = null;
            int exactCount = 0;
            GitHubAssetDto singleApk = null;
            int apkCount = 0;

            for (int i = 0; i < assets.Length; i++)
            {
                GitHubAssetDto asset = assets[i];
                if (asset == null || string.IsNullOrWhiteSpace(asset.Name)) continue;
                string name = asset.Name.Trim();

                if (string.Equals(name, expectedApkName, StringComparison.OrdinalIgnoreCase))
                {
                    exactApk = asset;
                    exactCount++;
                }

                if (name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                {
                    singleApk = asset;
                    apkCount++;
                }
            }

            if (exactCount == 1)
            {
                return exactApk;
            }
            if (exactCount > 1)
            {
                return null;
            }

            return apkCount == 1 ? singleApk : null;
        }

        public static UpdateCheckResult SelectUpdateCandidate(
            GitHubReleaseDto[] releases,
            UpdateChannel channel,
            SemanticVersion currentVersion)
        {
            if (currentVersion == null)
            {
                throw new ArgumentNullException("currentVersion");
            }

            if (releases == null || releases.Length == 0)
            {
                return UpdateCheckResult.UpToDate();
            }

            GitHubReleaseDto bestRelease = null;
            SemanticVersion bestVersion = null;
            GitHubAssetDto bestAsset = null;

            for (int i = 0; i < releases.Length; i++)
            {
                GitHubReleaseDto release = releases[i];
                if (release == null || release.Draft || release.Prerelease)
                {
                    continue;
                }

                SemanticVersion parsedVersion;
                if (!TryParseChannelTag(release.TagName, channel, out parsedVersion))
                {
                    continue;
                }

                if (parsedVersion <= currentVersion)
                {
                    continue;
                }

                GitHubAssetDto asset = SelectAssetForChannel(release.Assets, channel, parsedVersion);
                if (asset == null)
                {
                    continue;
                }

                if (bestVersion == null || parsedVersion > bestVersion)
                {
                    bestVersion = parsedVersion;
                    bestRelease = release;
                    bestAsset = asset;
                }
            }

            if (bestRelease == null || bestVersion == null || bestAsset == null)
            {
                return UpdateCheckResult.UpToDate();
            }

            string releasePageUrl = ReleasesPageUrl;
            Uri validatedPageUri;
            if (ValidateHttpsWhitelistUri(bestRelease.HtmlUrl, out validatedPageUri))
            {
                releasePageUrl = validatedPageUri.AbsoluteUri;
            }

            Uri validatedAssetUri;
            if (!ValidateHttpsWhitelistUri(bestAsset.BrowserDownloadUrl, out validatedAssetUri))
            {
                return UpdateCheckResult.Failed(
                    UpdateErrorKind.RedirectBlocked,
                    GetFriendlyErrorMessage(UpdateErrorKind.RedirectBlocked),
                    releasePageUrl);
            }

            long maxBytes = GetMaxAssetBytes(channel);
            if (bestAsset.Size <= 0 || bestAsset.Size > maxBytes)
            {
                return UpdateCheckResult.Failed(
                    UpdateErrorKind.SizeMismatch,
                    GetFriendlyErrorMessage(UpdateErrorKind.SizeMismatch),
                    releasePageUrl);
            }

            string expectedSha = "";
            string checksumSource = "";
            string parsedDigest;
            if (TryParseAssetDigest(bestAsset.Digest, out parsedDigest))
            {
                expectedSha = parsedDigest;
                checksumSource = "digest";
            }

            string checksumAssetUrl = "";
            if (string.IsNullOrEmpty(expectedSha))
            {
                GitHubAssetDto sumsAsset = FindSha256SumsAsset(bestRelease.Assets);
                if (sumsAsset != null)
                {
                    Uri validatedSumsUri;
                    if (!ValidateHttpsWhitelistUri(sumsAsset.BrowserDownloadUrl, out validatedSumsUri))
                    {
                        return UpdateCheckResult.Failed(
                            UpdateErrorKind.RedirectBlocked,
                            GetFriendlyErrorMessage(UpdateErrorKind.RedirectBlocked),
                            releasePageUrl);
                    }
                    checksumAssetUrl = validatedSumsUri.AbsoluteUri;
                }
            }

            string summary = ExtractReleaseSummary(bestRelease.Body, 220);

            UpdateCandidate candidate = new UpdateCandidate(
                channel,
                bestVersion,
                bestRelease.TagName,
                bestRelease.Name,
                releasePageUrl,
                bestRelease.Body,
                summary,
                bestAsset.Name.Trim(),
                validatedAssetUri.AbsoluteUri,
                bestAsset.Size,
                expectedSha,
                checksumAssetUrl,
                checksumSource,
                bestRelease.PublishedAt);

            return UpdateCheckResult.Available(candidate);
        }

        private static GitHubAssetDto FindSha256SumsAsset(GitHubAssetDto[] assets)
        {
            if (assets == null)
            {
                return null;
            }

            for (int i = 0; i < assets.Length; i++)
            {
                GitHubAssetDto asset = assets[i];
                if (asset == null || string.IsNullOrWhiteSpace(asset.Name)) continue;
                if (string.Equals(asset.Name.Trim(), Sha256SumsFileName, StringComparison.OrdinalIgnoreCase))
                {
                    return asset;
                }
            }

            return null;
        }

        public static bool TryParseAssetDigest(string digest, out string sha256Lower)
        {
            sha256Lower = "";
            if (string.IsNullOrWhiteSpace(digest))
            {
                return false;
            }

            Match match = DigestRegex.Match(digest.Trim());
            if (!match.Success)
            {
                return false;
            }

            sha256Lower = match.Groups[1].Value.ToLowerInvariant();
            return true;
        }

        public static bool TryParseSha256Sums(string content, string targetAssetName, out string sha256Lower)
        {
            sha256Lower = "";
            if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(targetAssetName))
            {
                return false;
            }

            string target = targetAssetName.Trim();
            string found = null;
            string[] lines = content.Split(new string[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (string.IsNullOrEmpty(line)) continue;

                Match match = Sha256SumsLineRegex.Match(line);
                if (!match.Success) continue;

                string candidateHash = match.Groups[1].Value.ToLowerInvariant();
                string fileName = match.Groups[2].Value.Trim();
                if (fileName.StartsWith("./", StringComparison.Ordinal) || fileName.StartsWith(".\\", StringComparison.Ordinal))
                {
                    fileName = fileName.Substring(2);
                }

                if (string.Equals(fileName, target, StringComparison.OrdinalIgnoreCase))
                {
                    if (found != null && !string.Equals(found, candidateHash, StringComparison.Ordinal))
                    {
                        return false;
                    }
                    found = candidateHash;
                }
            }

            if (found == null)
            {
                return false;
            }

            sha256Lower = found;
            return true;
        }

        public static bool TryParseSha256FromBody(string body, string targetAssetName, out string sha256Lower)
        {
            sha256Lower = "";
            if (string.IsNullOrWhiteSpace(body))
            {
                return false;
            }

            string[] lines = body.Split(new string[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            string target = string.IsNullOrWhiteSpace(targetAssetName) ? "" : targetAssetName.Trim();

            if (!string.IsNullOrEmpty(target))
            {
                List<int> matchingLineIndices = new List<int>();
                for (int i = 0; i < lines.Length; i++)
                {
                    if (LineMentionsFileName(lines[i], target))
                    {
                        matchingLineIndices.Add(i);
                    }
                }

                if (matchingLineIndices.Count > 0)
                {
                    HashSet<string> sameLineHashes = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < matchingLineIndices.Count; i++)
                    {
                        AddSha256Tokens(lines[matchingLineIndices[i]], sameLineHashes);
                    }

                    if (sameLineHashes.Count == 1)
                    {
                        sha256Lower = GetFirst(sameLineHashes);
                        return true;
                    }
                    if (sameLineHashes.Count > 1)
                    {
                        return false;
                    }

                    HashSet<string> adjacentHashes = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < matchingLineIndices.Count; i++)
                    {
                        int idx = matchingLineIndices[i];
                        if (idx - 1 >= 0) AddSha256Tokens(lines[idx - 1], adjacentHashes);
                        if (idx + 1 < lines.Length) AddSha256Tokens(lines[idx + 1], adjacentHashes);
                    }

                    if (adjacentHashes.Count == 1)
                    {
                        sha256Lower = GetFirst(adjacentHashes);
                        return true;
                    }

                    return false;
                }
            }

            HashSet<string> allHashes = new HashSet<string>(StringComparer.Ordinal);
            AddSha256Tokens(body, allHashes);
            if (allHashes.Count == 1)
            {
                sha256Lower = GetFirst(allHashes);
                return true;
            }

            return false;
        }

        private static bool LineMentionsFileName(string line, string fileName)
        {
            if (string.IsNullOrEmpty(line) || string.IsNullOrEmpty(fileName))
            {
                return false;
            }

            int start = 0;
            while (start < line.Length)
            {
                int index = line.IndexOf(fileName, start, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    return false;
                }

                bool leftOk = (index == 0) || !IsFileNameChar(line[index - 1]);
                int end = index + fileName.Length;
                bool rightOk = (end >= line.Length) || !IsFileNameChar(line[end]);
                if (leftOk && rightOk)
                {
                    return true;
                }

                start = index + 1;
            }

            return false;
        }

        private static bool IsFileNameChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-';
        }

        private static void AddSha256Tokens(string text, HashSet<string> targetSet)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            MatchCollection matches = Sha256TokenRegex.Matches(text);
            for (int i = 0; i < matches.Count; i++)
            {
                targetSet.Add(matches[i].Groups[1].Value.ToLowerInvariant());
            }
        }

        private static string GetFirst(HashSet<string> set)
        {
            foreach (string item in set)
            {
                return item;
            }
            return "";
        }

        public static bool IsValidSha256Hex(string sha256)
        {
            if (string.IsNullOrWhiteSpace(sha256))
            {
                return false;
            }
            return Sha256HexStrictRegex.IsMatch(sha256.Trim());
        }

        public static bool FixedTimeEqualsHex(string a, string b)
        {
            if (!IsValidSha256Hex(a) || !IsValidSha256Hex(b))
            {
                return false;
            }

            string left = a.Trim().ToLowerInvariant();
            string right = b.Trim().ToLowerInvariant();
            if (left.Length != right.Length)
            {
                return false;
            }

            int diff = 0;
            for (int i = 0; i < left.Length; i++)
            {
                diff |= (left[i] ^ right[i]);
            }
            return diff == 0;
        }

        public static bool TryParseIsoUtc(string value, out DateTime utc)
        {
            utc = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string trimmed = value.Trim();
            if (!IsoUtcRegex.IsMatch(trimmed))
            {
                return false;
            }

            DateTimeOffset dto;
            if (!DateTimeOffset.TryParseExact(
                trimmed,
                IsoUtcFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out dto))
            {
                return false;
            }

            utc = DateTime.SpecifyKind(dto.UtcDateTime, DateTimeKind.Utc);
            return true;
        }

        public static string FormatIsoUtc(DateTime value)
        {
            DateTime utc = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
            return utc.ToString("O", CultureInfo.InvariantCulture);
        }

        public static string NormalizeIsoUtcOrEmpty(string value)
        {
            DateTime parsedUtc;
            if (!TryParseIsoUtc(value, out parsedUtc))
            {
                return "";
            }

            string trimmed = value.Trim();
            if (trimmed.EndsWith("Z", StringComparison.Ordinal))
            {
                return trimmed;
            }

            return FormatIsoUtc(parsedUtc);
        }

        public static bool IsCheckDue(bool autoCheckEnabled, string lastCheckUtcStr, DateTime nowUtc)
        {
            if (!autoCheckEnabled)
            {
                return false;
            }

            DateTime lastCheckUtc;
            if (!TryParseIsoUtc(lastCheckUtcStr, out lastCheckUtc))
            {
                return true;
            }

            DateTime normalizedNow = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : nowUtc.ToUniversalTime();
            if (normalizedNow < lastCheckUtc)
            {
                // Clock rolled back: recalibrate immediately instead of stalling.
                return true;
            }

            return (normalizedNow - lastCheckUtc) >= PeriodicCheckInterval;
        }

        public static bool IsVersionSkipped(SemanticVersion candidateVersion, string skippedVersionStr)
        {
            if (candidateVersion == null || string.IsNullOrWhiteSpace(skippedVersionStr))
            {
                return false;
            }

            SemanticVersion skipped;
            if (!SemanticVersion.TryParse(skippedVersionStr, out skipped))
            {
                return false;
            }

            return skipped == candidateVersion;
        }

        public static bool IsVersionSnoozed(
            SemanticVersion candidateVersion,
            string snoozedVersionStr,
            string snoozedUntilUtcStr,
            DateTime nowUtc)
        {
            if (candidateVersion == null ||
                string.IsNullOrWhiteSpace(snoozedVersionStr) ||
                string.IsNullOrWhiteSpace(snoozedUntilUtcStr))
            {
                return false;
            }

            SemanticVersion snoozedVersion;
            if (!SemanticVersion.TryParse(snoozedVersionStr, out snoozedVersion))
            {
                return false;
            }

            if (snoozedVersion != candidateVersion)
            {
                return false;
            }

            DateTime snoozedUntilUtc;
            if (!TryParseIsoUtc(snoozedUntilUtcStr, out snoozedUntilUtc))
            {
                return false;
            }

            DateTime normalizedNow = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : nowUtc.ToUniversalTime();
            return normalizedNow < snoozedUntilUtc;
        }

        public static bool ShouldAutoNotify(
            UpdateCandidate candidate,
            string skippedVersionStr,
            string snoozedVersionStr,
            string snoozedUntilUtcStr,
            bool isManualCheck,
            bool isGuardBusy,
            DateTime nowUtc)
        {
            if (candidate == null || isGuardBusy)
            {
                return false;
            }

            if (isManualCheck)
            {
                return true;
            }

            if (IsVersionSkipped(candidate.Version, skippedVersionStr))
            {
                return false;
            }

            if (IsVersionSnoozed(candidate.Version, snoozedVersionStr, snoozedUntilUtcStr, nowUtc))
            {
                return false;
            }

            return true;
        }

        public static UpdateErrorKind ClassifyHttpStatusError(int statusCode, string rateLimitRemaining)
        {
            if (statusCode == 429 || statusCode == 403)
            {
                return UpdateErrorKind.RateLimited;
            }

            if (statusCode >= 500 && statusCode <= 599)
            {
                return UpdateErrorKind.ServerError;
            }

            return UpdateErrorKind.InvalidResponse;
        }

        public static bool ShouldShowWebFallbackButton(UpdateErrorKind kind)
        {
            return kind == UpdateErrorKind.MissingChecksum ||
                   kind == UpdateErrorKind.ChecksumMismatch ||
                   kind == UpdateErrorKind.RedirectBlocked;
        }

        public static string GetFriendlyErrorMessage(UpdateErrorKind kind)
        {
            switch (kind)
            {
                case UpdateErrorKind.Offline:
                    return "目前無法連線至更新伺服器，請確認網路後再試";
                case UpdateErrorKind.Timeout:
                    return "連線更新伺服器逾時，請稍後再試";
                case UpdateErrorKind.RateLimited:
                    return "更新查詢次數已達暫時上限，請稍後再試";
                case UpdateErrorKind.ServerError:
                    return "更新伺服器目前暫時忙碌，請稍後再試";
                case UpdateErrorKind.InvalidResponse:
                    return "收到的版本資訊格式異常，請稍後再試";
                case UpdateErrorKind.MissingChecksum:
                    return "此版本未提供完整的安全校驗碼，為確保安全已取消自動安裝，請改由網頁查看";
                case UpdateErrorKind.ChecksumMismatch:
                    return "下載檔案安全校驗失敗，已自動刪除暫存檔，請重新下載或改由網頁查看";
                case UpdateErrorKind.SizeMismatch:
                    return "下載檔案大小異常或已損毀，已自動刪除，請稍後再試";
                case UpdateErrorKind.RedirectBlocked:
                    return "已攔截不安全的重新導向來源，更新已中止";
                case UpdateErrorKind.DiskError:
                    return "無法儲存更新檔案，請確認剩餘儲存空間後再試";
                case UpdateErrorKind.PermissionDenied:
                    return "沒有足夠權限覆蓋目前程式目錄，原程式已保留；請開啟下載資料夾手動替換或以管理員權限重試";
                case UpdateErrorKind.Cancelled:
                    return "已取消更新下載";
                case UpdateErrorKind.ApplyFailed:
                    return "套用更新失敗，已保留並恢復原本版本；請稍後再試或改由下載資料夾手動替換";
                case UpdateErrorKind.None:
                default:
                    return "";
            }
        }

        public static string ExtractReleaseSummary(string markdownBody, int maxLength)
        {
            if (maxLength <= 0)
            {
                return "";
            }

            if (string.IsNullOrWhiteSpace(markdownBody))
            {
                return "包含穩定性改善與功能更新。";
            }

            string[] rawLines = markdownBody.Split(new string[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            List<string> cleanedLines = new List<string>();
            bool insideCodeFence = false;

            for (int i = 0; i < rawLines.Length && cleanedLines.Count < 4; i++)
            {
                string line = rawLines[i].Trim();
                if (line.StartsWith("```", StringComparison.Ordinal))
                {
                    insideCodeFence = !insideCodeFence;
                    continue;
                }
                if (insideCodeFence || string.IsNullOrEmpty(line))
                {
                    continue;
                }

                if (TableSeparatorRegex.IsMatch(line))
                {
                    continue;
                }

                string upper = line.ToUpperInvariant();
                if (upper.Contains("SHA-256") || upper.Contains("SHA256SUMS") || Sha256TokenRegex.IsMatch(line))
                {
                    continue;
                }

                line = MarkdownImageRegex.Replace(line, "");
                line = MarkdownLinkRegex.Replace(line, "$1");
                line = line.TrimStart('#', ' ', '\t', '>', '-', '+', '*');
                line = line.Replace("**", "").Replace("__", "").Replace("`", "");
                line = StripUnsupportedSymbols(line);
                line = CollapseSpaces(line).Trim();

                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                cleanedLines.Add(line);
            }

            if (cleanedLines.Count == 0)
            {
                return "包含穩定性改善與功能更新。";
            }

            string joined = string.Join("\n", cleanedLines.ToArray());
            if (joined.Length > maxLength)
            {
                if (maxLength <= 1)
                {
                    return joined.Substring(0, maxLength);
                }
                return joined.Substring(0, maxLength - 1).TrimEnd() + "\u2026";
            }

            return joined;
        }

        private static string StripUnsupportedSymbols(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return "";
            }

            StringBuilder sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (char.IsSurrogate(c) || c == '\uFE0F' || c == '\uFE0E' || c == '\u200D')
                {
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string CollapseSpaces(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return "";
            }

            StringBuilder sb = new StringBuilder(input.Length);
            bool prevSpace = false;
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (c == ' ' || c == '\t')
                {
                    if (!prevSpace)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else
                {
                    sb.Append(c);
                    prevSpace = false;
                }
            }
            return sb.ToString();
        }
    }
}
