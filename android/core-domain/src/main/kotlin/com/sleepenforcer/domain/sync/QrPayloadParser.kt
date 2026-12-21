package com.sleepenforcer.domain.sync

/**
 * QR Code 配對 URI 解析錯誤類型。
 */
enum class QrParseError {
    Empty,
    InvalidFormat,
    UnsupportedVersion,
    NonPrivateIp,
    InvalidPort,
    InvalidSessionId,
    InvalidTempKey,
    InvalidExpiry,
    Expired
}

sealed class QrParseResult {
    data class Success(val payload: QrPairPayload) : QrParseResult()
    data class Failure(val error: QrParseError, val detail: String) : QrParseResult()
}

/**
 * Windows 一次性配對 QR Code URI 解析器（design.md §5.5）與 6 位數 PIN 驗證器。
 *
 * 格式：`SE1|<ipv4>|<port>|<sessionId16Hex>|<tempPairKeyB64url43>|<expiresEpochSec>`
 */
object QrPayloadParser {
    const val QR_PREFIX = "SE1"
    const val SESSION_ID_HEX_LENGTH = 16
    const val TEMP_KEY_B64URL_LENGTH = 43
    const val TEMP_KEY_BYTES = 32
    const val PIN_LENGTH = 6

    fun parse(
        raw: String?,
        nowEpochMs: Long? = null,
        allowLoopbackForTest: Boolean = false
    ): QrParseResult {
        if (raw.isNullOrBlank()) {
            return QrParseResult.Failure(QrParseError.Empty, "QR payload is empty")
        }
        val trimmed = raw.trim()
        if (trimmed.any { it.code < 0x20 || it.code == 0x7F }) {
            return QrParseResult.Failure(QrParseError.InvalidFormat, "QR payload contains control characters")
        }

        val parts = trimmed.split('|')
        if (parts.size != 6) {
            return QrParseResult.Failure(QrParseError.InvalidFormat, "Expected 6 pipe-delimited fields, got ${parts.size}")
        }

        if (parts[0] != QR_PREFIX) {
            return QrParseResult.Failure(QrParseError.UnsupportedVersion, "Unsupported QR prefix '${parts[0]}'")
        }

        val ipv4 = parts[1]
        if (!SyncProtocol.isPrivateRfc1918Ipv4(ipv4, allowLoopbackForTest)) {
            return QrParseResult.Failure(QrParseError.NonPrivateIp, "IP is not a valid RFC 1918 private IPv4 address")
        }

        val port = parseStrictPositiveInt(parts[2])
        if (port == null || port !in SyncProtocol.MIN_TCP_PORT..SyncProtocol.MAX_TCP_PORT) {
            return QrParseResult.Failure(QrParseError.InvalidPort, "Invalid TCP port '${parts[2]}'")
        }

        val sessionIdRaw = parts[3]
        if (sessionIdRaw.length != SESSION_ID_HEX_LENGTH || !sessionIdRaw.all { isHexChar(it) }) {
            return QrParseResult.Failure(QrParseError.InvalidSessionId, "sessionId must be 16 hex characters")
        }
        val sessionIdHex = sessionIdRaw.lowercase()

        val tempKeyB64 = parts[4]
        if (tempKeyB64.length != TEMP_KEY_B64URL_LENGTH) {
            return QrParseResult.Failure(QrParseError.InvalidTempKey, "tempPairKey must be 43 base64url chars")
        }
        val tempPairKey = SyncCrypto.decodeBase64UrlNoPad(tempKeyB64)
        if (tempPairKey == null || tempPairKey.size != TEMP_KEY_BYTES) {
            return QrParseResult.Failure(QrParseError.InvalidTempKey, "tempPairKey failed strict base64url decoding")
        }

        val expiresEpochSec = parseStrictPositiveLong(parts[5])
        if (expiresEpochSec == null || expiresEpochSec <= 0L) {
            return QrParseResult.Failure(QrParseError.InvalidExpiry, "Invalid expiresEpochSec '${parts[5]}'")
        }

        if (nowEpochMs != null) {
            val expiresMs = if (expiresEpochSec > Long.MAX_VALUE / 1000L) {
                Long.MAX_VALUE
            } else {
                expiresEpochSec * 1000L
            }
            if (expiresMs <= nowEpochMs) {
                return QrParseResult.Failure(QrParseError.Expired, "QR pairing code has expired")
            }
        }

        return QrParseResult.Success(
            QrPairPayload(
                ipv4 = ipv4,
                port = port,
                sessionIdHex = sessionIdHex,
                tempPairKey = tempPairKey,
                expiresEpochSec = expiresEpochSec
            )
        )
    }

    /**
     * 寬容去除使用者輸入的空格或連字號（如 "482 913" / "482-913"），並嚴格驗證為 6 位 ASCII 數字。
     */
    fun normalizePin6(raw: String?): String? {
        if (raw.isNullOrBlank()) return null
        val cleaned = raw.filterNot { it == ' ' || it == '-' || it == '\t' }
        return if (isValidPin6(cleaned)) cleaned else null
    }

    fun isValidPin6(pin: String?): Boolean {
        return pin != null && pin.length == PIN_LENGTH && pin.all { it in '0'..'9' }
    }

    private fun isHexChar(ch: Char): Boolean {
        return ch in '0'..'9' || ch in 'a'..'f' || ch in 'A'..'F'
    }

    private fun parseStrictPositiveInt(raw: String): Int? {
        if (raw.isEmpty() || !raw.all { it in '0'..'9' }) return null
        if (raw.length > 1 && raw[0] == '0') return null
        return raw.toIntOrNull()
    }

    private fun parseStrictPositiveLong(raw: String): Long? {
        if (raw.isEmpty() || !raw.all { it in '0'..'9' }) return null
        if (raw.length > 1 && raw[0] == '0') return null
        return raw.toLongOrNull()
    }
}
