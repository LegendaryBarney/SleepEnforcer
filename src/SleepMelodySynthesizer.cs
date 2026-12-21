using System;

namespace SleepEnforcer
{
    /// <summary>
    /// Built-in bedtime reminder melody variants.
    /// </summary>
    public enum MelodyKind
    {
        Primary = 0,
        FinalOneMinute = 1
    }

    /// <summary>
    /// Offline pure-math PCM/WAV synthesizer for gentle F-major pentatonic bedtime melodies.
    /// Shared acoustic specification with the Android core-domain synthesizer.
    /// </summary>
    public static class SleepMelodySynthesizer
    {
        public const int SampleRateHz = 22050;
        public const int Channels = 1;
        public const int BitsPerSample = 16;
        public const double PrimaryDurationSeconds = 11.0;
        public const double FinalOneMinuteDurationSeconds = 5.5;

        private const double NoteAttackSeconds = 0.045;
        private const double NoteReleaseSeconds = 0.100;
        private const double PrimaryFadeInSeconds = 0.40;
        private const double PrimaryFadeOutSeconds = 1.00;
        private const double FinalFadeInSeconds = 0.40;
        private const double FinalFadeOutSeconds = 0.80;
        private const double PeakCeiling = 0.75;
        private const double NormScale = 1.35;
        private const double VolumeCurveExponent = 1.45;
        private const double PadAmplitude = 0.22;
        private const double LeadAmplitude = 0.55;

        // Warm middle-low register F-major pentatonic pitches (D3..C5)
        private const double FreqD3 = 146.83;
        private const double FreqF3 = 174.61;
        private const double FreqA3 = 220.00;
        private const double FreqC4 = 261.63;
        private const double FreqF4 = 349.23;
        private const double FreqG4 = 392.00;
        private const double FreqA4 = 440.00;
        private const double FreqC5 = 523.25;

        private struct NoteEvent
        {
            public readonly double FrequencyHz;
            public readonly double StartSeconds;
            public readonly double DurationSeconds;
            public readonly double Amplitude;

            public NoteEvent(double frequencyHz, double startSeconds, double durationSeconds, double amplitude)
            {
                FrequencyHz = frequencyHz;
                StartSeconds = startSeconds;
                DurationSeconds = durationSeconds;
                Amplitude = amplitude;
            }
        }

        private static readonly NoteEvent[] PrimaryScore = new NoteEvent[]
        {
            // Warm sustained pad layer
            new NoteEvent(FreqF3, 0.10, 5.50, PadAmplitude),
            new NoteEvent(FreqC4, 0.10, 5.50, PadAmplitude),
            new NoteEvent(FreqD3, 5.20, 2.90, PadAmplitude),
            new NoteEvent(FreqA3, 5.20, 2.90, PadAmplitude),
            new NoteEvent(FreqF3, 7.80, 3.10, PadAmplitude),
            new NoteEvent(FreqC4, 7.80, 3.10, PadAmplitude),

            // Phrase A: gentle ascending lullaby arpeggio
            new NoteEvent(FreqF4, 0.30, 2.60, LeadAmplitude),
            new NoteEvent(FreqA4, 1.15, 2.60, LeadAmplitude),
            new NoteEvent(FreqC5, 2.00, 2.80, LeadAmplitude),
            new NoteEvent(FreqA4, 3.10, 2.40, LeadAmplitude),
            new NoteEvent(FreqG4, 4.00, 2.60, LeadAmplitude),

            // Phrase B: soft descending resolution
            new NoteEvent(FreqF4, 5.30, 2.60, LeadAmplitude),
            new NoteEvent(FreqG4, 6.20, 2.50, LeadAmplitude),
            new NoteEvent(FreqA4, 7.10, 2.60, LeadAmplitude),
            new NoteEvent(FreqG4, 8.15, 2.40, LeadAmplitude),
            new NoteEvent(FreqF4, 9.05, 1.90, LeadAmplitude)
        };

        private static readonly NoteEvent[] FinalOneMinuteScore = new NoteEvent[]
        {
            // Warm sustained pad layer
            new NoteEvent(FreqF3, 0.05, 5.40, PadAmplitude),
            new NoteEvent(FreqC4, 0.05, 5.40, PadAmplitude),

            // Gentle descending cadence to remind user to save work
            new NoteEvent(FreqC5, 0.20, 2.20, LeadAmplitude),
            new NoteEvent(FreqA4, 1.15, 2.20, LeadAmplitude),
            new NoteEvent(FreqG4, 2.10, 2.30, LeadAmplitude),
            new NoteEvent(FreqF4, 3.15, 2.25, LeadAmplitude)
        };

        public static int NormalizeVolumePercent(int volumePercent)
        {
            if (volumePercent < AppSettings.MinMusicVolumePercent || volumePercent > AppSettings.MaxMusicVolumePercent)
            {
                return AppSettings.DefaultMusicVolumePercent;
            }

            return volumePercent;
        }

        public static int GetSampleCount(MelodyKind kind)
        {
            double durationSeconds = kind == MelodyKind.FinalOneMinute
                ? FinalOneMinuteDurationSeconds
                : PrimaryDurationSeconds;
            return (int)Math.Round(durationSeconds * SampleRateHz);
        }

        public static short[] SynthesizePcm(MelodyKind kind, int volumePercent)
        {
            int normalizedVolume = NormalizeVolumePercent(volumePercent);
            double gain = Math.Pow(normalizedVolume / 100.0, VolumeCurveExponent);

            bool isFinal = kind == MelodyKind.FinalOneMinute;
            int totalSamples = GetSampleCount(kind);
            double fadeInSeconds = isFinal ? FinalFadeInSeconds : PrimaryFadeInSeconds;
            double fadeOutSeconds = isFinal ? FinalFadeOutSeconds : PrimaryFadeOutSeconds;
            NoteEvent[] score = isFinal ? FinalOneMinuteScore : PrimaryScore;

            double[] mix = new double[totalSamples];

            for (int n = 0; n < score.Length; n++)
            {
                RenderNote(mix, score[n], totalSamples);
            }

            int fadeInSamples = (int)Math.Round(fadeInSeconds * SampleRateHz);
            int fadeOutSamples = (int)Math.Round(fadeOutSeconds * SampleRateHz);

            short[] pcm = new short[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                double masterEnv = 1.0;
                if (fadeInSamples > 0 && i < fadeInSamples)
                {
                    double uIn = (double)i / fadeInSamples;
                    masterEnv *= RaisedCosine(uIn);
                }

                int distFromEnd = (totalSamples - 1) - i;
                if (fadeOutSamples > 0 && distFromEnd < fadeOutSamples)
                {
                    double uOut = (double)distFromEnd / fadeOutSamples;
                    masterEnv *= RaisedCosine(uOut);
                }

                double shaped = PeakCeiling * Math.Tanh(mix[i] / NormScale);
                double sampleValue = shaped * masterEnv * gain;

                int quantized = (int)Math.Round(sampleValue * 32767.0);
                if (quantized > 32767)
                {
                    quantized = 32767;
                }
                else if (quantized < -32767)
                {
                    quantized = -32767;
                }

                pcm[i] = (short)quantized;
            }

            return pcm;
        }

        public static byte[] BuildWavBytes(MelodyKind kind, int volumePercent)
        {
            short[] pcm = SynthesizePcm(kind, volumePercent);
            int dataByteCount = pcm.Length * (BitsPerSample / 8);
            int byteRate = SampleRateHz * Channels * (BitsPerSample / 8);
            short blockAlign = (short)(Channels * (BitsPerSample / 8));

            byte[] wav = new byte[44 + dataByteCount];

            // RIFF chunk descriptor
            WriteAscii(wav, 0, "RIFF");
            WriteInt32LittleEndian(wav, 4, 36 + dataByteCount);
            WriteAscii(wav, 8, "WAVE");

            // fmt sub-chunk
            WriteAscii(wav, 12, "fmt ");
            WriteInt32LittleEndian(wav, 16, 16);
            WriteInt16LittleEndian(wav, 20, 1); // PCM format
            WriteInt16LittleEndian(wav, 22, (short)Channels);
            WriteInt32LittleEndian(wav, 24, SampleRateHz);
            WriteInt32LittleEndian(wav, 28, byteRate);
            WriteInt16LittleEndian(wav, 32, blockAlign);
            WriteInt16LittleEndian(wav, 34, (short)BitsPerSample);

            // data sub-chunk
            WriteAscii(wav, 36, "data");
            WriteInt32LittleEndian(wav, 40, dataByteCount);

            int offset = 44;
            for (int i = 0; i < pcm.Length; i++)
            {
                short sample = pcm[i];
                wav[offset] = (byte)(sample & 0xFF);
                wav[offset + 1] = (byte)((sample >> 8) & 0xFF);
                offset += 2;
            }

            return wav;
        }

        private static void RenderNote(double[] mix, NoteEvent note, int totalSamples)
        {
            int startSample = (int)Math.Round(note.StartSeconds * SampleRateHz);
            int lengthSamples = (int)Math.Round(note.DurationSeconds * SampleRateHz);
            if (startSample < 0)
            {
                startSample = 0;
            }

            int endSample = startSample + lengthSamples;
            if (endSample > totalSamples)
            {
                endSample = totalSamples;
            }

            double twoPiFreq = 2.0 * Math.PI * note.FrequencyHz;
            double invSampleRate = 1.0 / SampleRateHz;

            for (int i = startSample; i < endSample; i++)
            {
                double localTime = (i - startSample) * invSampleRate;
                double phase = twoPiFreq * localTime;

                double timbre =
                    0.72 * Math.Sin(phase) * Math.Exp(-localTime / 1.55) +
                    0.20 * Math.Sin(2.0 * phase) * Math.Exp(-localTime / 0.70) +
                    0.08 * Math.Sin(3.0 * phase) * Math.Exp(-localTime / 0.32);

                double env = 1.0;
                if (localTime < NoteAttackSeconds)
                {
                    env *= RaisedCosine(localTime / NoteAttackSeconds);
                }

                double remaining = note.DurationSeconds - localTime;
                if (remaining < NoteReleaseSeconds)
                {
                    double u = remaining / NoteReleaseSeconds;
                    if (u < 0.0)
                    {
                        u = 0.0;
                    }
                    env *= RaisedCosine(u);
                }

                mix[i] += note.Amplitude * timbre * env;
            }
        }

        private static double RaisedCosine(double u)
        {
            if (u <= 0.0)
            {
                return 0.0;
            }
            if (u >= 1.0)
            {
                return 1.0;
            }
            return 0.5 * (1.0 - Math.Cos(Math.PI * u));
        }

        private static void WriteAscii(byte[] buffer, int offset, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                buffer[offset + i] = (byte)text[i];
            }
        }

        private static void WriteInt16LittleEndian(byte[] buffer, int offset, short value)
        {
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
        }

        private static void WriteInt32LittleEndian(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
        }
    }
}
