package com.sleepenforcer.domain.sync

import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.CodingErrorAction
import java.security.GeneralSecurityException

/**
 * 同步協定驗證失敗原因（供上層顯示友善提示與防重放稽核）。
 */
enum class SyncProtocolError {
    InvalidHeader,
    InvalidLength,
    MacVerificationFailed,
    TimestampSkewed,
    ReplayedNonce,
    DecryptionFailed,
    InvalidUtf8,
    UnauthorizedPeerIp
}

data class UdpDiscoveryPacket(
    val magic: String,
    val tcpPort: Int,
    val nonce8: ByteArray
) {
    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is UdpDiscoveryPacket) return false
        return magic == other.magic && tcpPort == other.tcpPort && nonce8.contentEquals(other.nonce8)
    }

    override fun hashCode(): Int {
        var result = magic.hashCode()
        result = 31 * result + tcpPort
        result = 31 * result + nonce8.contentHashCode()
        return result
    }
}

data class Sei1Header(
    val type: PairInitType,
    val payloadLength: Int
)

data class Sei1Frame(
    val type: PairInitType,
    val jsonText: String
)

data class Ses1Header(
    val msgType: SyncMsgType,
    val timestampEpochMs: Long,
    val nonce: ByteArray,
    val iv: ByteArray,
    val ciphertextLength: Int
) {
    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is Ses1Header) return false
        return msgType == other.msgType &&
            timestampEpochMs == other.timestampEpochMs &&
            nonce.contentEquals(other.nonce) &&
            iv.contentEquals(other.iv) &&
            ciphertextLength == other.ciphertextLength
    }

    override fun hashCode(): Int {
        var result = msgType.hashCode()
        result = 31 * result + timestampEpochMs.hashCode()
        result = 31 * result + nonce.contentHashCode()
        result = 31 * result + iv.contentHashCode()
        result = 31 * result + ciphertextLength
        return result
    }
}

sealed class Ses1HeaderResult {
    data class Valid(val header: Ses1Header) : Ses1HeaderResult()
    data class Invalid(val error: SyncProtocolError, val detail: String) : Ses1HeaderResult()
}

sealed class Ses1DecodeResult {
    data class Success(
        val msgType: SyncMsgType,
        val timestampEpochMs: Long,
        val nonce: ByteArray,
        val jsonText: String
    ) : Ses1DecodeResult() {
        override fun equals(other: Any?): Boolean {
            if (this === other) return true
            if (other !is Success) return false
            return msgType == other.msgType &&
                timestampEpochMs == other.timestampEpochMs &&
                nonce.contentEquals(other.nonce) &&
                jsonText == other.jsonText
        }

        override fun hashCode(): Int {
            var result = msgType.hashCode()
            result = 31 * result + timestampEpochMs.hashCode()
            result = 31 * result + nonce.contentHashCode()
            result = 31 * result + jsonText.hashCode()
            return result
        }
    }

    data class Failure(
        val error: SyncProtocolError,
        val detail: String
    ) : Ses1DecodeResult()
}

/**
 * 區網同步二進位封包編解碼與 RFC 1918 私網判斷（design.md §5.2–§5.4）。
 */
object SyncProtocol {
    const val DEFAULT_TCP_PORT = 47821
    const val DEFAULT_UDP_PORT = 47822
    const val MIN_TCP_PORT = 1024
    const val MAX_TCP_PORT = 65535

    const val PROTOCOL_VERSION: Byte = 0x01
    const val MAX_TIMESTAMP_SKEW_MS = 300_000L
    const val PAIR_SESSION_TTL_MS = 300_000L
    const val MAX_PAIR_FAILED_ATTEMPTS = 5
    const val MAX_LOCK_ALIGN_DURATION_MS = 8L * 3_600_000L

    const val MAGIC_SEP1 = "SEP1"
    const val MAGIC_SEB1 = "SEB1"
    const val MAGIC_SEI1 = "SEI1"
    const val MAGIC_SES1 = "SES1"

    const val UDP_PACKET_BYTES = 28
    const val UDP_NONCE_BYTES = 8
    const val UDP_TAG_BYTES = 12

    const val SEI1_HEADER_BYTES = 10
    const val MAX_SEI1_PAYLOAD_BYTES = 4096

    const val SES1_HEADER_BYTES = 52
    const val SES1_TAG_BYTES = 32
    const val MIN_SES1_CIPHERTEXT_BYTES = 16
    const val MAX_SES1_CIPHERTEXT_BYTES = 65_536

    private val SEP1_BYTES = MAGIC_SEP1.toByteArray(Charsets.US_ASCII)
    private val SEB1_BYTES = MAGIC_SEB1.toByteArray(Charsets.US_ASCII)
    private val SEI1_BYTES = MAGIC_SEI1.toByteArray(Charsets.US_ASCII)
    private val SES1_BYTES = MAGIC_SES1.toByteArray(Charsets.US_ASCII)

    /**
     * 嚴格驗證 IPv4 字面位址是否落於 RFC 1918 私人網段（零 DNS 查詢）。
     * 正式環境（allowLoopbackForTest = false）拒收公網、link-local、loopback、廣播與 IPv6。
     */
    fun isPrivateRfc1918Ipv4(ip: String?, allowLoopbackForTest: Boolean = false): Boolean {
        val octets = parseIpv4Octets(ip) ?: return false
        val a = octets[0]
        val b = octets[1]
        if (a == 10) return true
        if (a == 172 && b in 16..31) return true
        if (a == 192 && b == 168) return true
        if (allowLoopbackForTest && a == 127) return true
        return false
    }

    fun parseIpv4Octets(ip: String?): IntArray? {
        if (ip.isNullOrEmpty()) return null
        val parts = ip.split('.')
        if (parts.size != 4) return null
        val octets = IntArray(4)
        for (i in 0 until 4) {
            val part = parts[i]
            if (part.isEmpty() || part.length > 3) return null
            if (part.length > 1 && part[0] == '0') return null
            var value = 0
            for (ch in part) {
                if (ch !in '0'..'9') return null
                value = value * 10 + (ch - '0')
            }
            if (value !in 0..255) return null
            octets[i] = value
        }
        return octets
    }

    // ------------------------------------------------------------------
    // UDP discovery packets (SEP1 / SEB1, fixed 28 bytes)
    // ------------------------------------------------------------------

    fun encodeUdpProbe(
        macKey: ByteArray,
        nonce8: ByteArray = SyncCrypto.randomBytes(UDP_NONCE_BYTES)
    ): ByteArray {
        return encodeUdpDiscovery(SEP1_BYTES, 0, macKey, nonce8)
    }

    fun encodeUdpBeacon(
        macKey: ByteArray,
        tcpPort: Int,
        nonce8: ByteArray = SyncCrypto.randomBytes(UDP_NONCE_BYTES)
    ): ByteArray {
        require(tcpPort in MIN_TCP_PORT..MAX_TCP_PORT) { "tcpPort out of range: $tcpPort" }
        return encodeUdpDiscovery(SEB1_BYTES, tcpPort, macKey, nonce8)
    }

    private fun encodeUdpDiscovery(
        magicBytes: ByteArray,
        tcpPort: Int,
        macKey: ByteArray,
        nonce8: ByteArray
    ): ByteArray {
        require(macKey.size == SyncCrypto.KEY_BYTES) { "macKey must be 32 bytes" }
        require(nonce8.size == UDP_NONCE_BYTES) { "nonce8 must be 8 bytes" }

        val packet = ByteArray(UDP_PACKET_BYTES)
        System.arraycopy(magicBytes, 0, packet, 0, 4)
        packet[4] = PROTOCOL_VERSION
        packet[5] = 0x00
        packet[6] = ((tcpPort ushr 8) and 0xFF).toByte()
        packet[7] = (tcpPort and 0xFF).toByte()
        System.arraycopy(nonce8, 0, packet, 8, UDP_NONCE_BYTES)

        val fullTag = SyncCrypto.hmacSha256Slice(macKey, packet, 0, 16)
        System.arraycopy(fullTag, 0, packet, 16, UDP_TAG_BYTES)
        return packet
    }

    fun decodeUdpDiscovery(
        packet: ByteArray,
        macKey: ByteArray,
        expectedMagic: String? = null
    ): UdpDiscoveryPacket? {
        if (packet.size != UDP_PACKET_BYTES || macKey.size != SyncCrypto.KEY_BYTES) {
            return null
        }
        val magic = when {
            matchesBytes(packet, 0, SEP1_BYTES) -> MAGIC_SEP1
            matchesBytes(packet, 0, SEB1_BYTES) -> MAGIC_SEB1
            else -> return null
        }
        if (expectedMagic != null && magic != expectedMagic) {
            return null
        }
        if (packet[4] != PROTOCOL_VERSION || packet[5] != 0x00.toByte()) {
            return null
        }

        val expectedTag = SyncCrypto.hmacSha256Slice(macKey, packet, 0, 16).copyOfRange(0, UDP_TAG_BYTES)
        val receivedTag = packet.copyOfRange(16, UDP_PACKET_BYTES)
        if (!SyncCrypto.constantTimeEquals(expectedTag, receivedTag)) {
            return null
        }

        val port = ((packet[6].toInt() and 0xFF) shl 8) or (packet[7].toInt() and 0xFF)
        if (magic == MAGIC_SEB1 && port !in MIN_TCP_PORT..MAX_TCP_PORT) {
            return null
        }
        return UdpDiscoveryPacket(
            magic = magic,
            tcpPort = port,
            nonce8 = packet.copyOfRange(8, 16)
        )
    }

    // ------------------------------------------------------------------
    // TCP SEI1 pairing preface frames
    // ------------------------------------------------------------------

    fun encodeSei1Frame(type: PairInitType, jsonText: String): ByteArray {
        val jsonBytes = jsonText.toByteArray(Charsets.UTF_8)
        require(jsonBytes.size in 1..MAX_SEI1_PAYLOAD_BYTES) {
            "SEI1 payload size out of bounds: ${jsonBytes.size}"
        }
        val frame = ByteArray(SEI1_HEADER_BYTES + jsonBytes.size)
        System.arraycopy(SEI1_BYTES, 0, frame, 0, 4)
        frame[4] = PROTOCOL_VERSION
        frame[5] = type.code
        writeUInt32BE(frame, 6, jsonBytes.size.toLong())
        System.arraycopy(jsonBytes, 0, frame, SEI1_HEADER_BYTES, jsonBytes.size)
        return frame
    }

    fun parseSei1Header(header10: ByteArray): Sei1Header? {
        if (header10.size != SEI1_HEADER_BYTES) return null
        if (!matchesBytes(header10, 0, SEI1_BYTES)) return null
        if (header10[4] != PROTOCOL_VERSION) return null
        val type = PairInitType.fromCode(header10[5]) ?: return null
        val payloadLen = readUInt32BE(header10, 6)
        if (payloadLen !in 1L..MAX_SEI1_PAYLOAD_BYTES.toLong()) return null
        return Sei1Header(type, payloadLen.toInt())
    }

    fun decodeSei1Frame(frame: ByteArray): Sei1Frame? {
        if (frame.size < SEI1_HEADER_BYTES) return null
        val header = parseSei1Header(frame.copyOfRange(0, SEI1_HEADER_BYTES)) ?: return null
        if (frame.size != SEI1_HEADER_BYTES + header.payloadLength) return null
        val jsonText = decodeStrictUtf8(frame, SEI1_HEADER_BYTES, header.payloadLength) ?: return null
        return Sei1Frame(header.type, jsonText)
    }

    // ------------------------------------------------------------------
    // TCP SES1 Encrypt-then-MAC frames
    // ------------------------------------------------------------------

    fun encodeSes1Frame(
        msgType: SyncMsgType,
        plaintextJson: String,
        encKey: ByteArray,
        macKey: ByteArray,
        timestampEpochMs: Long,
        nonce16: ByteArray = SyncCrypto.randomBytes(SyncCrypto.NONCE_BYTES),
        iv16: ByteArray = SyncCrypto.randomBytes(SyncCrypto.IV_BYTES)
    ): ByteArray {
        require(encKey.size == SyncCrypto.KEY_BYTES) { "encKey must be 32 bytes" }
        require(macKey.size == SyncCrypto.KEY_BYTES) { "macKey must be 32 bytes" }
        require(nonce16.size == SyncCrypto.NONCE_BYTES) { "nonce16 must be 16 bytes" }
        require(iv16.size == SyncCrypto.IV_BYTES) { "iv16 must be 16 bytes" }

        val plaintextBytes = plaintextJson.toByteArray(Charsets.UTF_8)
        val ciphertext = SyncCrypto.aesCbcEncrypt(encKey, iv16, plaintextBytes)
        require(ciphertext.size in MIN_SES1_CIPHERTEXT_BYTES..MAX_SES1_CIPHERTEXT_BYTES && ciphertext.size % 16 == 0) {
            "SES1 ciphertext length out of bounds: ${ciphertext.size}"
        }

        val totalLen = SES1_HEADER_BYTES + ciphertext.size + SES1_TAG_BYTES
        val frame = ByteArray(totalLen)
        System.arraycopy(SES1_BYTES, 0, frame, 0, 4)
        frame[4] = PROTOCOL_VERSION
        frame[5] = msgType.code
        frame[6] = 0x00
        frame[7] = 0x00
        writeInt64BE(frame, 8, timestampEpochMs)
        System.arraycopy(nonce16, 0, frame, 16, SyncCrypto.NONCE_BYTES)
        System.arraycopy(iv16, 0, frame, 32, SyncCrypto.IV_BYTES)
        writeUInt32BE(frame, 48, ciphertext.size.toLong())
        System.arraycopy(ciphertext, 0, frame, SES1_HEADER_BYTES, ciphertext.size)

        val macInputLen = SES1_HEADER_BYTES + ciphertext.size
        val tag = SyncCrypto.hmacSha256Slice(macKey, frame, 0, macInputLen)
        System.arraycopy(tag, 0, frame, macInputLen, SES1_TAG_BYTES)
        return frame
    }

    /**
     * 先驗證 52-byte 標頭與密文長度範圍，供 Socket 串流讀取器在配置緩衝區前擋下惡意超大封包。
     */
    fun parseSes1Header(header52: ByteArray): Ses1HeaderResult {
        if (header52.size != SES1_HEADER_BYTES) {
            return Ses1HeaderResult.Invalid(SyncProtocolError.InvalidLength, "Header must be 52 bytes")
        }
        if (!matchesBytes(header52, 0, SES1_BYTES)) {
            return Ses1HeaderResult.Invalid(SyncProtocolError.InvalidHeader, "Invalid SES1 magic")
        }
        if (header52[4] != PROTOCOL_VERSION) {
            return Ses1HeaderResult.Invalid(SyncProtocolError.InvalidHeader, "Unsupported protocol version")
        }
        val msgType = SyncMsgType.fromCode(header52[5])
            ?: return Ses1HeaderResult.Invalid(SyncProtocolError.InvalidHeader, "Unknown message type")
        if (header52[6] != 0x00.toByte() || header52[7] != 0x00.toByte()) {
            return Ses1HeaderResult.Invalid(SyncProtocolError.InvalidHeader, "Unsupported flags")
        }
        val ciphertextLenLong = readUInt32BE(header52, 48)
        if (ciphertextLenLong < MIN_SES1_CIPHERTEXT_BYTES ||
            ciphertextLenLong > MAX_SES1_CIPHERTEXT_BYTES ||
            ciphertextLenLong % 16L != 0L
        ) {
            return Ses1HeaderResult.Invalid(
                SyncProtocolError.InvalidLength,
                "Invalid ciphertextLen: $ciphertextLenLong"
            )
        }
        return Ses1HeaderResult.Valid(
            Ses1Header(
                msgType = msgType,
                timestampEpochMs = readInt64BE(header52, 8),
                nonce = header52.copyOfRange(16, 32),
                iv = header52.copyOfRange(32, 48),
                ciphertextLength = ciphertextLenLong.toInt()
            )
        )
    }

    /**
     * 嚴格依 design.md §5.4 順序驗證並解密 `SES1` 完整封包：
     * Header → Length → HMAC（常數時間） → ±5 分鐘時間窗 → Nonce 防重放 → AES-CBC 解密 → 嚴格 UTF-8。
     */
    fun decodeSes1Frame(
        frame: ByteArray,
        encKey: ByteArray,
        macKey: ByteArray,
        localNowMs: Long,
        replayCache: ReplayNonceCache?
    ): Ses1DecodeResult {
        if (frame.size < SES1_HEADER_BYTES + MIN_SES1_CIPHERTEXT_BYTES + SES1_TAG_BYTES) {
            return Ses1DecodeResult.Failure(SyncProtocolError.InvalidLength, "Frame shorter than minimum SES1 size")
        }
        val headerResult = parseSes1Header(frame.copyOfRange(0, SES1_HEADER_BYTES))
        val header = when (headerResult) {
            is Ses1HeaderResult.Valid -> headerResult.header
            is Ses1HeaderResult.Invalid -> return Ses1DecodeResult.Failure(headerResult.error, headerResult.detail)
        }

        val expectedTotalLen = SES1_HEADER_BYTES + header.ciphertextLength + SES1_TAG_BYTES
        if (frame.size != expectedTotalLen) {
            return Ses1DecodeResult.Failure(
                SyncProtocolError.InvalidLength,
                "Frame size ${frame.size} does not match expected $expectedTotalLen"
            )
        }

        return verifyAndDecryptSes1(frame, header, encKey, macKey, localNowMs, replayCache)
    }

    fun decodeSes1FrameFromParts(
        header52: ByteArray,
        ciphertext: ByteArray,
        tag32: ByteArray,
        encKey: ByteArray,
        macKey: ByteArray,
        localNowMs: Long,
        replayCache: ReplayNonceCache?
    ): Ses1DecodeResult {
        val headerResult = parseSes1Header(header52)
        val header = when (headerResult) {
            is Ses1HeaderResult.Valid -> headerResult.header
            is Ses1HeaderResult.Invalid -> return Ses1DecodeResult.Failure(headerResult.error, headerResult.detail)
        }
        if (ciphertext.size != header.ciphertextLength || tag32.size != SES1_TAG_BYTES) {
            return Ses1DecodeResult.Failure(SyncProtocolError.InvalidLength, "Part length mismatch")
        }
        val frame = ByteArray(SES1_HEADER_BYTES + ciphertext.size + SES1_TAG_BYTES)
        System.arraycopy(header52, 0, frame, 0, SES1_HEADER_BYTES)
        System.arraycopy(ciphertext, 0, frame, SES1_HEADER_BYTES, ciphertext.size)
        System.arraycopy(tag32, 0, frame, SES1_HEADER_BYTES + ciphertext.size, SES1_TAG_BYTES)
        return verifyAndDecryptSes1(frame, header, encKey, macKey, localNowMs, replayCache)
    }

    private fun verifyAndDecryptSes1(
        frame: ByteArray,
        header: Ses1Header,
        encKey: ByteArray,
        macKey: ByteArray,
        localNowMs: Long,
        replayCache: ReplayNonceCache?
    ): Ses1DecodeResult {
        if (encKey.size != SyncCrypto.KEY_BYTES || macKey.size != SyncCrypto.KEY_BYTES) {
            return Ses1DecodeResult.Failure(SyncProtocolError.MacVerificationFailed, "Invalid key length")
        }

        val macInputLen = SES1_HEADER_BYTES + header.ciphertextLength
        val computedTag = SyncCrypto.hmacSha256Slice(macKey, frame, 0, macInputLen)
        val receivedTag = frame.copyOfRange(macInputLen, macInputLen + SES1_TAG_BYTES)
        if (!SyncCrypto.constantTimeEquals(computedTag, receivedTag)) {
            return Ses1DecodeResult.Failure(SyncProtocolError.MacVerificationFailed, "HMAC-SHA256 mismatch")
        }

        if (!isWithinTimestampSkew(localNowMs, header.timestampEpochMs, MAX_TIMESTAMP_SKEW_MS)) {
            return Ses1DecodeResult.Failure(
                SyncProtocolError.TimestampSkewed,
                "Timestamp outside ±5 minute replay window"
            )
        }

        if (replayCache != null && !replayCache.checkAndRecord(header.nonce, localNowMs)) {
            return Ses1DecodeResult.Failure(SyncProtocolError.ReplayedNonce, "Duplicate nonce rejected")
        }

        val ciphertext = frame.copyOfRange(SES1_HEADER_BYTES, macInputLen)
        val plaintext = try {
            SyncCrypto.aesCbcDecrypt(encKey, header.iv, ciphertext)
        } catch (e: GeneralSecurityException) {
            return Ses1DecodeResult.Failure(SyncProtocolError.DecryptionFailed, e.message ?: "AES decryption failed")
        } catch (e: IllegalArgumentException) {
            return Ses1DecodeResult.Failure(SyncProtocolError.DecryptionFailed, e.message ?: "Invalid ciphertext")
        }

        val jsonText = decodeStrictUtf8(plaintext, 0, plaintext.size)
            ?: return Ses1DecodeResult.Failure(SyncProtocolError.InvalidUtf8, "Plaintext is not valid UTF-8")

        return Ses1DecodeResult.Success(
            msgType = header.msgType,
            timestampEpochMs = header.timestampEpochMs,
            nonce = header.nonce,
            jsonText = jsonText
        )
    }

    private fun isWithinTimestampSkew(localNowMs: Long, remoteTsMs: Long, maxSkewMs: Long): Boolean {
        val diff = if (localNowMs >= remoteTsMs) {
            val d = localNowMs - remoteTsMs
            if (d < 0L) return false // 溢位
            d
        } else {
            val d = remoteTsMs - localNowMs
            if (d < 0L) return false // 溢位
            d
        }
        return diff <= maxSkewMs
    }

    private fun decodeStrictUtf8(bytes: ByteArray, offset: Int, length: Int): String? {
        return try {
            val decoder = Charsets.UTF_8.newDecoder()
                .onMalformedInput(CodingErrorAction.REPORT)
                .onUnmappableCharacter(CodingErrorAction.REPORT)
            decoder.decode(ByteBuffer.wrap(bytes, offset, length)).toString()
        } catch (_: CharacterCodingException) {
            null
        }
    }

    private fun matchesBytes(data: ByteArray, offset: Int, expected: ByteArray): Boolean {
        if (offset + expected.size > data.size) return false
        for (i in expected.indices) {
            if (data[offset + i] != expected[i]) return false
        }
        return true
    }

    private fun writeUInt32BE(out: ByteArray, offset: Int, value: Long) {
        out[offset] = ((value ushr 24) and 0xFF).toByte()
        out[offset + 1] = ((value ushr 16) and 0xFF).toByte()
        out[offset + 2] = ((value ushr 8) and 0xFF).toByte()
        out[offset + 3] = (value and 0xFF).toByte()
    }

    private fun readUInt32BE(data: ByteArray, offset: Int): Long {
        return ((data[offset].toLong() and 0xFF) shl 24) or
            ((data[offset + 1].toLong() and 0xFF) shl 16) or
            ((data[offset + 2].toLong() and 0xFF) shl 8) or
            (data[offset + 3].toLong() and 0xFF)
    }

    private fun writeInt64BE(out: ByteArray, offset: Int, value: Long) {
        for (i in 0 until 8) {
            out[offset + i] = ((value ushr ((7 - i) * 8)) and 0xFF).toByte()
        }
    }

    private fun readInt64BE(data: ByteArray, offset: Int): Long {
        var result = 0L
        for (i in 0 until 8) {
            result = (result shl 8) or (data[offset + i].toLong() and 0xFF)
        }
        return result
    }
}
