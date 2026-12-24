package com.sleepenforcer.domain.sync

import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.work.WorkGuardSettings
import java.time.Instant
import java.time.ZoneId

/**
 * 遠端狀態合併結果。呼叫端僅應回傳 [syncAck]（與必要時的 [shouldPushLockAlignEndMs] 對應 `LockAlign`），
 * 絕不回播同內容 `SyncDelta` 以防回音風暴。
 */
data class MergeStateResult(
    val updatedSync: SyncLocalSettings,
    val updatedSleep: SleepSettings,
    val updatedWork: WorkGuardSettings,
    val acceptedCategories: List<String>,
    val rejectedNightLockActive: Boolean,
    val effectiveAlignedLockEndMs: Long,
    val shouldPushLockAlignEndMs: Long,
    val syncAck: SyncAckPayload,
    val didChangeAnyLocalState: Boolean
)

/**
 * `LockAlign` 封包處理結果。
 */
data class LockAlignResult(
    val accepted: Boolean,
    val updatedSync: SyncLocalSettings,
    val effectiveAlignedLockEndMs: Long
)

/**
 * 鎖屏自然結束後延遲夜間排程套用結果。
 */
data class DeferredApplyResult(
    val applied: Boolean,
    val updatedSync: SyncLocalSettings,
    val updatedSleep: SleepSettings
)

/**
 * 跨裝置衝突解決與夜間防反悔閘門（design.md §6.2）。
 *
 * 規則摘要：
 * 1. 嚴格交集原則：僅當 `local.paired && local.flags[C] && remote.flags[C]` 時才合併類別 C。
 * 2. LWW：較新 `(updatedAtMs, sourceDeviceId)` 勝出；雙方皆為 0 時由 Windows 主機勝出。
 * 3. 夜間防反悔：正式鎖定／已對齊鎖定期間，拒絕任何停用或縮短鎖定的覆蓋，暫存至 `deferredNightSchedule` 並回傳 `LockAlign` 指示。
 * 4. `LockAlign` 上限 8 小時，僅延長絕不縮短；安全測試鎖（TestLock）絕不送出 `LockAlign`。
 */
object SyncConflictResolver {
    const val CATEGORY_NIGHT = "night"
    const val CATEGORY_AUDIO = "audio"
    const val CATEGORY_WORK = "work"

    fun shouldRemoteWin(
        localUpdatedAtMs: Long,
        localSourceDeviceId: String,
        remoteUpdatedAtMs: Long,
        remoteSourceDeviceId: String,
        remoteIsWindowsHost: Boolean,
        localIsWindowsHost: Boolean = false
    ): Boolean {
        if (localUpdatedAtMs == 0L && remoteUpdatedAtMs == 0L) {
            return remoteIsWindowsHost && !localIsWindowsHost
        }
        if (remoteUpdatedAtMs != localUpdatedAtMs) {
            return remoteUpdatedAtMs > localUpdatedAtMs
        }
        return remoteSourceDeviceId > localSourceDeviceId
    }

    fun shouldBroadcastLockAlign(
        isScheduledLock: Boolean,
        isTestLock: Boolean,
        localSync: SyncLocalSettings,
        activeLockEndMs: Long,
        nowMs: Long
    ): Boolean {
        if (!isScheduledLock || isTestLock) return false
        if (!localSync.paired || !localSync.flags.night) return false
        return activeLockEndMs > nowMs
    }

    fun canAcceptActivityReset(
        localSync: SyncLocalSettings,
        remoteFlags: SyncFlags
    ): Boolean {
        return localSync.paired && localSync.flags.activity && remoteFlags.activity
    }

    fun mergeState(
        nowMs: Long,
        localSync: SyncLocalSettings,
        localSleep: SleepSettings,
        localWork: WorkGuardSettings,
        localActiveScheduledLockEndMs: Long,
        remote: StatePayload,
        remoteIsWindowsHost: Boolean = true,
        localIsWindowsHost: Boolean = false,
        zoneId: ZoneId = ZoneId.systemDefault()
    ): MergeStateResult {
        var nextSync = localSync
        var nextSleep = localSleep
        var nextWork = localWork
        val accepted = ArrayList<String>(3)
        var rejectedNightLock = false
        var shouldPushLockAlignEndMs = 0L

        val localAlignedActive = if (localSync.alignedLockEndEpochMs > nowMs) {
            localSync.alignedLockEndEpochMs
        } else {
            0L
        }
        val localDirectActive = if (localActiveScheduledLockEndMs > nowMs) {
            localActiveScheduledLockEndMs
        } else {
            0L
        }
        var effectiveLockEnd = maxOf(localDirectActive, localAlignedActive)

        if (!localSync.paired) {
            return MergeStateResult(
                updatedSync = nextSync,
                updatedSleep = nextSleep,
                updatedWork = nextWork,
                acceptedCategories = emptyList(),
                rejectedNightLockActive = false,
                effectiveAlignedLockEndMs = localAlignedActive,
                shouldPushLockAlignEndMs = 0L,
                syncAck = SyncAckPayload(
                    deviceId = localSync.deviceId,
                    acceptedCategories = emptyList(),
                    rejectedNightLockActive = false,
                    activeScheduledLockEndMs = effectiveLockEnd
                ),
                didChangeAnyLocalState = false
            )
        }

        val nightIntersection = localSync.flags.night && remote.flags.night
        val audioIntersection = localSync.flags.audio && remote.flags.audio
        val workIntersection = localSync.flags.work && remote.flags.work

        // 0. 先對齊對端正在進行的正式夜間鎖定結束時刻（上限 now + 8h，僅延長絕不縮短）
        var nextAlignedEnd = localAlignedActive
        if (nightIntersection && isValidIncomingLockAlign(remote.activeScheduledLockEndMs, nowMs)) {
            if (remote.activeScheduledLockEndMs > nextAlignedEnd) {
                nextAlignedEnd = remote.activeScheduledLockEndMs
            }
            if (remote.activeScheduledLockEndMs > effectiveLockEnd) {
                effectiveLockEnd = remote.activeScheduledLockEndMs
            }
        }
        // 透傳單幀 StateExchange 回應所帶的遠端防反悔拒絕旗標（不回播 LockAlign）
        if (nightIntersection && remote.rejectedNightLockActive) {
            rejectedNightLock = true
        }

        // 1. 類別①：夜間睡眠排程與防反悔對齊
        val incomingNight = remote.nightSchedule?.sanitized()
        if (nightIntersection && incomingNight != null) {
            val remoteWins = shouldRemoteWin(
                localUpdatedAtMs = localSync.nightUpdatedAtMs,
                localSourceDeviceId = localSync.nightSourceDeviceId,
                remoteUpdatedAtMs = incomingNight.updatedAtMs,
                remoteSourceDeviceId = incomingNight.sourceDeviceId,
                remoteIsWindowsHost = remoteIsWindowsHost,
                localIsWindowsHost = localIsWindowsHost
            )
            if (remoteWins) {
                val weakensActiveLock = effectiveLockEnd > nowMs &&
                    wouldWeakenActiveLock(incomingNight, nextSleep, nowMs, effectiveLockEnd, zoneId)
                if (weakensActiveLock) {
                    rejectedNightLock = true
                    shouldPushLockAlignEndMs = effectiveLockEnd.coerceAtMost(
                        nowMs + SyncProtocol.MAX_LOCK_ALIGN_DURATION_MS
                    )
                    val existingDeferred = nextSync.deferredNightSchedule
                    val replaceDeferred = existingDeferred == null || shouldRemoteWin(
                        localUpdatedAtMs = existingDeferred.updatedAtMs,
                        localSourceDeviceId = existingDeferred.sourceDeviceId,
                        remoteUpdatedAtMs = incomingNight.updatedAtMs,
                        remoteSourceDeviceId = incomingNight.sourceDeviceId,
                        remoteIsWindowsHost = remoteIsWindowsHost,
                        localIsWindowsHost = localIsWindowsHost
                    )
                    if (replaceDeferred) {
                        nextSync = nextSync.copy(deferredNightSchedule = incomingNight)
                    }
                } else {
                    nextSleep = incomingNight.applyTo(nextSleep)
                    nextSync = nextSync.copy(
                        nightUpdatedAtMs = incomingNight.updatedAtMs,
                        nightSourceDeviceId = incomingNight.sourceDeviceId,
                        deferredNightSchedule = null
                    )
                    accepted.add(CATEGORY_NIGHT)
                }
            } else if (localIsWindowsHost && !remoteIsWindowsHost &&
                localSync.nightUpdatedAtMs == 0L && incomingNight.updatedAtMs == 0L && nowMs > 0L
            ) {
                // 0 vs 0 初次配對：Windows 主機勝出並蓋上非零基準時間戳供對端 1 RTT 收斂
                nextSync = nextSync.copy(
                    nightUpdatedAtMs = nowMs,
                    nightSourceDeviceId = localSync.deviceId
                )
            }
        }

        // 2. 類別②：舒眠音樂與靜音偏好
        val incomingAudio = remote.audioPrefs?.sanitized()
        if (audioIntersection && incomingAudio != null) {
            val remoteWins = shouldRemoteWin(
                localUpdatedAtMs = localSync.audioUpdatedAtMs,
                localSourceDeviceId = localSync.audioSourceDeviceId,
                remoteUpdatedAtMs = incomingAudio.updatedAtMs,
                remoteSourceDeviceId = incomingAudio.sourceDeviceId,
                remoteIsWindowsHost = remoteIsWindowsHost,
                localIsWindowsHost = localIsWindowsHost
            )
            if (remoteWins) {
                nextSleep = incomingAudio.applyTo(nextSleep)
                nextSync = nextSync.copy(
                    audioUpdatedAtMs = incomingAudio.updatedAtMs,
                    audioSourceDeviceId = incomingAudio.sourceDeviceId
                )
                accepted.add(CATEGORY_AUDIO)
            } else if (localIsWindowsHost && !remoteIsWindowsHost &&
                localSync.audioUpdatedAtMs == 0L && incomingAudio.updatedAtMs == 0L && nowMs > 0L
            ) {
                nextSync = nextSync.copy(
                    audioUpdatedAtMs = nowMs,
                    audioSourceDeviceId = localSync.deviceId
                )
            }
        }

        // 3. 類別③：久坐與護眼參數（忽略舊工作時段欄位，完整保留本機感測器開關）
        val incomingWork = remote.workGuard?.sanitized()
        if (workIntersection && incomingWork != null) {
            val remoteWins = shouldRemoteWin(
                localUpdatedAtMs = localSync.workUpdatedAtMs,
                localSourceDeviceId = localSync.workSourceDeviceId,
                remoteUpdatedAtMs = incomingWork.updatedAtMs,
                remoteSourceDeviceId = incomingWork.sourceDeviceId,
                remoteIsWindowsHost = remoteIsWindowsHost,
                localIsWindowsHost = localIsWindowsHost
            )
            if (remoteWins) {
                nextWork = incomingWork.applyTo(nextWork)
                nextSync = nextSync.copy(
                    workUpdatedAtMs = incomingWork.updatedAtMs,
                    workSourceDeviceId = incomingWork.sourceDeviceId
                )
                accepted.add(CATEGORY_WORK)
            } else if (localIsWindowsHost && !remoteIsWindowsHost &&
                localSync.workUpdatedAtMs == 0L && incomingWork.updatedAtMs == 0L && nowMs > 0L
            ) {
                nextSync = nextSync.copy(
                    workUpdatedAtMs = nowMs,
                    workSourceDeviceId = localSync.deviceId
                )
            }
        }

        nextSync = nextSync.copy(
            alignedLockEndEpochMs = nextAlignedEnd,
            lastSyncEpochMs = nowMs
        )

        val changed = nextSleep != localSleep ||
            nextWork != localWork ||
            nextSync.alignedLockEndEpochMs != localSync.alignedLockEndEpochMs ||
            nextSync.deferredNightSchedule != localSync.deferredNightSchedule ||
            nextSync.nightUpdatedAtMs != localSync.nightUpdatedAtMs ||
            nextSync.audioUpdatedAtMs != localSync.audioUpdatedAtMs ||
            nextSync.workUpdatedAtMs != localSync.workUpdatedAtMs ||
            accepted.isNotEmpty()

        val ack = SyncAckPayload(
            deviceId = localSync.deviceId,
            acceptedCategories = accepted,
            rejectedNightLockActive = rejectedNightLock,
            activeScheduledLockEndMs = effectiveLockEnd
        )

        return MergeStateResult(
            updatedSync = nextSync,
            updatedSleep = nextSleep,
            updatedWork = nextWork,
            acceptedCategories = accepted,
            rejectedNightLockActive = rejectedNightLock,
            effectiveAlignedLockEndMs = nextAlignedEnd,
            shouldPushLockAlignEndMs = shouldPushLockAlignEndMs,
            syncAck = ack,
            didChangeAnyLocalState = changed
        )
    }

    /**
     * 處理專用的 `LockAlign` 訊息（`0x07`）。
     * 上限 `nowMs + 8h`、僅延長絕不縮短，且遵守 `night` 交集開關。
     */
    fun applyLockAlign(
        nowMs: Long,
        localSync: SyncLocalSettings,
        localActiveScheduledLockEndMs: Long,
        payload: LockAlignPayload
    ): LockAlignResult {
        val currentAligned = if (localSync.alignedLockEndEpochMs > nowMs) {
            localSync.alignedLockEndEpochMs
        } else {
            0L
        }
        val currentDirect = if (localActiveScheduledLockEndMs > nowMs) {
            localActiveScheduledLockEndMs
        } else {
            0L
        }

        if (!localSync.paired || !localSync.flags.night || !payload.flags.night) {
            return LockAlignResult(
                accepted = false,
                updatedSync = localSync,
                effectiveAlignedLockEndMs = currentAligned
            )
        }
        if (!isValidIncomingLockAlign(payload.activeScheduledLockEndMs, nowMs)) {
            return LockAlignResult(
                accepted = false,
                updatedSync = localSync,
                effectiveAlignedLockEndMs = currentAligned
            )
        }

        val currentEffective = maxOf(currentAligned, currentDirect)
        val effectiveEnd = maxOf(currentEffective, payload.activeScheduledLockEndMs)
        val updated = if (effectiveEnd > currentAligned) {
            localSync.copy(alignedLockEndEpochMs = effectiveEnd, lastSyncEpochMs = nowMs)
        } else {
            localSync.copy(lastSyncEpochMs = nowMs)
        }
        return LockAlignResult(
            accepted = effectiveEnd >= payload.activeScheduledLockEndMs,
            updatedSync = updated,
            effectiveAlignedLockEndMs = updated.alignedLockEndEpochMs
        )
    }

    /**
     * 鎖定自然結束後自動套用先前暫存之 `deferredNightSchedule`。
     */
    fun applyDeferredNightIfReady(
        nowMs: Long,
        localSync: SyncLocalSettings,
        localSleep: SleepSettings,
        localActiveScheduledLockEndMs: Long,
        remoteIsWindowsHost: Boolean = true,
        localIsWindowsHost: Boolean = false
    ): DeferredApplyResult {
        val deferred = localSync.deferredNightSchedule
            ?: return DeferredApplyResult(false, localSync, localSleep)

        if (nowMs < localActiveScheduledLockEndMs || nowMs < localSync.alignedLockEndEpochMs) {
            return DeferredApplyResult(false, localSync, localSleep)
        }

        val shouldApply = localSync.flags.night && shouldRemoteWin(
            localUpdatedAtMs = localSync.nightUpdatedAtMs,
            localSourceDeviceId = localSync.nightSourceDeviceId,
            remoteUpdatedAtMs = deferred.updatedAtMs,
            remoteSourceDeviceId = deferred.sourceDeviceId,
            remoteIsWindowsHost = remoteIsWindowsHost,
            localIsWindowsHost = localIsWindowsHost
        )

        return if (shouldApply) {
            val clean = deferred.sanitized()
            DeferredApplyResult(
                applied = true,
                updatedSync = localSync.copy(
                    nightUpdatedAtMs = clean.updatedAtMs,
                    nightSourceDeviceId = clean.sourceDeviceId,
                    alignedLockEndEpochMs = 0L,
                    deferredNightSchedule = null
                ),
                updatedSleep = clean.applyTo(localSleep)
            )
        } else {
            DeferredApplyResult(
                applied = false,
                updatedSync = localSync.copy(
                    alignedLockEndEpochMs = 0L,
                    deferredNightSchedule = null
                ),
                updatedSleep = localSleep
            )
        }
    }

    private fun isValidIncomingLockAlign(incomingEndMs: Long, nowMs: Long): Boolean {
        if (incomingEndMs <= nowMs) return false
        val diff = incomingEndMs - nowMs
        if (diff <= 0L) return false // 溢位防禦
        return diff <= SyncProtocol.MAX_LOCK_ALIGN_DURATION_MS
    }

    private fun wouldWeakenActiveLock(
        incoming: NightSchedulePayload,
        baseSleep: SleepSettings,
        nowMs: Long,
        localEffectiveLockEndMs: Long,
        zoneId: ZoneId
    ): Boolean {
        if (!incoming.scheduleEnabled) {
            return true
        }
        val candidatePolicy = incoming.applyTo(baseSleep).toSchedulePolicy()
        val localNow = Instant.ofEpochMilli(nowMs).atZone(zoneId).toLocalDateTime()
        val incomingEndLocal = candidatePolicy.getActiveWindowEnd(localNow) ?: return true
        val incomingEndMs = incomingEndLocal.atZone(zoneId).toInstant().toEpochMilli()
        return incomingEndMs < localEffectiveLockEndMs
    }
}
