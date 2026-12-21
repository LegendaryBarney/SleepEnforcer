package com.sleepenforcer.domain.sync

import com.sleepenforcer.domain.SleepSettings
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.DayOfWeek

class SyncJsonCodecTest {

    @Test
    fun dayOfWeekMaskMatchesWindowsBitOrder() {
        assertEquals(127, DayOfWeekMask.toMask(SleepSettings.EVERY_DAY))
        assertEquals(62, DayOfWeekMask.toMask(SleepSettings.WEEKDAYS))
        assertEquals(1, DayOfWeekMask.toMask(setOf(DayOfWeek.SUNDAY)))
        assertEquals(64, DayOfWeekMask.toMask(setOf(DayOfWeek.SATURDAY)))
        assertEquals(SleepSettings.WEEKDAYS, DayOfWeekMask.fromMask(62))
        assertEquals(emptySet<DayOfWeek>(), DayOfWeekMask.fromMask(0))
    }

    @Test
    fun activityResetMatchesExactDesignSection56Json() {
        val payload = ActivityResetPayload(
            deviceId = "01",
            eventId = "02",
            reason = "steps",
            occurredAtMs = 1766323200000L,
            flags = SyncFlags(night = true, audio = true, work = true, activity = true)
        )
        val encoded = SyncJsonCodec.encodeActivityReset(payload)
        assertEquals(
            "{\"deviceId\":\"01\",\"eventId\":\"02\",\"reason\":\"steps\",\"occurredAtMs\":1766323200000,\"flags\":{\"night\":true,\"audio\":true,\"work\":true,\"activity\":true}}",
            encoded
        )
        val decoded = SyncJsonCodec.decodeActivityReset(encoded) as SyncJsonResult.Success
        assertEquals(payload, decoded.value)
    }

    @Test
    fun statePayloadRoundTripWithUnicodeEscapesAndUnknownFields() {
        val state = StatePayload(
            deviceId = "9f8e7d6c5b4a3210",
            deviceName = "Galaxy \"S24\"\nLine\\2",
            sentAtMs = 1766323200123L,
            flags = SyncFlags(night = true, audio = false, work = true, activity = true),
            activeScheduledLockEndMs = 0L,
            nightSchedule = NightSchedulePayload(
                updatedAtMs = 1766323199000L,
                sourceDeviceId = "9f8e7d6c5b4a3210",
                scheduleEnabled = true,
                startHour = 1,
                startMinute = 0,
                durationMinutes = 60,
                enabledDaysMask = 127,
                preWarningMinutes = 5,
                reminderMessage = "該去睡覺了"
            ),
            audioPrefs = AudioPrefsPayload(
                updatedAtMs = 1766320000000L,
                sourceDeviceId = "1a2b3c4d5e6f7890",
                reminderMode = "AudioOnly",
                musicVolumePercent = 60,
                autoMuteOnLock = true
            ),
            workGuard = WorkGuardPayload(
                updatedAtMs = 1766322000000L,
                sourceDeviceId = "1a2b3c4d5e6f7890",
                enabled = true,
                workStartHour = 9,
                workStartMinute = 0,
                workEndHour = 18,
                workEndMinute = 0,
                workDaysMask = 62,
                eyeIntervalMinutes = 25,
                eyeDurationSeconds = 40,
                sedentaryMultiplier = 2,
                sedentaryBreakMinutes = 5
            )
        )
        val json = SyncJsonCodec.encodeState(state)
        val decoded = SyncJsonCodec.decodeState(json) as SyncJsonResult.Success
        assertEquals(state, decoded.value)

        // Extra unknown nested field should be gracefully skipped
        val withUnknown = json.dropLast(1) + ",\"futureField\":{\"a\":[1,2.5,null,true,false]}}"
        val decodedUnknown = SyncJsonCodec.decodeState(withUnknown) as SyncJsonResult.Success
        assertEquals(state, decodedUnknown.value)
    }

    @Test
    fun partialStateWithNullCategoriesDecodesCleanly() {
        val raw = """
            {"deviceId":"a","deviceName":null,"sentAtMs":100,"flags":{"night":true,"audio":true,"work":true,"activity":true},"nightSchedule":null}
        """.trimIndent()
        val decoded = SyncJsonCodec.decodeState(raw) as SyncJsonResult.Success
        assertEquals("", decoded.value.deviceName)
        assertNull(decoded.value.nightSchedule)
        assertNull(decoded.value.audioPrefs)
        assertNull(decoded.value.workGuard)
    }

    @Test
    fun allOtherPayloadsRoundTripCleanly() {
        val initReq = PairInitReqPayload(1, "qr", "a1b2c3d4e5f60708", "pubB64", "nonceB64")
        assertEquals(initReq, (SyncJsonCodec.decodePairInitReq(SyncJsonCodec.encodePairInitReq(initReq)) as SyncJsonResult.Success).value)

        val initResp = PairInitRespPayload(1, "a1b2c3d4e5f60708", 1766323500000L, "hostPub", "hostNonce")
        assertEquals(initResp, (SyncJsonCodec.decodePairInitResp(SyncJsonCodec.encodePairInitResp(initResp)) as SyncJsonResult.Success).value)

        val pairReq = PairRequestPayload("id1", "Pixel", "android", SyncFlags())
        assertEquals(pairReq, (SyncJsonCodec.decodePairRequest(SyncJsonCodec.encodePairRequest(pairReq)) as SyncJsonResult.Success).value)

        val pairResp = PairResponsePayload(true, "id2", "BARNEY-PC", "windows", 47821, SyncFlags(audio = false))
        assertEquals(pairResp, (SyncJsonCodec.decodePairResponse(SyncJsonCodec.encodePairResponse(pairResp)) as SyncJsonResult.Success).value)

        val ack = SyncAckPayload("id1", listOf("night", "work"), true, 1766340000000L)
        assertEquals(ack, (SyncJsonCodec.decodeSyncAck(SyncJsonCodec.encodeSyncAck(ack)) as SyncJsonResult.Success).value)

        val lockAlign = LockAlignPayload("id2", 1766340000000L, "該去睡覺了", "01:00 – 02:00", SyncFlags())
        assertEquals(lockAlign, (SyncJsonCodec.decodeLockAlign(SyncJsonCodec.encodeLockAlign(lockAlign)) as SyncJsonResult.Success).value)

        val unpair = UnpairPayload("id1", "user_unpair")
        assertEquals(unpair, (SyncJsonCodec.decodeUnpair(SyncJsonCodec.encodeUnpair(unpair)) as SyncJsonResult.Success).value)

        val ping = PingPongPayload("id1", 123456L)
        assertEquals(ping, (SyncJsonCodec.decodePingPong(SyncJsonCodec.encodePingPong(ping)) as SyncJsonResult.Success).value)

        val err = ErrorPayload("clock_skew", "time diff too large")
        assertEquals(err, (SyncJsonCodec.decodeError(SyncJsonCodec.encodeError(err)) as SyncJsonResult.Success).value)
    }

    @Test
    fun malformedJsonDeepNestingAndWrongTypesAreRejectedSafely() {
        assertTrue(SyncJsonCodec.decodeActivityReset(null) is SyncJsonResult.Failure)
        assertTrue(SyncJsonCodec.decodeActivityReset("") is SyncJsonResult.Failure)
        assertTrue(SyncJsonCodec.decodeActivityReset("{bad") is SyncJsonResult.Failure)

        // Float where Long is required
        val floatTs = "{\"deviceId\":\"01\",\"eventId\":\"02\",\"reason\":\"steps\",\"occurredAtMs\":12.5,\"flags\":{\"night\":true,\"audio\":true,\"work\":true,\"activity\":true}}"
        assertTrue(SyncJsonCodec.decodeActivityReset(floatTs) is SyncJsonResult.Failure)

        // Unescaped control char
        val ctrl = "{\"deviceId\":\"01\n\",\"eventId\":\"02\",\"reason\":\"steps\",\"occurredAtMs\":1,\"flags\":{\"night\":true,\"audio\":true,\"work\":true,\"activity\":true}}"
        assertTrue(SyncJsonCodec.decodeActivityReset(ctrl) is SyncJsonResult.Failure)

        // Excess nesting depth (> 16)
        val deep = "{\"deviceId\":\"01\",\"eventId\":\"02\",\"reason\":\"steps\",\"occurredAtMs\":1,\"flags\":{\"night\":true,\"audio\":true,\"work\":true,\"activity\":true},\"x\":" +
            "[".repeat(20) + "0" + "]".repeat(20) + "}"
        assertTrue(SyncJsonCodec.decodeActivityReset(deep) is SyncJsonResult.Failure)

        // Surrogate pair decoding & lone surrogate replacement
        val unicodeJson = "{\"deviceId\":\"\\uD83D\\uDE00\",\"reason\":\"\\uD83D\"}"
        val decoded = SyncJsonCodec.decodeUnpair(unicodeJson) as SyncJsonResult.Success
        assertEquals("\uD83D\uDE00", decoded.value.deviceId)
        assertEquals("\uFFFD", decoded.value.reason)
    }
}
