using System;
using System.Collections.Generic;

namespace DjStudio.Core.Audio
{
    public struct WaveformSlice
    {
        public float MinL;
        public float MaxL;
        public float MinR;
        public float MaxR;
        public float RmsL;
        public float RmsR;
        public float TruePeakL;
        public float TruePeakR;
        public bool HasClipped;
        public float LowEnergy;
        public float MidEnergy;
        public float HighEnergy;
        public float GainReductionDb;

        public WaveformSlice(float minL, float maxL, float minR, float maxR, float tpL, float tpR, bool clipped)
            : this(minL, maxL, minR, maxR, Math.Max(Math.Abs(minL), Math.Abs(maxL)) * 0.707f,
                   Math.Max(Math.Abs(minR), Math.Abs(maxR)) * 0.707f, tpL, tpR, clipped)
        {
        }

        public WaveformSlice(float minL, float maxL, float minR, float maxR, float rmsL, float rmsR, float tpL, float tpR, bool clipped)
            : this(minL, maxL, minR, maxR, rmsL, rmsR, tpL, tpR, clipped, 0f, 0f, 0f, 0f)
        {
        }

        public WaveformSlice(float minL, float maxL, float minR, float maxR, float rmsL, float rmsR,
            float tpL, float tpR, bool clipped, float lowEnergy, float midEnergy, float highEnergy, float gainReductionDb)
        {
            MinL = minL;
            MaxL = maxL;
            MinR = minR;
            MaxR = maxR;
            RmsL = rmsL;
            RmsR = rmsR;
            TruePeakL = tpL;
            TruePeakR = tpR;
            HasClipped = clipped;
            LowEnergy = lowEnergy;
            MidEnergy = midEnergy;
            HighEnergy = highEnergy;
            GainReductionDb = gainReductionDb;
        }
    }

    public struct WaveformBucket
    {
        public float MinL;
        public float MaxL;
        public float MinR;
        public float MaxR;
        public float RmsL;
        public float RmsR;
        public float PeakL;
        public float PeakR;
        public bool HasClipped;
        public float LowEnergy;
        public float MidEnergy;
        public float HighEnergy;
        public float GainReductionDb;
    }

    /// <summary>
    /// Thread-safe, high-resolution history buffer for recording sessions.
    /// Captures ~50 slices/sec (20ms audio intervals) across multi-hour DJ sets with minimal RAM usage (~5 MB/hour).
    /// Provides bucket-aggregation that preserves min/max transients, RMS energy, and clipping at any zoom level.
    /// </summary>
    public sealed class WaveformHistoryBuffer
    {
        private readonly List<WaveformSlice> slices = new List<WaveformSlice>(18000);
        private readonly object syncRoot = new object();

        public int Count
        {
            get { lock (syncRoot) return slices.Count; }
        }

        public double TotalDurationSeconds
        {
            get { lock (syncRoot) return slices.Count * 0.020; } // 20ms per slice
        }

        public void Clear()
        {
            lock (syncRoot)
            {
                slices.Clear();
            }
        }

        public void AddSlice(float minL, float maxL, float minR, float maxR, float tpL, float tpR, bool clipped)
        {
            AddSlice(minL, maxL, minR, maxR,
                Math.Max(Math.Abs(minL), Math.Abs(maxL)) * 0.707f,
                Math.Max(Math.Abs(minR), Math.Abs(maxR)) * 0.707f,
                tpL, tpR, clipped, 0);
        }

        public void AddSlice(float minL, float maxL, float minR, float maxR, float rmsL, float rmsR,
            float tpL, float tpR, bool clipped, int maxRetainedSlices = 0)
        {
            AddSlice(minL, maxL, minR, maxR, rmsL, rmsR, tpL, tpR, clipped, 0f, 0f, 0f, 0f, maxRetainedSlices);
        }

        public void AddSlice(float minL, float maxL, float minR, float maxR, float rmsL, float rmsR,
            float tpL, float tpR, bool clipped, float lowEnergy, float midEnergy, float highEnergy,
            float gainReductionDb, int maxRetainedSlices = 0)
        {
            lock (syncRoot)
            {
                slices.Add(new WaveformSlice(minL, maxL, minR, maxR, rmsL, rmsR, tpL, tpR, clipped,
                    lowEnergy, midEnergy, highEnergy, gainReductionDb));
                if (maxRetainedSlices > 0 && slices.Count > maxRetainedSlices + 500)
                {
                    int removeCount = slices.Count - maxRetainedSlices;
                    slices.RemoveRange(0, removeCount);
                }
            }
        }

        /// <summary>
        /// Aggregates slices into a specified number of pixel buckets across a time window.
        /// Preserves signal extremes (min/max), RMS body, and clipping flags without averaging away transients.
        /// </summary>
        public WaveformBucket[] GetBuckets(int bucketCount, double windowSeconds = 0)
        {
            if (bucketCount <= 0) return Array.Empty<WaveformBucket>();
            var buckets = new WaveformBucket[bucketCount];
            GetBuckets(buckets, windowSeconds);
            return buckets;
        }

        /// <summary>
        /// Zero-allocation overload writing directly into a reusable caller-owned array.
        /// Returns total slice count at snapshot time.
        /// </summary>
        public int GetBuckets(WaveformBucket[] buckets, double windowSeconds = 0)
        {
            if (buckets == null || buckets.Length == 0) return 0;
            int bucketCount = buckets.Length;

            lock (syncRoot)
            {
                int totalSlices = slices.Count;
                if (totalSlices == 0)
                {
                    Array.Clear(buckets, 0, bucketCount);
                    return 0;
                }

                int startSlice = 0;
                int endSlice = totalSlices;

                if (windowSeconds > 0)
                {
                    int windowSlices = (int)Math.Ceiling(windowSeconds / 0.020);
                    startSlice = Math.Max(0, totalSlices - windowSlices);
                }

                int sliceCount = endSlice - startSlice;
                if (sliceCount <= 0)
                {
                    Array.Clear(buckets, 0, bucketCount);
                    return totalSlices;
                }

                // Right-align when fewer slices than window so "JETZT" stays on the right edge
                if (windowSeconds > 0)
                {
                    int windowSlices = (int)Math.Ceiling(windowSeconds / 0.020);
                    if (totalSlices < windowSlices)
                    {
                        double fillRatio = (double)totalSlices / windowSlices;
                        int filledBuckets = Math.Clamp((int)Math.Round(fillRatio * bucketCount), 1, bucketCount);
                        int emptyBuckets = bucketCount - filledBuckets;
                        if (emptyBuckets > 0)
                        {
                            Array.Clear(buckets, 0, emptyBuckets);
                        }

                        double filledSlicesPerBucket = (double)totalSlices / filledBuckets;
                        for (int b = 0; b < filledBuckets; b++)
                        {
                            int sStart = (int)(b * filledSlicesPerBucket);
                            int sEnd = (int)((b + 1) * filledSlicesPerBucket);
                            if (sEnd <= sStart) sEnd = sStart + 1;
                            if (sEnd > totalSlices) sEnd = totalSlices;
                            buckets[emptyBuckets + b] = AggregateRange(sStart, sEnd, totalSlices);
                        }
                        return totalSlices;
                    }
                }

                double slicesPerBucket = (double)sliceCount / bucketCount;
                for (int b = 0; b < bucketCount; b++)
                {
                    int sStart = startSlice + (int)(b * slicesPerBucket);
                    int sEnd = startSlice + (int)((b + 1) * slicesPerBucket);
                    if (sEnd <= sStart) sEnd = sStart + 1;
                    if (sEnd > totalSlices) sEnd = totalSlices;
                    buckets[b] = AggregateRange(sStart, sEnd, totalSlices);
                }
                return totalSlices;
            }
        }

        private WaveformBucket AggregateRange(int sStart, int sEnd, int totalSlices)
        {
            float minL = 0f, maxL = 0f;
            float minR = 0f, maxR = 0f;
            float sumSqRmsL = 0f, sumSqRmsR = 0f;
            float sumSqLow = 0f, sumSqMid = 0f, sumSqHigh = 0f;
            float peakL = 0f, peakR = 0f;
            float maxGr = 0f;
            bool clipped = false;
            int count = 0;

            for (int s = sStart; s < sEnd && s < totalSlices; s++)
            {
                var slice = slices[s];
                if (slice.MinL < minL) minL = slice.MinL;
                if (slice.MaxL > maxL) maxL = slice.MaxL;
                if (slice.MinR < minR) minR = slice.MinR;
                if (slice.MaxR > maxR) maxR = slice.MaxR;
                sumSqRmsL += slice.RmsL * slice.RmsL;
                sumSqRmsR += slice.RmsR * slice.RmsR;
                sumSqLow += slice.LowEnergy * slice.LowEnergy;
                sumSqMid += slice.MidEnergy * slice.MidEnergy;
                sumSqHigh += slice.HighEnergy * slice.HighEnergy;
                if (slice.TruePeakL > peakL) peakL = slice.TruePeakL;
                if (slice.TruePeakR > peakR) peakR = slice.TruePeakR;
                if (slice.GainReductionDb > maxGr) maxGr = slice.GainReductionDb;
                if (slice.HasClipped) clipped = true;
                count++;
            }

            return new WaveformBucket
            {
                MinL = minL,
                MaxL = maxL,
                MinR = minR,
                MaxR = maxR,
                RmsL = count > 0 ? (float)Math.Sqrt(sumSqRmsL / count) : 0f,
                RmsR = count > 0 ? (float)Math.Sqrt(sumSqRmsR / count) : 0f,
                PeakL = peakL,
                PeakR = peakR,
                HasClipped = clipped,
                LowEnergy = count > 0 ? (float)Math.Sqrt(sumSqLow / count) : 0f,
                MidEnergy = count > 0 ? (float)Math.Sqrt(sumSqMid / count) : 0f,
                HighEnergy = count > 0 ? (float)Math.Sqrt(sumSqHigh / count) : 0f,
                GainReductionDb = maxGr
            };
        }
    }

    /// <summary>
    /// Audio-clock-locked 20ms waveform slice accumulator fed directly from the WASAPI capture thread.
    /// Guarantees 1:1 timeline accuracy with audio time and zero heap allocations per packet.
    /// </summary>
    public sealed class WaveformAudioSampler
    {
        private static readonly Guid IeeeFloatSubFormat = new Guid("00000003-0000-0010-8000-00aa00389b71");
        private const float SvfQ = 1.41421356f; // k = 1/Q = sqrt(2) for 2-pole Butterworth

        private float minL, maxL, minR, maxR;
        private double sumSqL, sumSqR;
        private double sumSqLow, sumSqMid, sumSqHigh;
        private float sliceMaxGrDb;
        private bool sliceClipped;
        private int framesInSlice;

        // 2-pole TPT State-Variable crossover coefficients & states (Low @ 250 Hz, High @ 4 kHz)
        private uint configuredSampleRate;
        private float lowA1, lowA2, lowA3;
        private float highA1, highA2, highA3;
        private float svfLowIc1, svfLowIc2;
        private float svfHighIc1, svfHighIc2;
        private float svfMidIc1, svfMidIc2;

        public WaveformAudioSampler()
        {
            ConfigureSampleRate(48000);
        }

        private void ConfigureSampleRate(uint sampleRate)
        {
            if (sampleRate == 0) sampleRate = 48000;
            configuredSampleRate = sampleRate;

            double fs = sampleRate;
            double fcLow = Math.Min(250.0, fs * 0.40);
            double gLow = Math.Tan(Math.PI * fcLow / fs);
            lowA1 = (float)(1.0 / (1.0 + gLow * (gLow + SvfQ)));
            lowA2 = (float)(gLow * lowA1);
            lowA3 = (float)(gLow * lowA2);

            double fcHigh = Math.Min(4000.0, fs * 0.45);
            double gHigh = Math.Tan(Math.PI * fcHigh / fs);
            highA1 = (float)(1.0 / (1.0 + gHigh * (gHigh + SvfQ)));
            highA2 = (float)(gHigh * highA1);
            highA3 = (float)(gHigh * highA2);
        }

        public void Reset()
        {
            ResetSliceAccumulators();
            svfLowIc1 = 0f; svfLowIc2 = 0f;
            svfHighIc1 = 0f; svfHighIc2 = 0f;
            svfMidIc1 = 0f; svfMidIc2 = 0f;
        }

        private void ResetSliceAccumulators()
        {
            minL = 0f; maxL = 0f;
            minR = 0f; maxR = 0f;
            sumSqL = 0.0; sumSqR = 0.0;
            sumSqLow = 0.0; sumSqMid = 0.0; sumSqHigh = 0.0;
            sliceMaxGrDb = 0f;
            sliceClipped = false;
            framesInSlice = 0;
        }

        public void ProcessBlock(byte[] raw, int numFrames, AudioStreamInfo info, WaveformHistoryBuffer target,
            float currentTpL, float currentTpR, bool blockClipped, int maxRetainedSlices = 0, float blockGrDb = 0f)
        {
            if (target == null || raw == null || raw.Length == 0 || info == null || numFrames <= 0) return;

            if (info.SampleRate > 0 && info.SampleRate != configuredSampleRate)
            {
                ConfigureSampleRate(info.SampleRate);
            }
            if (blockGrDb > sliceMaxGrDb) sliceMaxGrDb = blockGrDb;

            int framesPerSlice = Math.Max(1, (int)Math.Round(info.SampleRate * 0.020));
            int channels = info.Channels;
            int bits = info.BitsPerSample;
            bool isFloat32 = bits == 32 && (info.SubFormat == IeeeFloatSubFormat ||
                (info.SubFormat == Guid.Empty && (info.RawWaveFormat == null || info.RawWaveFormat.Length < 2 || BitConverter.ToUInt16(info.RawWaveFormat, 0) != 1)));

            if (bits == 32 && isFloat32)
            {
                int step = channels * 4;
                int limit = Math.Min(raw.Length, numFrames * step) - step;
                for (int i = 0; i <= limit; i += step)
                {
                    float sL = BitConverter.ToSingle(raw, i);
                    float sR = channels > 1 ? BitConverter.ToSingle(raw, i + 4) : sL;
                    AccumulateSample(sL, sR, framesPerSlice, target, currentTpL, currentTpR, blockClipped, maxRetainedSlices, blockGrDb);
                }
            }
            else if (bits == 16)
            {
                int step = channels * 2;
                int limit = Math.Min(raw.Length, numFrames * step) - step;
                const float norm16 = 1f / 32768f;
                for (int i = 0; i <= limit; i += step)
                {
                    float sL = BitConverter.ToInt16(raw, i) * norm16;
                    float sR = channels > 1 ? BitConverter.ToInt16(raw, i + 2) * norm16 : sL;
                    AccumulateSample(sL, sR, framesPerSlice, target, currentTpL, currentTpR, blockClipped, maxRetainedSlices, blockGrDb);
                }
            }
            else if (bits == 24)
            {
                int step = channels * 3;
                int limit = Math.Min(raw.Length, numFrames * step) - step;
                const float norm24 = 1f / 8388608f;
                for (int i = 0; i <= limit; i += step)
                {
                    int rawL = (raw[i + 2] << 24) | (raw[i + 1] << 16) | (raw[i] << 8);
                    float sL = (rawL >> 8) * norm24;
                    float sR = sL;
                    if (channels > 1)
                    {
                        int rawR = (raw[i + 5] << 24) | (raw[i + 4] << 16) | (raw[i + 3] << 8);
                        sR = (rawR >> 8) * norm24;
                    }
                    AccumulateSample(sL, sR, framesPerSlice, target, currentTpL, currentTpR, blockClipped, maxRetainedSlices, blockGrDb);
                }
            }
            else if (bits == 32)
            {
                int step = channels * 4;
                int limit = Math.Min(raw.Length, numFrames * step) - step;
                const double norm32 = 1.0 / 2147483648.0;
                for (int i = 0; i <= limit; i += step)
                {
                    float sL = (float)(BitConverter.ToInt32(raw, i) * norm32);
                    float sR = channels > 1 ? (float)(BitConverter.ToInt32(raw, i + 4) * norm32) : sL;
                    AccumulateSample(sL, sR, framesPerSlice, target, currentTpL, currentTpR, blockClipped, maxRetainedSlices, blockGrDb);
                }
            }
        }

        private void AccumulateSample(float sL, float sR, int framesPerSlice, WaveformHistoryBuffer target,
            float currentTpL, float currentTpR, bool blockClipped, int maxRetainedSlices, float blockGrDb)
        {
            if (!float.IsFinite(sL)) sL = 0f;
            if (!float.IsFinite(sR)) sR = 0f;

            if (sL < minL) minL = sL;
            if (sL > maxL) maxL = sL;
            if (sR < minR) minR = sR;
            if (sR > maxR) maxR = sR;
            sumSqL += sL * sL;
            sumSqR += sR * sR;
            if (blockClipped || Math.Abs(sL) >= 0.999f || Math.Abs(sR) >= 0.999f)
            {
                sliceClipped = true;
            }

            // 3-band TPT State-Variable crossover on mono sum
            float mono = (sL + sR) * 0.5f;

            // Band 1: 250 Hz LPF (Low) + 250 Hz HPF (for Mid input)
            float v3Low = mono - svfLowIc2;
            float v1Low = lowA1 * svfLowIc1 + lowA2 * v3Low;
            float v2Low = svfLowIc2 + lowA2 * svfLowIc1 + lowA3 * v3Low;
            svfLowIc1 = 2f * v1Low - svfLowIc1;
            svfLowIc2 = 2f * v2Low - svfLowIc2;
            float low = v2Low;
            float hp250 = mono - SvfQ * v1Low - v2Low;

            // Band 2: 4 kHz HPF (High)
            float v3High = mono - svfHighIc2;
            float v1High = highA1 * svfHighIc1 + highA2 * v3High;
            float v2High = svfHighIc2 + highA2 * svfHighIc1 + highA3 * v3High;
            svfHighIc1 = 2f * v1High - svfHighIc1;
            svfHighIc2 = 2f * v2High - svfHighIc2;
            float high = mono - SvfQ * v1High - v2High;

            // Band 3: 250 Hz HPF -> 4 kHz LPF (Mid bandpass)
            float v3Mid = hp250 - svfMidIc2;
            float v1Mid = highA1 * svfMidIc1 + highA2 * v3Mid;
            float v2Mid = svfMidIc2 + highA2 * svfMidIc1 + highA3 * v3Mid;
            svfMidIc1 = 2f * v1Mid - svfMidIc1;
            svfMidIc2 = 2f * v2Mid - svfMidIc2;
            float mid = v2Mid;

            sumSqLow += low * low;
            sumSqMid += mid * mid;
            sumSqHigh += high * high;

            framesInSlice++;
            if (framesInSlice >= framesPerSlice)
            {
                float rmsL = (float)Math.Sqrt(sumSqL / framesInSlice);
                float rmsR = (float)Math.Sqrt(sumSqR / framesInSlice);
                float lowE = (float)Math.Sqrt(sumSqLow / framesInSlice);
                float midE = (float)Math.Sqrt(sumSqMid / framesInSlice);
                float highE = (float)Math.Sqrt(sumSqHigh / framesInSlice);
                target.AddSlice(minL, maxL, minR, maxR, rmsL, rmsR, currentTpL, currentTpR, sliceClipped,
                    lowE, midE, highE, sliceMaxGrDb, maxRetainedSlices);
                ResetSliceAccumulators();
                sliceMaxGrDb = blockGrDb;
            }
        }
    }
}
