package com.sleepenforcer.domain

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.math.abs
import kotlin.math.sqrt

class SleepMelodySynthesizerTest {

    @Test
    fun durationsAndSampleCountsMatchSpec() {
        assertEquals(11.0, SleepMelodySynthesizer.durationSeconds(MelodyKind.PRIMARY), 0.0001)
        assertEquals(5.5, SleepMelodySynthesizer.durationSeconds(MelodyKind.FINAL_ONE_MINUTE), 0.0001)

        val primary = SleepMelodySynthesizer.synthesizePcm(MelodyKind.PRIMARY, 60)
        val finalOneMinute = SleepMelodySynthesizer.synthesizePcm(MelodyKind.FINAL_ONE_MINUTE, 60)

        assertEquals(242_550, primary.size)
        assertEquals(121_275, finalOneMinute.size)
    }

    @Test
    fun waveformsHaveZeroEndpointsAndNoDigitalClippingEvenAtMaxVolume() {
        for (kind in MelodyKind.entries) {
            val pcm = SleepMelodySynthesizer.synthesizePcm(kind, 100)
            assertEquals("First sample must be 0 for $kind", 0.toShort(), pcm.first())
            assertEquals("Last sample must be 0 for $kind", 0.toShort(), pcm.last())

            var maxAbs = 0
            for (sample in pcm) {
                val magnitude = abs(sample.toInt())
                if (magnitude > maxAbs) {
                    maxAbs = magnitude
                }
            }

            assertTrue("Expected audible waveform for $kind, got maxAbs=$maxAbs", maxAbs > 5_000)
            assertTrue("Expected no clipping (maxAbs <= 25000) for $kind, got $maxAbs", maxAbs <= 25_000)
        }
    }

    @Test
    fun fadeInAndFadeOutEnvelopesAreSmoothAndMuchQuieterThanBody() {
        val sampleRate = SleepMelodySynthesizer.SAMPLE_RATE_HZ

        for (kind in MelodyKind.entries) {
            val pcm = SleepMelodySynthesizer.synthesizePcm(kind, 60)

            // 前 20ms（無聲或極柔和淡入起頭）RMS 應遠低於中段主體
            val headEnd = (0.02 * sampleRate).toInt()
            val bodyStart = (1.0 * sampleRate).toInt()
            val bodyEnd = (3.5 * sampleRate).toInt()
            val tailStart = pcm.size - (0.05 * sampleRate).toInt()

            val headRms = computeRms(pcm, 0, headEnd)
            val bodyRms = computeRms(pcm, bodyStart, bodyEnd)
            val tailRms = computeRms(pcm, tailStart, pcm.size)

            assertTrue("Body RMS must be audible for $kind, got $bodyRms", bodyRms > 500.0)
            assertTrue(
                "Head 20ms RMS ($headRms) must be much quieter than body RMS ($bodyRms) for $kind",
                headRms < bodyRms * 0.15
            )
            assertTrue(
                "Tail 50ms RMS ($tailRms) must be much quieter than body RMS ($bodyRms) for $kind",
                tailRms < bodyRms * 0.15
            )

            // 最後 200ms 應平滑漸弱至結尾（前 100ms RMS > 後 100ms RMS，或皆已近靜音）
            val tailPrevStart = pcm.size - (0.20 * sampleRate).toInt()
            val tailMid = pcm.size - (0.10 * sampleRate).toInt()
            val tailPrevRms = computeRms(pcm, tailPrevStart, tailMid)
            val tailLastRms = computeRms(pcm, tailMid, pcm.size)
            assertTrue(
                "Final 100ms RMS ($tailLastRms) should not exceed preceding 100ms RMS ($tailPrevRms) for $kind",
                tailLastRms <= tailPrevRms
            )
        }
    }

    @Test
    fun volumeScalingIsStrictlyMonotonicAndAudibleAtMinVolume() {
        for (kind in MelodyKind.entries) {
            val pcm10 = SleepMelodySynthesizer.synthesizePcm(kind, 10)
            val pcm60 = SleepMelodySynthesizer.synthesizePcm(kind, 60)
            val pcm100 = SleepMelodySynthesizer.synthesizePcm(kind, 100)

            val rms10 = computeRms(pcm10, 0, pcm10.size)
            val rms60 = computeRms(pcm60, 0, pcm60.size)
            val rms100 = computeRms(pcm100, 0, pcm100.size)

            assertTrue("RMS(10%) must be > 0 for $kind, got $rms10", rms10 > 0.0)
            assertTrue("RMS(10%) ($rms10) must be < RMS(60%) ($rms60) for $kind", rms10 < rms60)
            assertTrue("RMS(60%) ($rms60) must be < RMS(100%) ($rms100) for $kind", rms60 < rms100)
        }
    }

    @Test
    fun outOfRangeVolumeNormalizesToDefault60IdenticalWaveform() {
        val expectedPrimary = SleepMelodySynthesizer.synthesizePcm(MelodyKind.PRIMARY, 60)
        val expectedFinal = SleepMelodySynthesizer.synthesizePcm(MelodyKind.FINAL_ONE_MINUTE, 60)

        for (invalidVolume in listOf(-50, 0, 9, 101, 500)) {
            assertArrayEquals(
                "PRIMARY invalid volume $invalidVolume should match 60%",
                expectedPrimary,
                SleepMelodySynthesizer.synthesizePcm(MelodyKind.PRIMARY, invalidVolume)
            )
            assertArrayEquals(
                "FINAL_ONE_MINUTE invalid volume $invalidVolume should match 60%",
                expectedFinal,
                SleepMelodySynthesizer.synthesizePcm(MelodyKind.FINAL_ONE_MINUTE, invalidVolume)
            )
        }
    }

    private fun computeRms(samples: ShortArray, startInclusive: Int, endExclusive: Int): Double {
        if (endExclusive <= startInclusive) {
            return 0.0
        }
        var sumSquares = 0.0
        for (i in startInclusive until endExclusive) {
            val v = samples[i].toDouble()
            sumSquares += v * v
        }
        return sqrt(sumSquares / (endExclusive - startInclusive).toDouble())
    }
}
