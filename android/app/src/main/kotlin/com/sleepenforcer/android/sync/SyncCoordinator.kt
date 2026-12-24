package com.sleepenforcer.android.sync

import android.content.Context
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.android.data.SyncSettingsStore
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.sync.ActivityResetPayload
import com.sleepenforcer.domain.sync.ActivityResetReason
import com.sleepenforcer.domain.sync.AudioPrefsPayload
import com.sleepenforcer.domain.sync.LockAlignPayload
import com.sleepenforcer.domain.sync.NightSchedulePayload
import com.sleepenforcer.domain.sync.PairRequestPayload
import com.sleepenforcer.domain.sync.PingPongPayload
import com.sleepenforcer.domain.sync.QrParseError
import com.sleepenforcer.domain.sync.QrParseResult
import com.sleepenforcer.domain.sync.QrPayloadParser
import com.sleepenforcer.domain.sync.ReplayNonceCache
import com.sleepenforcer.domain.sync.Ses1DecodeResult
import com.sleepenforcer.domain.sync.SessionKeys
import com.sleepenforcer.domain.sync.StatePayload
import com.sleepenforcer.domain.sync.SyncAckPayload
import com.sleepenforcer.domain.sync.SyncConflictResolver
import com.sleepenforcer.domain.sync.SyncCrypto
import com.sleepenforcer.domain.sync.SyncFlags
import com.sleepenforcer.domain.sync.SyncJsonCodec
import com.sleepenforcer.domain.sync.SyncJsonResult
import com.sleepenforcer.domain.sync.SyncLocalSettings
import com.sleepenforcer.domain.sync.SyncMsgType
import com.sleepenforcer.domain.sync.SyncProtocol
import com.sleepenforcer.domain.sync.UnpairPayload
import com.sleepenforcer.domain.sync.WorkGuardPayload
import com.sleepenforcer.domain.work.WorkGuardSettings
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.time.ZoneId
import java.util.concurrent.atomic.AtomicBoolean

enum class SyncConnectionState {
    Unpaired,
    PairedStandby,
    Pairing,
    Syncing,
    Connected,
    Offline,
    ClockSkewError,
    Error
}

data class SyncStatusSnapshot(
    val connectionState: SyncConnectionState = SyncConnectionState.Unpaired,
    val localDeviceId: String = "",
    val localDeviceName: String = "",
    val paired: Boolean = false,
    val peerDeviceId: String = "",
    val peerDeviceName: String = "",
    val peerLastIp: String = "",
    val peerLastPort: Int = SyncProtocol.DEFAULT_TCP_PORT,
    val flags: SyncFlags = SyncFlags(),
    val lastSyncEpochMs: Long = 0L,
    val alignedLockEndEpochMs: Long = 0L,
    val hasDeferredNightSchedule: Boolean = false,
    val statusMessage: String = "尚未配對",
    val lastErrorMessage: String? = null
)

sealed class SyncPairOutcome {
    data class Success(
        val peerDeviceName: String,
        val peerIp: String,
        val peerPort: Int
    ) : SyncPairOutcome()

    data class Failure(
        val message: String,
        val errorKind: SyncTransportErrorKind? = null
    ) : SyncPairOutcome()
}

data class SyncCallbacks(
    val currentSleepSettings: suspend () -> SleepSettings = { SleepSettings() },
    val currentWorkSettings: suspend () -> WorkGuardSettings = { WorkGuardSettings() },
    val activeScheduledLockEndMs: () -> Long = { 0L },
    val onApplySyncedSleepSettings: suspend (SleepSettings) -> Unit = {},
    val onApplySyncedWorkSettings: suspend (WorkGuardSettings) -> Unit = {},
    val onRemoteActivityReset: suspend (ActivityResetReason) -> Unit = {},
    val onAlignedLockEndChanged: suspend (Long) -> Unit = {}
)

/**
 * Android 區網加密同步協調中樞（design.md §1, §5, §6）。
 *
 * 職責：
 * - 管理一次性 QR / 6 位數 PIN 配對（ECDH P-256 + 雙因子認證 + Android Keystore 包裝）。
 * - 先直連快取 `lastPeerIp:lastPeerPort`，失敗時發 28B `SEP1` UDP 探針收 `SEB1` 單播自動發現。
 * - 嚴格執行交集原則、LWW、夜間鎖防反悔暫存／`LockAlign`（上限 8h，`TestLock` 絕不送出）與防回音風暴。
 * - 監聽 Wi-Fi `NetworkCallback` 於回到同區網後立即補齊（≤ 15s），並提供友善時鐘偏差／防火牆訊息。
 */
class SyncCoordinator(
    private val syncStore: SyncSettingsStore,
    private val keyVault: SyncKeyVault,
    private val transport: SyncTransport,
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.IO),
    private val nowMsProvider: () -> Long = { System.currentTimeMillis() },
    private val zoneIdProvider: () -> ZoneId = { ZoneId.systemDefault() },
    private val defaultDeviceNameProvider: () -> String = { SettingsRepository.resolveDefaultDeviceName() },
    private val foregroundPollIntervalMs: Long = FOREGROUND_POLL_INTERVAL_MS
) {
    private val syncMutex = Mutex()
    private val replayCache = ReplayNonceCache()
    private val processedActivityEventIds = LinkedHashSet<String>()
    private val wifiMonitorStarted = AtomicBoolean(false)

    @Volatile
    private var callbacks: SyncCallbacks = SyncCallbacks()

    @Volatile
    private var isForegroundActive: Boolean = false

    @Volatile
    private var isScreenInteractive: Boolean = true

    private var pollJob: Job? = null

    private val _statusSnapshot = MutableStateFlow(SyncStatusSnapshot())
    val statusSnapshot: StateFlow<SyncStatusSnapshot> = _statusSnapshot.asStateFlow()

    fun setCallbacks(callbacks: SyncCallbacks) {
        this.callbacks = callbacks
    }

    suspend fun initialize() {
        syncStore.ensureLocalDeviceIdentity(defaultDeviceNameProvider())
        val local = syncStore.getSyncSettings()
        if (local.paired && local.alignedLockEndEpochMs > nowMsProvider()) {
            callbacks.onAlignedLockEndChanged(local.alignedLockEndEpochMs)
        }
        publishSnapshot(
            local = local,
            state = if (local.paired) SyncConnectionState.PairedStandby else SyncConnectionState.Unpaired,
            statusMessage = if (local.paired) {
                "已配對 · 等待連線同步"
            } else {
                "尚未配對"
            }
        )
        if (local.paired) {
            ensureWifiMonitorStarted()
            scope.launch {
                runCatching { triggerImmediateSync() }
            }
            updatePollingState()
        }
    }

    fun setForegroundActive(active: Boolean) {
        isForegroundActive = active
        updatePollingState()
        if (active && _statusSnapshot.value.paired) {
            scope.launch {
                runCatching { triggerImmediateSync() }
            }
        }
    }

    fun onScreenInteractiveChanged(interactive: Boolean) {
        isScreenInteractive = interactive
        updatePollingState()
    }

    suspend fun pairByQrUri(uri: String): SyncPairOutcome {
        val parsed = when (
            val result = QrPayloadParser.parse(
                raw = uri,
                nowEpochMs = nowMsProvider(),
                allowLoopbackForTest = transport.allowLoopbackForTest
            )
        ) {
            is QrParseResult.Success -> result.payload
            is QrParseResult.Failure -> return SyncPairOutcome.Failure(mapQrError(result.error))
        }

        val secretCopy = parsed.tempPairKey.copyOf()
        return try {
            performPairing(
                ip = parsed.ipv4,
                port = parsed.port,
                mode = "qr",
                sessionIdHex = parsed.sessionIdHex,
                pairSecretBytes = secretCopy
            )
        } finally {
            secretCopy.fill(0)
            parsed.tempPairKey.fill(0)
        }
    }

    suspend fun pairByPin(ip: String, port: Int, pin6: String): SyncPairOutcome {
        val cleanIp = ip.trim()
        if (!SyncProtocol.isPrivateRfc1918Ipv4(cleanIp, transport.allowLoopbackForTest)) {
            return SyncPairOutcome.Failure(
                message = "請輸入區域網路 IP（10.x / 172.16-31.x / 192.168.x）",
                errorKind = SyncTransportErrorKind.NonPrivateIp
            )
        }
        if (port !in SyncProtocol.MIN_TCP_PORT..SyncProtocol.MAX_TCP_PORT) {
            return SyncPairOutcome.Failure(
                message = "請輸入有效的 TCP 埠號（1024–65535）",
                errorKind = SyncTransportErrorKind.ProtocolError
            )
        }
        val cleanPin = QrPayloadParser.normalizePin6(pin6)
            ?: return SyncPairOutcome.Failure("請輸入正確的 6 位數配對碼")

        val secretBytes = cleanPin.toByteArray(Charsets.UTF_8)
        return try {
            performPairing(
                ip = cleanIp,
                port = port,
                mode = "pin",
                sessionIdHex = "",
                pairSecretBytes = secretBytes
            )
        } finally {
            secretBytes.fill(0)
        }
    }

    private suspend fun performPairing(
        ip: String,
        port: Int,
        mode: String,
        sessionIdHex: String,
        pairSecretBytes: ByteArray
    ): SyncPairOutcome = syncMutex.withLock {
        val (deviceId, deviceName) = syncStore.ensureLocalDeviceIdentity(defaultDeviceNameProvider())
        val current = syncStore.getSyncSettings()
        publishSnapshot(
            local = current,
            state = SyncConnectionState.Pairing,
            statusMessage = "正在與電腦建立加密配對…"
        )

        val request = PairRequestPayload(
            deviceId = deviceId,
            deviceName = deviceName,
            platform = "android",
            flags = current.flags
        )
        val result = transport.performPairingHandshake(
            ip = ip,
            port = port,
            mode = mode,
            sessionIdHex = sessionIdHex,
            pairSecretBytes = pairSecretBytes,
            request = request,
            nowMsProvider = nowMsProvider
        )

        when (result) {
            is SyncTransportResult.Failure -> {
                val friendly = mapTransportError(result)
                publishSnapshot(
                    local = current,
                    state = if (result.reason == SyncTransportErrorKind.TimestampSkewed) {
                        SyncConnectionState.ClockSkewError
                    } else {
                        SyncConnectionState.Error
                    },
                    statusMessage = friendly,
                    lastError = friendly
                )
                return@withLock SyncPairOutcome.Failure(friendly, result.reason)
            }

            is SyncTransportResult.Success -> {
                val pairing = result.value
                val wrapped = try {
                    keyVault.wrap(pairing.masterKey)
                } catch (_: Exception) {
                    pairing.masterKey.fill(0)
                    val msg = "無法於本機安全金鑰區儲存配對金鑰"
                    publishSnapshot(current, SyncConnectionState.Error, msg, msg)
                    return@withLock SyncPairOutcome.Failure(msg)
                } finally {
                    pairing.masterKey.fill(0)
                }

                syncStore.saveWrappedMasterKey(wrapped)
                val pairedLocal = syncStore.updateSyncSettings { existing ->
                    existing.copy(
                        deviceId = deviceId,
                        deviceName = deviceName,
                        paired = true,
                        peerDeviceId = pairing.response.deviceId,
                        peerDeviceName = pairing.response.deviceName,
                        peerLastIp = pairing.peerEndpoint.ip,
                        peerLastPort = pairing.peerEndpoint.port
                    )
                }
                replayCache.clear()
                ensureWifiMonitorStarted()
                publishSnapshot(
                    local = pairedLocal,
                    state = SyncConnectionState.Connected,
                    statusMessage = "已與「${pairedLocal.peerDeviceName}」配對，正在初始對齊…"
                )
                // 立即執行初始 StateExchange（持有 syncMutex 直接呼叫內部函式避免死鎖）
                executeStateExchangeLocked(SyncMsgType.StateExchange)
                updatePollingState()
                SyncPairOutcome.Success(
                    peerDeviceName = pairedLocal.peerDeviceName,
                    peerIp = pairedLocal.peerLastIp,
                    peerPort = pairedLocal.peerLastPort
                )
            }
        }
    }

    suspend fun updateSyncFlags(flags: SyncFlags): SyncStatusSnapshot {
        val updated = syncStore.updateSyncSettings { it.copy(flags = flags) }
        publishSnapshot(
            local = updated,
            state = _statusSnapshot.value.connectionState,
            statusMessage = _statusSnapshot.value.statusMessage,
            lastError = _statusSnapshot.value.lastErrorMessage
        )
        if (updated.paired) {
            triggerImmediateSync()
        }
        return _statusSnapshot.value
    }

    suspend fun triggerImmediateSync(): SyncStatusSnapshot = syncMutex.withLock {
        executeStateExchangeLocked(SyncMsgType.StateExchange)
        _statusSnapshot.value
    }

    suspend fun notifyLocalSettingsChanged(
        sleepChangedNight: Boolean = false,
        sleepChangedAudio: Boolean = false,
        workChanged: Boolean = false
    ) {
        if (!sleepChangedNight && !sleepChangedAudio && !workChanged) {
            return
        }
        val nowMs = nowMsProvider()
        val (deviceId, _) = syncStore.ensureLocalDeviceIdentity(defaultDeviceNameProvider())
        val updated = syncStore.updateSyncSettings { current ->
            current.copy(
                deviceId = deviceId,
                nightUpdatedAtMs = if (sleepChangedNight) nowMs else current.nightUpdatedAtMs,
                nightSourceDeviceId = if (sleepChangedNight) deviceId else current.nightSourceDeviceId,
                audioUpdatedAtMs = if (sleepChangedAudio) nowMs else current.audioUpdatedAtMs,
                audioSourceDeviceId = if (sleepChangedAudio) deviceId else current.audioSourceDeviceId,
                workUpdatedAtMs = if (workChanged) nowMs else current.workUpdatedAtMs,
                workSourceDeviceId = if (workChanged) deviceId else current.workSourceDeviceId
            )
        }
        if (updated.paired) {
            syncMutex.withLock {
                executeStateExchangeLocked(SyncMsgType.SyncDelta)
            }
        } else {
            publishSnapshot(updated, SyncConnectionState.Unpaired, "尚未配對")
        }
    }

    suspend fun notifyLocalActivityReset(reason: ActivityResetReason): Boolean {
        val local = syncStore.getSyncSettings()
        if (!local.paired || !local.flags.activity) {
            return false
        }
        return syncMutex.withLock {
            val keys = loadSessionKeys() ?: return@withLock false
            val payload = ActivityResetPayload(
                deviceId = local.deviceId,
                eventId = SyncCrypto.bytesToHex(SyncCrypto.randomBytes(8)),
                reason = reason.wireName,
                occurredAtMs = nowMsProvider(),
                flags = local.flags
            )
            val result = sendWithDiscoveryFallback(
                local = local,
                keys = keys,
                msgType = SyncMsgType.ActivityReset,
                jsonPayload = SyncJsonCodec.encodeActivityReset(payload),
                expectReply = false
            )
            result is SyncTransportResult.Success
        }
    }

    /**
     * 正式排程夜間鎖開始或結束時刻延長時推送 `LockAlign`。
     * 安全測試鎖（`isTestLock == true`）絕對禁止發送 `LockAlign`！
     */
    suspend fun notifyNightLockStateChanged(
        isScheduledLock: Boolean,
        isTestLock: Boolean,
        activeLockEndEpochMs: Long,
        reminderMessage: String,
        windowRange: String
    ): Boolean {
        val local = syncStore.getSyncSettings()
        val nowMs = nowMsProvider()
        if (!SyncConflictResolver.shouldBroadcastLockAlign(
                isScheduledLock = isScheduledLock,
                isTestLock = isTestLock,
                localSync = local,
                activeLockEndMs = activeLockEndEpochMs,
                nowMs = nowMs
            )
        ) {
            return false
        }
        val cappedEnd = activeLockEndEpochMs.coerceAtMost(nowMs + SyncProtocol.MAX_LOCK_ALIGN_DURATION_MS)
        return syncMutex.withLock {
            sendLockAlignLocked(local, cappedEnd, reminderMessage, windowRange)
        }
    }

    suspend fun applyDeferredNightIfReady(localActiveScheduledLockEndMs: Long): Boolean = syncMutex.withLock {
        val local = syncStore.getSyncSettings()
        val currentSleep = callbacks.currentSleepSettings()
        val nowMs = nowMsProvider()
        val result = SyncConflictResolver.applyDeferredNightIfReady(
            nowMs = nowMs,
            localSync = local,
            localSleep = currentSleep,
            localActiveScheduledLockEndMs = localActiveScheduledLockEndMs,
            remoteIsWindowsHost = true,
            localIsWindowsHost = false
        )
        if (result.updatedSync != local) {
            syncStore.saveSyncSettings(result.updatedSync)
            callbacks.onAlignedLockEndChanged(result.updatedSync.alignedLockEndEpochMs)
        }
        if (result.applied) {
            callbacks.onApplySyncedSleepSettings(result.updatedSleep)
        }
        publishSnapshot(
            local = result.updatedSync,
            state = _statusSnapshot.value.connectionState,
            statusMessage = _statusSnapshot.value.statusMessage,
            lastError = _statusSnapshot.value.lastErrorMessage
        )
        result.applied
    }

    /**
     * 處理來自已通過 `SES1` 解密驗證之遠端封包（供測試與雙向串流入口共用）。
     * 絕不反向回播同內容 `SyncDelta` 以防回音風暴。
     */
    suspend fun handleIncomingFrame(
        msgType: SyncMsgType,
        jsonText: String,
        nowMs: Long = nowMsProvider()
    ): Pair<SyncMsgType, String>? {
        return when (msgType) {
            SyncMsgType.StateExchange, SyncMsgType.SyncDelta -> {
                val parsed = when (val decoded = SyncJsonCodec.decodeState(jsonText)) {
                    is SyncJsonResult.Success -> decoded.value
                    is SyncJsonResult.Failure -> return null
                }
                val local = syncStore.getSyncSettings()
                if (local.peerDeviceId.isNotBlank() && parsed.deviceId != local.peerDeviceId) {
                    return null
                }
                val localSleep = callbacks.currentSleepSettings()
                val localWork = callbacks.currentWorkSettings()
                val merge = SyncConflictResolver.mergeState(
                    nowMs = nowMs,
                    localSync = local,
                    localSleep = localSleep,
                    localWork = localWork,
                    localActiveScheduledLockEndMs = callbacks.activeScheduledLockEndMs(),
                    remote = parsed,
                    remoteIsWindowsHost = true,
                    localIsWindowsHost = false,
                    zoneId = zoneIdProvider()
                )
                if (merge.didChangeAnyLocalState || merge.updatedSync != local) {
                    syncStore.saveSyncSettings(merge.updatedSync)
                }
                if (merge.updatedSleep != localSleep) {
                    callbacks.onApplySyncedSleepSettings(merge.updatedSleep)
                }
                if (merge.updatedWork != localWork) {
                    callbacks.onApplySyncedWorkSettings(merge.updatedWork)
                }
                if (merge.effectiveAlignedLockEndMs != local.alignedLockEndEpochMs) {
                    callbacks.onAlignedLockEndChanged(merge.effectiveAlignedLockEndMs)
                }
                publishSnapshot(
                    local = merge.updatedSync,
                    state = if (merge.updatedSync.paired) SyncConnectionState.Connected else SyncConnectionState.Unpaired,
                    statusMessage = "已連線 · 剛才同步"
                )
                SyncMsgType.SyncAck to SyncJsonCodec.encodeSyncAck(merge.syncAck)
            }

            SyncMsgType.ActivityReset -> {
                val parsed = when (val decoded = SyncJsonCodec.decodeActivityReset(jsonText)) {
                    is SyncJsonResult.Success -> decoded.value
                    is SyncJsonResult.Failure -> return null
                }
                val local = syncStore.getSyncSettings()
                if (!SyncConflictResolver.canAcceptActivityReset(local, parsed.flags)) {
                    return null
                }
                val reason = ActivityResetReason.fromWireName(parsed.reason) ?: return null
                if (!markActivityEventProcessed(parsed.eventId)) {
                    return null
                }
                callbacks.onRemoteActivityReset(reason)
                null
            }

            SyncMsgType.LockAlign -> {
                val parsed = when (val decoded = SyncJsonCodec.decodeLockAlign(jsonText)) {
                    is SyncJsonResult.Success -> decoded.value
                    is SyncJsonResult.Failure -> return null
                }
                val local = syncStore.getSyncSettings()
                val align = SyncConflictResolver.applyLockAlign(
                    nowMs = nowMs,
                    localSync = local,
                    localActiveScheduledLockEndMs = callbacks.activeScheduledLockEndMs(),
                    payload = parsed
                )
                if (align.updatedSync != local) {
                    syncStore.saveSyncSettings(align.updatedSync)
                }
                if (align.accepted && align.effectiveAlignedLockEndMs > local.alignedLockEndEpochMs) {
                    callbacks.onAlignedLockEndChanged(align.effectiveAlignedLockEndMs)
                }
                publishSnapshot(
                    local = align.updatedSync,
                    state = if (align.updatedSync.paired) SyncConnectionState.Connected else SyncConnectionState.Unpaired,
                    statusMessage = if (align.accepted) "已對齊電腦夜間鎖定時間" else _statusSnapshot.value.statusMessage
                )
                null
            }

            SyncMsgType.Unpair -> {
                val parsed = when (val decoded = SyncJsonCodec.decodeUnpair(jsonText)) {
                    is SyncJsonResult.Success -> decoded.value
                    is SyncJsonResult.Failure -> return null
                }
                val local = syncStore.getSyncSettings()
                if (!local.paired || (local.peerDeviceId.isNotEmpty() && parsed.deviceId != local.peerDeviceId)) {
                    return null
                }
                clearLocalPairingState()
                null
            }

            SyncMsgType.Ping -> {
                val local = syncStore.getSyncSettings()
                val pong = PingPongPayload(deviceId = local.deviceId, sentAtMs = nowMs)
                SyncMsgType.Pong to SyncJsonCodec.encodePingPong(pong)
            }

            else -> null
        }
    }

    suspend fun unpair(): SyncStatusSnapshot = syncMutex.withLock {
        val local = syncStore.getSyncSettings()
        if (local.paired) {
            val keys = loadSessionKeys()
            if (keys != null) {
                val payload = UnpairPayload(deviceId = local.deviceId, reason = "user_unpair")
                runCatching {
                    sendWithDiscoveryFallback(
                        local = local,
                        keys = keys,
                        msgType = SyncMsgType.Unpair,
                        jsonPayload = SyncJsonCodec.encodeUnpair(payload),
                        expectReply = false
                    )
                }
            }
        }
        clearLocalPairingState()
        _statusSnapshot.value
    }

    fun dispose() {
        pollJob?.cancel()
        pollJob = null
        stopWifiMonitor()
    }

    private suspend fun executeStateExchangeLocked(msgType: SyncMsgType) {
        val local = syncStore.getSyncSettings()
        if (!local.paired) {
            publishSnapshot(local, SyncConnectionState.Unpaired, "尚未配對")
            return
        }
        val keys = loadSessionKeys()
        if (keys == null) {
            val msg = "配對金鑰遺失或損壞，請解除後重新配對"
            publishSnapshot(local, SyncConnectionState.Error, msg, msg)
            return
        }

        val nowMs = nowMsProvider()
        val localSleep = callbacks.currentSleepSettings()
        val localWork = callbacks.currentWorkSettings()
        val activeLockEndMs = maxOf(
            callbacks.activeScheduledLockEndMs(),
            if (local.alignedLockEndEpochMs > nowMs) local.alignedLockEndEpochMs else 0L
        )
        val outgoing = buildLocalStatePayload(local, localSleep, localWork, activeLockEndMs, nowMs)
        val outgoingJson = SyncJsonCodec.encodeState(outgoing)

        publishSnapshot(
            local = local,
            state = SyncConnectionState.Syncing,
            statusMessage = "正在同步設定…"
        )

        val result = sendWithDiscoveryFallback(
            local = local,
            keys = keys,
            msgType = msgType,
            jsonPayload = outgoingJson,
            expectReply = true
        )

        when (result) {
            is SyncTransportResult.Failure -> {
                val friendly = mapTransportError(result)
                val nextState = when (result.reason) {
                    SyncTransportErrorKind.TimestampSkewed -> SyncConnectionState.ClockSkewError
                    SyncTransportErrorKind.Unreachable,
                    SyncTransportErrorKind.Timeout -> SyncConnectionState.Offline
                    else -> SyncConnectionState.Error
                }
                publishSnapshot(local, nextState, friendly, friendly)
            }

            is SyncTransportResult.Success -> {
                val reply = result.value
                if (reply == null) {
                    publishSnapshot(local, SyncConnectionState.Offline, "未收到電腦同步回應")
                    return
                }
                val refreshedLocal = syncStore.getSyncSettings()
                when (reply.msgType) {
                    SyncMsgType.StateExchange, SyncMsgType.SyncDelta -> {
                        val parsed = when (val decoded = SyncJsonCodec.decodeState(reply.jsonText)) {
                            is SyncJsonResult.Success -> decoded.value
                            is SyncJsonResult.Failure -> {
                                publishSnapshot(refreshedLocal, SyncConnectionState.Error, "同步資料格式異常", decoded.reason)
                                return
                            }
                        }
                        if (refreshedLocal.peerDeviceId.isNotBlank() && parsed.deviceId != refreshedLocal.peerDeviceId) {
                            publishSnapshot(
                                local = refreshedLocal,
                                state = SyncConnectionState.Error,
                                statusMessage = MSG_PEER_DEVICE_MISMATCH,
                                lastError = "Unexpected deviceId in sync response"
                            )
                            return
                        }
                        val merge = SyncConflictResolver.mergeState(
                            nowMs = nowMsProvider(),
                            localSync = refreshedLocal,
                            localSleep = localSleep,
                            localWork = localWork,
                            localActiveScheduledLockEndMs = callbacks.activeScheduledLockEndMs(),
                            remote = parsed,
                            remoteIsWindowsHost = true,
                            localIsWindowsHost = false,
                            zoneId = zoneIdProvider()
                        )
                        syncStore.saveSyncSettings(merge.updatedSync)
                        if (merge.updatedSleep != localSleep) {
                            callbacks.onApplySyncedSleepSettings(merge.updatedSleep)
                        }
                        if (merge.updatedWork != localWork) {
                            callbacks.onApplySyncedWorkSettings(merge.updatedWork)
                        }
                        if (merge.effectiveAlignedLockEndMs != refreshedLocal.alignedLockEndEpochMs) {
                            callbacks.onAlignedLockEndChanged(merge.effectiveAlignedLockEndMs)
                        }
                        // 防回音風暴：不回播同內容 SyncDelta；若遠端已於單幀 StateExchange 回報 rejectedNightLockActive 則不再反彈 LockAlign
                        if (merge.shouldPushLockAlignEndMs > 0L && !parsed.rejectedNightLockActive) {
                            sendLockAlignLocked(
                                local = merge.updatedSync,
                                endEpochMs = merge.shouldPushLockAlignEndMs,
                                reminderMessage = merge.updatedSleep.reminderMessage,
                                windowRange = merge.updatedSleep.formatWindowRange()
                            )
                        }
                        val msg = if (merge.rejectedNightLockActive) {
                            MSG_NIGHT_LOCK_ALIGNED
                        } else {
                            MSG_SYNCED_JUST_NOW
                        }
                        publishSnapshot(merge.updatedSync, SyncConnectionState.Connected, msg)
                    }

                    SyncMsgType.SyncAck -> {
                        val ack = when (val decoded = SyncJsonCodec.decodeSyncAck(reply.jsonText)) {
                            is SyncJsonResult.Success -> decoded.value
                            is SyncJsonResult.Failure -> {
                                publishSnapshot(refreshedLocal, SyncConnectionState.Error, "同步確認格式異常", decoded.reason)
                                return
                            }
                        }
                        if (refreshedLocal.peerDeviceId.isNotBlank() && ack.deviceId != refreshedLocal.peerDeviceId) {
                            publishSnapshot(
                                local = refreshedLocal,
                                state = SyncConnectionState.Error,
                                statusMessage = MSG_PEER_DEVICE_MISMATCH,
                                lastError = "Unexpected deviceId in legacy SyncAck"
                            )
                            return
                        }
                        var updatedSync = refreshedLocal
                        val ackNowMs = nowMsProvider()
                        if (ack.activeScheduledLockEndMs > ackNowMs) {
                            val align = SyncConflictResolver.applyLockAlign(
                                nowMs = ackNowMs,
                                localSync = refreshedLocal,
                                localActiveScheduledLockEndMs = callbacks.activeScheduledLockEndMs(),
                                payload = LockAlignPayload(
                                    deviceId = ack.deviceId,
                                    activeScheduledLockEndMs = ack.activeScheduledLockEndMs,
                                    reminderMessage = localSleep.reminderMessage,
                                    windowRange = localSleep.formatWindowRange(),
                                    flags = refreshedLocal.flags
                                )
                            )
                            // 嚴格禁止舊版 SyncAck 更新或偽造 lastSyncEpochMs
                            updatedSync = align.updatedSync.copy(lastSyncEpochMs = refreshedLocal.lastSyncEpochMs)
                            if (align.accepted && align.effectiveAlignedLockEndMs > refreshedLocal.alignedLockEndEpochMs) {
                                callbacks.onAlignedLockEndChanged(align.effectiveAlignedLockEndMs)
                            }
                        }
                        if (updatedSync != refreshedLocal) {
                            syncStore.saveSyncSettings(updatedSync)
                        }
                        publishSnapshot(updatedSync, SyncConnectionState.Connected, MSG_LEGACY_HOST_UPDATE_HINT)
                    }

                    SyncMsgType.Unpair -> {
                        val parsed = when (val decoded = SyncJsonCodec.decodeUnpair(reply.jsonText)) {
                            is SyncJsonResult.Success -> decoded.value
                            is SyncJsonResult.Failure -> {
                                publishSnapshot(refreshedLocal, SyncConnectionState.Error, MSG_UNEXPECTED_SYNC_REPLY, decoded.reason)
                                return
                            }
                        }
                        if (refreshedLocal.peerDeviceId.isEmpty() || parsed.deviceId == refreshedLocal.peerDeviceId) {
                            clearLocalPairingState()
                        } else {
                            publishSnapshot(refreshedLocal, SyncConnectionState.Error, MSG_PEER_DEVICE_MISMATCH)
                        }
                    }

                    else -> {
                        // 嚴格禁止非預期封包類型更新 lastSyncEpochMs 或顯示同步成功
                        publishSnapshot(
                            local = refreshedLocal,
                            state = SyncConnectionState.Error,
                            statusMessage = MSG_UNEXPECTED_SYNC_REPLY,
                            lastError = "Unexpected msgType=${reply.msgType}"
                        )
                    }
                }
            }
        }
    }

    private suspend fun sendLockAlignLocked(
        local: SyncLocalSettings,
        endEpochMs: Long,
        reminderMessage: String,
        windowRange: String
    ): Boolean {
        val keys = loadSessionKeys() ?: return false
        val payload = LockAlignPayload(
            deviceId = local.deviceId,
            activeScheduledLockEndMs = endEpochMs,
            reminderMessage = reminderMessage,
            windowRange = windowRange,
            flags = local.flags
        )
        val result = sendWithDiscoveryFallback(
            local = local,
            keys = keys,
            msgType = SyncMsgType.LockAlign,
            jsonPayload = SyncJsonCodec.encodeLockAlign(payload),
            expectReply = false
        )
        return result is SyncTransportResult.Success
    }

    private suspend fun sendWithDiscoveryFallback(
        local: SyncLocalSettings,
        keys: SessionKeys,
        msgType: SyncMsgType,
        jsonPayload: String,
        expectReply: Boolean
    ): SyncTransportResult<Ses1DecodeResult.Success?> {
        val nowMs = nowMsProvider()
        val hasValidCachedPeer = SyncProtocol.isPrivateRfc1918Ipv4(
            local.peerLastIp,
            transport.allowLoopbackForTest
        ) && local.peerLastPort in SyncProtocol.MIN_TCP_PORT..SyncProtocol.MAX_TCP_PORT

        if (hasValidCachedPeer) {
            val direct = transport.sendAndReceive(
                peer = PeerEndpoint(local.peerLastIp, local.peerLastPort),
                keys = keys,
                msgType = msgType,
                jsonPayload = jsonPayload,
                nowMs = nowMs,
                expectReply = expectReply,
                replayCache = replayCache
            )
            if (direct is SyncTransportResult.Success) {
                return direct
            }
            val failure = direct as SyncTransportResult.Failure
            if (failure.reason == SyncTransportErrorKind.TimestampSkewed ||
                failure.reason == SyncTransportErrorKind.ReplayedNonce ||
                failure.reason == SyncTransportErrorKind.NonPrivateIp
            ) {
                return direct
            }
        }

        // 快取 IP 失敗或無快取：發送 28B SEP1 UDP 探針自動發現電腦新 IP／埠
        val discovered = transport.discoverPeerViaUdp(keys.macKey)
            ?: return SyncTransportResult.Failure(
                SyncTransportErrorKind.Unreachable,
                "未在同區網（離線照常守護）"
            )

        if (!SyncProtocol.isPrivateRfc1918Ipv4(discovered.ip, transport.allowLoopbackForTest)) {
            return SyncTransportResult.Failure(
                SyncTransportErrorKind.NonPrivateIp,
                "探索到非私人網段位址，已安全拒絕"
            )
        }

        val retry = transport.sendAndReceive(
            peer = discovered,
            keys = keys,
            msgType = msgType,
            jsonPayload = jsonPayload,
            nowMs = nowMsProvider(),
            expectReply = expectReply,
            replayCache = replayCache
        )
        if (retry is SyncTransportResult.Success &&
            (discovered.ip != local.peerLastIp || discovered.port != local.peerLastPort)
        ) {
            syncStore.updateSyncSettings {
                it.copy(peerLastIp = discovered.ip, peerLastPort = discovered.port)
            }
        }
        return retry
    }

    private fun buildLocalStatePayload(
        local: SyncLocalSettings,
        localSleep: SleepSettings,
        localWork: WorkGuardSettings,
        activeScheduledLockEndMs: Long,
        nowMs: Long
    ): StatePayload {
        return StatePayload(
            deviceId = local.deviceId,
            deviceName = local.deviceName,
            sentAtMs = nowMs,
            flags = local.flags,
            activeScheduledLockEndMs = activeScheduledLockEndMs,
            nightSchedule = if (local.flags.night) {
                NightSchedulePayload.fromSleepSettings(
                    settings = localSleep,
                    updatedAtMs = local.nightUpdatedAtMs,
                    sourceDeviceId = local.nightSourceDeviceId
                )
            } else {
                null
            },
            audioPrefs = if (local.flags.audio) {
                AudioPrefsPayload.fromSleepSettings(
                    settings = localSleep,
                    updatedAtMs = local.audioUpdatedAtMs,
                    sourceDeviceId = local.audioSourceDeviceId
                )
            } else {
                null
            },
            workGuard = if (local.flags.work) {
                WorkGuardPayload.fromWorkGuardSettings(
                    settings = localWork,
                    updatedAtMs = local.workUpdatedAtMs,
                    sourceDeviceId = local.workSourceDeviceId
                )
            } else {
                null
            }
        )
    }

    private suspend fun loadSessionKeys(): SessionKeys? {
        val wrapped = syncStore.loadWrappedMasterKey()
        if (wrapped.isBlank()) return null
        val masterKey = keyVault.unwrap(wrapped) ?: return null
        return try {
            SyncCrypto.deriveSessionKeys(masterKey)
        } finally {
            masterKey.fill(0)
        }
    }

    private suspend fun clearLocalPairingState() {
        stopWifiMonitor()
        pollJob?.cancel()
        pollJob = null
        replayCache.clear()
        synchronized(processedActivityEventIds) { processedActivityEventIds.clear() }
        keyVault.clearKey()
        syncStore.clearPairingAndKey()
        callbacks.onAlignedLockEndChanged(0L)
        val cleared = syncStore.getSyncSettings()
        publishSnapshot(cleared, SyncConnectionState.Unpaired, "已解除配對")
    }

    private fun ensureWifiMonitorStarted() {
        if (wifiMonitorStarted.compareAndSet(false, true)) {
            transport.startWifiMonitor {
                scope.launch {
                    runCatching {
                        if (_statusSnapshot.value.paired) {
                            triggerImmediateSync()
                        }
                    }
                }
            }
        }
    }

    private fun stopWifiMonitor() {
        if (wifiMonitorStarted.compareAndSet(true, false)) {
            transport.stopWifiMonitor()
        }
    }

    private fun updatePollingState() {
        val shouldPoll = _statusSnapshot.value.paired &&
            (isForegroundActive || isScreenInteractive) &&
            foregroundPollIntervalMs > 0L

        if (!shouldPoll) {
            pollJob?.cancel()
            pollJob = null
            return
        }
        if (pollJob?.isActive == true) {
            return
        }
        pollJob = scope.launch {
            while (isActive && _statusSnapshot.value.paired) {
                val interval = if (isForegroundActive) {
                    foregroundPollIntervalMs
                } else {
                    BACKGROUND_WIFI_POLL_INTERVAL_MS
                }
                delay(interval)
                if (!isActive || !_statusSnapshot.value.paired) break
                if (!isForegroundActive && !isScreenInteractive) break
                runCatching { triggerImmediateSync() }
            }
        }
    }

    private fun markActivityEventProcessed(eventId: String): Boolean {
        if (eventId.isBlank()) return false
        synchronized(processedActivityEventIds) {
            if (!processedActivityEventIds.add(eventId)) {
                return false
            }
            while (processedActivityEventIds.size > MAX_ACTIVITY_EVENT_CACHE) {
                val first = processedActivityEventIds.first()
                processedActivityEventIds.remove(first)
            }
            return true
        }
    }

    private fun publishSnapshot(
        local: SyncLocalSettings,
        state: SyncConnectionState,
        statusMessage: String,
        lastError: String? = null
    ) {
        _statusSnapshot.value = SyncStatusSnapshot(
            connectionState = state,
            localDeviceId = local.deviceId,
            localDeviceName = local.deviceName,
            paired = local.paired,
            peerDeviceId = local.peerDeviceId,
            peerDeviceName = local.peerDeviceName,
            peerLastIp = local.peerLastIp,
            peerLastPort = local.peerLastPort,
            flags = local.flags,
            lastSyncEpochMs = local.lastSyncEpochMs,
            alignedLockEndEpochMs = local.alignedLockEndEpochMs,
            hasDeferredNightSchedule = local.deferredNightSchedule != null,
            statusMessage = statusMessage,
            lastErrorMessage = lastError
        )
    }

    private fun mapQrError(error: QrParseError): String = when (error) {
        QrParseError.Empty -> "QR Code 內容為空"
        QrParseError.InvalidFormat -> "無法辨識此 QR Code 格式"
        QrParseError.UnsupportedVersion -> "不支援的配對 QR 版本，請更新兩端 App"
        QrParseError.NonPrivateIp -> "QR Code 位址非私人區域網路，已安全拒絕"
        QrParseError.InvalidPort -> "QR Code 埠號無效"
        QrParseError.InvalidSessionId -> "QR Code 工作階段無效"
        QrParseError.InvalidTempKey -> "QR Code 臨時金鑰無效"
        QrParseError.InvalidExpiry -> "QR Code 效期格式無效"
        QrParseError.Expired -> "此配對 QR Code 已過期，請在電腦重新產生"
    }

    private fun mapTransportError(failure: SyncTransportResult.Failure): String = when (failure.reason) {
        SyncTransportErrorKind.TimestampSkewed -> MSG_CLOCK_SKEW
        SyncTransportErrorKind.Unreachable -> "未在同區網（離線照常守護）· 若在同 Wi-Fi 請檢查防火牆私人網路存取"
        SyncTransportErrorKind.Timeout -> "連線逾時（請確認同 Wi-Fi 與 Windows 防火牆設定）"
        SyncTransportErrorKind.AuthFailed -> failure.detail.ifBlank { "同步驗證失敗，已拒絕未授權封包" }
        SyncTransportErrorKind.ReplayedNonce -> "偵測到重複封包，已安全丟棄"
        SyncTransportErrorKind.NonPrivateIp -> "已拒絕非私人區網位址"
        SyncTransportErrorKind.ProtocolError -> failure.detail.ifBlank { "同步封包格式錯誤" }
        SyncTransportErrorKind.IoError -> failure.detail.ifBlank { "區網連線中斷" }
    }

    companion object {
        const val MSG_CLOCK_SKEW = "兩端裝置時間差異過大（超過 5 分鐘），請開啟自動對時"
        const val MSG_SYNCED_JUST_NOW = "已連線 · 剛才同步"
        const val MSG_NIGHT_LOCK_ALIGNED = "電腦夜間鎖定進行中，已對齊結束時間"
        const val MSG_LEGACY_HOST_UPDATE_HINT = "已連上舊版電腦（建議更新電腦版至 v2.5.0）"
        const val MSG_UNEXPECTED_SYNC_REPLY = "收到非預期的同步回應格式"
        const val MSG_PEER_DEVICE_MISMATCH = "同步回應來源裝置不符，已安全忽略"
        const val FOREGROUND_POLL_INTERVAL_MS = 5_000L
        const val BACKGROUND_WIFI_POLL_INTERVAL_MS = 15_000L
        private const val MAX_ACTIVITY_EVENT_CACHE = 128

        @Volatile
        private var instance: SyncCoordinator? = null

        fun getInstance(context: Context): SyncCoordinator {
            return instance ?: synchronized(this) {
                instance ?: run {
                    val appContext = context.applicationContext
                    val repo = SettingsRepository(appContext)
                    SyncCoordinator(
                        syncStore = repo,
                        keyVault = AndroidKeystoreSyncKeyVault(),
                        transport = LanSyncTransport(context = appContext)
                    ).also { instance = it }
                }
            }
        }
    }
}
