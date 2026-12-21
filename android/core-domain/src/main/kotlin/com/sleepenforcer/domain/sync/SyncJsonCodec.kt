package com.sleepenforcer.domain.sync

/**
 * [SyncJsonCodec] 解碼結果（絕不向呼叫端洩漏未捕捉例外）。
 */
sealed class SyncJsonResult<out T> {
    data class Success<out T>(val value: T) : SyncJsonResult<T>()
    data class Failure(val reason: String) : SyncJsonResult<Nothing>()
}

/**
 * 純 Kotlin 零第三方依賴之同步封包 RFC 8259 JSON 編解碼器。
 *
 * 安全設計（design.md §5.4 步驟 7）：
 * - 巢狀深度上限 [MAX_DEPTH] = 16
 * - 單一字串上限 [MAX_STRING_CHARS] = 65,536
 * - 整份 JSON 長度上限 [MAX_JSON_CHARS] = 131,072
 * - 嚴格處理跳脫字元、UTF-16 surrogate pairs、Long/Int/Boolean/null 型別驗證
 * - 緊湊輸出（無多餘空白）與精確欄位順序，確保跨平台測試向量位元組一致。
 */
object SyncJsonCodec {
    const val MAX_DEPTH = 16
    const val MAX_STRING_CHARS = 65_536
    const val MAX_JSON_CHARS = 131_072

    private class JsonSyntaxException(message: String) : Exception(message)

    // ------------------------------------------------------------------
    // Encoders (compact JSON, deterministic field order per design.md §5.5 & §5.6)
    // ------------------------------------------------------------------

    fun encodePairInitReq(payload: PairInitReqPayload): String = buildString {
        append("{\"v\":").append(payload.v)
        append(",\"mode\":"); appendJsonString(this, payload.mode)
        append(",\"sessionId\":"); appendJsonString(this, payload.sessionId)
        append(",\"clientPub\":"); appendJsonString(this, payload.clientPub)
        append(",\"clientNonce\":"); appendJsonString(this, payload.clientNonce)
        append('}')
    }

    fun encodePairInitResp(payload: PairInitRespPayload): String = buildString {
        append("{\"v\":").append(payload.v)
        append(",\"sessionId\":"); appendJsonString(this, payload.sessionId)
        append(",\"expiresAtMs\":").append(payload.expiresAtMs)
        append(",\"hostPub\":"); appendJsonString(this, payload.hostPub)
        append(",\"hostNonce\":"); appendJsonString(this, payload.hostNonce)
        append('}')
    }

    fun encodePairRequest(payload: PairRequestPayload): String = buildString {
        append("{\"deviceId\":"); appendJsonString(this, payload.deviceId)
        append(",\"deviceName\":"); appendJsonString(this, payload.deviceName)
        append(",\"platform\":"); appendJsonString(this, payload.platform)
        append(",\"flags\":"); appendFlags(this, payload.flags)
        append('}')
    }

    fun encodePairResponse(payload: PairResponsePayload): String = buildString {
        append("{\"accepted\":").append(payload.accepted)
        append(",\"deviceId\":"); appendJsonString(this, payload.deviceId)
        append(",\"deviceName\":"); appendJsonString(this, payload.deviceName)
        append(",\"platform\":"); appendJsonString(this, payload.platform)
        append(",\"tcpPort\":").append(payload.tcpPort)
        append(",\"flags\":"); appendFlags(this, payload.flags)
        append('}')
    }

    fun encodeState(payload: StatePayload): String = buildString {
        append("{\"deviceId\":"); appendJsonString(this, payload.deviceId)
        append(",\"deviceName\":"); appendJsonString(this, payload.deviceName)
        append(",\"sentAtMs\":").append(payload.sentAtMs)
        append(",\"flags\":"); appendFlags(this, payload.flags)
        append(",\"activeScheduledLockEndMs\":").append(payload.activeScheduledLockEndMs)
        if (payload.nightSchedule != null) {
            append(",\"nightSchedule\":"); appendNightSchedule(this, payload.nightSchedule)
        }
        if (payload.audioPrefs != null) {
            append(",\"audioPrefs\":"); appendAudioPrefs(this, payload.audioPrefs)
        }
        if (payload.workGuard != null) {
            append(",\"workGuard\":"); appendWorkGuard(this, payload.workGuard)
        }
        append('}')
    }

    fun encodeNightSchedule(payload: NightSchedulePayload): String = buildString {
        appendNightSchedule(this, payload)
    }

    fun encodeSyncAck(payload: SyncAckPayload): String = buildString {
        append("{\"deviceId\":"); appendJsonString(this, payload.deviceId)
        append(",\"acceptedCategories\":[")
        payload.acceptedCategories.forEachIndexed { index, item ->
            if (index > 0) append(',')
            appendJsonString(this, item)
        }
        append("],\"rejectedNightLockActive\":").append(payload.rejectedNightLockActive)
        append(",\"activeScheduledLockEndMs\":").append(payload.activeScheduledLockEndMs)
        append('}')
    }

    fun encodeActivityReset(payload: ActivityResetPayload): String = buildString {
        append("{\"deviceId\":"); appendJsonString(this, payload.deviceId)
        append(",\"eventId\":"); appendJsonString(this, payload.eventId)
        append(",\"reason\":"); appendJsonString(this, payload.reason)
        append(",\"occurredAtMs\":").append(payload.occurredAtMs)
        append(",\"flags\":"); appendFlags(this, payload.flags)
        append('}')
    }

    fun encodeLockAlign(payload: LockAlignPayload): String = buildString {
        append("{\"deviceId\":"); appendJsonString(this, payload.deviceId)
        append(",\"activeScheduledLockEndMs\":").append(payload.activeScheduledLockEndMs)
        append(",\"reminderMessage\":"); appendJsonString(this, payload.reminderMessage)
        append(",\"windowRange\":"); appendJsonString(this, payload.windowRange)
        append(",\"flags\":"); appendFlags(this, payload.flags)
        append('}')
    }

    fun encodeUnpair(payload: UnpairPayload): String = buildString {
        append("{\"deviceId\":"); appendJsonString(this, payload.deviceId)
        append(",\"reason\":"); appendJsonString(this, payload.reason)
        append('}')
    }

    fun encodePingPong(payload: PingPongPayload): String = buildString {
        append("{\"deviceId\":"); appendJsonString(this, payload.deviceId)
        append(",\"sentAtMs\":").append(payload.sentAtMs)
        append('}')
    }

    fun encodeError(payload: ErrorPayload): String = buildString {
        append("{\"code\":"); appendJsonString(this, payload.code)
        append(",\"message\":"); appendJsonString(this, payload.message)
        append('}')
    }

    private fun appendFlags(sb: StringBuilder, flags: SyncFlags) {
        sb.append("{\"night\":").append(flags.night)
        sb.append(",\"audio\":").append(flags.audio)
        sb.append(",\"work\":").append(flags.work)
        sb.append(",\"activity\":").append(flags.activity)
        sb.append('}')
    }

    private fun appendNightSchedule(sb: StringBuilder, p: NightSchedulePayload) {
        sb.append("{\"updatedAtMs\":").append(p.updatedAtMs)
        sb.append(",\"sourceDeviceId\":"); appendJsonString(sb, p.sourceDeviceId)
        sb.append(",\"scheduleEnabled\":").append(p.scheduleEnabled)
        sb.append(",\"startHour\":").append(p.startHour)
        sb.append(",\"startMinute\":").append(p.startMinute)
        sb.append(",\"durationMinutes\":").append(p.durationMinutes)
        sb.append(",\"enabledDaysMask\":").append(p.enabledDaysMask)
        sb.append(",\"preWarningMinutes\":").append(p.preWarningMinutes)
        sb.append(",\"reminderMessage\":"); appendJsonString(sb, p.reminderMessage)
        sb.append('}')
    }

    private fun appendAudioPrefs(sb: StringBuilder, p: AudioPrefsPayload) {
        sb.append("{\"updatedAtMs\":").append(p.updatedAtMs)
        sb.append(",\"sourceDeviceId\":"); appendJsonString(sb, p.sourceDeviceId)
        sb.append(",\"reminderMode\":"); appendJsonString(sb, p.reminderMode)
        sb.append(",\"musicVolumePercent\":").append(p.musicVolumePercent)
        sb.append(",\"autoMuteOnLock\":").append(p.autoMuteOnLock)
        sb.append('}')
    }

    private fun appendWorkGuard(sb: StringBuilder, p: WorkGuardPayload) {
        sb.append("{\"updatedAtMs\":").append(p.updatedAtMs)
        sb.append(",\"sourceDeviceId\":"); appendJsonString(sb, p.sourceDeviceId)
        sb.append(",\"enabled\":").append(p.enabled)
        sb.append(",\"workStartHour\":").append(p.workStartHour)
        sb.append(",\"workStartMinute\":").append(p.workStartMinute)
        sb.append(",\"workEndHour\":").append(p.workEndHour)
        sb.append(",\"workEndMinute\":").append(p.workEndMinute)
        sb.append(",\"workDaysMask\":").append(p.workDaysMask)
        sb.append(",\"eyeIntervalMinutes\":").append(p.eyeIntervalMinutes)
        sb.append(",\"eyeDurationSeconds\":").append(p.eyeDurationSeconds)
        sb.append(",\"sedentaryMultiplier\":").append(p.sedentaryMultiplier)
        sb.append(",\"sedentaryBreakMinutes\":").append(p.sedentaryBreakMinutes)
        sb.append('}')
    }

    private fun appendJsonString(sb: StringBuilder, raw: String) {
        sb.append('"')
        for (ch in raw) {
            when (ch) {
                '"' -> sb.append("\\\"")
                '\\' -> sb.append("\\\\")
                '\b' -> sb.append("\\b")
                '\u000C' -> sb.append("\\f")
                '\n' -> sb.append("\\n")
                '\r' -> sb.append("\\r")
                '\t' -> sb.append("\\t")
                else -> if (ch.code < 0x20) {
                    val hex = ch.code.toString(16).padStart(4, '0')
                    sb.append("\\u").append(hex)
                } else {
                    sb.append(ch)
                }
            }
        }
        sb.append('"')
    }

    // ------------------------------------------------------------------
    // Decoders
    // ------------------------------------------------------------------

    fun decodePairInitReq(raw: String?): SyncJsonResult<PairInitReqPayload> = parseRoot(raw) { r ->
        var v: Int? = null
        var mode: String? = null
        var sessionId: String? = null
        var clientPub: String? = null
        var clientNonce: String? = null

        r.readObject("PairInitReq") { key ->
            when (key) {
                "v" -> v = r.parseInt("v")
                "mode" -> mode = r.parseString("mode")
                "sessionId" -> sessionId = r.parseNullableString("sessionId") ?: ""
                "clientPub" -> clientPub = r.parseString("clientPub")
                "clientNonce" -> clientNonce = r.parseString("clientNonce")
                else -> r.skipValue()
            }
        }
        PairInitReqPayload(
            v = v ?: throw JsonSyntaxException("Missing required field 'v'"),
            mode = mode ?: throw JsonSyntaxException("Missing required field 'mode'"),
            sessionId = sessionId ?: "",
            clientPub = clientPub ?: throw JsonSyntaxException("Missing required field 'clientPub'"),
            clientNonce = clientNonce ?: throw JsonSyntaxException("Missing required field 'clientNonce'")
        )
    }

    fun decodePairInitResp(raw: String?): SyncJsonResult<PairInitRespPayload> = parseRoot(raw) { r ->
        var v: Int? = null
        var sessionId: String? = null
        var expiresAtMs: Long? = null
        var hostPub: String? = null
        var hostNonce: String? = null

        r.readObject("PairInitResp") { key ->
            when (key) {
                "v" -> v = r.parseInt("v")
                "sessionId" -> sessionId = r.parseString("sessionId")
                "expiresAtMs" -> expiresAtMs = r.parseLong("expiresAtMs")
                "hostPub" -> hostPub = r.parseString("hostPub")
                "hostNonce" -> hostNonce = r.parseString("hostNonce")
                else -> r.skipValue()
            }
        }
        PairInitRespPayload(
            v = v ?: throw JsonSyntaxException("Missing required field 'v'"),
            sessionId = sessionId ?: throw JsonSyntaxException("Missing required field 'sessionId'"),
            expiresAtMs = expiresAtMs ?: throw JsonSyntaxException("Missing required field 'expiresAtMs'"),
            hostPub = hostPub ?: throw JsonSyntaxException("Missing required field 'hostPub'"),
            hostNonce = hostNonce ?: throw JsonSyntaxException("Missing required field 'hostNonce'")
        )
    }

    fun decodePairRequest(raw: String?): SyncJsonResult<PairRequestPayload> = parseRoot(raw) { r ->
        var deviceId: String? = null
        var deviceName: String? = null
        var platform: String? = null
        var flags: SyncFlags? = null

        r.readObject("PairRequest") { key ->
            when (key) {
                "deviceId" -> deviceId = r.parseString("deviceId")
                "deviceName" -> deviceName = r.parseString("deviceName")
                "platform" -> platform = r.parseString("platform")
                "flags" -> flags = r.parseFlags()
                else -> r.skipValue()
            }
        }
        PairRequestPayload(
            deviceId = deviceId ?: throw JsonSyntaxException("Missing required field 'deviceId'"),
            deviceName = deviceName ?: throw JsonSyntaxException("Missing required field 'deviceName'"),
            platform = platform ?: throw JsonSyntaxException("Missing required field 'platform'"),
            flags = flags ?: throw JsonSyntaxException("Missing required field 'flags'")
        )
    }

    fun decodePairResponse(raw: String?): SyncJsonResult<PairResponsePayload> = parseRoot(raw) { r ->
        var accepted: Boolean? = null
        var deviceId: String? = null
        var deviceName: String? = null
        var platform: String? = null
        var tcpPort: Int? = null
        var flags: SyncFlags? = null

        r.readObject("PairResponse") { key ->
            when (key) {
                "accepted" -> accepted = r.parseBoolean("accepted")
                "deviceId" -> deviceId = r.parseString("deviceId")
                "deviceName" -> deviceName = r.parseString("deviceName")
                "platform" -> platform = r.parseString("platform")
                "tcpPort" -> tcpPort = r.parseInt("tcpPort")
                "flags" -> flags = r.parseFlags()
                else -> r.skipValue()
            }
        }
        PairResponsePayload(
            accepted = accepted ?: throw JsonSyntaxException("Missing required field 'accepted'"),
            deviceId = deviceId ?: throw JsonSyntaxException("Missing required field 'deviceId'"),
            deviceName = deviceName ?: throw JsonSyntaxException("Missing required field 'deviceName'"),
            platform = platform ?: throw JsonSyntaxException("Missing required field 'platform'"),
            tcpPort = tcpPort ?: throw JsonSyntaxException("Missing required field 'tcpPort'"),
            flags = flags ?: throw JsonSyntaxException("Missing required field 'flags'")
        )
    }

    fun decodeState(raw: String?): SyncJsonResult<StatePayload> = parseRoot(raw) { r ->
        var deviceId: String? = null
        var deviceName: String? = null
        var sentAtMs: Long? = null
        var flags: SyncFlags? = null
        var activeScheduledLockEndMs = 0L
        var nightSchedule: NightSchedulePayload? = null
        var audioPrefs: AudioPrefsPayload? = null
        var workGuard: WorkGuardPayload? = null

        r.readObject("StatePayload") { key ->
            when (key) {
                "deviceId" -> deviceId = r.parseString("deviceId")
                "deviceName" -> deviceName = r.parseNullableString("deviceName") ?: ""
                "sentAtMs" -> sentAtMs = r.parseLong("sentAtMs")
                "flags" -> flags = r.parseFlags()
                "activeScheduledLockEndMs" -> activeScheduledLockEndMs = r.parseLong("activeScheduledLockEndMs")
                "nightSchedule" -> nightSchedule = r.parseNullable { r.parseNightSchedule() }
                "audioPrefs" -> audioPrefs = r.parseNullable { r.parseAudioPrefs() }
                "workGuard" -> workGuard = r.parseNullable { r.parseWorkGuard() }
                else -> r.skipValue()
            }
        }
        StatePayload(
            deviceId = deviceId ?: throw JsonSyntaxException("Missing required field 'deviceId'"),
            deviceName = deviceName ?: "",
            sentAtMs = sentAtMs ?: throw JsonSyntaxException("Missing required field 'sentAtMs'"),
            flags = flags ?: throw JsonSyntaxException("Missing required field 'flags'"),
            activeScheduledLockEndMs = activeScheduledLockEndMs,
            nightSchedule = nightSchedule,
            audioPrefs = audioPrefs,
            workGuard = workGuard
        )
    }

    fun decodeNightSchedule(raw: String?): SyncJsonResult<NightSchedulePayload> = parseRoot(raw) { r ->
        r.parseNightSchedule()
    }

    fun decodeSyncAck(raw: String?): SyncJsonResult<SyncAckPayload> = parseRoot(raw) { r ->
        var deviceId: String? = null
        var acceptedCategories: List<String>? = null
        var rejectedNightLockActive: Boolean? = null
        var activeScheduledLockEndMs: Long? = null

        r.readObject("SyncAck") { key ->
            when (key) {
                "deviceId" -> deviceId = r.parseString("deviceId")
                "acceptedCategories" -> acceptedCategories = r.parseStringArray("acceptedCategories")
                "rejectedNightLockActive" -> rejectedNightLockActive = r.parseBoolean("rejectedNightLockActive")
                "activeScheduledLockEndMs" -> activeScheduledLockEndMs = r.parseLong("activeScheduledLockEndMs")
                else -> r.skipValue()
            }
        }
        SyncAckPayload(
            deviceId = deviceId ?: throw JsonSyntaxException("Missing required field 'deviceId'"),
            acceptedCategories = acceptedCategories ?: emptyList(),
            rejectedNightLockActive = rejectedNightLockActive ?: false,
            activeScheduledLockEndMs = activeScheduledLockEndMs ?: 0L
        )
    }

    fun decodeActivityReset(raw: String?): SyncJsonResult<ActivityResetPayload> = parseRoot(raw) { r ->
        var deviceId: String? = null
        var eventId: String? = null
        var reason: String? = null
        var occurredAtMs: Long? = null
        var flags: SyncFlags? = null

        r.readObject("ActivityReset") { key ->
            when (key) {
                "deviceId" -> deviceId = r.parseString("deviceId")
                "eventId" -> eventId = r.parseString("eventId")
                "reason" -> reason = r.parseString("reason")
                "occurredAtMs" -> occurredAtMs = r.parseLong("occurredAtMs")
                "flags" -> flags = r.parseFlags()
                else -> r.skipValue()
            }
        }
        ActivityResetPayload(
            deviceId = deviceId ?: throw JsonSyntaxException("Missing required field 'deviceId'"),
            eventId = eventId ?: throw JsonSyntaxException("Missing required field 'eventId'"),
            reason = reason ?: throw JsonSyntaxException("Missing required field 'reason'"),
            occurredAtMs = occurredAtMs ?: throw JsonSyntaxException("Missing required field 'occurredAtMs'"),
            flags = flags ?: throw JsonSyntaxException("Missing required field 'flags'")
        )
    }

    fun decodeLockAlign(raw: String?): SyncJsonResult<LockAlignPayload> = parseRoot(raw) { r ->
        var deviceId: String? = null
        var activeScheduledLockEndMs: Long? = null
        var reminderMessage: String? = null
        var windowRange: String? = null
        var flags: SyncFlags? = null

        r.readObject("LockAlign") { key ->
            when (key) {
                "deviceId" -> deviceId = r.parseString("deviceId")
                "activeScheduledLockEndMs" -> activeScheduledLockEndMs = r.parseLong("activeScheduledLockEndMs")
                "reminderMessage" -> reminderMessage = r.parseNullableString("reminderMessage") ?: ""
                "windowRange" -> windowRange = r.parseNullableString("windowRange") ?: ""
                "flags" -> flags = r.parseFlags()
                else -> r.skipValue()
            }
        }
        LockAlignPayload(
            deviceId = deviceId ?: throw JsonSyntaxException("Missing required field 'deviceId'"),
            activeScheduledLockEndMs = activeScheduledLockEndMs
                ?: throw JsonSyntaxException("Missing required field 'activeScheduledLockEndMs'"),
            reminderMessage = reminderMessage ?: "",
            windowRange = windowRange ?: "",
            flags = flags ?: throw JsonSyntaxException("Missing required field 'flags'")
        )
    }

    fun decodeUnpair(raw: String?): SyncJsonResult<UnpairPayload> = parseRoot(raw) { r ->
        var deviceId: String? = null
        var reason: String? = null

        r.readObject("Unpair") { key ->
            when (key) {
                "deviceId" -> deviceId = r.parseString("deviceId")
                "reason" -> reason = r.parseNullableString("reason") ?: ""
                else -> r.skipValue()
            }
        }
        UnpairPayload(
            deviceId = deviceId ?: throw JsonSyntaxException("Missing required field 'deviceId'"),
            reason = reason ?: ""
        )
    }

    fun decodePingPong(raw: String?): SyncJsonResult<PingPongPayload> = parseRoot(raw) { r ->
        var deviceId: String? = null
        var sentAtMs: Long? = null

        r.readObject("PingPong") { key ->
            when (key) {
                "deviceId" -> deviceId = r.parseString("deviceId")
                "sentAtMs" -> sentAtMs = r.parseLong("sentAtMs")
                else -> r.skipValue()
            }
        }
        PingPongPayload(
            deviceId = deviceId ?: throw JsonSyntaxException("Missing required field 'deviceId'"),
            sentAtMs = sentAtMs ?: throw JsonSyntaxException("Missing required field 'sentAtMs'")
        )
    }

    fun decodeError(raw: String?): SyncJsonResult<ErrorPayload> = parseRoot(raw) { r ->
        var code: String? = null
        var message: String? = null

        r.readObject("Error") { key ->
            when (key) {
                "code" -> code = r.parseString("code")
                "message" -> message = r.parseNullableString("message") ?: ""
                else -> r.skipValue()
            }
        }
        ErrorPayload(
            code = code ?: throw JsonSyntaxException("Missing required field 'code'"),
            message = message ?: ""
        )
    }

    private fun <T> parseRoot(raw: String?, parser: (Reader) -> T): SyncJsonResult<T> {
        if (raw == null) return SyncJsonResult.Failure("JSON payload is null")
        if (raw.length > MAX_JSON_CHARS) {
            return SyncJsonResult.Failure("JSON payload exceeds max length ($MAX_JSON_CHARS)")
        }
        if (raw.isBlank()) return SyncJsonResult.Failure("JSON payload is blank")

        return try {
            val reader = Reader(raw, MAX_DEPTH, MAX_STRING_CHARS)
            reader.skipLeadingBomIfPresent()
            reader.skipWhitespace()
            val value = parser(reader)
            reader.skipWhitespace()
            if (!reader.isAtEnd()) {
                throw JsonSyntaxException("Unexpected trailing content at index ${reader.pos}")
            }
            SyncJsonResult.Success(value)
        } catch (e: JsonSyntaxException) {
            SyncJsonResult.Failure(e.message ?: "Malformed JSON")
        }
    }

    private class Reader(
        private val input: String,
        private val maxDepth: Int,
        private val maxStringChars: Int
    ) {
        var pos: Int = 0
            private set
        private var depth: Int = 0

        fun isAtEnd(): Boolean = pos >= input.length

        fun skipLeadingBomIfPresent() {
            if (pos < input.length && input[pos] == '\uFEFF') {
                pos++
            }
        }

        fun skipWhitespace() {
            while (pos < input.length) {
                when (input[pos]) {
                    ' ', '\t', '\r', '\n' -> pos++
                    else -> return
                }
            }
        }

        fun readObject(name: String, onField: (String) -> Unit) {
            skipWhitespace()
            expect('{')
            enterContainer()
            skipWhitespace()
            if (peek() == '}') {
                pos++
                exitContainer()
                return
            }
            while (true) {
                skipWhitespace()
                val key = parseString("key")
                skipWhitespace()
                expect(':')
                skipWhitespace()
                onField(key)
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or '}' in $name")) {
                    ',' -> continue
                    '}' -> {
                        exitContainer()
                        return
                    }
                    else -> throw JsonSyntaxException("Expected ',' or '}' in $name at index ${pos - 1}, got '$ch'")
                }
            }
        }

        fun <T> parseNullable(parser: () -> T): T? {
            skipWhitespace()
            if (tryConsumeLiteral("null")) return null
            return parser()
        }

        fun parseFlags(): SyncFlags {
            var night: Boolean? = null
            var audio: Boolean? = null
            var work: Boolean? = null
            var activity: Boolean? = null
            readObject("flags") { key ->
                when (key) {
                    "night" -> night = parseBoolean("flags.night")
                    "audio" -> audio = parseBoolean("flags.audio")
                    "work" -> work = parseBoolean("flags.work")
                    "activity" -> activity = parseBoolean("flags.activity")
                    else -> skipValue()
                }
            }
            return SyncFlags(
                night = night ?: throw JsonSyntaxException("Missing required field 'flags.night'"),
                audio = audio ?: throw JsonSyntaxException("Missing required field 'flags.audio'"),
                work = work ?: throw JsonSyntaxException("Missing required field 'flags.work'"),
                activity = activity ?: throw JsonSyntaxException("Missing required field 'flags.activity'")
            )
        }

        fun parseNightSchedule(): NightSchedulePayload {
            var updatedAtMs: Long? = null
            var sourceDeviceId: String? = null
            var scheduleEnabled: Boolean? = null
            var startHour: Int? = null
            var startMinute: Int? = null
            var durationMinutes: Int? = null
            var enabledDaysMask: Int? = null
            var preWarningMinutes: Int? = null
            var reminderMessage: String? = null

            readObject("nightSchedule") { key ->
                when (key) {
                    "updatedAtMs" -> updatedAtMs = parseLong("nightSchedule.updatedAtMs")
                    "sourceDeviceId" -> sourceDeviceId = parseNullableString("nightSchedule.sourceDeviceId") ?: ""
                    "scheduleEnabled" -> scheduleEnabled = parseBoolean("nightSchedule.scheduleEnabled")
                    "startHour" -> startHour = parseInt("nightSchedule.startHour")
                    "startMinute" -> startMinute = parseInt("nightSchedule.startMinute")
                    "durationMinutes" -> durationMinutes = parseInt("nightSchedule.durationMinutes")
                    "enabledDaysMask" -> enabledDaysMask = parseInt("nightSchedule.enabledDaysMask")
                    "preWarningMinutes" -> preWarningMinutes = parseInt("nightSchedule.preWarningMinutes")
                    "reminderMessage" -> reminderMessage = parseNullableString("nightSchedule.reminderMessage") ?: ""
                    else -> skipValue()
                }
            }
            return NightSchedulePayload(
                updatedAtMs = updatedAtMs ?: throw JsonSyntaxException("Missing 'nightSchedule.updatedAtMs'"),
                sourceDeviceId = sourceDeviceId ?: "",
                scheduleEnabled = scheduleEnabled ?: throw JsonSyntaxException("Missing 'nightSchedule.scheduleEnabled'"),
                startHour = startHour ?: throw JsonSyntaxException("Missing 'nightSchedule.startHour'"),
                startMinute = startMinute ?: throw JsonSyntaxException("Missing 'nightSchedule.startMinute'"),
                durationMinutes = durationMinutes ?: throw JsonSyntaxException("Missing 'nightSchedule.durationMinutes'"),
                enabledDaysMask = enabledDaysMask ?: throw JsonSyntaxException("Missing 'nightSchedule.enabledDaysMask'"),
                preWarningMinutes = preWarningMinutes ?: throw JsonSyntaxException("Missing 'nightSchedule.preWarningMinutes'"),
                reminderMessage = reminderMessage ?: ""
            )
        }

        fun parseAudioPrefs(): AudioPrefsPayload {
            var updatedAtMs: Long? = null
            var sourceDeviceId: String? = null
            var reminderMode: String? = null
            var musicVolumePercent: Int? = null
            var autoMuteOnLock: Boolean? = null

            readObject("audioPrefs") { key ->
                when (key) {
                    "updatedAtMs" -> updatedAtMs = parseLong("audioPrefs.updatedAtMs")
                    "sourceDeviceId" -> sourceDeviceId = parseNullableString("audioPrefs.sourceDeviceId") ?: ""
                    "reminderMode" -> reminderMode = parseString("audioPrefs.reminderMode")
                    "musicVolumePercent" -> musicVolumePercent = parseInt("audioPrefs.musicVolumePercent")
                    "autoMuteOnLock" -> autoMuteOnLock = parseBoolean("audioPrefs.autoMuteOnLock")
                    else -> skipValue()
                }
            }
            return AudioPrefsPayload(
                updatedAtMs = updatedAtMs ?: throw JsonSyntaxException("Missing 'audioPrefs.updatedAtMs'"),
                sourceDeviceId = sourceDeviceId ?: "",
                reminderMode = reminderMode ?: throw JsonSyntaxException("Missing 'audioPrefs.reminderMode'"),
                musicVolumePercent = musicVolumePercent ?: throw JsonSyntaxException("Missing 'audioPrefs.musicVolumePercent'"),
                autoMuteOnLock = autoMuteOnLock ?: throw JsonSyntaxException("Missing 'audioPrefs.autoMuteOnLock'")
            )
        }

        fun parseWorkGuard(): WorkGuardPayload {
            var updatedAtMs: Long? = null
            var sourceDeviceId: String? = null
            var enabled: Boolean? = null
            var workStartHour: Int? = null
            var workStartMinute: Int? = null
            var workEndHour: Int? = null
            var workEndMinute: Int? = null
            var workDaysMask: Int? = null
            var eyeIntervalMinutes: Int? = null
            var eyeDurationSeconds: Int? = null
            var sedentaryMultiplier: Int? = null
            var sedentaryBreakMinutes: Int? = null

            readObject("workGuard") { key ->
                when (key) {
                    "updatedAtMs" -> updatedAtMs = parseLong("workGuard.updatedAtMs")
                    "sourceDeviceId" -> sourceDeviceId = parseNullableString("workGuard.sourceDeviceId") ?: ""
                    "enabled" -> enabled = parseBoolean("workGuard.enabled")
                    "workStartHour" -> workStartHour = parseInt("workGuard.workStartHour")
                    "workStartMinute" -> workStartMinute = parseInt("workGuard.workStartMinute")
                    "workEndHour" -> workEndHour = parseInt("workGuard.workEndHour")
                    "workEndMinute" -> workEndMinute = parseInt("workGuard.workEndMinute")
                    "workDaysMask" -> workDaysMask = parseInt("workGuard.workDaysMask")
                    "eyeIntervalMinutes" -> eyeIntervalMinutes = parseInt("workGuard.eyeIntervalMinutes")
                    "eyeDurationSeconds" -> eyeDurationSeconds = parseInt("workGuard.eyeDurationSeconds")
                    "sedentaryMultiplier" -> sedentaryMultiplier = parseInt("workGuard.sedentaryMultiplier")
                    "sedentaryBreakMinutes" -> sedentaryBreakMinutes = parseInt("workGuard.sedentaryBreakMinutes")
                    else -> skipValue()
                }
            }
            return WorkGuardPayload(
                updatedAtMs = updatedAtMs ?: throw JsonSyntaxException("Missing 'workGuard.updatedAtMs'"),
                sourceDeviceId = sourceDeviceId ?: "",
                enabled = enabled ?: throw JsonSyntaxException("Missing 'workGuard.enabled'"),
                workStartHour = workStartHour ?: throw JsonSyntaxException("Missing 'workGuard.workStartHour'"),
                workStartMinute = workStartMinute ?: throw JsonSyntaxException("Missing 'workGuard.workStartMinute'"),
                workEndHour = workEndHour ?: throw JsonSyntaxException("Missing 'workGuard.workEndHour'"),
                workEndMinute = workEndMinute ?: throw JsonSyntaxException("Missing 'workGuard.workEndMinute'"),
                workDaysMask = workDaysMask ?: throw JsonSyntaxException("Missing 'workGuard.workDaysMask'"),
                eyeIntervalMinutes = eyeIntervalMinutes ?: throw JsonSyntaxException("Missing 'workGuard.eyeIntervalMinutes'"),
                eyeDurationSeconds = eyeDurationSeconds ?: throw JsonSyntaxException("Missing 'workGuard.eyeDurationSeconds'"),
                sedentaryMultiplier = sedentaryMultiplier ?: throw JsonSyntaxException("Missing 'workGuard.sedentaryMultiplier'"),
                sedentaryBreakMinutes = sedentaryBreakMinutes ?: throw JsonSyntaxException("Missing 'workGuard.sedentaryBreakMinutes'")
            )
        }

        fun parseStringArray(fieldName: String): List<String> {
            expect('[')
            enterContainer()
            val list = ArrayList<String>()
            skipWhitespace()
            if (peek() == ']') {
                pos++
                exitContainer()
                return list
            }
            while (true) {
                skipWhitespace()
                list.add(parseString(fieldName))
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or ']' in '$fieldName'")) {
                    ',' -> continue
                    ']' -> {
                        exitContainer()
                        return list
                    }
                    else -> throw JsonSyntaxException("Expected ',' or ']' in '$fieldName' at index ${pos - 1}, got '$ch'")
                }
            }
        }

        fun parseNullableString(fieldName: String): String? {
            if (tryConsumeLiteral("null")) return null
            if (peek() != '"') {
                throw JsonSyntaxException("Expected string or null for '$fieldName' at index $pos")
            }
            return parseString(fieldName)
        }

        fun parseBoolean(fieldName: String): Boolean {
            if (tryConsumeLiteral("true")) return true
            if (tryConsumeLiteral("false")) return false
            throw JsonSyntaxException("Expected boolean for '$fieldName' at index $pos")
        }

        fun parseInt(fieldName: String): Int {
            val raw = readJsonNumberRaw()
            if (raw.contains('.') || raw.contains('e') || raw.contains('E')) {
                throw JsonSyntaxException("Expected integer for '$fieldName', got '$raw'")
            }
            return raw.toIntOrNull()
                ?: throw JsonSyntaxException("Integer out of range for '$fieldName': '$raw'")
        }

        fun parseLong(fieldName: String): Long {
            val raw = readJsonNumberRaw()
            if (raw.contains('.') || raw.contains('e') || raw.contains('E')) {
                throw JsonSyntaxException("Expected integer for '$fieldName', got '$raw'")
            }
            return raw.toLongOrNull()
                ?: throw JsonSyntaxException("Long out of range for '$fieldName': '$raw'")
        }

        fun skipValue() {
            skipWhitespace()
            val ch = peek() ?: throw JsonSyntaxException("Unexpected end of JSON while reading value")
            when (ch) {
                '"' -> parseString("skip")
                '{' -> skipObject()
                '[' -> skipArray()
                't' -> if (!tryConsumeLiteral("true")) throw JsonSyntaxException("Invalid literal at index $pos")
                'f' -> if (!tryConsumeLiteral("false")) throw JsonSyntaxException("Invalid literal at index $pos")
                'n' -> if (!tryConsumeLiteral("null")) throw JsonSyntaxException("Invalid literal at index $pos")
                '-', in '0'..'9' -> readJsonNumberRaw()
                else -> throw JsonSyntaxException("Unexpected character '$ch' at index $pos")
            }
        }

        private fun skipObject() {
            expect('{')
            enterContainer()
            skipWhitespace()
            if (peek() == '}') {
                pos++
                exitContainer()
                return
            }
            while (true) {
                skipWhitespace()
                parseString("skipKey")
                skipWhitespace()
                expect(':')
                skipWhitespace()
                skipValue()
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or '}' in object")) {
                    ',' -> continue
                    '}' -> {
                        exitContainer()
                        return
                    }
                    else -> throw JsonSyntaxException("Expected ',' or '}' at index ${pos - 1}, got '$ch'")
                }
            }
        }

        private fun skipArray() {
            expect('[')
            enterContainer()
            skipWhitespace()
            if (peek() == ']') {
                pos++
                exitContainer()
                return
            }
            while (true) {
                skipWhitespace()
                skipValue()
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or ']' in array")) {
                    ',' -> continue
                    ']' -> {
                        exitContainer()
                        return
                    }
                    else -> throw JsonSyntaxException("Expected ',' or ']' at index ${pos - 1}, got '$ch'")
                }
            }
        }

        fun parseString(fieldName: String): String {
            expect('"')
            val sb = StringBuilder()
            while (pos < input.length) {
                val ch = input[pos++]
                when {
                    ch == '"' -> return sb.toString()
                    ch == '\\' -> {
                        val esc = nextCharOrThrow("Unterminated escape sequence in '$fieldName'")
                        when (esc) {
                            '"' -> sb.append('"')
                            '\\' -> sb.append('\\')
                            '/' -> sb.append('/')
                            'b' -> sb.append('\b')
                            'f' -> sb.append('\u000C')
                            'n' -> sb.append('\n')
                            'r' -> sb.append('\r')
                            't' -> sb.append('\t')
                            'u' -> appendUnicodeEscape(sb)
                            else -> throw JsonSyntaxException("Invalid escape '\\$esc' in '$fieldName'")
                        }
                    }
                    ch.code < 0x20 ->
                        throw JsonSyntaxException("Unescaped control char in '$fieldName' at index ${pos - 1}")
                    else -> sb.append(ch)
                }
                if (sb.length > maxStringChars) {
                    throw JsonSyntaxException("String '$fieldName' exceeds max length ($maxStringChars)")
                }
            }
            throw JsonSyntaxException("Unterminated JSON string for '$fieldName'")
        }

        private fun appendUnicodeEscape(sb: StringBuilder) {
            val firstUnit = readHex4().toChar()
            if (firstUnit.isHighSurrogate()) {
                if (pos + 6 <= input.length && input[pos] == '\\' && input[pos + 1] == 'u') {
                    val savedPos = pos
                    pos += 2
                    val secondUnit = readHex4().toChar()
                    if (secondUnit.isLowSurrogate()) {
                        sb.append(firstUnit)
                        sb.append(secondUnit)
                        return
                    }
                    pos = savedPos
                }
                sb.append('\uFFFD')
            } else if (firstUnit.isLowSurrogate()) {
                sb.append('\uFFFD')
            } else {
                sb.append(firstUnit)
            }
        }

        private fun readHex4(): Int {
            if (pos + 4 > input.length) {
                throw JsonSyntaxException("Truncated \\uXXXX escape at index $pos")
            }
            var value = 0
            for (i in 0 until 4) {
                val ch = input[pos++]
                val digit = when (ch) {
                    in '0'..'9' -> ch - '0'
                    in 'a'..'f' -> 10 + (ch - 'a')
                    in 'A'..'F' -> 10 + (ch - 'A')
                    else -> -1
                }
                if (digit < 0) {
                    throw JsonSyntaxException("Invalid hex digit '$ch' in \\uXXXX escape")
                }
                value = (value shl 4) or digit
            }
            return value
        }

        private fun readJsonNumberRaw(): String {
            val start = pos
            if (peek() == '-') pos++
            val firstDigit = peek() ?: throw JsonSyntaxException("Incomplete number at index $pos")
            when {
                firstDigit == '0' -> pos++
                firstDigit in '1'..'9' -> {
                    pos++
                    while (isAsciiDigit(peek())) pos++
                }
                else -> throw JsonSyntaxException("Invalid number start '$firstDigit' at index $pos")
            }
            if (peek() == '.') {
                pos++
                if (!isAsciiDigit(peek())) {
                    throw JsonSyntaxException("Expected digit after decimal point at index $pos")
                }
                while (isAsciiDigit(peek())) pos++
            }
            val expChar = peek()
            if (expChar == 'e' || expChar == 'E') {
                pos++
                val sign = peek()
                if (sign == '+' || sign == '-') pos++
                if (!isAsciiDigit(peek())) {
                    throw JsonSyntaxException("Expected digit in exponent at index $pos")
                }
                while (isAsciiDigit(peek())) pos++
            }
            return input.substring(start, pos)
        }

        private fun isAsciiDigit(ch: Char?): Boolean = ch != null && ch in '0'..'9'

        private fun tryConsumeLiteral(literal: String): Boolean {
            if (!input.startsWith(literal, startIndex = pos)) return false
            pos += literal.length
            return true
        }

        private fun enterContainer() {
            depth++
            if (depth > maxDepth) {
                throw JsonSyntaxException("JSON nesting depth exceeded maximum limit ($maxDepth)")
            }
        }

        private fun exitContainer() {
            depth--
        }

        private fun expect(expected: Char) {
            val actual = nextCharOrThrow("Expected '$expected' at index $pos")
            if (actual != expected) {
                throw JsonSyntaxException("Expected '$expected' at index ${pos - 1}, got '$actual'")
            }
        }

        private fun nextCharOrThrow(message: String): Char {
            if (pos >= input.length) throw JsonSyntaxException(message)
            return input[pos++]
        }

        private fun peek(): Char? = if (pos < input.length) input[pos] else null
    }
}
