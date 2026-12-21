package com.sleepenforcer.domain.update

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class GitHubReleaseJsonParserTest {

    @Test
    fun parsesRealisticGitHubReleasesPayloadWithNestedUnknownFieldsAndLongSize() {
        val digest = "sha256:" + "a".repeat(64)
        val json = """
            [
              {
                "id": 999999999999,
                "tag_name": "android-v1.2.0",
                "name": "Android \u7248 v1.2.0 \uD83D\uDE80",
                "draft": false,
                "prerelease": false,
                "html_url": "https:\/\/github.com\/LegendaryBarney\/SleepEnforcer\/releases\/tag\/android-v1.2.0",
                "body": "第一行\r\n- \"引用\" 與 \\反斜線\tTab\n🎉 完整",
                "author": {
                  "login": "LegendaryBarney",
                  "nested": [1, 2, {"flag": true, "empty": null, "ratio": -12.34e+5}]
                },
                "assets": [
                  {
                    "id": 42,
                    "name": "SleepEnforcer-Android-v1.2.0.apk",
                    "browser_download_url": "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.2.0/SleepEnforcer-Android-v1.2.0.apk",
                    "size": 157286400,
                    "digest": "$digest",
                    "uploader": { "login": "bot", "tags": ["a", "b"] }
                  },
                  {
                    "name": "SHA256SUMS.txt",
                    "browser_download_url": "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.2.0/SHA256SUMS.txt",
                    "size": 128,
                    "digest": null
                  }
                ]
              },
              {
                "tag_name": "v2.3.0-beta.1",
                "name": null,
                "body": null,
                "draft": true,
                "prerelease": true,
                "assets": []
              }
            ]
        """.trimIndent()

        val result = GitHubReleaseJsonParser.parseReleases(json)
        assertTrue(result is ReleaseParseResult.Success)
        val releases = (result as ReleaseParseResult.Success).releases
        assertEquals(2, releases.size)

        val first = releases[0]
        assertEquals("android-v1.2.0", first.tagName)
        assertEquals("Android 版 v1.2.0 \uD83D\uDE80", first.name)
        assertFalse(first.draft)
        assertFalse(first.prerelease)
        assertEquals(
            "https://github.com/LegendaryBarney/SleepEnforcer/releases/tag/android-v1.2.0",
            first.htmlUrl
        )
        assertEquals("第一行\r\n- \"引用\" 與 \\反斜線\tTab\n🎉 完整", first.body)
        assertEquals(2, first.assets.size)
        assertEquals(157_286_400L, first.assets[0].size)
        assertEquals(digest, first.assets[0].digest)
        assertNull(first.assets[1].digest)

        val second = releases[1]
        assertEquals("v2.3.0-beta.1", second.tagName)
        assertEquals("", second.name)
        assertEquals("", second.body)
        assertTrue(second.draft)
        assertTrue(second.prerelease)
        assertTrue(second.assets.isEmpty())
    }

    @Test
    fun parsesEmptyArrayAndSupportsLeadingBomAndLargeLongAssetSize() {
        val emptyResult = GitHubReleaseJsonParser.parseReleases("\uFEFF  [ ]  ")
        assertTrue(emptyResult is ReleaseParseResult.Success)
        assertTrue((emptyResult as ReleaseParseResult.Success).releases.isEmpty())

        val largeSizeJson = """[{"tag_name":"android-v1.2.0","assets":[{"name":"big.apk","browser_download_url":"https://github.com/a","size":5000000000}]}]"""
        val largeResult = GitHubReleaseJsonParser.parseReleases(largeSizeJson)
        assertTrue(largeResult is ReleaseParseResult.Success)
        assertEquals(5_000_000_000L, (largeResult as ReleaseParseResult.Success).releases[0].assets[0].size)
    }

    @Test
    fun handlesLoneSurrogatesSafelyWithoutCrashing() {
        // Lone high surrogate followed by valid surrogate pair, plus lone low surrogate
        val json = """[{"tag_name":"android-v1.2.0","body":"\uD83D\uD83D\uDE80-\uDE00-\uD800"}]"""
        val result = GitHubReleaseJsonParser.parseReleases(json)
        assertTrue(result is ReleaseParseResult.Success)
        val body = (result as ReleaseParseResult.Success).releases[0].body
        assertEquals("\uFFFD\uD83D\uDE80-\uFFFD-\uFFFD", body)
    }

    @Test
    fun rejectsMalformedTruncatedNonArrayAndWrongTypePayloadsSafely() {
        val invalidPayloads = listOf(
            null,
            "",
            "   ",
            """{"message":"API rate limit exceeded"}""",
            "123",
            "true",
            "null",
            "[",
            "[{}]]",
            """[{"tag_name":"v1.0.0",}]""",
            """[{"tag_name":"v1.0.0" "draft":false}]""",
            """[{"tag_name":123}]""",
            """[{"draft":"false"}]""",
            """[{"prerelease":null}]""",
            """[{"assets":{}}]""",
            """[{"assets":[123]}]""",
            """[{"assets":[{"size":12.5}]}]""",
            """[{"assets":[{"size":99999999999999999999999999}]}]""",
            """[{"tag_name":"\uZZZZ"}]""",
            """[{"tag_name":"\u12"}]""",
            "[{\"tag_name\":\"bad\nnewline\"}]",
            "[{\"tag_name\":\"bad\u0001ctrl\"}]",
            """[{"tag_name":"\x01"}]""",
            """[{"extra":01}]""",
            """[{"extra":1e+}]""",
            """[{"extra":truefalse}]""",
            """[{"extra":unquoted}]"""
        )

        for (payload in invalidPayloads) {
            val result = GitHubReleaseJsonParser.parseReleases(payload)
            assertTrue("Expected failure for payload: $payload", result is ReleaseParseResult.Failure)
            assertEquals(UpdateErrorKind.InvalidResponse, (result as ReleaseParseResult.Failure).errorKind)
        }
    }

    @Test
    fun enforcesMaxPayloadLengthAndMaxNestingDepth() {
        // Length limit (default 2MB chars)
        val oversized = "[" + " ".repeat(UpdatePolicy.MAX_JSON_LENGTH_CHARS) + "]"
        val lengthResult = GitHubReleaseJsonParser.parseReleases(oversized)
        assertTrue(lengthResult is ReleaseParseResult.Failure)
        assertEquals(UpdateErrorKind.InvalidResponse, (lengthResult as ReleaseParseResult.Failure).errorKind)

        // Nesting depth limit (default 32): root '[' (1) + release '{' (2) + 30 nested '[' (32) passes; 31 fails
        val exactMaxDepth = """[{"extra":""" + "[".repeat(30) + "]".repeat(30) + "}]"
        assertTrue(GitHubReleaseJsonParser.parseReleases(exactMaxDepth) is ReleaseParseResult.Success)

        val overMaxDepth = """[{"extra":""" + "[".repeat(31) + "]".repeat(31) + "}]"
        val depthResult = GitHubReleaseJsonParser.parseReleases(overMaxDepth)
        assertTrue(depthResult is ReleaseParseResult.Failure)
        assertEquals(UpdateErrorKind.InvalidResponse, (depthResult as ReleaseParseResult.Failure).errorKind)
    }

    @Test
    fun integratesEndToEndWithUpdatePolicyCandidateSelection() {
        val hash = "c".repeat(64)
        val json = """
            [
              {
                "tag_name": "android-v1.3.0",
                "name": "SleepEnforcer Android v1.3.0",
                "draft": false,
                "prerelease": false,
                "html_url": "https://github.com/LegendaryBarney/SleepEnforcer/releases/tag/android-v1.3.0",
                "body": "### 更新摘要\n- 支援一鍵更新\nSHA-256: $hash",
                "assets": [
                  {
                    "name": "SleepEnforcer-Android-v1.3.0.apk",
                    "browser_download_url": "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.3.0/SleepEnforcer-Android-v1.3.0.apk",
                    "size": 29758488
                  }
                ]
              }
            ]
        """.trimIndent()

        val parsed = GitHubReleaseJsonParser.parseReleases(json) as ReleaseParseResult.Success
        val selection = UpdatePolicy.selectBestCandidate(
            parsed.releases,
            SemanticVersion(1, 2, 0),
            UpdateChannel.ANDROID
        ) as CandidateSelectionResult.Selected
        val finalized = UpdatePolicy.finalizeCandidateChecksum(selection.candidate)
        assertTrue(finalized is UpdateCheckResult.UpdateAvailable)
        val candidate = (finalized as UpdateCheckResult.UpdateAvailable).candidate
        assertEquals(SemanticVersion(1, 3, 0), candidate.version)
        assertEquals(hash, candidate.expectedSha256)
        assertEquals("更新摘要\n支援一鍵更新", candidate.summary)
    }
}
