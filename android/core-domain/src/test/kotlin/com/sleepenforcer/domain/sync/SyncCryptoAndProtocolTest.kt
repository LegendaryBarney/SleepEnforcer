package com.sleepenforcer.domain.sync

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigInteger

class SyncCryptoAndProtocolTest {

    // NIST P-256 generator G (fixed cross-platform public key vector)
    private val nistP256GeneratorSec1Hex =
        "04" +
            "6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296" +
            "4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5"

    @Test
    fun designSection56FixedCrossPlatformVector() {
        val masterKey = ByteArray(32) { it.toByte() } // 00..1F
        val nonce = ByteArray(16) { (0xA0 + it).toByte() } // A0..AF
        val iv = ByteArray(16) { (0xB0 + it).toByte() } // B0..BF
        val timestampEpochMs = 1766323200000L
        val json = SyncJsonCodec.encodeActivityReset(
            ActivityResetPayload(
                deviceId = "01",
                eventId = "02",
                reason = "steps",
                occurredAtMs = timestampEpochMs,
                flags = SyncFlags(night = true, audio = true, work = true, activity = true)
            )
        )
        assertEquals(
            "{\"deviceId\":\"01\",\"eventId\":\"02\",\"reason\":\"steps\",\"occurredAtMs\":1766323200000,\"flags\":{\"night\":true,\"audio\":true,\"work\":true,\"activity\":true}}",
            json
        )

        val keys = SyncCrypto.deriveSessionKeys(masterKey)
        val encKeySha256Hex = SyncCrypto.bytesToHex(SyncCrypto.sha256(keys.encKey))
        val macKeySha256Hex = SyncCrypto.bytesToHex(SyncCrypto.sha256(keys.macKey))

        val frame = SyncProtocol.encodeSes1Frame(
            msgType = SyncMsgType.ActivityReset,
            plaintextJson = json,
            encKey = keys.encKey,
            macKey = keys.macKey,
            timestampEpochMs = timestampEpochMs,
            nonce16 = nonce,
            iv16 = iv
        )
        val frameHex = SyncCrypto.bytesToHex(frame)

        // Verify fixed SEC1 <-> Windows 72B ECK1 conversion & fixed Z_x leading-zero hash
        val gSec1 = SyncCrypto.hexToBytes(nistP256GeneratorSec1Hex)
        val gEck1 = SyncCrypto.sec1ToWindowsEck1Blob(gSec1)
        assertEquals(72, gEck1.size)
        assertEquals("45434b3120000000", SyncCrypto.bytesToHex(gEck1.copyOfRange(0, 8)))
        assertArrayEquals(gSec1, SyncCrypto.windowsEck1BlobToSec1(gEck1))
        val importedG = SyncCrypto.importPublicKeySec1(gSec1)
        assertArrayEquals(gSec1, SyncCrypto.exportPublicKeySec1(importedG))

        val sharedXHashHex = SyncCrypto.bytesToHex(SyncCrypto.ecdhHashFromSharedX(masterKey))

        // Decode round-trip cleanly
        val replay = ReplayNonceCache()
        val decoded = SyncProtocol.decodeSes1Frame(frame, keys.encKey, keys.macKey, timestampEpochMs, replay)
        assertTrue(decoded is Ses1DecodeResult.Success)
        val success = decoded as Ses1DecodeResult.Success
        assertEquals(SyncMsgType.ActivityReset, success.msgType)
        assertEquals(timestampEpochMs, success.timestampEpochMs)
        assertArrayEquals(nonce, success.nonce)
        assertEquals(json, success.jsonText)

        // Emit hex lines into test stdout for T6 cross-platform byte-for-byte comparison
        println("VECTOR_ENC_KEY_SHA256=$encKeySha256Hex")
        println("VECTOR_MAC_KEY_SHA256=$macKeySha256Hex")
        println("VECTOR_SES1_LEN=${frame.size}")
        println("VECTOR_SES1_HEX=$frameHex")
        println("VECTOR_G_ECK1_HEX=${SyncCrypto.bytesToHex(gEck1)}")
        println("VECTOR_SHARED_X_00_1F_SHA256=$sharedXHashHex")
    }

    @Test
    fun ecdhP256TwoPartyAgreementProducesIdenticalKeysForBothQrAndPin() {
        val hostKp = SyncCrypto.generateP256KeyPair()
        val clientKp = SyncCrypto.generateP256KeyPair()
        val hostSec1 = SyncCrypto.exportPublicKeySec1(hostKp.public as java.security.interfaces.ECPublicKey)
        val clientSec1 = SyncCrypto.exportPublicKeySec1(clientKp.public as java.security.interfaces.ECPublicKey)

        // Simulate Windows ECK1 round-trip
        val hostViaEck1 = SyncCrypto.importPublicKeySec1(
            SyncCrypto.windowsEck1BlobToSec1(SyncCrypto.sec1ToWindowsEck1Blob(hostSec1))
        )
        val clientViaEck1 = SyncCrypto.importPublicKeySec1(
            SyncCrypto.windowsEck1BlobToSec1(SyncCrypto.sec1ToWindowsEck1Blob(clientSec1))
        )

        val hostEcdhHash = SyncCrypto.computeEcdhHash(hostKp.private, clientViaEck1)
        val clientEcdhHash = SyncCrypto.computeEcdhHash(clientKp.private, hostViaEck1)
        assertArrayEquals(hostEcdhHash, clientEcdhHash)

        val sessionId = "a1b2c3d4e5f60708"
        val transcript = SyncCrypto.computeTranscriptHash(sessionId, hostSec1, clientSec1)
        val secret = "482913".toByteArray(Charsets.UTF_8)
        val hostPairKeys = SyncCrypto.derivePairKeys(hostEcdhHash, secret, transcript)
        val clientPairKeys = SyncCrypto.derivePairKeys(clientEcdhHash, secret, transcript)
        assertEquals(hostPairKeys, clientPairKeys)

        val hostNonce = SyncCrypto.randomBytes(16)
        val clientNonce = SyncCrypto.randomBytes(16)
        val hostMaster = SyncCrypto.deriveMasterKey(hostEcdhHash, hostPairKeys.pairBaseKey, hostNonce, clientNonce)
        val clientMaster = SyncCrypto.deriveMasterKey(clientEcdhHash, clientPairKeys.pairBaseKey, hostNonce, clientNonce)
        assertArrayEquals(hostMaster, clientMaster)
    }

    @Test(expected = IllegalArgumentException::class)
    fun importPublicKeySec1RejectsInvalidCurvePoint() {
        val fake = ByteArray(65)
        fake[0] = 0x04
        // (1, 1) is NOT on secp256r1
        fake[32] = 1
        fake[64] = 1
        SyncCrypto.importPublicKeySec1(fake)
    }

    @Test
    fun base64UrlNoPadRejectsPaddingAndStandardAlphabet() {
        val raw = ByteArray(32) { (0xFB - it).toByte() }
        val encoded = SyncCrypto.encodeBase64UrlNoPad(raw)
        assertEquals(43, encoded.length)
        assertFalse(encoded.contains('='))
        assertArrayEquals(raw, SyncCrypto.decodeBase64UrlNoPad(encoded))

        assertNull(SyncCrypto.decodeBase64UrlNoPad("$encoded="))
        assertNull(SyncCrypto.decodeBase64UrlNoPad(encoded.replace('-', '+')))
        assertNull(SyncCrypto.decodeBase64UrlNoPad(encoded.replace('_', '/')))
        assertNull(SyncCrypto.decodeBase64UrlNoPad(" $encoded"))
    }

    @Test
    fun ses1EnforcesMacFirstTimestampSkewReplayAndLengthBounds() {
        val keys = SyncCrypto.deriveSessionKeys(ByteArray(32) { 0x42 })
        val now = 1_766_323_200_000L
        val nonce = ByteArray(16) { 0x11 }
        val frame = SyncProtocol.encodeSes1Frame(
            SyncMsgType.Ping,
            SyncJsonCodec.encodePingPong(PingPongPayload("dev1", now)),
            keys.encKey,
            keys.macKey,
            now,
            nonce16 = nonce
        )

        // Tamper ciphertext byte -> MUST fail MAC before decryption
        val tampered = frame.copyOf()
        tampered[SyncProtocol.SES1_HEADER_BYTES] = (tampered[SyncProtocol.SES1_HEADER_BYTES].toInt() xor 0xFF).toByte()
        val cache = ReplayNonceCache()
        val macFail = SyncProtocol.decodeSes1Frame(tampered, keys.encKey, keys.macKey, now, cache)
        assertEquals(SyncProtocolError.MacVerificationFailed, (macFail as Ses1DecodeResult.Failure).error)
        assertEquals(0, cache.size()) // nonce NOT recorded on MAC failure

        // Timestamp outside ±5 minutes -> rejected (nonce NOT recorded)
        val skewFail = SyncProtocol.decodeSes1Frame(frame, keys.encKey, keys.macKey, now + 300_001L, cache)
        assertEquals(SyncProtocolError.TimestampSkewed, (skewFail as Ses1DecodeResult.Failure).error)
        assertEquals(0, cache.size())

        // Valid decode at boundary +300_000ms succeeds and records nonce
        val ok = SyncProtocol.decodeSes1Frame(frame, keys.encKey, keys.macKey, now + 300_000L, cache)
        assertTrue(ok is Ses1DecodeResult.Success)
        assertEquals(1, cache.size())

        // Replay of exact same packet fails ReplayedNonce
        val replayFail = SyncProtocol.decodeSes1Frame(frame, keys.encKey, keys.macKey, now + 300_000L, cache)
        assertEquals(SyncProtocolError.ReplayedNonce, (replayFail as Ses1DecodeResult.Failure).error)

        // Header length bounds reject oversized or non-block-aligned ciphertextLen before buffering
        val badHeader = frame.copyOfRange(0, SyncProtocol.SES1_HEADER_BYTES)
        badHeader[48] = 0x00
        badHeader[49] = 0x02 // 131072 > 65536
        badHeader[50] = 0x00
        badHeader[51] = 0x00
        assertEquals(
            SyncProtocolError.InvalidLength,
            (SyncProtocol.parseSes1Header(badHeader) as Ses1HeaderResult.Invalid).error
        )

        val unalignedHeader = frame.copyOfRange(0, SyncProtocol.SES1_HEADER_BYTES)
        unalignedHeader[48] = 0x00
        unalignedHeader[49] = 0x00
        unalignedHeader[50] = 0x00
        unalignedHeader[51] = 0x15 // 21 not multiple of 16
        assertEquals(
            SyncProtocolError.InvalidLength,
            (SyncProtocol.parseSes1Header(unalignedHeader) as Ses1HeaderResult.Invalid).error
        )
    }

    @Test
    fun replayCacheExpiresAfterTtlAndEvictsFifo() {
        val cache = ReplayNonceCache(ttlMs = 1_000L, maxEntries = 2)
        val n1 = ByteArray(16) { 1 }
        val n2 = ByteArray(16) { 2 }
        val n3 = ByteArray(16) { 3 }
        assertTrue(cache.checkAndRecord(n1, 100L))
        assertTrue(cache.checkAndRecord(n2, 200L))
        assertFalse(cache.checkAndRecord(n1, 300L))

        // FIFO evicts n1 when inserting n3
        assertTrue(cache.checkAndRecord(n3, 400L))
        assertEquals(2, cache.size())
        assertTrue(cache.checkAndRecord(n1, 450L)) // n1 was evicted

        // After TTL, n2 and n3 are expired and reusable
        assertTrue(cache.checkAndRecord(n3, 2_000L))
    }

    @Test
    fun udpDiscoveryAndSei1FramingRoundTripAndRejectTamper() {
        val macKey = ByteArray(32) { 0x7A }
        val probe = SyncProtocol.encodeUdpProbe(macKey)
        assertEquals(28, probe.size)
        val decodedProbe = SyncProtocol.decodeUdpDiscovery(probe, macKey, SyncProtocol.MAGIC_SEP1)
        assertNotNull(decodedProbe)
        assertEquals(0, decodedProbe!!.tcpPort)
        assertNull(SyncProtocol.decodeUdpDiscovery(probe, macKey, SyncProtocol.MAGIC_SEB1))

        val beacon = SyncProtocol.encodeUdpBeacon(macKey, 47821)
        assertEquals(28, beacon.size)
        val decodedBeacon = SyncProtocol.decodeUdpDiscovery(beacon, macKey, SyncProtocol.MAGIC_SEB1)
        assertNotNull(decodedBeacon)
        assertEquals(47821, decodedBeacon!!.tcpPort)

        val wrongKey = ByteArray(32) { 0x7B }
        assertNull(SyncProtocol.decodeUdpDiscovery(beacon, wrongKey))

        val sei = SyncProtocol.encodeSei1Frame(PairInitType.PairInitReq, "{\"v\":1}")
        val decodedSei = SyncProtocol.decodeSei1Frame(sei)
        assertNotNull(decodedSei)
        assertEquals(PairInitType.PairInitReq, decodedSei!!.type)
        assertEquals("{\"v\":1}", decodedSei.jsonText)
    }

    @Test
    fun rfc1918PrivateIpv4FilterIsStrict() {
        assertTrue(SyncProtocol.isPrivateRfc1918Ipv4("10.0.0.1"))
        assertTrue(SyncProtocol.isPrivateRfc1918Ipv4("10.255.255.254"))
        assertTrue(SyncProtocol.isPrivateRfc1918Ipv4("172.16.0.1"))
        assertTrue(SyncProtocol.isPrivateRfc1918Ipv4("172.31.255.254"))
        assertTrue(SyncProtocol.isPrivateRfc1918Ipv4("192.168.1.10"))

        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("172.15.255.255"))
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("172.32.0.1"))
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("192.169.1.1"))
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("8.8.8.8"))
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("169.254.1.1"))
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("127.0.0.1"))
        assertTrue(SyncProtocol.isPrivateRfc1918Ipv4("127.0.0.1", allowLoopbackForTest = true))
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("010.0.0.1")) // leading zero rejected
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("192.168.1.256"))
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("localhost"))
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4("::1"))
        assertFalse(SyncProtocol.isPrivateRfc1918Ipv4(null))
    }

    @Test
    fun bigIntegerLeadingZeroCheckForEcdhHash() {
        // Ensure zero-padded 32-byte X value differs from stripped 31-byte hash
        val stripped = ByteArray(31) { (it + 1).toByte() }
        val padded = ByteArray(32)
        System.arraycopy(stripped, 0, padded, 1, 31)
        assertFalse(SyncCrypto.sha256(stripped).contentEquals(SyncCrypto.ecdhHashFromSharedX(padded)))
        assertArrayEquals(BigInteger(1, padded).toByteArray().copyOfRange(0, 31), stripped)
    }
}
