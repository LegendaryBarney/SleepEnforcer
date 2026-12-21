package com.sleepenforcer.domain

import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sin
import kotlin.math.tanh

/**
 * 舒眠提示旋律種類。
 */
enum class MelodyKind {
    /** 鎖定前主預警（5/10/15 分鐘前），時長 11.0 秒。 */
    PRIMARY,

    /** 最後 1 分鐘收尾提醒，時長 5.5 秒。 */
    FINAL_ONE_MINUTE
}

/**
 * 完全離線之純數學舒眠旋律 PCM 波形合成器（純領域層，零 Android 依賴）。
 * 聲學參數、音色泛音、Raised-Cosine 包絡、軟限制器與樂譜與 Windows 端完全一致：
 * - 取樣率：22,050 Hz, Mono, Signed 16-bit PCM ([-32767, 32767])
 * - F 大調五聲舒眠進行（中低暖音域 D3..C5），避免半夜高音刺耳
 * - 單音 0.045s / 0.100s Raised-Cosine 淡入淡出、全曲 0.40s 淡入與 1.00s / 0.80s 淡出，根除 click/pop
 * - 0.75 * tanh(x) 軟限制器峰值天花板，永不數位削波
 */
object SleepMelodySynthesizer {

    const val SAMPLE_RATE_HZ: Int = 22_050
    const val PRIMARY_DURATION_SECONDS: Double = 11.0
    const val FINAL_ONE_MINUTE_DURATION_SECONDS: Double = 5.5

    private const val PEAK_CEILING: Double = 0.75
    private const val THEORETICAL_PEAK_DIVISOR: Double = 1.35
    private const val VOLUME_EXPONENT: Double = 1.45

    private const val NOTE_ATTACK_SECONDS: Double = 0.045
    private const val NOTE_RELEASE_SECONDS: Double = 0.100
    private const val GLOBAL_FADE_IN_SECONDS: Double = 0.40
    private const val PRIMARY_GLOBAL_FADE_OUT_SECONDS: Double = 1.00
    private const val FINAL_GLOBAL_FADE_OUT_SECONDS: Double = 0.80

    private const val PAD_AMPLITUDE: Double = 0.22
    private const val MELODY_AMPLITUDE: Double = 0.55

    // F 大調五聲中低暖音域頻率（Hz）
    private const val FREQ_D3: Double = 146.83
    private const val FREQ_F3: Double = 174.61
    private const val FREQ_A3: Double = 220.00
    private const val FREQ_C4: Double = 261.63
    private const val FREQ_F4: Double = 349.23
    private const val FREQ_G4: Double = 392.00
    private const val FREQ_A4: Double = 440.00
    private const val FREQ_C5: Double = 523.25

    private data class NoteSpec(
        val startSec: Double,
        val durationSec: Double,
        val freqHz: Double,
        val amplitude: Double
    )

    private val PRIMARY_NOTES: List<NoteSpec> = listOf(
        // 底層溫暖持續音（Pad，振幅 0.22）
        NoteSpec(0.10, 5.50, FREQ_F3, PAD_AMPLITUDE),
        NoteSpec(0.10, 5.50, FREQ_C4, PAD_AMPLITUDE),
        NoteSpec(5.20, 3.00, FREQ_D3, PAD_AMPLITUDE),
        NoteSpec(5.20, 3.00, FREQ_A3, PAD_AMPLITUDE),
        NoteSpec(7.80, 3.10, FREQ_F3, PAD_AMPLITUDE),
        NoteSpec(7.80, 3.10, FREQ_C4, PAD_AMPLITUDE),

        // 主琶音聲部 - 樂句 A（緩緩升起，振幅 0.55）
        NoteSpec(0.30, 2.60, FREQ_F4, MELODY_AMPLITUDE),
        NoteSpec(1.15, 2.60, FREQ_A4, MELODY_AMPLITUDE),
        NoteSpec(2.00, 2.80, FREQ_C5, MELODY_AMPLITUDE),
        NoteSpec(3.10, 2.40, FREQ_A4, MELODY_AMPLITUDE),
        NoteSpec(4.00, 2.60, FREQ_G4, MELODY_AMPLITUDE),

        // 主琶音聲部 - 樂句 B（輕柔落定，振幅 0.55）
        NoteSpec(5.30, 2.60, FREQ_F4, MELODY_AMPLITUDE),
        NoteSpec(6.20, 2.50, FREQ_G4, MELODY_AMPLITUDE),
        NoteSpec(7.10, 2.60, FREQ_A4, MELODY_AMPLITUDE),
        NoteSpec(8.15, 2.40, FREQ_G4, MELODY_AMPLITUDE),
        NoteSpec(9.05, 1.90, FREQ_F4, MELODY_AMPLITUDE)
    )

    private val FINAL_ONE_MINUTE_NOTES: List<NoteSpec> = listOf(
        // 底層持續音（Pad，振幅 0.22）
        NoteSpec(0.05, 5.40, FREQ_F3, PAD_AMPLITUDE),
        NoteSpec(0.05, 5.40, FREQ_C4, PAD_AMPLITUDE),

        // 收尾下行樂句（振幅 0.55）
        NoteSpec(0.20, 2.20, FREQ_C5, MELODY_AMPLITUDE),
        NoteSpec(1.15, 2.20, FREQ_A4, MELODY_AMPLITUDE),
        NoteSpec(2.10, 2.30, FREQ_G4, MELODY_AMPLITUDE),
        NoteSpec(3.15, 2.25, FREQ_F4, MELODY_AMPLITUDE)
    )

    fun durationSeconds(kind: MelodyKind): Double = when (kind) {
        MelodyKind.PRIMARY -> PRIMARY_DURATION_SECONDS
        MelodyKind.FINAL_ONE_MINUTE -> FINAL_ONE_MINUTE_DURATION_SECONDS
    }

    /**
     * 合成指定種類與音量（10..100，越界先回落至預設 60%）之單聲道 16-bit PCM 波形。
     */
    fun synthesizePcm(kind: MelodyKind, volumePercent: Int): ShortArray {
        val cleanVolume = normalizeVolumePercent(volumePercent)
        val gain = (cleanVolume / 100.0).pow(VOLUME_EXPONENT)

        val totalDurationSec = durationSeconds(kind)
        val sampleCount = (totalDurationSec * SAMPLE_RATE_HZ).roundToInt()
        val notes = when (kind) {
            MelodyKind.PRIMARY -> PRIMARY_NOTES
            MelodyKind.FINAL_ONE_MINUTE -> FINAL_ONE_MINUTE_NOTES
        }
        val fadeOutSec = when (kind) {
            MelodyKind.PRIMARY -> PRIMARY_GLOBAL_FADE_OUT_SECONDS
            MelodyKind.FINAL_ONE_MINUTE -> FINAL_GLOBAL_FADE_OUT_SECONDS
        }

        val mix = DoubleArray(sampleCount)
        for (note in notes) {
            renderNoteInto(mix, note)
        }

        val fadeInSamples = (GLOBAL_FADE_IN_SECONDS * SAMPLE_RATE_HZ).roundToInt()
        val fadeOutSamples = (fadeOutSec * SAMPLE_RATE_HZ).roundToInt()
        val pcm = ShortArray(sampleCount)
        val maxAbsPcm = Short.MAX_VALUE.toInt()

        for (i in 0 until sampleCount) {
            val fadeIn = if (i < fadeInSamples) {
                raisedCosine(i.toDouble() / fadeInSamples.toDouble())
            } else {
                1.0
            }
            val distFromEnd = (sampleCount - 1) - i
            val fadeOut = if (distFromEnd < fadeOutSamples) {
                raisedCosine(distFromEnd.toDouble() / fadeOutSamples.toDouble())
            } else {
                1.0
            }

            val softLimited = PEAK_CEILING * tanh(mix[i] / THEORETICAL_PEAK_DIVISOR)
            val sample = softLimited * fadeIn * fadeOut * gain
            val scaled = (sample * Short.MAX_VALUE.toDouble())
                .roundToInt()
                .coerceIn(-maxAbsPcm, maxAbsPcm)
            pcm[i] = scaled.toShort()
        }

        return pcm
    }

    private fun renderNoteInto(mix: DoubleArray, note: NoteSpec) {
        val totalSamples = mix.size
        val startIdx = (note.startSec * SAMPLE_RATE_HZ).roundToInt().coerceIn(0, totalSamples)
        val endIdx = ((note.startSec + note.durationSec) * SAMPLE_RATE_HZ).roundToInt().coerceIn(startIdx, totalSamples)
        if (endIdx <= startIdx) {
            return
        }

        val sampleRate = SAMPLE_RATE_HZ.toDouble()
        val twoPiFreq = 2.0 * PI * note.freqHz

        for (i in startIdx until endIdx) {
            val t = (i - startIdx).toDouble() / sampleRate
            val remaining = ((endIdx - 1) - i).toDouble() / sampleRate

            val attackEnv = if (t < NOTE_ATTACK_SECONDS) {
                raisedCosine(t / NOTE_ATTACK_SECONDS)
            } else {
                1.0
            }
            val releaseEnv = if (remaining < NOTE_RELEASE_SECONDS) {
                raisedCosine(remaining / NOTE_RELEASE_SECONDS)
            } else {
                1.0
            }

            val omega = twoPiFreq * t
            val timbre = 0.72 * sin(omega) * exp(-t / 1.55) +
                0.20 * sin(2.0 * omega) * exp(-t / 0.70) +
                0.08 * sin(3.0 * omega) * exp(-t / 0.32)

            mix[i] += note.amplitude * attackEnv * releaseEnv * timbre
        }
    }

    private fun normalizeVolumePercent(volumePercent: Int): Int {
        return if (volumePercent in SleepSettings.MIN_MUSIC_VOLUME_PERCENT..SleepSettings.MAX_MUSIC_VOLUME_PERCENT) {
            volumePercent
        } else {
            SleepSettings.DEFAULT_MUSIC_VOLUME_PERCENT
        }
    }

    private fun raisedCosine(u: Double): Double {
        val clamped = u.coerceIn(0.0, 1.0)
        return 0.5 * (1.0 - cos(PI * clamped))
    }
}
