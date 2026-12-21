package com.sleepenforcer.domain.update

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdatePolicyTest {

    private val hashA = "a".repeat(64)
    private val hashB = "b".repeat(64)
    private val hashMixed = "0123456789AbCdEf".repeat(4)
    private val hashMixedLower = hashMixed.lowercase()

    // --- SemanticVersion & Tag Parsing ---

    @Test
    fun semanticVersionComparesMajorMinorPatchStrictly() {
        val v120 = SemanticVersion(1, 2, 0)
        val v121 = SemanticVersion(1, 2, 1)
        val v130 = SemanticVersion(1, 3, 0)
        val v200 = SemanticVersion(2, 0, 0)

        assertTrue(UpdatePolicy.isNewerVersion(v121, v120))
        assertTrue(UpdatePolicy.isNewerVersion(v130, v121))
        assertTrue(UpdatePolicy.isNewerVersion(v200, v130))
        assertFalse(UpdatePolicy.isNewerVersion(v120, v120))
        assertFalse(UpdatePolicy.isNewerVersion(v120, v121))
        assertEquals("1.2.0", v120.toPlainString())
        assertEquals("android-v1.2.0", v120.toDisplayTag(UpdateChannel.ANDROID))
        assertEquals("v1.2.0", v120.toDisplayTag(UpdateChannel.WINDOWS))
    }

    @Test
    fun semanticVersionParseRejectsPrefixesSuffixesAndOverflow() {
        assertEquals(SemanticVersion(1, 2, 3), SemanticVersion.parse("1.2.3"))
        assertEquals(SemanticVersion(0, 0, 0), SemanticVersion.parse("0.0.0"))
        assertEquals(SemanticVersion(1, 2, 3), SemanticVersion.parse(" 1.2.3 "))
        assertNull(SemanticVersion.parse(null))
        assertNull(SemanticVersion.parse(""))
        assertNull(SemanticVersion.parse("v1.2.3"))
        assertNull(SemanticVersion.parse("android-v1.2.3"))
        assertNull(SemanticVersion.parse("1.2"))
        assertNull(SemanticVersion.parse("1.2.3-beta.1"))
        assertNull(SemanticVersion.parse("1.2.3+build"))
        assertNull(SemanticVersion.parse("999999999999999.0.0"))
        assertNull(SemanticVersion.parse("-1.0.0"))
    }

    @Test(expected = IllegalArgumentException::class)
    fun semanticVersionRejectsNegativeComponent() {
        SemanticVersion(-1, 0, 0)
    }

    @Test
    fun parseReleaseTagEnforcesChannelIsolationCaseAndNoTrailingNewline() {
        assertEquals(
            SemanticVersion(1, 2, 0),
            UpdatePolicy.parseReleaseTag("android-v1.2.0", UpdateChannel.ANDROID)
        )
        assertNull(UpdatePolicy.parseReleaseTag("v1.2.0", UpdateChannel.ANDROID))
        assertNull(UpdatePolicy.parseReleaseTag("Android-v1.2.0", UpdateChannel.ANDROID))
        assertNull(UpdatePolicy.parseReleaseTag("android-v1.2.0-beta.1", UpdateChannel.ANDROID))
        assertNull(UpdatePolicy.parseReleaseTag("android-v1.2", UpdateChannel.ANDROID))
        assertNull(UpdatePolicy.parseReleaseTag("android-v1.2.0\n", UpdateChannel.ANDROID))
        assertNull(UpdatePolicy.parseReleaseTag(" android-v1.2.0 ", UpdateChannel.ANDROID))
        assertNull(UpdatePolicy.parseReleaseTag("android-v2147483648.0.0", UpdateChannel.ANDROID))

        assertEquals(
            SemanticVersion(2, 3, 0),
            UpdatePolicy.parseReleaseTag("v2.3.0", UpdateChannel.WINDOWS)
        )
        assertNull(UpdatePolicy.parseReleaseTag("android-v2.3.0", UpdateChannel.WINDOWS))
        assertNull(UpdatePolicy.parseReleaseTag("V2.3.0", UpdateChannel.WINDOWS))
        assertNull(UpdatePolicy.parseReleaseTag("v2.3.0-rc.1", UpdateChannel.WINDOWS))
        assertNull(UpdatePolicy.parseReleaseTag("v2.3.0\n", UpdateChannel.WINDOWS))
    }

    // --- HTTPS Allowlist & Redirect ---

    @Test
    fun allowlistAcceptsOnlyFourExactHttpsHostsOnDefaultPortWithoutUserInfo() {
        val allowed = listOf(
            "https://api.github.com/repos/LegendaryBarney/SleepEnforcer/releases?per_page=20",
            "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.2.0/SleepEnforcer-Android-v1.2.0.apk",
            "https://objects.githubusercontent.com/github-production-release-asset-123/file.apk",
            "https://release-assets.githubusercontent.com/github-production-release-asset-123/file.apk",
            "HTTPS://API.GITHUB.COM:443/repos/LegendaryBarney/SleepEnforcer/releases"
        )
        for (url in allowed) {
            assertTrue("Expected allowed: $url", UpdatePolicy.isAllowedHttpsUrl(url))
        }

        val blocked = listOf(
            null,
            "",
            "   ",
            "http://api.github.com/repos/LegendaryBarney/SleepEnforcer/releases",
            "file:///tmp/app.apk",
            "ftp://github.com/app.apk",
            "https://evil.com/app.apk",
            "https://api.github.com.evil.com/app.apk",
            "https://evil-github.com/app.apk",
            "https://sub.objects.githubusercontent.com/app.apk",
            "https://github.com./app.apk",
            "https://api.github.com@evil.com/app.apk",
            "https://user:pass@github.com/app.apk",
            "https://@github.com/app.apk",
            "https://github.com:8443/app.apk",
            "https://github.com:80/app.apk",
            "https://github.com\\@evil.com/app.apk",
            "https://github.com/path\r\nInjected: true",
            " https://github.com/app.apk"
        )
        for (url in blocked) {
            assertFalse("Expected blocked: $url", UpdatePolicy.isAllowedHttpsUrl(url))
        }
    }

    @Test
    fun redirectValidationSupportsRelativeAbsoluteAndBlocksUnsafeOrExcessiveHops() {
        val base = "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.2.0/app.apk"

        val absFollow = UpdatePolicy.resolveAndValidateRedirect(
            currentUrl = base,
            statusCode = 302,
            locationHeader = "https://objects.githubusercontent.com/blob/123",
            hopCount = 0
        )
        assertTrue(absFollow is RedirectDecision.Follow)
        absFollow as RedirectDecision.Follow
        assertEquals("https://objects.githubusercontent.com/blob/123", absFollow.nextUrl)
        assertEquals(1, absFollow.nextHopCount)

        val relFollow = UpdatePolicy.resolveAndValidateRedirect(
            currentUrl = base,
            statusCode = 307,
            locationHeader = "/LegendaryBarney/SleepEnforcer/releases/download/android-v1.2.1/app.apk",
            hopCount = 4
        )
        assertTrue(relFollow is RedirectDecision.Follow)
        relFollow as RedirectDecision.Follow
        assertEquals(
            "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.2.1/app.apk",
            relFollow.nextUrl
        )
        assertEquals(5, relFollow.nextHopCount)

        // All 5 redirect status codes accepted
        for (code in listOf(301, 302, 303, 307, 308)) {
            assertTrue(
                UpdatePolicy.resolveAndValidateRedirect(base, code, "https://release-assets.githubusercontent.com/a", 0)
                    is RedirectDecision.Follow
            )
        }

        // 6th hop (hopCount == 5) blocked
        assertTrue(
            UpdatePolicy.resolveAndValidateRedirect(base, 302, "https://objects.githubusercontent.com/a", 5)
                is RedirectDecision.Blocked
        )
        // Non-redirect status blocked
        assertTrue(
            UpdatePolicy.resolveAndValidateRedirect(base, 304, "https://objects.githubusercontent.com/a", 0)
                is RedirectDecision.Blocked
        )
        // Downgrade to http blocked
        assertTrue(
            UpdatePolicy.resolveAndValidateRedirect(base, 302, "http://objects.githubusercontent.com/a", 0)
                is RedirectDecision.Blocked
        )
        // Evil host blocked
        assertTrue(
            UpdatePolicy.resolveAndValidateRedirect(base, 302, "https://evil.example/a.apk", 0)
                is RedirectDecision.Blocked
        )
        // Protocol-relative evil host blocked
        assertTrue(
            UpdatePolicy.resolveAndValidateRedirect(base, 302, "//evil.example/a.apk", 0)
                is RedirectDecision.Blocked
        )
        // UserInfo spoof blocked
        assertTrue(
            UpdatePolicy.resolveAndValidateRedirect(base, 302, "https://github.com@evil.example/a.apk", 0)
                is RedirectDecision.Blocked
        )
        // Missing location blocked
        assertTrue(
            UpdatePolicy.resolveAndValidateRedirect(base, 302, null, 0)
                is RedirectDecision.Blocked
        )
        assertTrue(
            UpdatePolicy.resolveAndValidateRedirect(base, 302, "   ", 0)
                is RedirectDecision.Blocked
        )
        // CRLF injection blocked
        assertTrue(
            UpdatePolicy.resolveAndValidateRedirect(base, 302, "https://github.com/a\r\nX-Evil: 1", 0)
                is RedirectDecision.Blocked
        )
    }

    // --- Asset Matching & Candidate Selection ---

    @Test
    fun androidCandidateSelectionFiltersDraftPrereleaseOtherChannelAndSelectsHighestVersion() {
        val current = SemanticVersion(1, 1, 0)
        val releases = listOf(
            ReleaseInfo(
                tagName = "v2.5.0",
                assets = listOf(apkAsset("SleepEnforcer.exe", 120_000L, "sha256:$hashA"))
            ),
            ReleaseInfo(
                tagName = "android-v1.9.0",
                draft = true,
                assets = listOf(apkAsset("SleepEnforcer-Android-v1.9.0.apk", 30_000_000L, "sha256:$hashA"))
            ),
            ReleaseInfo(
                tagName = "android-v1.8.0",
                prerelease = true,
                assets = listOf(apkAsset("SleepEnforcer-Android-v1.8.0.apk", 30_000_000L, "sha256:$hashA"))
            ),
            ReleaseInfo(
                tagName = "android-v1.2.0",
                assets = listOf(apkAsset("SleepEnforcer-Android-v1.2.0.apk", 28_000_000L, "sha256:$hashA"))
            ),
            ReleaseInfo(
                tagName = "android-v1.3.0",
                name = "Android 1.3.0",
                body = "## 更新內容\n- 新增自動更新\n- 修正已知問題",
                htmlUrl = "https://github.com/LegendaryBarney/SleepEnforcer/releases/tag/android-v1.3.0",
                assets = listOf(
                    apkAsset("SleepEnforcer-Android-v1.3.0.apk", 29_000_000L, "sha256:$hashMixed")
                )
            ),
            ReleaseInfo(
                tagName = "android-v1.7.0",
                assets = listOf(
                    apkAsset("app-arm64.apk", 29_000_000L),
                    apkAsset("app-x86.apk", 29_000_000L)
                )
            )
        )

        val result = UpdatePolicy.selectBestCandidate(releases, current, UpdateChannel.ANDROID)
        assertTrue(result is CandidateSelectionResult.Selected)
        val candidate = (result as CandidateSelectionResult.Selected).candidate
        assertEquals(SemanticVersion(1, 3, 0), candidate.version)
        assertEquals("android-v1.3.0", candidate.tagName)
        assertEquals("SleepEnforcer-Android-v1.3.0.apk", candidate.asset.name)
        assertEquals(hashMixedLower, candidate.expectedSha256)
        assertFalse(candidate.needsChecksumDownload)
        assertEquals("更新內容\n新增自動更新\n修正已知問題", candidate.summary)
    }

    @Test
    fun androidAssetMatchingSupportsUniqueApkFallbackAndRejectsZeroOrAmbiguous() {
        val v130 = SemanticVersion(1, 3, 0)
        val uniqueFallback = ReleaseInfo(
            tagName = "android-v1.3.0",
            assets = listOf(
                apkAsset("SleepEnforcer-custom-release.apk", 25_000_000L),
                ReleaseAssetInfo("SHA256SUMS.txt", "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.3.0/SHA256SUMS.txt", 128L)
            )
        )
        assertEquals(
            "SleepEnforcer-custom-release.apk",
            UpdatePolicy.findTargetAsset(uniqueFallback, v130, UpdateChannel.ANDROID)?.name
        )

        val exactPreferred = ReleaseInfo(
            tagName = "android-v1.3.0",
            assets = listOf(
                apkAsset("other.apk", 25_000_000L),
                apkAsset("sleepenforcer-android-v1.3.0.apk", 26_000_000L)
            )
        )
        assertEquals(
            "sleepenforcer-android-v1.3.0.apk",
            UpdatePolicy.findTargetAsset(exactPreferred, v130, UpdateChannel.ANDROID)?.name
        )

        val ambiguous = ReleaseInfo(
            tagName = "android-v1.3.0",
            assets = listOf(
                apkAsset("a.apk", 25_000_000L),
                apkAsset("b.apk", 26_000_000L)
            )
        )
        assertNull(UpdatePolicy.findTargetAsset(ambiguous, v130, UpdateChannel.ANDROID))

        val noApk = ReleaseInfo(
            tagName = "android-v1.3.0",
            assets = listOf(apkAsset("SleepEnforcer.exe", 120_000L))
        )
        assertNull(UpdatePolicy.findTargetAsset(noApk, v130, UpdateChannel.ANDROID))
    }

    @Test
    fun selectBestCandidateRejectsUntrustedAssetUrlOrInvalidSizeAndSanitizesHtmlUrl() {
        val current = SemanticVersion(1, 1, 0)

        val badUrlRelease = listOf(
            ReleaseInfo(
                tagName = "android-v1.2.0",
                assets = listOf(
                    ReleaseAssetInfo(
                        name = "SleepEnforcer-Android-v1.2.0.apk",
                        browserDownloadUrl = "https://evil.example/SleepEnforcer-Android-v1.2.0.apk",
                        size = 20_000_000L,
                        digest = "sha256:$hashA"
                    )
                )
            )
        )
        val badUrlResult = UpdatePolicy.selectBestCandidate(badUrlRelease, current, UpdateChannel.ANDROID)
        assertTrue(badUrlResult is CandidateSelectionResult.Rejected)
        assertEquals(UpdateErrorKind.RedirectBlocked, (badUrlResult as CandidateSelectionResult.Rejected).errorKind)

        val zeroSizeRelease = listOf(
            ReleaseInfo(
                tagName = "android-v1.2.0",
                assets = listOf(apkAsset("SleepEnforcer-Android-v1.2.0.apk", 0L, "sha256:$hashA"))
            )
        )
        assertEquals(
            UpdateErrorKind.SizeMismatch,
            (UpdatePolicy.selectBestCandidate(zeroSizeRelease, current, UpdateChannel.ANDROID) as CandidateSelectionResult.Rejected).errorKind
        )

        val oversizeRelease = listOf(
            ReleaseInfo(
                tagName = "android-v1.2.0",
                assets = listOf(
                    apkAsset("SleepEnforcer-Android-v1.2.0.apk", UpdatePolicy.MAX_ANDROID_APK_BYTES + 1L, "sha256:$hashA")
                )
            )
        )
        assertEquals(
            UpdateErrorKind.SizeMismatch,
            (UpdatePolicy.selectBestCandidate(oversizeRelease, current, UpdateChannel.ANDROID) as CandidateSelectionResult.Rejected).errorKind
        )

        val badHtmlUrlRelease = listOf(
            ReleaseInfo(
                tagName = "android-v1.2.0",
                htmlUrl = "javascript:alert(1)",
                assets = listOf(apkAsset("SleepEnforcer-Android-v1.2.0.apk", 20_000_000L, "sha256:$hashA"))
            )
        )
        val selected = (UpdatePolicy.selectBestCandidate(badHtmlUrlRelease, current, UpdateChannel.ANDROID) as CandidateSelectionResult.Selected).candidate
        assertEquals(UpdatePolicy.RELEASES_PAGE_URL, selected.htmlUrl)
    }

    @Test
    fun selectBestCandidateReturnsUpToDateWhenOnlySameOrOlderVersionsExist() {
        val releases = listOf(
            ReleaseInfo(
                tagName = "android-v1.2.0",
                assets = listOf(apkAsset("SleepEnforcer-Android-v1.2.0.apk", 28_000_000L, "sha256:$hashA"))
            ),
            ReleaseInfo(
                tagName = "android-v1.1.0",
                assets = listOf(apkAsset("SleepEnforcer-Android-v1.1.0.apk", 28_000_000L, "sha256:$hashA"))
            )
        )
        assertEquals(
            CandidateSelectionResult.UpToDate,
            UpdatePolicy.selectBestCandidate(releases, SemanticVersion(1, 2, 0), UpdateChannel.ANDROID)
        )
    }

    // --- Three-Layer SHA-256 Resolution & Verification ---

    @Test
    fun sha256ResolutionEnforcesStrictThreeLayerPriorityAndChecksumDownloadDeferral() {
        val assetWithDigest = apkAsset("SleepEnforcer-Android-v1.2.0.apk", 20_000_000L, "sha256:$hashA")
        val sumsText = "$hashB  SleepEnforcer-Android-v1.2.0.apk\n"
        val bodyText = "SleepEnforcer-Android-v1.2.0.apk: $hashMixed"

        // Layer 1 beats Layer 2 and Layer 3
        assertEquals(hashA, UpdatePolicy.resolveExpectedSha256(assetWithDigest, bodyText, sumsText))

        // Layer 2 beats Layer 3 when digest is missing or malformed
        val assetBadDigest = apkAsset("SleepEnforcer-Android-v1.2.0.apk", 20_000_000L, "sha256:not-valid")
        assertEquals(hashB, UpdatePolicy.resolveExpectedSha256(assetBadDigest, bodyText, sumsText))

        // Layer 3 used when Layer 1 and Layer 2 yield no match
        assertEquals(hashMixedLower, UpdatePolicy.resolveExpectedSha256(assetBadDigest, bodyText, null))

        // Deferral via selectBestCandidate: Layer 2 asset present prevents premature Layer 3 lock-in
        val releaseWithSums = ReleaseInfo(
            tagName = "android-v1.2.0",
            body = bodyText,
            assets = listOf(
                assetBadDigest,
                ReleaseAssetInfo(
                    name = "SHA256SUMS.txt",
                    browserDownloadUrl = "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.2.0/SHA256SUMS.txt",
                    size = 128L
                )
            )
        )
        val selected = (UpdatePolicy.selectBestCandidate(
            listOf(releaseWithSums),
            SemanticVersion(1, 1, 0),
            UpdateChannel.ANDROID
        ) as CandidateSelectionResult.Selected).candidate
        assertNull(selected.expectedSha256)
        assertTrue(selected.needsChecksumDownload)
        assertNotNull(selected.checksumAsset)

        val finalized = UpdatePolicy.finalizeCandidateChecksum(selected, sumsText)
        assertTrue(finalized is UpdateCheckResult.UpdateAvailable)
        assertEquals(hashB, (finalized as UpdateCheckResult.UpdateAvailable).candidate.expectedSha256)
    }

    @Test
    fun parseSha256SumsSupportsBinaryMarkerDotSlashAndRejectsConflicts() {
        val target = "SleepEnforcer-Android-v1.2.0.apk"
        val sums = """
            # comment line
            $hashA *./SleepEnforcer-Android-v1.2.0.apk
            $hashB  SleepEnforcer.exe
        """.trimIndent()
        assertEquals(hashA, UpdatePolicy.parseSha256Sums(sums, target))

        val conflicting = """
            $hashA  $target
            $hashB  ./$target
        """.trimIndent()
        assertNull(UpdatePolicy.parseSha256Sums(conflicting, target))

        val duplicateSame = """
            $hashA  $target
            ${hashA.uppercase()} *$target
        """.trimIndent()
        assertEquals(hashA, UpdatePolicy.parseSha256Sums(duplicateSame, target))

        val wrongSubdir = "$hashA  sub/$target"
        assertNull(UpdatePolicy.parseSha256Sums(wrongSubdir, target))
    }

    @Test
    fun parseSha256FromReleaseBodyHandlesAssociationUniqueAndRejectsAmbiguity() {
        val target = "SleepEnforcer-Android-v1.2.0.apk"

        // Same line association beats another asset hash elsewhere
        val sameLine = """
            Windows SleepEnforcer.exe: $hashA
            Android $target: `$hashMixed`
        """.trimIndent()
        assertEquals(hashMixedLower, UpdatePolicy.parseSha256FromReleaseBody(sameLine, target))

        // Adjacent line association (skips neighbor belonging to .exe)
        val adjacentSkippingOther = """
            Windows SleepEnforcer.exe ($hashA)
            Android $target
            `$hashB`
        """.trimIndent()
        assertEquals(hashB, UpdatePolicy.parseSha256FromReleaseBody(adjacentSkippingOther, target))

        // Ambiguous adjacent hashes with no other filename -> fail closed
        val ambiguousAdjacent = """
            $hashA
            $target
            $hashB
        """.trimIndent()
        assertNull(UpdatePolicy.parseSha256FromReleaseBody(ambiguousAdjacent, target))

        // Unique hash in entire body without filename -> accepted
        val unique = "檢驗值：\n`$hashA`\n完成"
        assertEquals(hashA, UpdatePolicy.parseSha256FromReleaseBody(unique, target))

        // Multiple unassociated hashes -> MUST reject (MissingChecksum)
        val multiUnassociated = """
            Windows: $hashA
            Android: $hashB
        """.trimIndent()
        assertNull(UpdatePolicy.parseSha256FromReleaseBody(multiUnassociated, target))

        // Verify finalizeCandidateChecksum returns MissingChecksum
        val releaseNoHash = ReleaseInfo(
            tagName = "android-v1.2.0",
            body = multiUnassociated,
            assets = listOf(apkAsset(target, 20_000_000L))
        )
        val candidate = (UpdatePolicy.selectBestCandidate(
            listOf(releaseNoHash),
            SemanticVersion(1, 1, 0),
            UpdateChannel.ANDROID
        ) as CandidateSelectionResult.Selected).candidate
        val result = UpdatePolicy.finalizeCandidateChecksum(candidate, null)
        assertTrue(result is UpdateCheckResult.Failure)
        assertEquals(UpdateErrorKind.MissingChecksum, (result as UpdateCheckResult.Failure).errorKind)
    }

    @Test
    fun verifySha256ConstantTimeComparesCaseInsensitivelyAndRejectsInvalidHex() {
        assertTrue(UpdatePolicy.verifySha256ConstantTime(hashMixed, hashMixedLower))
        assertFalse(UpdatePolicy.verifySha256ConstantTime(hashA, hashB))
        assertFalse(UpdatePolicy.verifySha256ConstantTime(hashA.dropLast(1) + "b", hashA))
        assertFalse(UpdatePolicy.verifySha256ConstantTime("short", "short"))
        assertFalse(UpdatePolicy.verifySha256ConstantTime("g".repeat(64), "g".repeat(64)))
        assertFalse(UpdatePolicy.verifySha256ConstantTime(null, hashA))
    }

    // --- Cooldown, Skip, Schedule Due & Lock Yield ---

    @Test
    fun checkDueRespectsToggleIntervalAndClockRollback() {
        val t0 = 1_700_000_000_000L
        assertTrue(UpdatePolicy.isCheckDue(UpdateSettings(), t0))
        assertFalse(UpdatePolicy.isCheckDue(UpdateSettings(autoCheckUpdates = false), t0))

        val recent = UpdateSettings(autoCheckUpdates = true, lastUpdateCheckEpochMs = t0)
        assertFalse(UpdatePolicy.isCheckDue(recent, t0 + UpdatePolicy.CHECK_INTERVAL_MS - 1L))
        assertTrue(UpdatePolicy.isCheckDue(recent, t0 + UpdatePolicy.CHECK_INTERVAL_MS))
        // Clock rollback -> due immediately
        assertTrue(UpdatePolicy.isCheckDue(recent, t0 - 1_000L))
    }

    @Test
    fun skipSnoozeAndLockYieldRulesWorkPerTargetVersion() {
        val t0 = 1_700_000_000_000L
        val v130 = SemanticVersion(1, 3, 0)
        val v140 = SemanticVersion(1, 4, 0)

        val snoozed = UpdatePolicy.withSnooze(UpdateSettings(), v130, t0)
        assertTrue(UpdatePolicy.isVersionSnoozed(snoozed, v130, t0 + 1_000L))
        assertFalse(UpdatePolicy.isVersionSnoozed(snoozed, v140, t0 + 1_000L))
        assertFalse(UpdatePolicy.isVersionSnoozed(snoozed, v130, t0 + UpdatePolicy.SNOOZE_DURATION_MS))
        // Clock rollback beyond 24h window expires snooze
        assertFalse(UpdatePolicy.isVersionSnoozed(snoozed, v130, t0 - 10_000L))

        assertFalse(UpdatePolicy.shouldShowProactiveReminder(snoozed, v130, t0 + 1_000L, isLocked = false))
        assertTrue(UpdatePolicy.shouldShowProactiveReminder(snoozed, v140, t0 + 1_000L, isLocked = false))
        assertTrue(UpdatePolicy.shouldShowProactiveReminder(snoozed, v130, t0 + 1_000L, isLocked = false, isManualCheck = true))
        // Locked suppresses ALL proactive reminders even on manual check
        assertFalse(UpdatePolicy.shouldShowProactiveReminder(snoozed, v140, t0 + 1_000L, isLocked = true, isManualCheck = true))

        val skipped = UpdatePolicy.withSkip(UpdateSettings(), v130)
        assertTrue(UpdatePolicy.isVersionSkipped(skipped, v130))
        assertFalse(UpdatePolicy.isVersionSkipped(skipped, v140))
        assertFalse(UpdatePolicy.shouldShowProactiveReminder(skipped, v130, t0, isLocked = false))
        assertTrue(UpdatePolicy.shouldShowProactiveReminder(skipped, v140, t0, isLocked = false))
        assertTrue(UpdatePolicy.shouldShowProactiveReminder(skipped, v130, t0, isLocked = false, isManualCheck = true))
    }

    @Test
    fun updateSettingsSanitizedClearsCorruptValues() {
        val dirty = UpdateSettings(
            autoCheckUpdates = false,
            lastUpdateCheckEpochMs = -50L,
            skippedUpdateVersion = "android-v1.2.0",
            snoozedUpdateVersion = "1.3.0",
            snoozedUntilEpochMs = 0L
        )
        val clean = dirty.sanitized()
        assertFalse(clean.autoCheckUpdates)
        assertEquals(0L, clean.lastUpdateCheckEpochMs)
        assertEquals("", clean.skippedUpdateVersion)
        assertEquals("", clean.snoozedUpdateVersion)
        assertEquals(0L, clean.snoozedUntilEpochMs)
    }

    // --- Error Classification, Messages & Release Summary ---

    @Test
    fun errorClassificationAndAllFriendlyMessagesAreDefinedInTraditionalChinese() {
        assertNull(UpdatePolicy.classifyHttpStatus(200))
        assertEquals(UpdateErrorKind.RateLimited, UpdatePolicy.classifyHttpStatus(429))
        assertEquals(UpdateErrorKind.RateLimited, UpdatePolicy.classifyHttpStatus(403, "0"))
        assertEquals(UpdateErrorKind.RateLimited, UpdatePolicy.classifyHttpStatus(403, null))
        assertEquals(UpdateErrorKind.ServerError, UpdatePolicy.classifyHttpStatus(503))
        assertEquals(UpdateErrorKind.InvalidResponse, UpdatePolicy.classifyHttpStatus(404))

        for (kind in UpdateErrorKind.entries) {
            val msg = UpdatePolicy.friendlyErrorMessage(kind)
            assertTrue("Message must not be blank for $kind", msg.isNotBlank())
        }
    }

    @Test
    fun extractReleaseSummaryStripsMarkdownNonBmpEmojiControlCharsAndTruncates() {
        val markdown = """
            <!-- internal comment -->
            ## 🚀 **重大更新** `v1.3.0`
            - 新增自動檢查與[一鍵升級](https://github.com/LegendaryBarney/SleepEnforcer)
            - 修正高對比\u0007文字與🛡️\uFE0F問題
            $hashA
            | 檔案 | 大小 |
            | --- | --- |
            ```
            sha256sum app.apk
            ```
            - 第三項重點
            - 第四項重點
            - 第五項不該完整出現
        """.trimIndent().replace("\\u0007", "\u0007").replace("\\uFE0F", "\uFE0F")

        val summary = UpdatePolicy.extractReleaseSummary(markdown, maxLength = 160, maxLines = 4)
        assertFalse(summary.contains("**"))
        assertFalse(summary.contains("https://"))
        assertFalse(summary.contains("##"))
        assertFalse(summary.contains(hashA))
        assertFalse(summary.contains("sha256sum"))
        assertFalse(summary.contains("comment"))
        assertFalse(summary.contains("\u0007"))
        assertFalse(summary.contains("\uFE0F"))
        assertTrue(summary.contains("重大更新 v1.3.0"))
        assertTrue(summary.contains("新增自動檢查與一鍵升級"))
        assertTrue(summary.endsWith("…"))
        assertTrue(summary.lines().size <= 4)
        // Confirm zero supplementary code points or lone surrogates remain
        var i = 0
        while (i < summary.length) {
            val cp = summary.codePointAt(i)
            assertTrue("Found non-BMP code point: U+${cp.toString(16)}", cp <= 0xFFFF)
            assertFalse("Found lone surrogate", cp in 0xD800..0xDFFF)
            i += Character.charCount(cp)
        }

        val shortSummary = UpdatePolicy.extractReleaseSummary("一二三四五六七八九十", maxLength = 6)
        assertEquals("一二三四五…", shortSummary)
        assertEquals("", UpdatePolicy.extractReleaseSummary("   \n  "))
    }

    @Test
    fun constantsAndUserAgentsMatchDesignSpec() {
        assertEquals(
            "https://api.github.com/repos/LegendaryBarney/SleepEnforcer/releases?per_page=20",
            UpdatePolicy.RELEASES_API_URL
        )
        assertEquals("SleepEnforcer/2.3.0", UpdatePolicy.userAgent(UpdateChannel.WINDOWS, SemanticVersion(2, 3, 0)))
        assertEquals("SleepEnforcer-Android/1.2.0", UpdatePolicy.userAgent(UpdateChannel.ANDROID, SemanticVersion(1, 2, 0)))
        assertEquals(2L * 1024L * 1024L, UpdatePolicy.MAX_API_RESPONSE_BYTES)
        assertEquals(64L * 1024L, UpdatePolicy.MAX_CHECKSUM_FILE_BYTES)
        assertEquals(50L * 1024L * 1024L, UpdatePolicy.MAX_WINDOWS_EXE_BYTES)
        assertEquals(150L * 1024L * 1024L, UpdatePolicy.MAX_ANDROID_APK_BYTES)
    }

    private fun apkAsset(name: String, size: Long, digest: String? = null) = ReleaseAssetInfo(
        name = name,
        browserDownloadUrl = "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.3.0/$name",
        size = size,
        digest = digest
    )
}
