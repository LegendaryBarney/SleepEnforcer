package com.sleepenforcer.domain.sync

import java.math.BigInteger
import java.security.AlgorithmParameters
import java.security.KeyFactory
import java.security.KeyPair
import java.security.KeyPairGenerator
import java.security.MessageDigest
import java.security.PrivateKey
import java.security.PublicKey
import java.security.SecureRandom
import java.security.interfaces.ECPublicKey
import java.security.spec.ECFieldFp
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPublicKeySpec
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyAgreement
import javax.crypto.Mac
import javax.crypto.spec.IvParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * 衍生之對稱加密與認證金鑰對（32-byte AES-256 + 32-byte HMAC-SHA256）。
 */
data class SessionKeys(
    val encKey: ByteArray,
    val macKey: ByteArray
) {
    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is SessionKeys) return false
        return encKey.contentEquals(other.encKey) && macKey.contentEquals(other.macKey)
    }

    override fun hashCode(): Int {
        return 31 * encKey.contentHashCode() + macKey.contentHashCode()
    }

    override fun toString(): String = "SessionKeys(encKey=[REDACTED], macKey=[REDACTED])"
}

/**
 * 配對階段衍生金鑰（包含用以衍生永久 masterKey 的 pairBaseKey）。
 */
data class PairSessionKeys(
    val pairBaseKey: ByteArray,
    val encKey: ByteArray,
    val macKey: ByteArray
) {
    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is PairSessionKeys) return false
        return pairBaseKey.contentEquals(other.pairBaseKey) &&
            encKey.contentEquals(other.encKey) &&
            macKey.contentEquals(other.macKey)
    }

    override fun hashCode(): Int {
        var result = pairBaseKey.contentHashCode()
        result = 31 * result + encKey.contentHashCode()
        result = 31 * result + macKey.contentHashCode()
        return result
    }

    override fun toString(): String = "PairSessionKeys([REDACTED])"
}

/**
 * 防重放 nonce 滑動快取（TTL 10 分鐘，上限 2048 筆 FIFO 淘汰，執行緒安全）。
 */
class ReplayNonceCache(
    private val ttlMs: Long = DEFAULT_TTL_MS,
    private val maxEntries: Int = DEFAULT_MAX_ENTRIES
) {
    companion object {
        const val DEFAULT_TTL_MS = 600_000L
        const val DEFAULT_MAX_ENTRIES = 2048
        const val NONCE_BYTES = 16
    }

    private val entries = LinkedHashMap<String, Long>()

    @Synchronized
    fun checkAndRecord(nonce: ByteArray, nowMs: Long): Boolean {
        if (nonce.size != NONCE_BYTES) {
            return false
        }
        pruneExpired(nowMs)
        val key = SyncCrypto.bytesToHex(nonce)
        if (entries.containsKey(key)) {
            return false
        }
        while (entries.size >= maxEntries) {
            val iterator = entries.entries.iterator()
            if (iterator.hasNext()) {
                iterator.next()
                iterator.remove()
            } else {
                break
            }
        }
        entries[key] = nowMs
        return true
    }

    @Synchronized
    fun size(): Int = entries.size

    @Synchronized
    fun clear() {
        entries.clear()
    }

    private fun pruneExpired(nowMs: Long) {
        val iterator = entries.entries.iterator()
        while (iterator.hasNext()) {
            val entry = iterator.next()
            val age = nowMs - entry.value
            if (age > ttlMs) {
                iterator.remove()
            } else if (age >= 0L) {
                // LinkedHashMap 依寫入順序排列，通常最早筆未過期即可停止；若時鐘微幅回跳則繼續安全檢查
                break
            }
        }
    }
}

/**
 * 純 Kotlin / JDK 原生同步密碼學工具（零 Android 與零第三方依賴）。
 * 嚴格實作 design.md §5.1：ECDH P-256（SEC1 65B ↔ Windows ECK1 72B）、
 * SHA-256、HMAC-SHA256、AES-256-CBC/PKCS7（JDK PKCS5Padding 等價 PKCS7）。
 */
object SyncCrypto {
    const val KEY_BYTES = 32
    const val IV_BYTES = 16
    const val NONCE_BYTES = 16
    const val SEC1_PUBKEY_BYTES = 65
    const val ECK1_BLOB_BYTES = 72
    const val COORD_BYTES = 32

    private val LABEL_PAIR_PREFIX = "SleepEnforcer/v1/pair/".toByteArray(Charsets.UTF_8)
    private val LABEL_MASTER_PREFIX = "SleepEnforcer/v1/master/".toByteArray(Charsets.UTF_8)
    private val LABEL_ENC = "SleepEnforcer/v1/enc".toByteArray(Charsets.UTF_8)
    private val LABEL_MAC = "SleepEnforcer/v1/mac".toByteArray(Charsets.UTF_8)

    private val ECK1_HEADER = byteArrayOf(
        0x45, 0x43, 0x4B, 0x31, // "ECK1"
        0x20, 0x00, 0x00, 0x00  // cbKey = 32 (LE)
    )

    private val secureRandom = SecureRandom()

    private val p256Spec: ECParameterSpec by lazy {
        val params = AlgorithmParameters.getInstance("EC")
        params.init(ECGenParameterSpec("secp256r1"))
        params.getParameterSpec(ECParameterSpec::class.java)
    }

    fun randomBytes(length: Int): ByteArray {
        require(length > 0) { "length must be positive" }
        return ByteArray(length).also { secureRandom.nextBytes(it) }
    }

    fun constantTimeEquals(a: ByteArray, b: ByteArray): Boolean {
        return MessageDigest.isEqual(a, b)
    }

    fun sha256(vararg parts: ByteArray): ByteArray {
        val digest = MessageDigest.getInstance("SHA-256")
        for (part in parts) {
            digest.update(part)
        }
        return digest.digest()
    }

    fun hmacSha256(key: ByteArray, vararg parts: ByteArray): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(key, "HmacSHA256"))
        for (part in parts) {
            mac.update(part)
        }
        return mac.doFinal()
    }

    fun hmacSha256Slice(key: ByteArray, data: ByteArray, offset: Int, length: Int): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(key, "HmacSHA256"))
        mac.update(data, offset, length)
        return mac.doFinal()
    }

    fun computeTranscriptHash(
        sessionIdHex: String,
        hostPubSec1: ByteArray,
        clientPubSec1: ByteArray
    ): ByteArray {
        require(hostPubSec1.size == SEC1_PUBKEY_BYTES && hostPubSec1[0] == 0x04.toByte()) {
            "hostPubSec1 must be 65-byte uncompressed SEC1 point"
        }
        require(clientPubSec1.size == SEC1_PUBKEY_BYTES && clientPubSec1[0] == 0x04.toByte()) {
            "clientPubSec1 must be 65-byte uncompressed SEC1 point"
        }
        return sha256(
            sessionIdHex.toByteArray(Charsets.UTF_8),
            hostPubSec1,
            clientPubSec1
        )
    }

    fun derivePairKeys(
        ecdhHash: ByteArray,
        pairSecretBytes: ByteArray,
        transcriptHash: ByteArray
    ): PairSessionKeys {
        require(ecdhHash.size == KEY_BYTES) { "ecdhHash must be 32 bytes" }
        require(transcriptHash.size == KEY_BYTES) { "transcriptHash must be 32 bytes" }
        val pairBaseKey = hmacSha256(ecdhHash, LABEL_PAIR_PREFIX, pairSecretBytes, transcriptHash)
        val encKey = hmacSha256(pairBaseKey, LABEL_ENC)
        val macKey = hmacSha256(pairBaseKey, LABEL_MAC)
        return PairSessionKeys(pairBaseKey, encKey, macKey)
    }

    fun deriveMasterKey(
        ecdhHash: ByteArray,
        pairBaseKey: ByteArray,
        hostNonce16: ByteArray,
        clientNonce16: ByteArray
    ): ByteArray {
        require(ecdhHash.size == KEY_BYTES) { "ecdhHash must be 32 bytes" }
        require(pairBaseKey.size == KEY_BYTES) { "pairBaseKey must be 32 bytes" }
        require(hostNonce16.size == NONCE_BYTES) { "hostNonce16 must be 16 bytes" }
        require(clientNonce16.size == NONCE_BYTES) { "clientNonce16 must be 16 bytes" }
        return hmacSha256(ecdhHash, LABEL_MASTER_PREFIX, pairBaseKey, hostNonce16, clientNonce16)
    }

    fun deriveSessionKeys(masterKey: ByteArray): SessionKeys {
        require(masterKey.size == KEY_BYTES) { "masterKey must be 32 bytes" }
        val encKey = hmacSha256(masterKey, LABEL_ENC)
        val macKey = hmacSha256(masterKey, LABEL_MAC)
        return SessionKeys(encKey, macKey)
    }

    fun generateP256KeyPair(): KeyPair {
        val kpg = KeyPairGenerator.getInstance("EC")
        kpg.initialize(ECGenParameterSpec("secp256r1"), secureRandom)
        return kpg.generateKeyPair()
    }

    /**
     * 將 JDK P-256 公鑰轉出為 65-byte 未壓縮 SEC1 格式：`0x04 || X(32B BE) || Y(32B BE)`。
     */
    fun exportPublicKeySec1(publicKey: ECPublicKey): ByteArray {
        val x = toFixed32BE(publicKey.w.affineX)
        val y = toFixed32BE(publicKey.w.affineY)
        return ByteArray(SEC1_PUBKEY_BYTES).apply {
            this[0] = 0x04
            System.arraycopy(x, 0, this, 1, COORD_BYTES)
            System.arraycopy(y, 0, this, 1 + COORD_BYTES, COORD_BYTES)
        }
    }

    /**
     * 從 65-byte 未壓縮 SEC1 公鑰還原為 JDK P-256 [ECPublicKey]，並驗證點確實位於 secp256r1 曲線上（防止 invalid-curve 攻擊）。
     */
    fun importPublicKeySec1(sec1: ByteArray): ECPublicKey {
        require(sec1.size == SEC1_PUBKEY_BYTES && sec1[0] == 0x04.toByte()) {
            "Invalid SEC1 uncompressed P-256 public key"
        }
        val x = BigInteger(1, sec1.copyOfRange(1, 1 + COORD_BYTES))
        val y = BigInteger(1, sec1.copyOfRange(1 + COORD_BYTES, SEC1_PUBKEY_BYTES))
        validatePointOnP256(x, y)
        val spec = ECPublicKeySpec(ECPoint(x, y), p256Spec)
        return KeyFactory.getInstance("EC").generatePublic(spec) as ECPublicKey
    }

    /**
     * 將 65-byte 未壓縮 SEC1 公鑰轉為 Windows CNG 72-byte `ECCPUBLICBLOB`（`ECK1`）。
     */
    fun sec1ToWindowsEck1Blob(sec1: ByteArray): ByteArray {
        require(sec1.size == SEC1_PUBKEY_BYTES && sec1[0] == 0x04.toByte()) {
            "Invalid SEC1 uncompressed P-256 public key"
        }
        return ByteArray(ECK1_BLOB_BYTES).apply {
            System.arraycopy(ECK1_HEADER, 0, this, 0, ECK1_HEADER.size)
            System.arraycopy(sec1, 1, this, ECK1_HEADER.size, COORD_BYTES * 2)
        }
    }

    /**
     * 將 Windows CNG 72-byte `ECCPUBLICBLOB`（`ECK1`）轉為 65-byte 未壓縮 SEC1 公鑰。
     */
    fun windowsEck1BlobToSec1(blob: ByteArray): ByteArray {
        require(blob.size == ECK1_BLOB_BYTES) {
            "Windows ECK1 blob must be 72 bytes, got ${blob.size}"
        }
        for (i in ECK1_HEADER.indices) {
            require(blob[i] == ECK1_HEADER[i]) {
                "Invalid Windows ECK1 blob header at byte $i"
            }
        }
        return ByteArray(SEC1_PUBKEY_BYTES).apply {
            this[0] = 0x04
            System.arraycopy(blob, ECK1_HEADER.size, this, 1, COORD_BYTES * 2)
        }
    }

    /**
     * 計算 `ecdhHash = SHA256(Z_x_BE32)`（嚴格保留前導 0x00 至固定 32 位元組大端序，對齊 Windows `ECDiffieHellmanCng`）。
     */
    fun computeEcdhHash(privateKey: PrivateKey, peerPublicKey: PublicKey): ByteArray {
        val agreement = KeyAgreement.getInstance("ECDH")
        agreement.init(privateKey)
        agreement.doPhase(peerPublicKey, true)
        val rawSecret = agreement.generateSecret()
        return ecdhHashFromSharedX(toFixed32BE(rawSecret))
    }

    fun ecdhHashFromSharedX(sharedXBe32: ByteArray): ByteArray {
        require(sharedXBe32.size == COORD_BYTES) {
            "sharedXBe32 must be exactly 32 bytes"
        }
        return sha256(sharedXBe32)
    }

    fun aesCbcEncrypt(encKey: ByteArray, iv16: ByteArray, plaintext: ByteArray): ByteArray {
        require(encKey.size == KEY_BYTES) { "encKey must be 32 bytes" }
        require(iv16.size == IV_BYTES) { "iv16 must be 16 bytes" }
        val cipher = Cipher.getInstance("AES/CBC/PKCS5Padding")
        cipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(encKey, "AES"), IvParameterSpec(iv16))
        return cipher.doFinal(plaintext)
    }

    fun aesCbcDecrypt(encKey: ByteArray, iv16: ByteArray, ciphertext: ByteArray): ByteArray {
        require(encKey.size == KEY_BYTES) { "encKey must be 32 bytes" }
        require(iv16.size == IV_BYTES) { "iv16 must be 16 bytes" }
        require(ciphertext.size in 16..SyncProtocol.MAX_SES1_CIPHERTEXT_BYTES && ciphertext.size % 16 == 0) {
            "Invalid AES-CBC ciphertext length: ${ciphertext.size}"
        }
        val cipher = Cipher.getInstance("AES/CBC/PKCS5Padding")
        cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(encKey, "AES"), IvParameterSpec(iv16))
        return cipher.doFinal(ciphertext)
    }

    fun encodeBase64UrlNoPad(data: ByteArray): String {
        return Base64.getUrlEncoder().withoutPadding().encodeToString(data)
    }

    /**
     * 嚴格無填補 Base64url 解碼（拒絕 whitespace、`+`、`/`、`=` 與非規範尾端位元）。
     */
    fun decodeBase64UrlNoPad(raw: String): ByteArray? {
        if (raw.isEmpty() || raw.length % 4 == 1) {
            return null
        }
        for (ch in raw) {
            val valid = ch in 'A'..'Z' || ch in 'a'..'z' || ch in '0'..'9' || ch == '-' || ch == '_'
            if (!valid) return null
        }
        return try {
            val decoded = Base64.getUrlDecoder().decode(raw)
            if (encodeBase64UrlNoPad(decoded) != raw) null else decoded
        } catch (_: IllegalArgumentException) {
            null
        }
    }

    fun bytesToHex(data: ByteArray): String {
        val hexChars = "0123456789abcdef"
        val out = CharArray(data.size * 2)
        for (i in data.indices) {
            val v = data[i].toInt() and 0xFF
            out[i * 2] = hexChars[v ushr 4]
            out[i * 2 + 1] = hexChars[v and 0x0F]
        }
        return String(out)
    }

    fun hexToBytes(hex: String): ByteArray {
        require(hex.length % 2 == 0) { "Hex string length must be even" }
        val out = ByteArray(hex.length / 2)
        for (i in out.indices) {
            val hi = hexDigit(hex[i * 2])
            val lo = hexDigit(hex[i * 2 + 1])
            require(hi >= 0 && lo >= 0) { "Invalid hex character at index ${i * 2}" }
            out[i] = ((hi shl 4) or lo).toByte()
        }
        return out
    }

    private fun hexDigit(ch: Char): Int = when (ch) {
        in '0'..'9' -> ch - '0'
        in 'a'..'f' -> 10 + (ch - 'a')
        in 'A'..'F' -> 10 + (ch - 'A')
        else -> -1
    }

    private fun toFixed32BE(value: BigInteger): ByteArray {
        require(value.signum() >= 0) { "EC coordinate must be non-negative" }
        return toFixed32BE(value.toByteArray())
    }

    private fun toFixed32BE(raw: ByteArray): ByteArray {
        return when {
            raw.size == COORD_BYTES -> raw.copyOf()
            raw.size < COORD_BYTES -> ByteArray(COORD_BYTES).apply {
                System.arraycopy(raw, 0, this, COORD_BYTES - raw.size, raw.size)
            }
            raw.size == COORD_BYTES + 1 && raw[0] == 0x00.toByte() ->
                raw.copyOfRange(1, raw.size)
            else -> throw IllegalArgumentException("Cannot fit ${raw.size} bytes into fixed 32-byte BE array")
        }
    }

    private fun validatePointOnP256(x: BigInteger, y: BigInteger) {
        val field = p256Spec.curve.field as ECFieldFp
        val p = field.p
        val a = p256Spec.curve.a
        val b = p256Spec.curve.b
        require(x.signum() >= 0 && x < p && y.signum() >= 0 && y < p) {
            "EC point coordinates out of range for secp256r1"
        }
        val lhs = y.modPow(BigInteger.TWO, p)
        val rhs = x.modPow(BigInteger.valueOf(3), p).add(a.multiply(x)).add(b).mod(p)
        require(lhs == rhs) {
            "EC point does not lie on curve secp256r1"
        }
    }
}
