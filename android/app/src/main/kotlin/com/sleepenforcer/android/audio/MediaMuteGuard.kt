package com.sleepenforcer.android.audio

import android.content.Context
import android.media.AudioManager
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/**
 * 鎖屏自動靜音之跨重開機復原快照。
 */
data class MuteRecoverySnapshot(
    val mutedByApp: Boolean,
    val priorMusicVolume: Int,
    val priorMusicMuted: Boolean,
    val lockEndEpochMs: Long,
    val isTestMode: Boolean
)

/**
 * 媒體聲道（STREAM_MUSIC）控制抽象介面，便於純 JVM 單元測試替換 Fake 實作。
 */
interface MediaAudioBackend {
    fun getMusicVolume(): Int
    fun getMusicMaxVolume(): Int
    fun isMusicMuted(): Boolean
    fun setMusicVolume(volume: Int)
    fun ensureMusicUnmuted()
}

/**
 * 靜音復原快照持久化介面（由 SettingsRepository 於同一個 DataStore 實作）。
 */
interface MuteRecoveryStore {
    suspend fun load(): MuteRecoverySnapshot?
    suspend fun save(snapshot: MuteRecoverySnapshot)
    suspend fun clear()
}

/**
 * Android 16/17 媒體聲道實作。
 * 嚴格僅操作 AudioManager.STREAM_MUSIC，不變更任何其他音訊聲道，亦不使用 flags 彈出系統音量條。
 */
class AndroidMediaAudioBackend(context: Context) : MediaAudioBackend {

    private val audioManager: AudioManager? =
        context.applicationContext.getSystemService(AudioManager::class.java)

    override fun getMusicVolume(): Int {
        return runCatching {
            audioManager?.getStreamVolume(AudioManager.STREAM_MUSIC) ?: 0
        }.getOrDefault(0).coerceAtLeast(0)
    }

    override fun getMusicMaxVolume(): Int {
        return runCatching {
            audioManager?.getStreamMaxVolume(AudioManager.STREAM_MUSIC) ?: DEFAULT_MAX_VOLUME
        }.getOrDefault(DEFAULT_MAX_VOLUME).coerceAtLeast(0)
    }

    override fun isMusicMuted(): Boolean {
        return runCatching {
            audioManager?.isStreamMute(AudioManager.STREAM_MUSIC) == true
        }.getOrDefault(false)
    }

    override fun setMusicVolume(volume: Int) {
        runCatching {
            val am = audioManager ?: return
            val maxVol = am.getStreamMaxVolume(AudioManager.STREAM_MUSIC).coerceAtLeast(0)
            val clamped = volume.coerceIn(0, maxVol)
            am.setStreamVolume(AudioManager.STREAM_MUSIC, clamped, 0)
        }
    }

    override fun ensureMusicUnmuted() {
        runCatching {
            val am = audioManager ?: return
            if (am.isStreamMute(AudioManager.STREAM_MUSIC)) {
                am.adjustStreamVolume(AudioManager.STREAM_MUSIC, AudioManager.ADJUST_UNMUTE, 0)
            }
        }
    }

    companion object {
        private const val DEFAULT_MAX_VOLUME = 15
    }
}

/**
 * 媒體聲道自動靜音與跨重開機 1 秒內精準還原守護器。
 *
 * 關鍵保證：
 * 1. 先寫入持久化快照、再執行靜音，避免中途斷電遺失原始音量。
 * 2. 若原本已靜音或音量為 0，結束時絕不誤開聲。
 * 3. 若鎖定中途重開機且仍在鎖定窗內（或同一鎖定週期重入），沿用既有快照之原始音量絕不覆寫。
 * 4. 還原時執行 Android 17 背景回讀驗證：若 setMusicVolume 被背景策略靜默忽略而仍為 0，
 *    保留快照不清除並回傳 false，待下次前景重試成功後才清除。
 */
class MediaMuteGuard(
    private val backend: MediaAudioBackend,
    private val store: MuteRecoveryStore
) {
    private val mutex = Mutex()
    private var cacheLoaded: Boolean = false
    private var cachedSnapshot: MuteRecoverySnapshot? = null

    suspend fun onEnterLock(lockEndEpochMs: Long, isTestMode: Boolean) {
        mutex.withLock {
            val existing = loadSnapshotLocked()
            if (existing != null && existing.mutedByApp) {
                val updated = existing.copy(
                    lockEndEpochMs = lockEndEpochMs,
                    isTestMode = isTestMode
                )
                if (updated != existing) {
                    store.save(updated)
                    cachedSnapshot = updated
                }
                if (backend.getMusicVolume() > 0) {
                    backend.setMusicVolume(0)
                }
                return
            }

            val currentVol = backend.getMusicVolume().coerceAtLeast(0)
            val alreadyMuted = backend.isMusicMuted() || currentVol == 0
            val snapshot = MuteRecoverySnapshot(
                mutedByApp = true,
                priorMusicVolume = if (alreadyMuted) 0 else currentVol,
                priorMusicMuted = alreadyMuted,
                lockEndEpochMs = lockEndEpochMs,
                isTestMode = isTestMode
            )

            // 先持久化原始狀態，再將媒體音量歸零
            store.save(snapshot)
            cachedSnapshot = snapshot
            cacheLoaded = true

            if (!alreadyMuted && currentVol > 0) {
                backend.setMusicVolume(0)
            }
        }
    }

    /**
     * 供 LockOverlayActivity / LockEnforcerService 於前景建立時補呼保底，
     * 防禦 Android 17 背景靜音呼叫遭系統靜默忽略。
     */
    suspend fun ensureLockMuteApplied() {
        mutex.withLock {
            val active = loadSnapshotLocked()
            if (active != null && active.mutedByApp && backend.getMusicVolume() > 0) {
                backend.setMusicVolume(0)
            }
        }
    }

    /**
     * 冪等還原媒體音量。
     * @return true 表示無須還原或已成功還原並清除快照；false 表示系統疑似在背景忽略設值，已保留快照待下次前景重試。
     */
    suspend fun restoreIfNeeded(): Boolean {
        return mutex.withLock {
            val active = loadSnapshotLocked()
            if (active == null || !active.mutedByApp) {
                return@withLock true
            }

            if (!active.priorMusicMuted && active.priorMusicVolume > 0) {
                val maxVol = backend.getMusicMaxVolume().coerceAtLeast(0)
                val target = active.priorMusicVolume.coerceIn(0, maxVol)
                if (target > 0) {
                    backend.ensureMusicUnmuted()
                    backend.setMusicVolume(target)

                    val observed = backend.getMusicVolume()
                    if (observed <= 0) {
                        // Android 17 背景靜默忽略保護：保留快照，待下次前景（如 MainActivity.onResume）重試
                        return@withLock false
                    }
                }
            }

            store.clear()
            cachedSnapshot = null
            cacheLoaded = true
            true
        }
    }

    private suspend fun loadSnapshotLocked(): MuteRecoverySnapshot? {
        if (!cacheLoaded) {
            cachedSnapshot = runCatching { store.load() }.getOrNull()
            cacheLoaded = true
        }
        return cachedSnapshot
    }
}
