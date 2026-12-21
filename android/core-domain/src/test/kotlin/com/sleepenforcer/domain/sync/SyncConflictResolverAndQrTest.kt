package com.sleepenforcer.domain.sync

import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.work.WorkGuardSettings
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.LocalDateTime
import java.time.ZoneOffset

class SyncConflictResolverAndQrTest {

    private val zone = ZoneOffset.UTC

    private fun baseSync(flags: SyncFlags = SyncFlags()) = SyncLocalSettings(
        deviceId = "android-01",
        deviceName = "Galaxy S24",
        paired = true,
        peerDeviceId = "win-01",
        peerDeviceName = "BARNEY-PC",
        peerLastIp = "192.168.1.10",
        peerLastPort = 47821,
        flags = flags
    )

    @Test
    fun intersectionRuleSkipsCategoriesUncheckedByEitherSide() {
        val localSync = baseSync(SyncFlags(night = true, audio = false, work = true, activity = false))
        val localSleep = SleepSettings(startHour = 1, startMinute = 30, musicVolumePercent = 30)
        val localWork = WorkGuardSettings(
            enabled = false,
            allDayEyeCare = true,
            stepDetectionEnabled = false,
            stepThreshold = 45,
            locationMoveEnabled = true
        )

        val remote = StatePayload(
            deviceId = "win-01",
            deviceName = "BARNEY-PC",
            sentAtMs = 5000L,
            flags = SyncFlags(night = true, audio = true, work = false, activity = true),
            nightSchedule = NightSchedulePayload(2000L, "win-01", true, 1, 0, 90, 127, 10, "早點睡"),
            audioPrefs = AudioPrefsPayload(2000L, "win-01", "NotificationOnly", 90, false),
            workGuard = WorkGuardPayload(2000L, "win-01", true, 8, 0, 17, 0, 62, 20, 40, 3, 5)
        )

        val result = SyncConflictResolver.mergeState(
            nowMs = 5000L,
            localSync = localSync,
            localSleep = localSleep,
            localWork = localWork,
            localActiveScheduledLockEndMs = 0L,
            remote = remote,
            remoteIsWindowsHost = true,
            zoneId = zone
        )

        // Only 'night' is enabled on BOTH sides
        assertEquals(listOf("night"), result.acceptedCategories)
        assertEquals(1, result.updatedSleep.startHour)
        assertEquals(0, result.updatedSleep.startMinute)
        assertEquals(90, result.updatedSleep.durationMinutes)
        assertEquals("早點睡", result.updatedSleep.reminderMessage)
        // Audio untouched (local unchecked)
        assertEquals(30, result.updatedSleep.musicVolumePercent)
        assertEquals(ReminderMode.AudioOnly, result.updatedSleep.reminderMode)
        // Work untouched (remote unchecked)
        assertFalse(result.updatedWork.enabled)
        // Activity reset rejected because local unchecked
        assertFalse(SyncConflictResolver.canAcceptActivityReset(localSync, remote.flags))
    }

    @Test
    fun lwwTieBreakPrefersWindowsAtZeroAndLexicographicalDeviceIdOtherwise() {
        assertTrue(SyncConflictResolver.shouldRemoteWin(0L, "a", 0L, "b", remoteIsWindowsHost = true, localIsWindowsHost = false))
        assertFalse(SyncConflictResolver.shouldRemoteWin(0L, "a", 0L, "b", remoteIsWindowsHost = false, localIsWindowsHost = true))
        assertTrue(SyncConflictResolver.shouldRemoteWin(1000L, "aaa", 1000L, "bbb", remoteIsWindowsHost = false))
        assertFalse(SyncConflictResolver.shouldRemoteWin(1000L, "bbb", 1000L, "aaa", remoteIsWindowsHost = true))
        assertTrue(SyncConflictResolver.shouldRemoteWin(1000L, "zzz", 1001L, "aaa", remoteIsWindowsHost = false))
    }

    @Test
    fun workGuardMergePreservesLocalSensorAndAllDayEyeCareSettings() {
        val localWork = WorkGuardSettings(
            enabled = false,
            allDayEyeCare = true,
            stepDetectionEnabled = false,
            stepThreshold = 55,
            locationMoveEnabled = true
        )
        val remote = StatePayload(
            deviceId = "win-01",
            deviceName = "BARNEY-PC",
            sentAtMs = 5000L,
            flags = SyncFlags(),
            workGuard = WorkGuardPayload(3000L, "win-01", true, 10, 0, 19, 0, 62, 20, 45, 3, 10)
        )
        val result = SyncConflictResolver.mergeState(
            nowMs = 5000L,
            localSync = baseSync(),
            localSleep = SleepSettings(),
            localWork = localWork,
            localActiveScheduledLockEndMs = 0L,
            remote = remote,
            zoneId = zone
        )
        assertEquals(listOf("work"), result.acceptedCategories)
        assertTrue(result.updatedWork.enabled)
        assertEquals(10, result.updatedWork.workStartHour)
        assertEquals(20, result.updatedWork.eyeIntervalMinutes)
        // Local-only settings preserved
        assertTrue(result.updatedWork.allDayEyeCare)
        assertFalse(result.updatedWork.stepDetectionEnabled)
        assertEquals(55, result.updatedWork.stepThreshold)
        assertTrue(result.updatedWork.locationMoveEnabled)
    }

    @Test
    fun activeNightLockRejectsWeakeningDefersAndAppliesAfterLockEnds() {
        // Locked window: 2026-12-21 01:00 - 02:00 UTC
        val nowMs = LocalDateTime.of(2026, 12, 21, 1, 15, 0).toInstant(zone).toEpochMilli()
        val lockEndMs = LocalDateTime.of(2026, 12, 21, 2, 0, 0).toInstant(zone).toEpochMilli()
        val currentSleep = SleepSettings(scheduleEnabled = true, startHour = 1, startMinute = 0, durationMinutes = 60)

        // Incoming tries to disable schedule -> REJECTED & deferred
        val disableRemote = StatePayload(
            deviceId = "win-01",
            deviceName = "BARNEY-PC",
            sentAtMs = nowMs,
            flags = SyncFlags(),
            nightSchedule = NightSchedulePayload(nowMs + 100, "win-01", false, 2, 0, 60, 127, 5, "改晚")
        )
        val rejected = SyncConflictResolver.mergeState(
            nowMs = nowMs,
            localSync = baseSync(),
            localSleep = currentSleep,
            localWork = WorkGuardSettings(),
            localActiveScheduledLockEndMs = lockEndMs,
            remote = disableRemote,
            zoneId = zone
        )
        assertTrue(rejected.rejectedNightLockActive)
        assertTrue(rejected.syncAck.rejectedNightLockActive)
        assertEquals(lockEndMs, rejected.shouldPushLockAlignEndMs)
        assertTrue(rejected.updatedSleep.scheduleEnabled)
        assertNotNull(rejected.updatedSync.deferredNightSchedule)

        // Incoming tries to shorten lock (01:00 - 01:30 < 02:00) -> also REJECTED
        val shortenRemote = StatePayload(
            deviceId = "win-01",
            deviceName = "BARNEY-PC",
            sentAtMs = nowMs,
            flags = SyncFlags(),
            nightSchedule = NightSchedulePayload(nowMs + 200, "win-01", true, 1, 0, 30, 127, 5, "縮短")
        )
        val rejected2 = SyncConflictResolver.mergeState(
            nowMs = nowMs,
            localSync = rejected.updatedSync,
            localSleep = rejected.updatedSleep,
            localWork = WorkGuardSettings(),
            localActiveScheduledLockEndMs = lockEndMs,
            remote = shortenRemote,
            zoneId = zone
        )
        assertTrue(rejected2.rejectedNightLockActive)
        assertEquals(60, rejected2.updatedSleep.durationMinutes)
        assertEquals("縮短", rejected2.updatedSync.deferredNightSchedule?.reminderMessage)

        // Incoming EXTENDS lock (01:00 - 02:30 > 02:00) -> ACCEPTED immediately!
        val extendRemote = StatePayload(
            deviceId = "win-01",
            deviceName = "BARNEY-PC",
            sentAtMs = nowMs,
            flags = SyncFlags(),
            nightSchedule = NightSchedulePayload(nowMs + 300, "win-01", true, 1, 0, 90, 127, 5, "加長")
        )
        val acceptedExtend = SyncConflictResolver.mergeState(
            nowMs = nowMs,
            localSync = rejected.updatedSync,
            localSleep = currentSleep,
            localWork = WorkGuardSettings(),
            localActiveScheduledLockEndMs = lockEndMs,
            remote = extendRemote,
            zoneId = zone
        )
        assertFalse(acceptedExtend.rejectedNightLockActive)
        assertEquals(90, acceptedExtend.updatedSleep.durationMinutes)
        assertNull(acceptedExtend.updatedSync.deferredNightSchedule)

        // Deferred schedule does NOT apply before lockEndMs
        val notReady = SyncConflictResolver.applyDeferredNightIfReady(
            nowMs = lockEndMs - 1,
            localSync = rejected.updatedSync,
            localSleep = currentSleep,
            localActiveScheduledLockEndMs = lockEndMs
        )
        assertFalse(notReady.applied)

        // Applies cleanly once lockEndMs is reached
        val applied = SyncConflictResolver.applyDeferredNightIfReady(
            nowMs = lockEndMs,
            localSync = rejected.updatedSync,
            localSleep = currentSleep,
            localActiveScheduledLockEndMs = lockEndMs
        )
        assertTrue(applied.applied)
        assertFalse(applied.updatedSleep.scheduleEnabled)
        assertEquals(2, applied.updatedSleep.startHour)
        assertNull(applied.updatedSync.deferredNightSchedule)
    }

    @Test
    fun lockAlignCapsAt8HoursNeverShortensAndTestLockNeverBroadcasts() {
        val nowMs = 1_766_323_200_000L
        val local = baseSync().copy(alignedLockEndEpochMs = nowMs + 3_600_000L)

        // TestLock must NEVER broadcast LockAlign
        assertFalse(SyncConflictResolver.shouldBroadcastLockAlign(isScheduledLock = true, isTestLock = true, local, nowMs + 60_000L, nowMs))
        assertTrue(SyncConflictResolver.shouldBroadcastLockAlign(isScheduledLock = true, isTestLock = false, local, nowMs + 60_000L, nowMs))

        // Over 8h -> rejected
        val tooLong = SyncConflictResolver.applyLockAlign(
            nowMs,
            local,
            0L,
            LockAlignPayload("win-01", nowMs + SyncProtocol.MAX_LOCK_ALIGN_DURATION_MS + 1L, "x", "01:00 – 09:01", SyncFlags())
        )
        assertFalse(tooLong.accepted)
        assertEquals(nowMs + 3_600_000L, tooLong.effectiveAlignedLockEndMs)

        // Shorter than existing -> does NOT shorten
        val shorter = SyncConflictResolver.applyLockAlign(
            nowMs,
            local,
            0L,
            LockAlignPayload("win-01", nowMs + 1_800_000L, "x", "01:00 – 01:30", SyncFlags())
        )
        assertEquals(nowMs + 3_600_000L, shorter.effectiveAlignedLockEndMs)

        // Longer within 8h -> extends
        val longer = SyncConflictResolver.applyLockAlign(
            nowMs,
            local,
            0L,
            LockAlignPayload("win-01", nowMs + 7_200_000L, "x", "01:00 – 03:00", SyncFlags())
        )
        assertTrue(longer.accepted)
        assertEquals(nowMs + 7_200_000L, longer.effectiveAlignedLockEndMs)
    }

    @Test
    fun qrPayloadParserValidatesAllFieldsExpiryAndRedactsKeyInToString() {
        val tempKey = ByteArray(32) { (it * 3 + 7).toByte() }
        val keyB64 = SyncCrypto.encodeBase64UrlNoPad(tempKey)
        assertEquals(43, keyB64.length)
        val expiresSec = 1_766_323_500L
        val uri = "SE1|192.168.1.10|47821|A1B2C3D4E5F60708|$keyB64|$expiresSec"

        val parsed = QrPayloadParser.parse(uri, nowEpochMs = 1_766_323_200_000L)
        assertTrue(parsed is QrParseResult.Success)
        val payload = (parsed as QrParseResult.Success).payload
        assertEquals("192.168.1.10", payload.ipv4)
        assertEquals(47821, payload.port)
        assertEquals("a1b2c3d4e5f60708", payload.sessionIdHex)
        assertArrayEquals(tempKey, payload.tempPairKey)
        assertEquals(expiresSec, payload.expiresEpochSec)
        assertFalse(payload.toString().contains(keyB64))

        // Expired QR
        val expired = QrPayloadParser.parse(uri, nowEpochMs = expiresSec * 1000L)
        assertEquals(QrParseError.Expired, (expired as QrParseResult.Failure).error)

        // Public IP rejected
        val pubIp = "SE1|8.8.8.8|47821|a1b2c3d4e5f60708|$keyB64|$expiresSec"
        assertEquals(QrParseError.NonPrivateIp, (QrPayloadParser.parse(pubIp) as QrParseResult.Failure).error)

        // Loopback rejected unless test flag set
        val loopback = "SE1|127.0.0.1|47821|a1b2c3d4e5f60708|$keyB64|$expiresSec"
        assertEquals(QrParseError.NonPrivateIp, (QrPayloadParser.parse(loopback) as QrParseResult.Failure).error)
        assertTrue(QrPayloadParser.parse(loopback, allowLoopbackForTest = true) is QrParseResult.Success)

        // Bad port / prefix / sessionId / key
        assertEquals(QrParseError.InvalidPort, (QrPayloadParser.parse("SE1|192.168.1.10|80|a1b2c3d4e5f60708|$keyB64|$expiresSec") as QrParseResult.Failure).error)
        assertEquals(QrParseError.UnsupportedVersion, (QrPayloadParser.parse("SE2|192.168.1.10|47821|a1b2c3d4e5f60708|$keyB64|$expiresSec") as QrParseResult.Failure).error)
        assertEquals(QrParseError.InvalidSessionId, (QrPayloadParser.parse("SE1|192.168.1.10|47821|short|$keyB64|$expiresSec") as QrParseResult.Failure).error)
        assertEquals(QrParseError.InvalidTempKey, (QrPayloadParser.parse("SE1|192.168.1.10|47821|a1b2c3d4e5f60708|badkey|$expiresSec") as QrParseResult.Failure).error)
        assertEquals(QrParseError.InvalidFormat, (QrPayloadParser.parse("SE1|192.168.1.10|47821|extra|a1b2c3d4e5f60708|$keyB64|$expiresSec") as QrParseResult.Failure).error)

        // PIN6 normalization & validation
        assertEquals("482913", QrPayloadParser.normalizePin6("482 913"))
        assertEquals("482913", QrPayloadParser.normalizePin6("482-913"))
        assertNull(QrPayloadParser.normalizePin6("48291"))
        assertNull(QrPayloadParser.normalizePin6("48291a"))
        assertTrue(QrPayloadParser.isValidPin6("001234"))
    }
}
