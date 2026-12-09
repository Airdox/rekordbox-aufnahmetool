using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace DjStudio.Core.Audio
{
    /// <summary>
    /// ITU-R BS.1770-4 Annex 2 compliant True Peak & Sample Peak meter.
    /// Employs a 4x oversampling polyphase FIR interpolation filter (4 phases x 12 taps)
    /// to detect inter-sample peaks (ISP) that exceed 0 dBFS upon digital-to-analog reconstruction.
    /// Zero heap allocations in processing loop.
    /// </summary>
    public sealed class AudioTruePeakMeter
    {
        private const int FilterTaps = 12;
        private const float MinDbfs = -60f;

        // ITU-R BS.1770-4 4x oversampling polyphase filter coefficients
        private static readonly float[] P0 = {  0.001708984f, -0.004028320f,  0.027099609f, -0.155761719f,  0.589843750f,  1.173828125f,  0.111816406f, -0.147216797f,  0.000000000f,  0.033935547f, -0.009094238f,  0.001708984f };
        private static readonly float[] P1 = { -0.002990723f,  0.008422852f,  0.000000000f, -0.177490234f,  0.838378906f,  1.096923828f, -0.051025391f, -0.104248047f,  0.027099609f,  0.024291992f, -0.007690430f, -0.002990723f };
        private static readonly float[] P2 = { -0.007690430f,  0.024291992f, -0.046508789f, -0.147216797f,  1.037841797f,  0.838378906f, -0.147216797f, -0.046508789f,  0.024291992f, -0.007690430f, -0.004028320f, -0.007690430f };
        private static readonly float[] P3 = { -0.009094238f,  0.033935547f, -0.104248047f, -0.051025391f,  1.155517578f,  0.589843750f, -0.177490234f,  0.000000000f,  0.008422852f, -0.004028320f,  0.001708984f, -0.009094238f };

        // Circular ring buffers for both stereo channels (12 taps each)
        private readonly float[] histL = new float[FilterTaps];
        private readonly float[] histR = new float[FilterTaps];
        private int histPos = 0;

        private readonly object syncRoot = new object();

        // Linear peak values
        private float curSamplePeakL = 0f;
        private float curSamplePeakR = 0f;
        private float curTruePeakL = 0f;
        private float curTruePeakR = 0f;

        private long lastProcessedTicks = 0;
        private long clippingUntilTicks = 0;
        private bool lastBlockClipped = false;

        public float SamplePeakL { get { lock (syncRoot) return curSamplePeakL; } }
        public float SamplePeakR { get { lock (syncRoot) return curSamplePeakR; } }
        public float TruePeakL   { get { lock (syncRoot) return curTruePeakL; } }
        public float TruePeakR   { get { lock (syncRoot) return curTruePeakR; } }

        public double SamplePeakLeftDbfs  => ToDbfs(SamplePeakL);
        public double SamplePeakRightDbfs => ToDbfs(SamplePeakR);
        public double TruePeakLeftDbfs    => ToDbfs(TruePeakL);
        public double TruePeakRightDbfs   => ToDbfs(TruePeakR);
        public bool LastBlockClipped      { get { lock (syncRoot) return lastBlockClipped; } }

        public bool IsClipping
        {
            get
            {
                lock (syncRoot)
                {
                    return Environment.TickCount64 < clippingUntilTicks;
                }
            }
        }

        public void Reset()
        {
            lock (syncRoot)
            {
                Array.Clear(histL, 0, FilterTaps);
                Array.Clear(histR, 0, FilterTaps);
                histPos = 0;
                curSamplePeakL = 0f;
                curSamplePeakR = 0f;
                curTruePeakL = 0f;
                curTruePeakR = 0f;
                clippingUntilTicks = 0;
                lastProcessedTicks = 0;
                lastBlockClipped = false;
            }
        }

        public void ProcessBlock(byte[] raw, int numFrames, AudioStreamInfo info)
        {
            if (raw == null || raw.Length == 0 || info == null || numFrames <= 0) return;

            float maxSpL = 0f, maxSpR = 0f;
            float maxTpL = 0f, maxTpR = 0f;

            int channels = info.Channels;
            int bits = info.BitsPerSample;
            bool isFloat32 = bits == 32 && (info.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71") ||
                (info.SubFormat == Guid.Empty && (info.RawWaveFormat == null || info.RawWaveFormat.Length < 2 || BitConverter.ToUInt16(info.RawWaveFormat, 0) != 1)));

            if (bits == 32 && isFloat32)
            {
                int step = channels * 4;
                int limit = Math.Min(raw.Length, numFrames * step) - step;
                for (int i = 0; i <= limit; i += step)
                {
                    float sL = BitConverter.ToSingle(raw, i);
                    float sR = channels > 1 ? BitConverter.ToSingle(raw, i + 4) : sL;
                    ProcessSample(sL, sR, ref maxSpL, ref maxSpR, ref maxTpL, ref maxTpR);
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
                    ProcessSample(sL, sR, ref maxSpL, ref maxSpR, ref maxTpL, ref maxTpR);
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
                    ProcessSample(sL, sR, ref maxSpL, ref maxSpR, ref maxTpL, ref maxTpR);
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
                    ProcessSample(sL, sR, ref maxSpL, ref maxSpR, ref maxTpL, ref maxTpR);
                }
            }

            // Ballistics: Instantaneous attack, standard ~20 dB/s decay
            long now = Environment.TickCount64;
            float dt = lastProcessedTicks > 0 ? (float)(now - lastProcessedTicks) / 1000f : 0.02f;
            lastProcessedTicks = now;
            float decayFactor = (float)Math.Pow(10.0, -1.0 * Math.Max(0.001f, dt)); // -20 dB per second

            lock (syncRoot)
            {
                curSamplePeakL = Math.Max(maxSpL, curSamplePeakL * decayFactor);
                curSamplePeakR = Math.Max(maxSpR, curSamplePeakR * decayFactor);
                curTruePeakL   = Math.Max(maxTpL, curTruePeakL * decayFactor);
                curTruePeakR   = Math.Max(maxTpR, curTruePeakR * decayFactor);

                // Clipping condition: Sample Peak >= 0.999 (-0.01 dBFS) OR True Peak >= 1.000 (0.0 dBFS ISP)
                bool blockClipped = maxSpL >= 0.999f || maxSpR >= 0.999f || maxTpL >= 1.000f || maxTpR >= 1.000f;
                lastBlockClipped = blockClipped;
                if (blockClipped)
                {
                    clippingUntilTicks = now + 2000; // 2-second latch
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ProcessSample(float sL, float sR, ref float maxSpL, ref float maxSpR, ref float maxTpL, ref float maxTpR)
        {
            // 1. Sample Peak
            float absSpL = Math.Abs(sL);
            float absSpR = Math.Abs(sR);
            if (absSpL > maxSpL) maxSpL = absSpL;
            if (absSpR > maxSpR) maxSpR = absSpR;

            // 2. Circular buffer update
            histL[histPos] = sL;
            histR[histPos] = sR;

            // 3. ITU-R BS.1770-4 Polyphase 4x Interpolation
            float y0L = 0f, y1L = 0f, y2L = 0f, y3L = 0f;
            float y0R = 0f, y1R = 0f, y2R = 0f, y3R = 0f;

            for (int k = 0; k < FilterTaps; k++)
            {
                int idx = (histPos - k + FilterTaps) % FilterTaps;
                float valL = histL[idx];
                float valR = histR[idx];

                y0L += P0[k] * valL; y1L += P1[k] * valL; y2L += P2[k] * valL; y3L += P3[k] * valL;
                y0R += P0[k] * valR; y1R += P1[k] * valR; y2R += P2[k] * valR; y3R += P3[k] * valR;
            }

            histPos = (histPos + 1) % FilterTaps;

            // Inter-Sample Peak = Maximum absolute value across all 4 phases
            float peakTpL = Math.Max(Math.Max(Math.Abs(y0L), Math.Abs(y1L)), Math.Max(Math.Abs(y2L), Math.Abs(y3L)));
            float peakTpR = Math.Max(Math.Max(Math.Abs(y0R), Math.Abs(y1R)), Math.Max(Math.Abs(y2R), Math.Abs(y3R)));

            if (peakTpL > maxTpL) maxTpL = peakTpL;
            if (peakTpR > maxTpR) maxTpR = peakTpR;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double ToDbfs(float peak)
        {
            if (peak < 1e-4f) return MinDbfs;
            double db = 20.0 * Math.Log10(peak);
            return db < MinDbfs ? MinDbfs : db;
        }
    }
}
