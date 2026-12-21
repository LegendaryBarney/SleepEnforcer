package com.sleepenforcer.android.audio

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioTrack
import com.sleepenforcer.android.guard.DynamicWhitelistResolver
import com.sleepenforcer.domain.MelodyKind
import com.sleepenforcer.domain.SleepMelodySynthesizer
import com.sleepenforcer.domain.WarningKind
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
import java.util.concurrent.atomic.AtomicLong

fun WarningKind.toMelodyKind(): MelodyKind = when (this) {
    WarningKind.PRIMARY -> MelodyKind.PRIMARY
    WarningKind.FINAL_ONE_MINUTE -> MelodyKind.FINAL_ONE_MINUTE
}

/**
 * 免敏感權限之通話／來電響鈴狀態查詢介面。
 */
fun interface CallStateChecker {
    fun isInCallOrRinging(): Boolean
}

/**
 * 預設通話狀態檢查器：僅透過免權限之 AudioManager.mode 與安全降級 Telecom 檢查。
 */
class AndroidCallStateChecker(context: Context) : CallStateChecker {
    private val appContext: Context = context.applicationContext

    override fun isInCallOrRinging(): Boolean {
        return DynamicWhitelistResolver.isAudioInCallOrRinging(appContext) ||
            DynamicWhitelistResolver.isTelecomInCallSafely(appContext)
    }
}

/**
 * 舒眠旋律播放器抽象介面。
 */
interface SleepMelodyPlayer {
    val isPlaying: StateFlow<Boolean>

    fun play(
        kind: MelodyKind,
        volumePercent: Int,
        skipIfInCall: Boolean = true,
        onFinished: (() -> Unit)? = null
    ): Boolean

    fun stop()
}

/**
 * Android 16/17 離線舒眠旋律播放器（AudioTrack.Builder MODE_STREAM + AudioFocusRequest）。
 * - 固定走 USAGE_MEDIA / CONTENT_TYPE_MUSIC 媒體聲道。
 * - 請求 AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK 讓背景音訊柔和壓低，播放結束或中斷後立即歸還焦點。
 * - 透過 AtomicLong 世代號與分塊寫入，確保重入不疊音、stop() 立即中斷且安全釋放資源。
 */
class AndroidSleepMelodyPlayer(
    context: Context,
    private val callStateChecker: CallStateChecker = AndroidCallStateChecker(context)
) : SleepMelodyPlayer {

    private val appContext: Context = context.applicationContext
    private val audioManager: AudioManager? =
        appContext.getSystemService(AudioManager::class.java)
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    private val playbackToken = AtomicLong(0L)
    private val stateLock = Any()
    private var activeJob: Job? = null
    private var activeTrack: AudioTrack? = null

    private val _isPlaying = MutableStateFlow(false)
    override val isPlaying: StateFlow<Boolean> = _isPlaying.asStateFlow()

    override fun play(
        kind: MelodyKind,
        volumePercent: Int,
        skipIfInCall: Boolean,
        onFinished: (() -> Unit)?
    ): Boolean {
        if (skipIfInCall && callStateChecker.isInCallOrRinging()) {
            return false
        }

        val token = playbackToken.incrementAndGet()
        val previousJob: Job?
        val previousTrack: AudioTrack?

        synchronized(stateLock) {
            previousJob = activeJob
            previousTrack = activeTrack
            activeJob = null
            activeTrack = null
            _isPlaying.value = true
        }

        interruptTrackSafely(previousTrack)
        previousJob?.cancel()

        val newJob = scope.launch {
            var track: AudioTrack? = null
            var focusRequest: AudioFocusRequest? = null
            var completedNaturally = false

            try {
                val pcm = SleepMelodySynthesizer.synthesizePcm(kind, volumePercent)
                if (!isActive || playbackToken.get() != token) {
                    return@launch
                }

                val attributes = AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_MEDIA)
                    .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                    .build()

                val format = AudioFormat.Builder()
                    .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                    .setSampleRate(SleepMelodySynthesizer.SAMPLE_RATE_HZ)
                    .setChannelMask(AudioFormat.CHANNEL_OUT_MONO)
                    .build()

                val minBufferBytes = AudioTrack.getMinBufferSize(
                    SleepMelodySynthesizer.SAMPLE_RATE_HZ,
                    AudioFormat.CHANNEL_OUT_MONO,
                    AudioFormat.ENCODING_PCM_16BIT
                ).coerceAtLeast(0)
                val bufferSizeBytes = maxOf(minBufferBytes, MIN_BUFFER_BYTES)

                val request = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
                    .setAudioAttributes(attributes)
                    .build()
                focusRequest = request
                runCatching { audioManager?.requestAudioFocus(request) }

                val createdTrack = AudioTrack.Builder()
                    .setAudioAttributes(attributes)
                    .setAudioFormat(format)
                    .setBufferSizeInBytes(bufferSizeBytes)
                    .setTransferMode(AudioTrack.MODE_STREAM)
                    .build()
                track = createdTrack

                val stillValid = synchronized(stateLock) {
                    if (playbackToken.get() == token) {
                        activeTrack = createdTrack
                        true
                    } else {
                        false
                    }
                }
                if (!stillValid) {
                    return@launch
                }

                createdTrack.play()

                var offset = 0
                while (offset < pcm.size && isActive && playbackToken.get() == token) {
                    val count = minOf(CHUNK_SAMPLES, pcm.size - offset)
                    val written = createdTrack.write(pcm, offset, count, AudioTrack.WRITE_BLOCKING)
                    if (written < 0) {
                        break
                    }
                    offset += if (written > 0) written else count
                }

                if (offset >= pcm.size && isActive && playbackToken.get() == token) {
                    // 等待最後一塊硬體緩衝柔和播畢（可被取消立即打斷）
                    delay(DRAIN_BUFFER_DELAY_MS)
                    if (isActive && playbackToken.get() == token) {
                        completedNaturally = true
                    }
                }
            } catch (_: Exception) {
                // 防禦極端裝置音訊子系統例外，絕不崩潰
            } finally {
                synchronized(stateLock) {
                    if (activeTrack === track) {
                        activeTrack = null
                    }
                    if (playbackToken.get() == token) {
                        activeJob = null
                        _isPlaying.value = false
                    }
                }
                releaseTrackSafely(track)
                focusRequest?.let { req ->
                    runCatching { audioManager?.abandonAudioFocusRequest(req) }
                }
                if (completedNaturally && playbackToken.get() == token) {
                    runCatching { onFinished?.invoke() }
                }
            }
        }

        synchronized(stateLock) {
            if (playbackToken.get() == token) {
                activeJob = newJob
            } else {
                newJob.cancel()
            }
        }

        return true
    }

    override fun stop() {
        playbackToken.incrementAndGet()
        val jobToCancel: Job?
        val trackToStop: AudioTrack?

        synchronized(stateLock) {
            jobToCancel = activeJob
            trackToStop = activeTrack
            activeJob = null
            activeTrack = null
            _isPlaying.value = false
        }

        interruptTrackSafely(trackToStop)
        jobToCancel?.cancel()
    }

    private fun interruptTrackSafely(track: AudioTrack?) {
        if (track == null) return
        runCatching {
            if (track.playState == AudioTrack.PLAYSTATE_PLAYING) {
                track.pause()
            }
            track.flush()
            track.stop()
        }
    }

    private fun releaseTrackSafely(track: AudioTrack?) {
        if (track == null) return
        runCatching {
            if (track.playState == AudioTrack.PLAYSTATE_PLAYING) {
                track.pause()
            }
            track.flush()
            track.stop()
        }
        runCatching { track.release() }
    }

    companion object {
        private const val CHUNK_SAMPLES = 2_048
        private const val MIN_BUFFER_BYTES = 4_096 * 2
        private const val DRAIN_BUFFER_DELAY_MS = 180L
    }
}
