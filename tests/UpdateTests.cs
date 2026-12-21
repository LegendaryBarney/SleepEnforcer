using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace SleepEnforcer.UpdateTests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string HashB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const string HashC = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";

        private static int Main(string[] args)
        {
            if (args != null && args.Length == 2 && string.Equals(args[0], "--sleep-child", StringComparison.Ordinal))
            {
                int ms;
                if (int.TryParse(args[1], out ms) && ms > 0 && ms <= 5000)
                {
                    Thread.Sleep(ms);
                }
                return 0;
            }

            RunTest("SemVer: Parse, reject invalid/overflow/unicode, and strict comparison", TestSemVerParsingAndComparison);
            RunTest("Channel: Strict Windows/Android regex isolation and newline safety", TestChannelRegexIsolation);
            RunTest("ReleaseFilter: Draft/prerelease ignored, highest SemVer picked, asset rules", TestReleaseFilteringAndAssetSelection);
            RunTest("Whitelist: 4 exact HTTPS hosts allowed, HTTP/userinfo/port/spoofs blocked", TestWhitelistAndRedirectValidation);
            RunTest("Candidate: Asset URL/size validation and SHA256SUMS URL whitelist guard", TestCandidateUrlAndSizeValidation);
            RunTest("SHA256: Three-layer priority (digest, SHA256SUMS.txt, body) and ambiguity rejection", TestSha256ThreeLayersAndAmbiguity);
            RunTest("JSON: Rejects empty, object, null, truncated, and >2MB payload", TestJsonParserRobustness);
            RunTest("Errors: HTTP status classification, friendly messages, and web fallback flag", TestErrorClassificationAndMessages);
            RunTest("Summary: Strips markdown, hash noise, non-BMP emojis, and U+FE0F", TestReleaseSummarySanitization);
            RunTest("Schedule: 12h interval, auto-check off, clock rollback, snooze 24h, skip, guard busy", TestScheduleCooldownSkipAndGuardBusy);
            RunTest("AppSettings: v2.2.0 legacy upgrade, round-trip without /Date/, and sanitize pairing", TestAppSettingsV220UpgradeAndSanitize);
            RunTest("Applier: QuoteArg, IsPathWithinDirectory prefix guard, and CLI arg parsing", TestApplierQuotingPathAndArgParsing);
            RunTest("Applier: Isolated normal apply, real child PID wait, .bak backup, and cleanup", TestApplierIsolatedNormalApplyAndCleanup);
            RunTest("Applier: Isolated tampered SHA-256 refuses overwrite and leaves target untouched", TestApplierTamperedChecksumRefusesOverwrite);
            RunTest("Applier: Isolated out-of-bounds and prefix-spoofed source refused", TestApplierOutOfBoundsSourceRefused);
            RunTest("Applier: Isolated IOException retries then rolls back .bak and cleans .new", TestApplierIoExceptionRetriesAndRollsBack);
            RunTest("Applier: Isolated UnauthorizedAccessException stops immediately and rolls back .bak", TestApplierUnauthorizedAccessImmediateRollback);
            RunTest("Coordinator: Guard busy defers reminder until OnGuardStateChanged", TestCoordinatorGuardBusyDefersReminder);
            RunTest("Coordinator: Layer 2 SHA256SUMS, RedirectBlocked fail-closed, Layer 3, MissingChecksum", TestCoordinatorChecksumResolutionFlows);
            RunTest("Coordinator: Download verify success, checksum mismatch cleanup, and cancel recovery", TestCoordinatorDownloadVerifyMismatchAndCancel);
            RunTest("Coordinator: Launch guard check, start failure safety, single-flight, and silent bg error", TestCoordinatorLaunchSafetySingleFlightAndBgError);
            RunTest("Coordinator: Snooze and skip persist normalized version and UTC timestamp", TestCoordinatorSnoozeAndSkipPersist);
            RunTest("TLS: EnsureTls12Enabled sets Tls12 flag without throwing", TestTls12EnabledFlag);

            Console.WriteLine();
            Console.WriteLine("UpdateTests Results: {0} passed, {1} failed", _passed, _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void RunTest(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception(message);
            }
        }

        private static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!object.Equals(expected, actual))
            {
                throw new Exception(string.Format("{0} (expected: {1}, actual: {2})", message, expected, actual));
            }
        }

        private static void AssertThrows<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }
            throw new Exception(message + " (expected exception " + typeof(TException).Name + ")");
        }

        private static void TestSemVerParsingAndComparison()
        {
            SemanticVersion v;
            AssertTrue(SemanticVersion.TryParse("2.3.0", out v), "Should parse 2.3.0");
            AssertEqual(2, v.Major, "Major");
            AssertEqual(3, v.Minor, "Minor");
            AssertEqual(0, v.Patch, "Patch");
            AssertEqual("2.3.0", v.ToString(), "ToString");
            AssertEqual("v2.3.0", v.ToDisplayTag(UpdateChannel.Windows), "Windows tag");
            AssertEqual("android-v2.3.0", v.ToDisplayTag(UpdateChannel.Android), "Android tag");

            AssertTrue(!SemanticVersion.TryParse("v2.3.0", out v), "Must reject v prefix");
            AssertTrue(!SemanticVersion.TryParse("2.3", out v), "Must reject 2-part version");
            AssertTrue(!SemanticVersion.TryParse("2.3.0-beta.1", out v), "Must reject prerelease suffix");
            AssertTrue(!SemanticVersion.TryParse("999999999999.0.0", out v), "Must reject overflow");
            AssertTrue(!SemanticVersion.TryParse("٢.٣.٠", out v), "Must reject non-ASCII digits");
            AssertTrue(!SemanticVersion.TryParse("", out v), "Must reject empty");

            SemanticVersion a = new SemanticVersion(2, 2, 0);
            SemanticVersion b = new SemanticVersion(2, 3, 0);
            SemanticVersion c = new SemanticVersion(2, 3, 0);
            SemanticVersion d = new SemanticVersion(3, 0, 0);
            AssertTrue(b > a, "2.3.0 > 2.2.0");
            AssertTrue(!(b > c), "2.3.0 not > 2.3.0");
            AssertTrue(b == c, "2.3.0 == 2.3.0");
            AssertTrue(d > b, "3.0.0 > 2.3.0");
            AssertTrue(a < b, "2.2.0 < 2.3.0");
        }

        private static void TestChannelRegexIsolation()
        {
            SemanticVersion v;
            AssertTrue(UpdatePolicy.TryParseChannelTag("v2.3.0", UpdateChannel.Windows, out v), "Windows accepts v2.3.0");
            AssertEqual("2.3.0", v.ToString(), "Parsed Windows version");
            AssertTrue(!UpdatePolicy.TryParseChannelTag("android-v2.3.0", UpdateChannel.Windows, out v), "Windows rejects android tag");
            AssertTrue(!UpdatePolicy.TryParseChannelTag("v2.3.0-beta.1", UpdateChannel.Windows, out v), "Windows rejects beta");
            AssertTrue(!UpdatePolicy.TryParseChannelTag("V2.3.0", UpdateChannel.Windows, out v), "Windows case-sensitive");
            AssertTrue(!UpdatePolicy.TryParseChannelTag("v2.3", UpdateChannel.Windows, out v), "Windows rejects short tag");
            AssertTrue(!UpdatePolicy.TryParseChannelTag("v2.3.0\n", UpdateChannel.Windows, out v), "Windows rejects trailing newline");

            AssertTrue(UpdatePolicy.TryParseChannelTag("android-v1.2.0", UpdateChannel.Android, out v), "Android accepts android-v1.2.0");
            AssertEqual("1.2.0", v.ToString(), "Parsed Android version");
            AssertTrue(!UpdatePolicy.TryParseChannelTag("v1.2.0", UpdateChannel.Android, out v), "Android rejects Windows tag");
            AssertTrue(!UpdatePolicy.TryParseChannelTag("android-v1.2.0-beta.1", UpdateChannel.Android, out v), "Android rejects beta");
            AssertTrue(!UpdatePolicy.TryParseChannelTag("android-v1.2.0\n", UpdateChannel.Android, out v), "Android rejects trailing newline");
        }

        private static void TestReleaseFilteringAndAssetSelection()
        {
            GitHubReleaseDto[] releases = new GitHubReleaseDto[]
            {
                MakeRelease("v2.9.0", true, false, "SleepEnforcer.exe", 120000, "sha256:" + HashA, "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.9.0/SleepEnforcer.exe"),
                MakeRelease("v2.8.0", false, true, "SleepEnforcer.exe", 120000, "sha256:" + HashA, "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.8.0/SleepEnforcer.exe"),
                MakeRelease("v2.4.0", false, false, "SleepEnforcer.exe", 125000, "sha256:" + HashB, "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.4.0/SleepEnforcer.exe"),
                MakeRelease("android-v9.9.9", false, false, "SleepEnforcer-Android-v9.9.9.apk", 28000000, "sha256:" + HashC, "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v9.9.9/SleepEnforcer-Android-v9.9.9.apk"),
                MakeRelease("v2.5.0", false, false, "SleepEnforcer.exe", 130000, "sha256:" + HashC, "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.5.0/SleepEnforcer.exe"),
                MakeRelease("v2.2.0", false, false, "SleepEnforcer.exe", 112128, "sha256:" + HashA, "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.2.0/SleepEnforcer.exe")
            };

            UpdateCheckResult winResult = UpdatePolicy.SelectUpdateCandidate(releases, UpdateChannel.Windows, new SemanticVersion(2, 2, 0));
            AssertTrue(winResult.HasUpdate, "Should detect Windows update");
            AssertEqual("2.5.0", winResult.Candidate.Version.ToString(), "Should pick highest stable Windows version regardless of order");
            AssertEqual(HashC, winResult.Candidate.ExpectedSha256, "Digest parsed");
            AssertEqual("digest", winResult.Candidate.ChecksumSource, "Digest source");

            // Same or higher current version reports UpToDate
            UpdateCheckResult upToDate = UpdatePolicy.SelectUpdateCandidate(releases, UpdateChannel.Windows, new SemanticVersion(2, 5, 0));
            AssertTrue(!upToDate.HasUpdate && upToDate.ErrorKind == UpdateErrorKind.None, "Same version is UpToDate");

            // Android channel ignores Windows releases and picks unique .apk fallback or exact match
            GitHubReleaseDto[] androidReleases = new GitHubReleaseDto[]
            {
                new GitHubReleaseDto
                {
                    TagName = "android-v1.3.0",
                    Assets = new GitHubAssetDto[]
                    {
                        new GitHubAssetDto { Name = "app-release.apk", Size = 1000, BrowserDownloadUrl = "https://github.com/a/b.apk", Digest = "sha256:" + HashA }
                    }
                },
                new GitHubReleaseDto
                {
                    TagName = "android-v1.4.0",
                    Assets = new GitHubAssetDto[]
                    {
                        new GitHubAssetDto { Name = "one.apk", Size = 1000, BrowserDownloadUrl = "https://github.com/a/1.apk", Digest = "sha256:" + HashA },
                        new GitHubAssetDto { Name = "two.apk", Size = 1000, BrowserDownloadUrl = "https://github.com/a/2.apk", Digest = "sha256:" + HashB }
                    }
                }
            };

            UpdateCheckResult androidResult = UpdatePolicy.SelectUpdateCandidate(androidReleases, UpdateChannel.Android, new SemanticVersion(1, 2, 0));
            AssertTrue(androidResult.HasUpdate, "Should select unique .apk release and skip ambiguous 2-apk release");
            AssertEqual("1.3.0", androidResult.Candidate.Version.ToString(), "Android version selected");

            // Exact APK match wins even if another .apk exists
            GitHubAssetDto[] exactAssets = new GitHubAssetDto[]
            {
                new GitHubAssetDto { Name = "other.apk", Size = 1000 },
                new GitHubAssetDto { Name = "SleepEnforcer-Android-v1.5.0.apk", Size = 2000 }
            };
            GitHubAssetDto picked = UpdatePolicy.SelectAssetForChannel(exactAssets, UpdateChannel.Android, new SemanticVersion(1, 5, 0));
            AssertTrue(picked != null && picked.Name == "SleepEnforcer-Android-v1.5.0.apk", "Exact APK name wins");
        }

        private static void TestWhitelistAndRedirectValidation()
        {
            Uri validated;
            string[] validUrls = new string[]
            {
                "https://api.github.com/repos/LegendaryBarney/SleepEnforcer/releases?per_page=20",
                "https://GITHUB.COM/LegendaryBarney/SleepEnforcer/releases/download/v2.3.0/SleepEnforcer.exe",
                "https://objects.githubusercontent.com/github-production-release-asset/123",
                "https://release-assets.githubusercontent.com:443/assets/abc"
            };
            for (int i = 0; i < validUrls.Length; i++)
            {
                AssertTrue(UpdatePolicy.ValidateHttpsWhitelistUri(validUrls[i], out validated), "Should allow: " + validUrls[i]);
            }

            string[] blockedUrls = new string[]
            {
                "http://api.github.com/repos/test",
                "ftp://github.com/file",
                "file:///C:/Windows/System32/cmd.exe",
                "https://api.github.com@evil.com/payload.exe",
                "https://@api.github.com/foo",
                "https://api.github.com\\@evil.com/foo",
                "https://user:pass@github.com/payload.exe",
                "https://api.github.com:8443/repos/test",
                "https://api.github.com.evil.com/repos/test",
                "https://evil-api.github.com/repos/test",
                "https://github.com./releases",
                "https://127.0.0.1/payload.exe",
                "https://githubusercontent.com/foo",
                "https://evil.example.com/SleepEnforcer.exe",
                ""
            };
            for (int i = 0; i < blockedUrls.Length; i++)
            {
                AssertTrue(!UpdatePolicy.ValidateHttpsWhitelistUri(blockedUrls[i], out validated), "Should block: " + blockedUrls[i]);
            }

            Uri baseUri = new Uri("https://github.com/LegendaryBarney/SleepEnforcer/releases/latest");
            AssertTrue(UpdatePolicy.ValidateHttpsWhitelistUri(baseUri, "/LegendaryBarney/SleepEnforcer/releases/tag/v2.3.0", out validated), "Relative same-host redirect allowed");
            AssertTrue(!UpdatePolicy.ValidateHttpsWhitelistUri(baseUri, "https://evil.com/dropper.exe", out validated), "Cross-domain redirect blocked");
            AssertTrue(!UpdatePolicy.ValidateHttpsWhitelistUri(baseUri, "//evil.com/dropper.exe", out validated), "Protocol-relative evil redirect blocked");
            AssertTrue(!UpdatePolicy.ValidateHttpsWhitelistUri(baseUri, "/\\evil.com/x", out validated), "Relative slash-backslash redirect blocked");
            AssertTrue(!UpdatePolicy.ValidateHttpsWhitelistUri(baseUri, "\\evil.com/x", out validated), "Relative leading-backslash redirect blocked");
            AssertTrue(!UpdatePolicy.ValidateHttpsWhitelistUri(baseUri, "\\\\evil.com/x", out validated), "Relative double-backslash redirect blocked");
            AssertTrue(!UpdatePolicy.ValidateHttpsWhitelistUri(baseUri, "/path\r\ninjected", out validated), "Control char in redirect blocked");
        }

        private static void TestCandidateUrlAndSizeValidation()
        {
            GitHubReleaseDto[] badUrl = new GitHubReleaseDto[]
            {
                MakeRelease("v2.3.0", false, false, "SleepEnforcer.exe", 120000, "sha256:" + HashA, "https://evil.com/SleepEnforcer.exe")
            };
            UpdateCheckResult resBadUrl = UpdatePolicy.SelectUpdateCandidate(badUrl, UpdateChannel.Windows, new SemanticVersion(2, 2, 0));
            AssertTrue(!resBadUrl.HasUpdate && resBadUrl.ErrorKind == UpdateErrorKind.RedirectBlocked, "Non-whitelist asset URL blocked");

            GitHubReleaseDto[] badSumsUrl = new GitHubReleaseDto[]
            {
                new GitHubReleaseDto
                {
                    TagName = "v2.3.0",
                    Assets = new GitHubAssetDto[]
                    {
                        new GitHubAssetDto { Name = "SleepEnforcer.exe", Size = 120000, BrowserDownloadUrl = "https://github.com/a/SleepEnforcer.exe", Digest = "" },
                        new GitHubAssetDto { Name = "SHA256SUMS.txt", Size = 200, BrowserDownloadUrl = "http://github.com/a/SHA256SUMS.txt" }
                    }
                }
            };
            UpdateCheckResult resBadSums = UpdatePolicy.SelectUpdateCandidate(badSumsUrl, UpdateChannel.Windows, new SemanticVersion(2, 2, 0));
            AssertTrue(!resBadSums.HasUpdate && resBadSums.ErrorKind == UpdateErrorKind.RedirectBlocked, "Non-HTTPS SHA256SUMS URL blocked");

            GitHubReleaseDto[] zeroSize = new GitHubReleaseDto[]
            {
                MakeRelease("v2.3.0", false, false, "SleepEnforcer.exe", 0, "sha256:" + HashA, "https://github.com/a/SleepEnforcer.exe")
            };
            AssertEqual(UpdateErrorKind.SizeMismatch, UpdatePolicy.SelectUpdateCandidate(zeroSize, UpdateChannel.Windows, new SemanticVersion(2, 2, 0)).ErrorKind, "Zero size rejected");

            GitHubReleaseDto[] tooBigWin = new GitHubReleaseDto[]
            {
                MakeRelease("v2.3.0", false, false, "SleepEnforcer.exe", UpdatePolicy.MaxWindowsAssetBytes + 1, "sha256:" + HashA, "https://github.com/a/SleepEnforcer.exe")
            };
            AssertEqual(UpdateErrorKind.SizeMismatch, UpdatePolicy.SelectUpdateCandidate(tooBigWin, UpdateChannel.Windows, new SemanticVersion(2, 2, 0)).ErrorKind, "Oversized Windows asset rejected");

            GitHubReleaseDto[] tooBigAndroid = new GitHubReleaseDto[]
            {
                MakeRelease("android-v1.3.0", false, false, "SleepEnforcer-Android-v1.3.0.apk", UpdatePolicy.MaxAndroidAssetBytes + 1, "sha256:" + HashA, "https://github.com/a/app.apk")
            };
            AssertEqual(UpdateErrorKind.SizeMismatch, UpdatePolicy.SelectUpdateCandidate(tooBigAndroid, UpdateChannel.Android, new SemanticVersion(1, 2, 0)).ErrorKind, "Oversized Android asset rejected");
        }

        private static void TestSha256ThreeLayersAndAmbiguity()
        {
            string sha;
            AssertTrue(UpdatePolicy.TryParseAssetDigest("sha256:" + HashA.ToUpperInvariant(), out sha), "Digest uppercase valid");
            AssertEqual(HashA, sha, "Digest normalized lowercase");
            AssertTrue(!UpdatePolicy.TryParseAssetDigest("md5:" + HashA, out sha), "Reject md5 prefix");
            AssertTrue(!UpdatePolicy.TryParseAssetDigest("sha256:" + HashA.Substring(0, 63), out sha), "Reject 63-hex");
            AssertTrue(!UpdatePolicy.TryParseAssetDigest("sha256:" + HashA + "a", out sha), "Reject 65-hex");

            // Layer 2: GNU SHA256SUMS.txt with * and ./ and CRLF
            string sums = HashA.ToUpperInvariant() + " *./SleepEnforcer.exe\r\n" + HashB + "  SleepEnforcer-Android-v1.2.0.apk\r\n";
            AssertTrue(UpdatePolicy.TryParseSha256Sums(sums, "SleepEnforcer.exe", out sha), "Parse GNU SHA256SUMS");
            AssertEqual(HashA, sha, "Exact file matched");
            AssertTrue(!UpdatePolicy.TryParseSha256Sums(sums, "Unknown.exe", out sha), "Unknown file returns false");

            // Conflicting duplicate entry in SHA256SUMS.txt rejected
            string conflicting = HashA + "  SleepEnforcer.exe\n" + HashB + "  SleepEnforcer.exe\n";
            AssertTrue(!UpdatePolicy.TryParseSha256Sums(conflicting, "SleepEnforcer.exe", out sha), "Conflicting SHA256SUMS rejected");

            // Layer 3: same line
            string sameLine = "- `SleepEnforcer.exe`: `" + HashA + "`\n- `SleepEnforcer-Android-v1.2.0.apk`: `" + HashB + "`";
            AssertTrue(UpdatePolicy.TryParseSha256FromBody(sameLine, "SleepEnforcer.exe", out sha), "Same line match");
            AssertEqual(HashA, sha, "Same line picked Windows hash");

            // Layer 3: adjacent line (next line)
            string adjLine = "- `SleepEnforcer.exe`\n  SHA-256: `" + HashA + "`\n- `SleepEnforcer-Android-v1.2.0.apk`\n  SHA-256: `" + HashB + "`";
            AssertTrue(UpdatePolicy.TryParseSha256FromBody(adjLine, "SleepEnforcer.exe", out sha), "Adjacent line match");
            AssertEqual(HashA, sha, "Adjacent line picked Windows hash");

            // Layer 3: unique hash without filename
            string uniqueOnly = "Update notes\nSHA-256: " + HashC;
            AssertTrue(UpdatePolicy.TryParseSha256FromBody(uniqueOnly, "SleepEnforcer.exe", out sha), "Unique hash in body accepted");
            AssertEqual(HashC, sha, "Unique hash value");

            // Layer 3: multiple unassociated hashes -> MUST reject ambiguity
            string ambiguousBody = "Hashes:\n" + HashA + "\n" + HashB;
            AssertTrue(!UpdatePolicy.TryParseSha256FromBody(ambiguousBody, "SleepEnforcer.exe", out sha), "Multiple unassociated hashes rejected");

            // Layer 3: two distinct hashes adjacent to mentioned file -> MUST reject ambiguity
            string ambiguousAdj = HashA + "\nSleepEnforcer.exe\n" + HashB;
            AssertTrue(!UpdatePolicy.TryParseSha256FromBody(ambiguousAdj, "SleepEnforcer.exe", out sha), "Ambiguous adjacent hashes rejected");

            // Layer 3: filename boundary prevents matching SleepEnforcer.exe.bak
            string boundaryBody = "SleepEnforcer.exe.bak " + HashA + "\nOther " + HashB;
            AssertTrue(!UpdatePolicy.TryParseSha256FromBody(boundaryBody, "SleepEnforcer.exe", out sha), "Must not match .bak suffix");

            AssertTrue(UpdatePolicy.FixedTimeEqualsHex(HashA, HashA.ToUpperInvariant()), "FixedTimeEqualsHex case-insensitive");
            AssertTrue(!UpdatePolicy.FixedTimeEqualsHex(HashA, HashB), "FixedTimeEqualsHex mismatch");
            AssertTrue(!UpdatePolicy.FixedTimeEqualsHex(HashA, "short"), "FixedTimeEqualsHex invalid");
        }

        private static void TestJsonParserRobustness()
        {
            AssertThrows<UpdateException>(delegate { UpdatePolicy.ParseReleasesJson(""); }, "Empty JSON");
            AssertThrows<UpdateException>(delegate { UpdatePolicy.ParseReleasesJson("   "); }, "Whitespace JSON");
            AssertThrows<UpdateException>(delegate { UpdatePolicy.ParseReleasesJson("null"); }, "Null literal");
            AssertThrows<UpdateException>(delegate { UpdatePolicy.ParseReleasesJson("{\"message\":\"rate limited\"}"); }, "Object JSON");
            AssertThrows<UpdateException>(delegate { UpdatePolicy.ParseReleasesJson("[{\"tag_name\":\"v2.3.0\""); }, "Truncated JSON");

            string oversized = "[" + new string(' ', UpdatePolicy.MaxApiResponseBytes + 10) + "]";
            AssertThrows<UpdateException>(delegate { UpdatePolicy.ParseReleasesJson(oversized); }, "Oversized JSON");

            GitHubReleaseDto[] ok = UpdatePolicy.ParseReleasesJson("[{\"tag_name\":\"v2.3.0\",\"draft\":false,\"prerelease\":false,\"assets\":[]}]");
            AssertEqual(1, ok.Length, "Valid array parsed");
            AssertEqual("v2.3.0", ok[0].TagName, "Tag parsed");
        }

        private static void TestErrorClassificationAndMessages()
        {
            AssertEqual(UpdateErrorKind.RateLimited, UpdatePolicy.ClassifyHttpStatusError(403, "0"), "403 remaining=0");
            AssertEqual(UpdateErrorKind.RateLimited, UpdatePolicy.ClassifyHttpStatusError(403, null), "403 general");
            AssertEqual(UpdateErrorKind.RateLimited, UpdatePolicy.ClassifyHttpStatusError(429, null), "429");
            AssertEqual(UpdateErrorKind.ServerError, UpdatePolicy.ClassifyHttpStatusError(500, null), "500");
            AssertEqual(UpdateErrorKind.ServerError, UpdatePolicy.ClassifyHttpStatusError(503, null), "503");
            AssertEqual(UpdateErrorKind.InvalidResponse, UpdatePolicy.ClassifyHttpStatusError(404, null), "404");

            foreach (UpdateErrorKind kind in Enum.GetValues(typeof(UpdateErrorKind)))
            {
                string msg = UpdatePolicy.GetFriendlyErrorMessage(kind);
                if (kind == UpdateErrorKind.None)
                {
                    AssertEqual("", msg, "None message empty");
                }
                else
                {
                    AssertTrue(!string.IsNullOrWhiteSpace(msg), "Non-empty message for " + kind);
                }
            }

            AssertTrue(UpdatePolicy.ShouldShowWebFallbackButton(UpdateErrorKind.MissingChecksum), "Web fallback for MissingChecksum");
            AssertTrue(UpdatePolicy.ShouldShowWebFallbackButton(UpdateErrorKind.ChecksumMismatch), "Web fallback for ChecksumMismatch");
            AssertTrue(UpdatePolicy.ShouldShowWebFallbackButton(UpdateErrorKind.RedirectBlocked), "Web fallback for RedirectBlocked");
            AssertTrue(!UpdatePolicy.ShouldShowWebFallbackButton(UpdateErrorKind.Offline), "No web fallback for Offline");
        }

        private static void TestReleaseSummarySanitization()
        {
            string body = "# \uD83D\uDE80 Release v2.3.0\uFE0F\n" +
                          "- Added **auto update** (`SHA-256` verified)\n" +
                          "- Fixed [link text](https://github.com/a/b)\n" +
                          "SHA-256: " + HashA + "\n" +
                          "- Line 3 improvement\n" +
                          "- Line 4 improvement\n" +
                          "- Line 5 should be trimmed\n";
            string summary = UpdatePolicy.ExtractReleaseSummary(body, 120);
            AssertTrue(!summary.Contains("\uFE0F"), "No U+FE0F");
            for (int i = 0; i < summary.Length; i++)
            {
                AssertTrue(!char.IsSurrogate(summary[i]), "No surrogate non-BMP emoji");
            }
            AssertTrue(!summary.Contains(HashA), "No raw SHA-256 line");
            AssertTrue(!summary.Contains("https://"), "No raw markdown URL");
            AssertTrue(summary.Contains("link text"), "Preserves markdown link label");
            AssertTrue(summary.Split('\n').Length <= 4, "Max 4 lines");
            AssertTrue(summary.Length <= 120, "Respects maxLength");
        }

        private static void TestScheduleCooldownSkipAndGuardBusy()
        {
            DateTime now = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
            AssertTrue(!UpdatePolicy.IsCheckDue(false, "", now), "Disabled auto-check never due");
            AssertTrue(UpdatePolicy.IsCheckDue(true, "", now), "Empty last check is due");
            AssertTrue(!UpdatePolicy.IsCheckDue(true, UpdatePolicy.FormatIsoUtc(now.AddHours(-11.5)), now), "11.5h not due");
            AssertTrue(UpdatePolicy.IsCheckDue(true, UpdatePolicy.FormatIsoUtc(now.AddHours(-12)), now), "12h exact is due");
            AssertTrue(UpdatePolicy.IsCheckDue(true, UpdatePolicy.FormatIsoUtc(now.AddHours(5)), now), "Clock rollback treated as due");

            UpdateCandidate c231 = MakeCandidate("2.3.1", 120000, HashA);
            UpdateCandidate c240 = MakeCandidate("2.4.0", 120000, HashA);
            string until24h = UpdatePolicy.FormatIsoUtc(now.AddHours(24));

            AssertTrue(!UpdatePolicy.ShouldAutoNotify(c231, "", "", "", false, true, now), "Guard busy always suppresses");
            AssertTrue(!UpdatePolicy.ShouldAutoNotify(c231, "", "", "", true, true, now), "Guard busy suppresses even manual flag");
            AssertTrue(UpdatePolicy.ShouldAutoNotify(c231, "", "", "", false, false, now), "Normal candidate notifies");
            AssertTrue(!UpdatePolicy.ShouldAutoNotify(c231, "2.3.1", "", "", false, false, now), "Skipped version suppressed on bg");
            AssertTrue(UpdatePolicy.ShouldAutoNotify(c240, "2.3.1", "", "", false, false, now), "Newer version not suppressed by old skip");
            AssertTrue(UpdatePolicy.ShouldAutoNotify(c231, "2.3.1", "", "", true, false, now), "Manual check bypasses skip");
            AssertTrue(!UpdatePolicy.ShouldAutoNotify(c231, "", "2.3.1", until24h, false, false, now.AddHours(23)), "Snoozed within 24h");
            AssertTrue(UpdatePolicy.ShouldAutoNotify(c231, "", "2.3.1", until24h, false, false, now.AddHours(24)), "Snooze expires at 24h");
            AssertTrue(UpdatePolicy.ShouldAutoNotify(c240, "", "2.3.1", until24h, false, false, now.AddHours(1)), "Newer version not suppressed by old snooze");
        }

        private static void TestAppSettingsV220UpgradeAndSanitize()
        {
            // Legacy v2.2.0 JSON missing all 5 update fields
            string v220Json = "{"
                + "\"ScheduleEnabled\":true,\"StartHour\":2,\"StartMinute\":15,\"DurationMinutes\":90,"
                + "\"EnabledDays\":[false,true,true,true,true,true,false],"
                + "\"PreWarningMinutes\":10,\"ReminderMessage\":\"快睡覺\","
                + "\"AutoStartEnabled\":true,\"BlockControllerApps\":true,"
                + "\"ReminderMode\":\"AudioAndBanner\",\"MusicVolumePercent\":75,\"AutoMuteOnLock\":false,"
                + "\"SedentaryGuardEnabled\":true,\"WorkStartHour\":10,\"WorkStartMinute\":0,\"WorkEndHour\":19,\"WorkEndMinute\":30,"
                + "\"WorkEnabledDays\":[false,true,true,true,true,true,false],"
                + "\"EyeCareIntervalMinutes\":30,\"EyeCareDurationSeconds\":60,\"SedentaryMultiplier\":2,\"SedentaryBreakMinutes\":6"
                + "}";

            AppSettings upgraded = AppSettings.DeserializeFromJson(v220Json);
            AssertEqual(2, upgraded.StartHour, "Night start hour preserved");
            AssertEqual(75, upgraded.MusicVolumePercent, "Music volume preserved");
            AssertTrue(upgraded.SedentaryGuardEnabled, "Sedentary guard preserved");
            AssertTrue(upgraded.AutoCheckUpdates, "AutoCheckUpdates defaults true on v2.2.0 upgrade");
            AssertEqual("", upgraded.LastUpdateCheckUtc, "LastUpdateCheckUtc defaults empty");
            AssertEqual("", upgraded.SkippedUpdateVersion, "SkippedUpdateVersion defaults empty");
            AssertEqual("", upgraded.SnoozedUpdateVersion, "SnoozedUpdateVersion defaults empty");
            AssertEqual("", upgraded.SnoozedUntilUtc, "SnoozedUntilUtc defaults empty");

            // Round-trip & Clone & no /Date(
            upgraded.AutoCheckUpdates = false;
            upgraded.LastUpdateCheckUtc = "2026-12-21T09:00:00Z";
            upgraded.SkippedUpdateVersion = "2.3.1";
            upgraded.SnoozedUpdateVersion = "2.3.2";
            upgraded.SnoozedUntilUtc = "2026-12-22T09:00:00Z";

            string serialized = AppSettings.SerializeToJson(upgraded);
            AssertTrue(!serialized.Contains("/Date("), "Must never serialize /Date(...)/");

            AppSettings roundTrip = AppSettings.DeserializeFromJson(serialized);
            AssertTrue(!roundTrip.AutoCheckUpdates, "AutoCheckUpdates preserved");
            AssertEqual("2026-12-21T09:00:00Z", roundTrip.LastUpdateCheckUtc, "LastUpdateCheckUtc preserved");
            AssertEqual("2.3.1", roundTrip.SkippedUpdateVersion, "SkippedUpdateVersion preserved");
            AssertEqual("2.3.2", roundTrip.SnoozedUpdateVersion, "SnoozedUpdateVersion preserved");
            AssertEqual("2026-12-22T09:00:00Z", roundTrip.SnoozedUntilUtc, "SnoozedUntilUtc preserved");

            AppSettings cloned = roundTrip.Clone();
            AssertEqual("2.3.2", cloned.SnoozedUpdateVersion, "Clone preserved snooze version");

            // Invalid fields and unpaired snooze clear cleanly
            cloned.LastUpdateCheckUtc = "not-a-timestamp";
            cloned.SkippedUpdateVersion = "v2.3.1";
            cloned.SnoozedUpdateVersion = "2.3.2";
            cloned.SnoozedUntilUtc = "";
            cloned.Sanitize();
            AssertEqual("", cloned.LastUpdateCheckUtc, "Invalid timestamp cleared");
            AssertEqual("", cloned.SkippedUpdateVersion, "Invalid version cleared");
            AssertEqual("", cloned.SnoozedUpdateVersion, "Unpaired snooze version cleared");
            AssertEqual("", cloned.SnoozedUntilUtc, "Unpaired snooze until cleared");
        }

        private static void TestApplierQuotingPathAndArgParsing()
        {
            AssertEqual("simple", UpdateApplier.QuoteArg("simple"), "Simple arg unquoted");
            AssertEqual("\"C:\\My Folder\\App Dir\\\\\"", UpdateApplier.QuoteArg("C:\\My Folder\\App Dir\\"), "Trailing backslash escaped");
            AssertEqual("\"C:\\使用者\\Sleep Enforcer\\SleepEnforcer.exe\"", UpdateApplier.QuoteArg("C:\\使用者\\Sleep Enforcer\\SleepEnforcer.exe"), "Unicode and space quoted");
            AssertEqual("\"a\\\"b\"", UpdateApplier.QuoteArg("a\"b"), "Embedded quote escaped");

            string baseDir = Path.Combine(Path.GetTempPath(), "SleepEnforcerPathTest_" + Guid.NewGuid().ToString("N"));
            string allowed = Path.Combine(baseDir, "updates");
            string sibling = Path.Combine(baseDir, "updates_evil");
            AssertTrue(UpdateApplier.IsPathWithinDirectory(Path.Combine(allowed, "SleepEnforcer-v2.3.0.exe"), allowed), "Child allowed");
            AssertTrue(!UpdateApplier.IsPathWithinDirectory(Path.Combine(sibling, "SleepEnforcer-v2.3.0.exe"), allowed), "Prefix spoof blocked");
            AssertTrue(!UpdateApplier.IsPathWithinDirectory(Path.Combine(allowed, "..\\evil.exe"), allowed), "Parent traversal blocked");
            AssertTrue(!UpdateApplier.IsPathWithinDirectory(allowed, allowed), "Directory itself blocked");

            string[] cliArgs = new string[]
            {
                "--apply-update",
                "--target", @"C:\Apps\Sleep Enforcer\SleepEnforcer.exe",
                "--source", @"C:\Users\Test\AppData\Local\SleepEnforcer\updates\SleepEnforcer-v2.3.0.exe",
                "--wait-pid", "12345",
                "--expected-sha256", HashA.ToUpperInvariant(),
                "--expected-size", "123456",
                "--updated-from", "2.2.0"
            };
            UpdateApplyOptions parsed;
            string err;
            AssertTrue(UpdateApplier.TryParseApplyUpdateArgs(cliArgs, out parsed, out err), "Valid CLI args parse: " + err);
            AssertEqual(12345, parsed.WaitPid, "Parsed PID");
            AssertEqual(HashA, parsed.ExpectedSha256, "Parsed SHA lowercased");
            AssertEqual(123456L, parsed.ExpectedSize, "Parsed size");
            AssertEqual("2.2.0", parsed.UpdatedFromVersion, "Parsed updated-from");

            string updatedFrom;
            AssertTrue(UpdateApplier.TryParseUpdatedFromArg(new string[] { "--updated-from", "2.2.0" }, out updatedFrom), "UpdatedFrom parses");
            AssertEqual("2.2.0", updatedFrom, "UpdatedFrom value");
            AssertTrue(!UpdateApplier.TryParseUpdatedFromArg(new string[] { "--updated-from", "bad" }, out updatedFrom), "Invalid UpdatedFrom rejected");
        }

        private static void TestApplierIsolatedNormalApplyAndCleanup()
        {
            string root = CreateTempTestDir();
            try
            {
                string appDir = Path.Combine(root, "app dir 中文");
                string updatesDir = Path.Combine(root, "updates");
                Directory.CreateDirectory(appDir);
                Directory.CreateDirectory(updatesDir);

                string targetPath = Path.Combine(appDir, "SleepEnforcer.exe");
                string sourcePath = Path.Combine(updatesDir, "SleepEnforcer-v2.3.0.exe");
                byte[] oldBytes = Encoding.UTF8.GetBytes("OLD-BINARY-v2.2.0");
                byte[] newBytes = Encoding.UTF8.GetBytes("NEW-BINARY-v2.3.0-VERIFIED");
                File.WriteAllBytes(targetPath, oldBytes);
                File.WriteAllBytes(sourcePath, newBytes);
                File.WriteAllBytes(Path.Combine(updatesDir, "stale.part"), new byte[] { 1, 2, 3 });

                string expectedSha = UpdateApplier.ComputeFileSha256(sourcePath);

                // Spawn harmless short-lived child using this test executable itself (zero cmd.exe!)
                string selfExe = Assembly.GetExecutingAssembly().Location;
                ProcessStartInfo childPsi = new ProcessStartInfo(selfExe, "--sleep-child 350");
                childPsi.UseShellExecute = false;
                childPsi.CreateNoWindow = true;
                int childPid;
                using (Process child = Process.Start(childPsi))
                {
                    childPid = child.Id;
                    string relaunchedExe = "";
                    string relaunchedArgs = "";

                    UpdateApplyOptions opts = new UpdateApplyOptions();
                    opts.TargetPath = targetPath;
                    opts.SourcePath = sourcePath;
                    opts.AllowedSourceDirectory = updatesDir;
                    opts.WaitPid = childPid;
                    opts.ExpectedSha256 = expectedSha;
                    opts.ExpectedSize = newBytes.Length;
                    opts.UpdatedFromVersion = "2.2.0";
                    opts.RelaunchAfterApply = true;
                    opts.WaitTimeoutMs = 5000;
                    opts.WaitPollIntervalMs = 50;
                    opts.ProcessStarter = delegate(string exe, string a)
                    {
                        relaunchedExe = exe;
                        relaunchedArgs = a;
                        return true;
                    };

                    UpdateApplyResult result = UpdateApplier.ExecuteApply(opts);
                    AssertTrue(result.Success, "Normal apply should succeed: " + result.Message);
                    AssertTrue(result.Relaunched, "Should relaunch");
                    AssertEqual(targetPath, relaunchedExe, "Relaunched target path");
                    AssertEqual("--updated-from 2.2.0", relaunchedArgs, "Relaunch args");
                    AssertTrue(child.HasExited, "Child process exited before overwrite completed");
                }

                AssertEqual("NEW-BINARY-v2.3.0-VERIFIED", Encoding.UTF8.GetString(File.ReadAllBytes(targetPath)), "Target replaced with new bytes");
                AssertTrue(File.Exists(targetPath + ".bak"), ".bak created");
                AssertEqual("OLD-BINARY-v2.2.0", Encoding.UTF8.GetString(File.ReadAllBytes(targetPath + ".bak")), ".bak preserves old bytes");

                int cleaned = UpdateApplier.CleanupResidualFiles(targetPath, updatesDir);
                AssertTrue(cleaned >= 3, "Cleanup removed .bak, source .exe, and stale .part");
                AssertTrue(!File.Exists(targetPath + ".bak"), ".bak removed");
                AssertTrue(!File.Exists(sourcePath), "Temp source .exe removed");
                AssertTrue(!File.Exists(Path.Combine(updatesDir, "stale.part")), "Stale .part removed");
                AssertTrue(File.Exists(targetPath), "Target executable untouched by cleanup");
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestApplierTamperedChecksumRefusesOverwrite()
        {
            string root = CreateTempTestDir();
            try
            {
                string appDir = Path.Combine(root, "app");
                string updatesDir = Path.Combine(root, "updates");
                Directory.CreateDirectory(appDir);
                Directory.CreateDirectory(updatesDir);

                string targetPath = Path.Combine(appDir, "SleepEnforcer.exe");
                string sourcePath = Path.Combine(updatesDir, "SleepEnforcer-v2.3.0.exe");
                File.WriteAllBytes(targetPath, Encoding.UTF8.GetBytes("ORIGINAL"));
                File.WriteAllBytes(sourcePath, Encoding.UTF8.GetBytes("TAMPERED"));

                UpdateApplyOptions opts = new UpdateApplyOptions();
                opts.TargetPath = targetPath;
                opts.SourcePath = sourcePath;
                opts.AllowedSourceDirectory = updatesDir;
                opts.ExpectedSha256 = HashA; // wrong SHA-256
                opts.ExpectedSize = 8;
                opts.RelaunchAfterApply = false;

                UpdateApplyResult result = UpdateApplier.ExecuteApply(opts);
                AssertTrue(!result.Success && result.ErrorKind == UpdateErrorKind.ChecksumMismatch, "Tampered SHA must reject");
                AssertEqual("ORIGINAL", Encoding.UTF8.GetString(File.ReadAllBytes(targetPath)), "Target bytes untouched");
                AssertTrue(!File.Exists(targetPath + ".bak"), "No .bak created");
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestApplierOutOfBoundsSourceRefused()
        {
            string root = CreateTempTestDir();
            try
            {
                string appDir = Path.Combine(root, "app");
                string updatesDir = Path.Combine(root, "updates");
                string spoofDir = Path.Combine(root, "updates_evil");
                Directory.CreateDirectory(appDir);
                Directory.CreateDirectory(updatesDir);
                Directory.CreateDirectory(spoofDir);

                string targetPath = Path.Combine(appDir, "SleepEnforcer.exe");
                string spoofSource = Path.Combine(spoofDir, "SleepEnforcer-v2.3.0.exe");
                File.WriteAllBytes(targetPath, Encoding.UTF8.GetBytes("ORIGINAL"));
                File.WriteAllBytes(spoofSource, Encoding.UTF8.GetBytes("EVIL"));

                UpdateApplyOptions opts = new UpdateApplyOptions();
                opts.TargetPath = targetPath;
                opts.SourcePath = spoofSource;
                opts.AllowedSourceDirectory = updatesDir;
                opts.ExpectedSha256 = UpdateApplier.ComputeFileSha256(spoofSource);
                opts.ExpectedSize = 4;
                opts.RelaunchAfterApply = false;

                UpdateApplyResult result = UpdateApplier.ExecuteApply(opts);
                AssertTrue(!result.Success, "Prefix-spoofed source must be rejected");
                AssertEqual("ORIGINAL", Encoding.UTF8.GetString(File.ReadAllBytes(targetPath)), "Target untouched");
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestApplierIoExceptionRetriesAndRollsBack()
        {
            string root = CreateTempTestDir();
            try
            {
                string appDir = Path.Combine(root, "app");
                string updatesDir = Path.Combine(root, "updates");
                Directory.CreateDirectory(appDir);
                Directory.CreateDirectory(updatesDir);

                string targetPath = Path.Combine(appDir, "SleepEnforcer.exe");
                string sourcePath = Path.Combine(updatesDir, "SleepEnforcer-v2.3.0.exe");
                File.WriteAllBytes(targetPath, Encoding.UTF8.GetBytes("ORIGINAL-INTACT"));
                File.WriteAllBytes(sourcePath, Encoding.UTF8.GetBytes("NEW-BYTES"));

                FaultInjectingReplacer replacer = new FaultInjectingReplacer(targetPath, targetPath + ".new", new IOException("Simulated file lock"));
                int relaunchCount = 0;

                UpdateApplyOptions opts = new UpdateApplyOptions();
                opts.TargetPath = targetPath;
                opts.SourcePath = sourcePath;
                opts.AllowedSourceDirectory = updatesDir;
                opts.ExpectedSha256 = UpdateApplier.ComputeFileSha256(sourcePath);
                opts.ExpectedSize = 9;
                opts.RelaunchAfterApply = true;
                opts.ReplaceMaxAttempts = 10;
                opts.ReplaceRetryDelayMs = 1;
                opts.FileReplacer = replacer;
                opts.ProcessStarter = delegate(string exe, string a) { relaunchCount++; return true; };

                UpdateApplyResult result = UpdateApplier.ExecuteApply(opts);
                AssertTrue(!result.Success, "Should fail when Move(staging, target) throws IOException");
                AssertTrue(result.RolledBack, "Should report rolled back");
                AssertEqual(10, replacer.FailedStagingMoveAttempts, "Should retry 10 times on IOException");
                AssertEqual(1, relaunchCount, "Should relaunch original version after rollback");
                AssertEqual("ORIGINAL-INTACT", Encoding.UTF8.GetString(File.ReadAllBytes(targetPath)), "Original target fully restored");
                AssertTrue(!File.Exists(targetPath + ".new"), "Staging .new cleaned up");
                AssertTrue(!File.Exists(targetPath + ".bak"), ".bak moved back to target");
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestApplierUnauthorizedAccessImmediateRollback()
        {
            string root = CreateTempTestDir();
            try
            {
                string appDir = Path.Combine(root, "app");
                string updatesDir = Path.Combine(root, "updates");
                Directory.CreateDirectory(appDir);
                Directory.CreateDirectory(updatesDir);

                string targetPath = Path.Combine(appDir, "SleepEnforcer.exe");
                string sourcePath = Path.Combine(updatesDir, "SleepEnforcer-v2.3.0.exe");
                File.WriteAllBytes(targetPath, Encoding.UTF8.GetBytes("ORIGINAL-PROTECTED"));
                File.WriteAllBytes(sourcePath, Encoding.UTF8.GetBytes("NEW-BYTES"));

                FaultInjectingReplacer replacer = new FaultInjectingReplacer(targetPath, targetPath + ".new", new UnauthorizedAccessException("Access denied"));

                UpdateApplyOptions opts = new UpdateApplyOptions();
                opts.TargetPath = targetPath;
                opts.SourcePath = sourcePath;
                opts.AllowedSourceDirectory = updatesDir;
                opts.ExpectedSha256 = UpdateApplier.ComputeFileSha256(sourcePath);
                opts.ExpectedSize = 9;
                opts.RelaunchAfterApply = false;
                opts.ReplaceMaxAttempts = 10;
                opts.ReplaceRetryDelayMs = 1;
                opts.FileReplacer = replacer;

                UpdateApplyResult result = UpdateApplier.ExecuteApply(opts);
                AssertTrue(!result.Success && result.ErrorKind == UpdateErrorKind.PermissionDenied, "Must classify PermissionDenied");
                AssertTrue(result.RolledBack, "Must roll back .bak");
                AssertEqual(1, replacer.FailedStagingMoveAttempts, "Must NOT retry on UnauthorizedAccessException");
                AssertEqual("ORIGINAL-PROTECTED", Encoding.UTF8.GetString(File.ReadAllBytes(targetPath)), "Original target intact");
                AssertTrue(!File.Exists(targetPath + ".new"), ".new deleted");
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestCoordinatorGuardBusyDefersReminder()
        {
            string root = CreateTempTestDir();
            try
            {
                bool guardBusy = true;
                DateTime now = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc);
                FakeHttpClient http = new FakeHttpClient();
                http.ReleasesJson = "[{\"tag_name\":\"v2.3.0\",\"body\":\"Bug fixes\",\"html_url\":\"https://github.com/LegendaryBarney/SleepEnforcer/releases/tag/v2.3.0\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"SleepEnforcer.exe\",\"size\":10,\"browser_download_url\":\"https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v2.3.0/SleepEnforcer.exe\",\"digest\":\"sha256:" + HashA + "\"}]}]";
                FakeSettingsStore store = new FakeSettingsStore();
                FakeApplier applier = new FakeApplier(root);

                List<string> reminders = new List<string>();
                using (UpdateCoordinator coordinator = new UpdateCoordinator(
                    new SemanticVersion(2, 2, 0),
                    http,
                    store,
                    applier,
                    delegate { return guardBusy; },
                    delegate { return now; },
                    Path.Combine(root, "SleepEnforcer.exe"),
                    false))
                {
                    coordinator.ReminderRequested += delegate(object sender, UpdateCandidate c)
                    {
                        reminders.Add(c.Version.ToString());
                    };

                    AssertTrue(coordinator.CheckForUpdates(false), "Background check executes");
                    AssertEqual(0, reminders.Count, "No reminder while locked/sedentary break active");
                    AssertEqual(UpdateState.UpdateAvailable, coordinator.GetSnapshot().State, "Candidate cached");

                    guardBusy = false;
                    coordinator.OnGuardStateChanged();
                    AssertEqual(1, reminders.Count, "Pending reminder fires once after exiting guard");
                    AssertEqual("2.3.0", reminders[0], "Reminder version matches");

                    coordinator.OnGuardStateChanged();
                    AssertEqual(1, reminders.Count, "Pending reminder does not fire twice");
                }
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestCoordinatorChecksumResolutionFlows()
        {
            string root = CreateTempTestDir();
            try
            {
                FakeSettingsStore store = new FakeSettingsStore();
                FakeApplier applier = new FakeApplier(root);
                FakeHttpClient http = new FakeHttpClient();

                // Layer 2 SHA256SUMS.txt
                http.ReleasesJson = "[{\"tag_name\":\"v2.3.0\",\"body\":\"Notes\",\"draft\":false,\"prerelease\":false,\"assets\":["
                    + "{\"name\":\"SleepEnforcer.exe\",\"size\":10,\"browser_download_url\":\"https://github.com/a/SleepEnforcer.exe\"},"
                    + "{\"name\":\"SHA256SUMS.txt\",\"size\":100,\"browser_download_url\":\"https://github.com/a/SHA256SUMS.txt\"}"
                    + "]}]";
                http.TextFileResponse = HashB + " *SleepEnforcer.exe\n";

                using (UpdateCoordinator coord = new UpdateCoordinator(
                    new SemanticVersion(2, 2, 0), http, store, applier, delegate { return false; }, delegate { return DateTime.UtcNow; }, Path.Combine(root, "SleepEnforcer.exe"), false))
                {
                    coord.CheckForUpdates(true);
                    AssertEqual(UpdateState.UpdateAvailable, coord.GetSnapshot().State, "Layer 2 succeeds");
                    AssertEqual(HashB, coord.GetSnapshot().Candidate.ExpectedSha256, "Layer 2 hash applied");
                    AssertEqual("sha256sums", coord.GetSnapshot().Candidate.ChecksumSource, "Layer 2 source tag");

                    // Layer 2 RedirectBlocked MUST NOT fall through to layer 3
                    http.ReleasesJson = "[{\"tag_name\":\"v2.3.0\",\"body\":\"SHA-256: " + HashC + "\",\"draft\":false,\"prerelease\":false,\"assets\":["
                        + "{\"name\":\"SleepEnforcer.exe\",\"size\":10,\"browser_download_url\":\"https://github.com/a/SleepEnforcer.exe\"},"
                        + "{\"name\":\"SHA256SUMS.txt\",\"size\":100,\"browser_download_url\":\"https://github.com/a/SHA256SUMS.txt\"}"
                        + "]}]";
                    http.TextFileException = new UpdateException(UpdateErrorKind.RedirectBlocked, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.RedirectBlocked));
                    coord.CheckForUpdates(true);
                    AssertEqual(UpdateState.Error, coord.GetSnapshot().State, "RedirectBlocked on SHA256SUMS stops check");
                    AssertEqual(UpdateErrorKind.RedirectBlocked, coord.GetSnapshot().ErrorKind, "Error kind is RedirectBlocked");

                    // Layer 3 body fallback when no digest and no SHA256SUMS.txt
                    http.TextFileException = null;
                    http.ReleasesJson = "[{\"tag_name\":\"v2.3.0\",\"body\":\"SleepEnforcer.exe " + HashC + "\",\"draft\":false,\"prerelease\":false,\"assets\":["
                        + "{\"name\":\"SleepEnforcer.exe\",\"size\":10,\"browser_download_url\":\"https://github.com/a/SleepEnforcer.exe\"}"
                        + "]}]";
                    coord.CheckForUpdates(true);
                    AssertEqual(UpdateState.UpdateAvailable, coord.GetSnapshot().State, "Layer 3 succeeds");
                    AssertEqual(HashC, coord.GetSnapshot().Candidate.ExpectedSha256, "Layer 3 hash applied");
                    AssertEqual("body", coord.GetSnapshot().Candidate.ChecksumSource, "Layer 3 source tag");

                    // Missing all 3 layers -> MissingChecksum
                    http.ReleasesJson = "[{\"tag_name\":\"v2.3.0\",\"body\":\"No checksum here\",\"draft\":false,\"prerelease\":false,\"assets\":["
                        + "{\"name\":\"SleepEnforcer.exe\",\"size\":10,\"browser_download_url\":\"https://github.com/a/SleepEnforcer.exe\"}"
                        + "]}]";
                    coord.CheckForUpdates(true);
                    AssertEqual(UpdateState.Error, coord.GetSnapshot().State, "MissingChecksum errors");
                    AssertEqual(UpdateErrorKind.MissingChecksum, coord.GetSnapshot().ErrorKind, "Error kind is MissingChecksum");
                }
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestCoordinatorDownloadVerifyMismatchAndCancel()
        {
            string root = CreateTempTestDir();
            try
            {
                byte[] payload = Encoding.UTF8.GetBytes("VALID-NEW-EXE-DATA");
                string validSha = ComputeSha256(payload);

                FakeHttpClient http = new FakeHttpClient();
                http.ReleasesJson = "[{\"tag_name\":\"v2.3.0\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"SleepEnforcer.exe\",\"size\":" + payload.Length + ",\"browser_download_url\":\"https://github.com/a/SleepEnforcer.exe\",\"digest\":\"sha256:" + validSha + "\"}]}]";
                http.DownloadBytes = payload;

                FakeSettingsStore store = new FakeSettingsStore();
                WindowsUpdateApplier realApplier = new WindowsUpdateApplier(Path.Combine(root, "updates"));

                using (UpdateCoordinator coord = new UpdateCoordinator(
                    new SemanticVersion(2, 2, 0), http, store, realApplier, delegate { return false; }, delegate { return DateTime.UtcNow; }, Path.Combine(root, "SleepEnforcer.exe"), false))
                {
                    coord.CheckForUpdates(true);
                    AssertTrue(coord.DownloadAndVerifyCurrentCandidate(), "Valid download verifies");
                    AssertEqual(UpdateState.ReadyToInstall, coord.GetSnapshot().State, "State ReadyToInstall");
                    AssertEqual(100, coord.GetSnapshot().ProgressPercent, "Progress 100%");
                    AssertTrue(File.Exists(coord.GetSnapshot().VerifiedFilePath), "Verified file exists");

                    // Tampered download -> deletes .part and reports ChecksumMismatch
                    http.DownloadBytes = Encoding.UTF8.GetBytes("BAD-TAMPERED-BYTES");
                    AssertTrue(!coord.DownloadAndVerifyCurrentCandidate(), "Tampered download rejected");
                    AssertEqual(UpdateState.Error, coord.GetSnapshot().State, "State Error");
                    AssertEqual(UpdateErrorKind.ChecksumMismatch, coord.GetSnapshot().ErrorKind, "ChecksumMismatch reported");
                    AssertTrue(Directory.GetFiles(realApplier.UpdatesDirectory, "*.part").Length == 0, "No .part residual");

                    // Cancel -> restores UpdateAvailable (not Error) and cleans .part
                    http.DownloadException = new UpdateException(UpdateErrorKind.Cancelled, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Cancelled));
                    AssertTrue(!coord.DownloadAndVerifyCurrentCandidate(), "Cancelled returns false");
                    AssertEqual(UpdateState.UpdateAvailable, coord.GetSnapshot().State, "Cancel restores UpdateAvailable");
                    AssertEqual(UpdateErrorKind.None, coord.GetSnapshot().ErrorKind, "Cancel does not set ErrorKind");
                }
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestCoordinatorLaunchSafetySingleFlightAndBgError()
        {
            string root = CreateTempTestDir();
            try
            {
                byte[] payload = Encoding.UTF8.GetBytes("EXE-BYTES");
                string sha = ComputeSha256(payload);
                bool guardBusy = false;

                FakeHttpClient http = new FakeHttpClient();
                http.ReleasesJson = "[{\"tag_name\":\"v2.3.0\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"SleepEnforcer.exe\",\"size\":" + payload.Length + ",\"browser_download_url\":\"https://github.com/a/SleepEnforcer.exe\",\"digest\":\"sha256:" + sha + "\"}]}]";
                http.DownloadBytes = payload;

                FakeSettingsStore store = new FakeSettingsStore();
                FakeApplier applier = new FakeApplier(root);
                applier.StartResult = false;
                applier.StartError = "AV blocked";

                using (UpdateCoordinator coord = new UpdateCoordinator(
                    new SemanticVersion(2, 2, 0), http, store, applier, delegate { return guardBusy; }, delegate { return DateTime.UtcNow; }, Path.Combine(root, "SleepEnforcer.exe"), false))
                {
                    coord.CheckForUpdates(true);

                    // Background network failure does NOT clobber known UpdateAvailable candidate
                    http.FetchException = new UpdateException(UpdateErrorKind.RateLimited, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.RateLimited));
                    store.LastUpdateCheckUtc = "";
                    coord.CheckForUpdates(false);
                    AssertEqual(UpdateState.UpdateAvailable, coord.GetSnapshot().State, "Silent bg error keeps known UpdateAvailable");

                    http.FetchException = null;
                    AssertTrue(coord.DownloadAndVerifyCurrentCandidate(), "Download ready");

                    // Refuse launch while guard busy
                    guardBusy = true;
                    string err;
                    AssertTrue(!coord.TryLaunchVerifiedUpdate(out err), "Refuses launch during lock/sedentary break");
                    AssertEqual(UpdateState.ReadyToInstall, coord.GetSnapshot().State, "Stays ReadyToInstall");
                    AssertEqual(0, applier.StartCallCount, "StartApplyUpdate not called during guard busy");

                    // Start failure keeps Error(ApplyFailed)
                    guardBusy = false;
                    AssertTrue(!coord.TryLaunchVerifiedUpdate(out err), "Start failure returns false");
                    AssertEqual(UpdateState.Error, coord.GetSnapshot().State, "Start failure moves to Error");
                    AssertEqual(UpdateErrorKind.ApplyFailed, coord.GetSnapshot().ErrorKind, "ApplyFailed error");

                    // Single-flight blocks re-entrant CheckForUpdates while first fetch is inside callback
                    bool nestedResult = true;
                    http.OnFetchEntered = delegate
                    {
                        nestedResult = coord.CheckForUpdates(true);
                    };
                    coord.CheckForUpdates(true);
                    AssertTrue(!nestedResult, "Single-flight blocked concurrent check");
                }
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestCoordinatorSnoozeAndSkipPersist()
        {
            string root = CreateTempTestDir();
            try
            {
                DateTime now = new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc);
                FakeHttpClient http = new FakeHttpClient();
                http.ReleasesJson = "[{\"tag_name\":\"v2.3.1\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"SleepEnforcer.exe\",\"size\":10,\"browser_download_url\":\"https://github.com/a/SleepEnforcer.exe\",\"digest\":\"sha256:" + HashA + "\"}]}]";
                FakeSettingsStore store = new FakeSettingsStore();
                FakeApplier applier = new FakeApplier(root);

                using (UpdateCoordinator coord = new UpdateCoordinator(
                    new SemanticVersion(2, 2, 0), http, store, applier, delegate { return false; }, delegate { return now; }, Path.Combine(root, "SleepEnforcer.exe"), false))
                {
                    coord.CheckForUpdates(true);
                    coord.SnoozeCurrentCandidate();
                    AssertEqual("2.3.1", store.SnoozedUpdateVersion, "Snooze stores pure semver");
                    AssertEqual(UpdatePolicy.FormatIsoUtc(now.AddHours(24)), store.SnoozedUntilUtc, "Snooze stores +24h UTC");

                    coord.SkipCurrentCandidate();
                    AssertEqual("2.3.1", store.SkippedUpdateVersion, "Skip stores pure semver");
                }
            }
            finally
            {
                DeleteDirQuietly(root);
            }
        }

        private static void TestTls12EnabledFlag()
        {
            UpdateHttpClient.EnsureTls12Enabled();
            int proto = (int)System.Net.ServicePointManager.SecurityProtocol;
            AssertTrue((proto & 3072) == 3072, "TLS 1.2 (3072) flag must be enabled");
        }

        private static GitHubReleaseDto MakeRelease(
            string tag,
            bool draft,
            bool prerelease,
            string assetName,
            long size,
            string digest,
            string downloadUrl)
        {
            GitHubReleaseDto dto = new GitHubReleaseDto();
            dto.TagName = tag;
            dto.Name = tag;
            dto.Draft = draft;
            dto.Prerelease = prerelease;
            dto.HtmlUrl = "https://github.com/LegendaryBarney/SleepEnforcer/releases/tag/" + tag;
            dto.Body = "Release notes for " + tag;
            dto.Assets = new GitHubAssetDto[]
            {
                new GitHubAssetDto
                {
                    Name = assetName,
                    Size = size,
                    Digest = digest,
                    BrowserDownloadUrl = downloadUrl
                }
            };
            return dto;
        }

        private static UpdateCandidate MakeCandidate(string ver, long size, string sha)
        {
            SemanticVersion v;
            SemanticVersion.TryParse(ver, out v);
            return new UpdateCandidate(
                UpdateChannel.Windows,
                v,
                "v" + ver,
                "v" + ver,
                UpdatePolicy.ReleasesPageUrl,
                "notes",
                "notes",
                "SleepEnforcer.exe",
                "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/v" + ver + "/SleepEnforcer.exe",
                size,
                sha,
                "",
                "digest",
                "");
        }

        private static string ComputeSha256(byte[] data)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private static string CreateTempTestDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "SleepEnforcerUpdateTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void DeleteDirQuietly(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
            }
        }

        private sealed class FaultInjectingReplacer : IFileReplacer
        {
            private readonly string _failMoveDest;
            private readonly string _failMoveSource;
            private readonly Exception _exceptionToThrow;

            public int FailedStagingMoveAttempts { get; private set; }

            public FaultInjectingReplacer(string failMoveDest, string failMoveSource, Exception exceptionToThrow)
            {
                _failMoveDest = failMoveDest;
                _failMoveSource = failMoveSource;
                _exceptionToThrow = exceptionToThrow;
            }

            public void CopyFile(string sourcePath, string destinationPath, bool overwrite)
            {
                File.Copy(sourcePath, destinationPath, overwrite);
            }

            public void MoveFile(string sourcePath, string destinationPath)
            {
                if (string.Equals(sourcePath, _failMoveSource, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(destinationPath, _failMoveDest, StringComparison.OrdinalIgnoreCase))
                {
                    FailedStagingMoveAttempts++;
                    throw _exceptionToThrow;
                }
                File.Move(sourcePath, destinationPath);
            }

            public void DeleteFile(string path)
            {
                File.Delete(path);
            }

            public bool FileExists(string path)
            {
                return File.Exists(path);
            }
        }

        private sealed class FakeHttpClient : IUpdateHttpClient
        {
            public string ReleasesJson = "[]";
            public string TextFileResponse = "";
            public byte[] DownloadBytes = new byte[0];
            public Exception FetchException;
            public Exception TextFileException;
            public Exception DownloadException;
            public Action OnFetchEntered;

            public string FetchReleasesJson(CancellationToken cancellationToken)
            {
                if (OnFetchEntered != null)
                {
                    Action cb = OnFetchEntered;
                    OnFetchEntered = null;
                    cb();
                }
                if (FetchException != null) throw FetchException;
                return ReleasesJson;
            }

            public string FetchTextFile(string url, long maxBytes, int connectTimeoutMs, int readTimeoutMs, CancellationToken cancellationToken)
            {
                if (TextFileException != null) throw TextFileException;
                return TextFileResponse;
            }

            public void DownloadFile(string url, string destinationPartPath, long maxBytes, int connectTimeoutMs, int readTimeoutMs, Action<long, long> progressCallback, CancellationToken cancellationToken)
            {
                if (DownloadException != null) throw DownloadException;
                File.WriteAllBytes(destinationPartPath, DownloadBytes);
                if (progressCallback != null)
                {
                    progressCallback(DownloadBytes.Length, DownloadBytes.Length);
                }
            }
        }

        private sealed class FakeSettingsStore : IUpdateSettingsStore
        {
            public bool AutoCheckUpdates { get; set; }
            public string LastUpdateCheckUtc { get; set; }
            public string SkippedUpdateVersion { get; set; }
            public string SnoozedUpdateVersion { get; set; }
            public string SnoozedUntilUtc { get; set; }

            public FakeSettingsStore()
            {
                AutoCheckUpdates = true;
                LastUpdateCheckUtc = "";
                SkippedUpdateVersion = "";
                SnoozedUpdateVersion = "";
                SnoozedUntilUtc = "";
            }

            public void SaveCheckTimestamp(string utcIso)
            {
                LastUpdateCheckUtc = utcIso ?? "";
            }

            public void SaveSkippedVersion(string versionString)
            {
                SkippedUpdateVersion = versionString ?? "";
            }

            public void SaveSnooze(string versionString, string untilUtcIso)
            {
                SnoozedUpdateVersion = versionString ?? "";
                SnoozedUntilUtc = untilUtcIso ?? "";
            }
        }

        private sealed class FakeApplier : IUpdateApplier
        {
            public string UpdatesDirectory { get; private set; }
            public bool StartResult = true;
            public string StartError = "";
            public int StartCallCount { get; private set; }

            public FakeApplier(string root)
            {
                UpdatesDirectory = Path.Combine(root, "updates");
                Directory.CreateDirectory(UpdatesDirectory);
            }

            public bool VerifyFile(string filePath, long expectedSize, string expectedSha256, out UpdateErrorKind errorKind, out string errorMessage)
            {
                return UpdateApplier.VerifyFileIntegrity(filePath, expectedSize, expectedSha256, out errorKind, out errorMessage);
            }

            public bool StartApplyUpdate(UpdateApplyOptions options, out string errorMessage)
            {
                StartCallCount++;
                errorMessage = StartError;
                return StartResult;
            }
        }
    }
}
