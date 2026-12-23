package com.sleepenforcer.android.sync

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import com.sleepenforcer.domain.sync.PairInitReqPayload
import com.sleepenforcer.domain.sync.PairInitType
import com.sleepenforcer.domain.sync.PairRequestPayload
import com.sleepenforcer.domain.sync.PairResponsePayload
import com.sleepenforcer.domain.sync.ReplayNonceCache
import com.sleepenforcer.domain.sync.Ses1DecodeResult
import com.sleepenforcer.domain.sync.Ses1HeaderResult
import com.sleepenforcer.domain.sync.SessionKeys
import com.sleepenforcer.domain.sync.SyncCrypto
import com.sleepenforcer.domain.sync.SyncJsonCodec
import com.sleepenforcer.domain.sync.SyncJsonResult
import com.sleepenforcer.domain.sync.SyncMsgType
import com.sleepenforcer.domain.sync.SyncProtocol
import com.sleepenforcer.domain.sync.SyncProtocolError
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.net.ConnectException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.NoRouteToHostException
import java.net.Socket
import java.net.SocketTimeoutException
import java.net.UnknownHostException

data class PeerEndpoint(
    val ip: String,
    val port: Int
)

enum class SyncTransportErrorKind {
    NonPrivateIp,
    Unreachable,
    Timeout,
    AuthFailed,
    TimestampSkewed,
    ReplayedNonce,
    ProtocolError,
    IoError
}

sealed class SyncTransportResult<out T> {
    data class Success<out T>(val value: T) : SyncTransportResult<T>()
    data class Failure(
        val reason: SyncTransportErrorKind,
        val detail: String,
        val protocolError: SyncProtocolError? = null
    ) : SyncTransportResult<Nothing>()
}

data class PairingSessionResult(
    val response: PairResponsePayload,
    val masterKey: ByteArray,
    val peerEndpoint: PeerEndpoint
) {
    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is PairingSessionResult) return false
        return response == other.response &&
            masterKey.contentEquals(other.masterKey) &&
            peerEndpoint == other.peerEndpoint
    }

    override fun hashCode(): Int {
        var result = response.hashCode()
        result = 31 * result + masterKey.contentHashCode()
        result = 31 * result + peerEndpoint.hashCode()
        return result
    }

    override fun toString(): String {
        return "PairingSessionResult(response=$response, masterKey=[REDACTED], peerEndpoint=$peerEndpoint)"
    }
}

/**
 * 區網同步傳輸介面（供單元測試以 Loopback 或記憶體 Fake 替換）。
 */
interface SyncTransport {
    val allowLoopbackForTest: Boolean

    suspend fun discoverPeerViaUdp(macKey: ByteArray): PeerEndpoint?

    suspend fun performPairingHandshake(
        ip: String,
        port: Int,
        mode: String,
        sessionIdHex: String,
        pairSecretBytes: ByteArray,
        request: PairRequestPayload,
        nowMsProvider: () -> Long
    ): SyncTransportResult<PairingSessionResult>

    suspend fun sendAndReceive(
        peer: PeerEndpoint,
        keys: SessionKeys,
        msgType: SyncMsgType,
        jsonPayload: String,
        nowMs: Long,
        expectReply: Boolean = true,
        replayCache: ReplayNonceCache? = null
    ): SyncTransportResult<Ses1DecodeResult.Success?>

    fun startWifiMonitor(onWifiAvailable: () -> Unit) {}
    fun stopWifiMonitor() {}
}

/**
 * 原生 Java Socket 區網同步傳輸實作（design.md §1, §5.1–§5.4）。
 * - 零第三方網路依賴、零 `CHANGE_WIFI_MULTICAST_STATE`、零 `ACCESS_WIFI_STATE`。
 * - 強制驗證 RFC 1918 私網 IPv4（測試僅透過 DI `allowLoopbackForTest = true` 開放 `127.0.0.1`）。
 * - UDP 發現採主動送出 28B `SEP1` 廣播探針至埠 47822，接收 28B `SEB1` 單播回覆。
 * - TCP 配對與日常同步嚴格先驗標頭與密文長度再配置緩衝區。
 */
class LanSyncTransport(
    context: Context? = null,
    override val allowLoopbackForTest: Boolean = false,
    private val udpPort: Int = SyncProtocol.DEFAULT_UDP_PORT,
    private val connectTimeoutMs: Int = DEFAULT_CONNECT_TIMEOUT_MS,
    private val readTimeoutMs: Int = DEFAULT_READ_TIMEOUT_MS,
    private val udpTimeoutMs: Int = DEFAULT_UDP_TIMEOUT_MS
) : SyncTransport {

    private val appContext: Context? = context?.applicationContext
    private var networkCallback: ConnectivityManager.NetworkCallback? = null

    override suspend fun discoverPeerViaUdp(macKey: ByteArray): PeerEndpoint? = withContext(Dispatchers.IO) {
        if (macKey.size != SyncCrypto.KEY_BYTES) {
            return@withContext null
        }
        val probePacket = SyncProtocol.encodeUdpProbe(macKey)
        val targets = resolveBroadcastTargets()
        if (targets.isEmpty()) {
            return@withContext null
        }

        try {
            DatagramSocket().use { socket ->
                socket.broadcast = true
                socket.soTimeout = udpTimeoutMs

                for (target in targets) {
                    runCatching {
                        val packet = DatagramPacket(probePacket, probePacket.size, target, udpPort)
                        socket.send(packet)
                    }
                }

                val deadlineMs = System.currentTimeMillis() + udpTimeoutMs
                val buffer = ByteArray(SyncProtocol.UDP_PACKET_BYTES)
                while (true) {
                    val remaining = (deadlineMs - System.currentTimeMillis()).toInt()
                    if (remaining <= 0) {
                        return@withContext null
                    }
                    socket.soTimeout = remaining
                    val responsePacket = DatagramPacket(buffer, buffer.size)
                    try {
                        socket.receive(responsePacket)
                    } catch (_: SocketTimeoutException) {
                        return@withContext null
                    }

                    val senderAddr = responsePacket.address
                    val senderIp = (senderAddr as? Inet4Address)?.hostAddress ?: continue
                    if (!SyncProtocol.isPrivateRfc1918Ipv4(senderIp, allowLoopbackForTest)) {
                        continue
                    }
                    if (responsePacket.length != SyncProtocol.UDP_PACKET_BYTES) {
                        continue
                    }
                    val bytes = responsePacket.data.copyOfRange(
                        responsePacket.offset,
                        responsePacket.offset + responsePacket.length
                    )
                    val decoded = SyncProtocol.decodeUdpDiscovery(
                        packet = bytes,
                        macKey = macKey,
                        expectedMagic = SyncProtocol.MAGIC_SEB1
                    ) ?: continue
                    return@withContext PeerEndpoint(senderIp, decoded.tcpPort)
                }
                @Suppress("UNREACHABLE_CODE")
                null
            }
        } catch (_: IOException) {
            null
        } catch (_: SecurityException) {
            null
        }
    }

    override suspend fun performPairingHandshake(
        ip: String,
        port: Int,
        mode: String,
        sessionIdHex: String,
        pairSecretBytes: ByteArray,
        request: PairRequestPayload,
        nowMsProvider: () -> Long
    ): SyncTransportResult<PairingSessionResult> = withContext(Dispatchers.IO) {
        if (!SyncProtocol.isPrivateRfc1918Ipv4(ip, allowLoopbackForTest)) {
            return@withContext SyncTransportResult.Failure(
                SyncTransportErrorKind.NonPrivateIp,
                "目標 IP 不屬於私人區域網路（RFC 1918）"
            )
        }
        if (port !in SyncProtocol.MIN_TCP_PORT..SyncProtocol.MAX_TCP_PORT) {
            return@withContext SyncTransportResult.Failure(
                SyncTransportErrorKind.ProtocolError,
                "TCP 埠號超出有效範圍"
            )
        }

        val clientKeyPair = SyncCrypto.generateP256KeyPair()
        val clientPubSec1 = SyncCrypto.exportPublicKeySec1(
            clientKeyPair.public as java.security.interfaces.ECPublicKey
        )
        val clientNonce = SyncCrypto.randomBytes(SyncCrypto.NONCE_BYTES)

        val initReq = PairInitReqPayload(
            v = 1,
            mode = mode,
            sessionId = sessionIdHex.lowercase(),
            clientPub = SyncCrypto.encodeBase64UrlNoPad(clientPubSec1),
            clientNonce = SyncCrypto.encodeBase64UrlNoPad(clientNonce)
        )
        val initReqFrame = SyncProtocol.encodeSei1Frame(
            type = PairInitType.PairInitReq,
            jsonText = SyncJsonCodec.encodePairInitReq(initReq)
        )

        try {
            Socket().use { socket ->
                socket.tcpNoDelay = true
                socket.connect(InetSocketAddress(ip, port), connectTimeoutMs)
                socket.soTimeout = readTimeoutMs

                val output = socket.getOutputStream()
                val input = socket.getInputStream()

                output.write(initReqFrame)
                output.flush()

                // 讀取 SEI1 PairInitResp（先驗標頭與長度）
                val sei1HeaderBytes = ByteArray(SyncProtocol.SEI1_HEADER_BYTES)
                readFully(input, sei1HeaderBytes)
                val sei1Header = SyncProtocol.parseSei1Header(sei1HeaderBytes)
                    ?: return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.ProtocolError,
                        "配對握手標頭無效"
                    )
                if (sei1Header.type != PairInitType.PairInitResp) {
                    return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.ProtocolError,
                        "未預期的配對握手回應類型"
                    )
                }
                val sei1PayloadBytes = ByteArray(sei1Header.payloadLength)
                readFully(input, sei1PayloadBytes)
                val initRespFrame = ByteArray(sei1HeaderBytes.size + sei1PayloadBytes.size).apply {
                    System.arraycopy(sei1HeaderBytes, 0, this, 0, sei1HeaderBytes.size)
                    System.arraycopy(sei1PayloadBytes, 0, this, sei1HeaderBytes.size, sei1PayloadBytes.size)
                }
                val decodedInitResp = SyncProtocol.decodeSei1Frame(initRespFrame)
                    ?: return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.ProtocolError,
                        "配對握手內容無效"
                    )

                val initResp = when (val parsed = SyncJsonCodec.decodePairInitResp(decodedInitResp.jsonText)) {
                    is SyncJsonResult.Success -> parsed.value
                    is SyncJsonResult.Failure -> return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.ProtocolError,
                        "配對握手 JSON 格式錯誤"
                    )
                }

                val sessionIdLower = initResp.sessionId.lowercase()
                if (mode == "qr" && sessionIdLower != sessionIdHex.lowercase()) {
                    return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.AuthFailed,
                        "配對工作階段 ID 不符"
                    )
                }
                if (sessionIdLower.length != 16 || !sessionIdLower.all { it in '0'..'9' || it in 'a'..'f' }) {
                    return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.ProtocolError,
                        "主機回傳之配對工作階段無效"
                    )
                }

                val hostPubSec1 = SyncCrypto.decodeBase64UrlNoPad(initResp.hostPub)
                val hostNonce = SyncCrypto.decodeBase64UrlNoPad(initResp.hostNonce)
                if (hostPubSec1 == null || hostPubSec1.size != SyncCrypto.SEC1_PUBKEY_BYTES ||
                    hostNonce == null || hostNonce.size != SyncCrypto.NONCE_BYTES
                ) {
                    return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.AuthFailed,
                        "主機公鑰或隨機數格式無效"
                    )
                }

                val hostPubKey = try {
                    SyncCrypto.importPublicKeySec1(hostPubSec1)
                } catch (_: Exception) {
                    return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.AuthFailed,
                        "主機公鑰曲線驗證失敗"
                    )
                }

                val ecdhHash = SyncCrypto.computeEcdhHash(clientKeyPair.private, hostPubKey)
                val transcriptHash = SyncCrypto.computeTranscriptHash(sessionIdLower, hostPubSec1, clientPubSec1)
                val pairKeys = SyncCrypto.derivePairKeys(ecdhHash, pairSecretBytes, transcriptHash)

                val pairReqJson = SyncJsonCodec.encodePairRequest(request)
                val pairReqFrame = SyncProtocol.encodeSes1Frame(
                    msgType = SyncMsgType.PairRequest,
                    plaintextJson = pairReqJson,
                    encKey = pairKeys.encKey,
                    macKey = pairKeys.macKey,
                    timestampEpochMs = nowMsProvider()
                )
                output.write(pairReqFrame)
                output.flush()

                val pairReplayCache = ReplayNonceCache()
                val pairReplyResult = readAndDecodeSes1(
                    input = input,
                    encKey = pairKeys.encKey,
                    macKey = pairKeys.macKey,
                    localNowMs = nowMsProvider(),
                    replayCache = pairReplayCache
                )
                val pairReply = when (pairReplyResult) {
                    is SyncTransportResult.Success -> pairReplyResult.value
                        ?: return@withContext SyncTransportResult.Failure(
                            SyncTransportErrorKind.AuthFailed,
                            "主機拒絕配對或配對碼錯誤"
                        )
                    is SyncTransportResult.Failure -> return@withContext pairReplyResult
                }

                if (pairReply.msgType != SyncMsgType.PairResponse) {
                    return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.ProtocolError,
                        "未預期的配對回應訊息類型"
                    )
                }

                val pairResp = when (val parsed = SyncJsonCodec.decodePairResponse(pairReply.jsonText)) {
                    is SyncJsonResult.Success -> parsed.value
                    is SyncJsonResult.Failure -> return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.ProtocolError,
                        "配對回應 JSON 格式錯誤"
                    )
                }
                if (!pairResp.accepted) {
                    return@withContext SyncTransportResult.Failure(
                        SyncTransportErrorKind.AuthFailed,
                        "對方已拒絕配對請求"
                    )
                }

                val masterKey = SyncCrypto.deriveMasterKey(
                    ecdhHash = ecdhHash,
                    pairBaseKey = pairKeys.pairBaseKey,
                    hostNonce16 = hostNonce,
                    clientNonce16 = clientNonce
                )
                val effectivePort = if (pairResp.tcpPort in SyncProtocol.MIN_TCP_PORT..SyncProtocol.MAX_TCP_PORT) {
                    pairResp.tcpPort
                } else {
                    port
                }

                SyncTransportResult.Success(
                    PairingSessionResult(
                        response = pairResp,
                        masterKey = masterKey,
                        peerEndpoint = PeerEndpoint(ip, effectivePort)
                    )
                )
            }
        } catch (_: SocketTimeoutException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.Timeout, "配對連線逾時，請確認同區網與防火牆設定")
        } catch (_: ConnectException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.Unreachable, "無法連線至配對電腦，請確認 IP 與防火牆")
        } catch (_: NoRouteToHostException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.Unreachable, "找不到區域網路主機")
        } catch (_: UnknownHostException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.Unreachable, "無效的主機位址")
        } catch (_: EOFException) {
            SyncTransportResult.Failure(
                SyncTransportErrorKind.AuthFailed,
                "配對失敗：配對碼錯誤、已逾時或已被鎖定（請於電腦重新產生配對碼）"
            )
        } catch (e: IOException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.IoError, e.message ?: "區網通訊中斷")
        }
    }

    override suspend fun sendAndReceive(
        peer: PeerEndpoint,
        keys: SessionKeys,
        msgType: SyncMsgType,
        jsonPayload: String,
        nowMs: Long,
        expectReply: Boolean,
        replayCache: ReplayNonceCache?
    ): SyncTransportResult<Ses1DecodeResult.Success?> = withContext(Dispatchers.IO) {
        if (!SyncProtocol.isPrivateRfc1918Ipv4(peer.ip, allowLoopbackForTest)) {
            return@withContext SyncTransportResult.Failure(
                SyncTransportErrorKind.NonPrivateIp,
                "目標 IP 不屬於私人區域網路（RFC 1918）"
            )
        }
        if (peer.port !in SyncProtocol.MIN_TCP_PORT..SyncProtocol.MAX_TCP_PORT) {
            return@withContext SyncTransportResult.Failure(
                SyncTransportErrorKind.ProtocolError,
                "TCP 埠號超出有效範圍"
            )
        }

        val frame = SyncProtocol.encodeSes1Frame(
            msgType = msgType,
            plaintextJson = jsonPayload,
            encKey = keys.encKey,
            macKey = keys.macKey,
            timestampEpochMs = nowMs
        )

        try {
            Socket().use { socket ->
                socket.tcpNoDelay = true
                socket.connect(InetSocketAddress(peer.ip, peer.port), connectTimeoutMs)
                socket.soTimeout = readTimeoutMs

                val output = socket.getOutputStream()
                output.write(frame)
                output.flush()

                if (!expectReply) {
                    return@withContext SyncTransportResult.Success(null)
                }

                val input = socket.getInputStream()
                readAndDecodeSes1(
                    input = input,
                    encKey = keys.encKey,
                    macKey = keys.macKey,
                    localNowMs = nowMs,
                    replayCache = replayCache
                )
            }
        } catch (_: SocketTimeoutException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.Timeout, "連線逾時")
        } catch (_: ConnectException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.Unreachable, "無法連線至配對電腦")
        } catch (_: NoRouteToHostException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.Unreachable, "找不到區域網路主機")
        } catch (_: UnknownHostException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.Unreachable, "無效的主機位址")
        } catch (_: EOFException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.IoError, "對端提前關閉連線")
        } catch (e: IOException) {
            SyncTransportResult.Failure(SyncTransportErrorKind.IoError, e.message ?: "區網通訊錯誤")
        }
    }

    override fun startWifiMonitor(onWifiAvailable: () -> Unit) {
        val ctx = appContext ?: return
        stopWifiMonitor()
        val manager = runCatching { ctx.getSystemService(ConnectivityManager::class.java) }.getOrNull() ?: return
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                onWifiAvailable()
            }
        }
        val request = NetworkRequest.Builder()
            .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
            .build()
        val registered = runCatching {
            manager.registerNetworkCallback(request, callback)
            true
        }.getOrDefault(false)
        if (registered) {
            networkCallback = callback
        }
    }

    override fun stopWifiMonitor() {
        val callback = networkCallback ?: return
        networkCallback = null
        val ctx = appContext ?: return
        val manager = runCatching { ctx.getSystemService(ConnectivityManager::class.java) }.getOrNull() ?: return
        runCatching { manager.unregisterNetworkCallback(callback) }
    }

    private fun readAndDecodeSes1(
        input: InputStream,
        encKey: ByteArray,
        macKey: ByteArray,
        localNowMs: Long,
        replayCache: ReplayNonceCache?
    ): SyncTransportResult<Ses1DecodeResult.Success?> {
        val headerBytes = ByteArray(SyncProtocol.SES1_HEADER_BYTES)
        readFully(input, headerBytes)

        val header = when (val result = SyncProtocol.parseSes1Header(headerBytes)) {
            is Ses1HeaderResult.Valid -> result.header
            is Ses1HeaderResult.Invalid -> return SyncTransportResult.Failure(
                reason = SyncTransportErrorKind.ProtocolError,
                detail = result.detail,
                protocolError = result.error
            )
        }

        // 先驗證 ciphertextLength（已於 parseSes1Header 限制 16..65536 且為 16 倍數）再配置緩衝區
        val ciphertext = ByteArray(header.ciphertextLength)
        readFully(input, ciphertext)
        val tag = ByteArray(SyncProtocol.SES1_TAG_BYTES)
        readFully(input, tag)

        return when (
            val decoded = SyncProtocol.decodeSes1FrameFromParts(
                header52 = headerBytes,
                ciphertext = ciphertext,
                tag32 = tag,
                encKey = encKey,
                macKey = macKey,
                localNowMs = localNowMs,
                replayCache = replayCache
            )
        ) {
            is Ses1DecodeResult.Success -> SyncTransportResult.Success(decoded)
            is Ses1DecodeResult.Failure -> {
                val kind = when (decoded.error) {
                    SyncProtocolError.MacVerificationFailed,
                    SyncProtocolError.DecryptionFailed -> SyncTransportErrorKind.AuthFailed
                    SyncProtocolError.TimestampSkewed -> SyncTransportErrorKind.TimestampSkewed
                    SyncProtocolError.ReplayedNonce -> SyncTransportErrorKind.ReplayedNonce
                    SyncProtocolError.UnauthorizedPeerIp -> SyncTransportErrorKind.NonPrivateIp
                    else -> SyncTransportErrorKind.ProtocolError
                }
                SyncTransportResult.Failure(
                    reason = kind,
                    detail = decoded.detail,
                    protocolError = decoded.error
                )
            }
        }
    }

    private fun resolveBroadcastTargets(): List<InetAddress> {
        val targets = LinkedHashSet<InetAddress>()
        if (allowLoopbackForTest) {
            runCatching { InetAddress.getByName("127.0.0.1") }.getOrNull()?.let { targets.add(it) }
            return targets.toList()
        }
        runCatching {
            val interfaces = NetworkInterface.getNetworkInterfaces()
            while (interfaces != null && interfaces.hasMoreElements()) {
                val nif = interfaces.nextElement()
                if (!nif.isUp || nif.isLoopback) continue
                for (ifAddr in nif.interfaceAddresses) {
                    val addr = ifAddr.address
                    val broadcast = ifAddr.broadcast
                    if (addr is Inet4Address && broadcast is Inet4Address) {
                        val ip = addr.hostAddress
                        if (SyncProtocol.isPrivateRfc1918Ipv4(ip, allowLoopbackForTest = false)) {
                            targets.add(broadcast)
                        }
                    }
                }
            }
        }
        if (targets.isEmpty()) {
            runCatching { InetAddress.getByName("255.255.255.255") }.getOrNull()?.let { targets.add(it) }
        }
        return targets.toList()
    }

    private fun readFully(input: InputStream, buffer: ByteArray) {
        var offset = 0
        while (offset < buffer.size) {
            val read = input.read(buffer, offset, buffer.size - offset)
            if (read < 0) {
                throw EOFException("Unexpected end of stream after $offset/${buffer.size} bytes")
            }
            offset += read
        }
    }

    companion object {
        const val DEFAULT_CONNECT_TIMEOUT_MS = 2_500
        const val DEFAULT_READ_TIMEOUT_MS = 5_000
        const val DEFAULT_UDP_TIMEOUT_MS = 1_500
    }
}
