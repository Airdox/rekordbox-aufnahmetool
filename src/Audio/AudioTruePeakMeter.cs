using System;
using System.Runtime.CompilerServices;

namespace DjStudio.Core.Audio
{
    /// <summary>
    /// ITU-R BS.1770-4 Annex 2 compliant True Peak &amp; Sample Peak meter.
    /// Employs a 4x oversampling polyphase FIR interpolation filter (4 phases x 12 taps)
    /// to detect inter-sample peaks (ISP) that exceed 0 dBFS upon digital-to-analog reconstruction.
    /// Zero heap allocations in processing loop.
    /// </summary>
    public sealed class AudioTruePeakMeter
    {
        private const float MinDbfs = -60f;

        private readonly StereoPolyphaseTruePeak4x polyphase = new StereoPolyphaseTruePeak4x();
        private readonly object syncRoot = new object();

        // Reusable scratch buffers for standalone ProcessBlock(byte[]) calls
        private float[] scratchL = Array.Empty<float>();
        private float[] scratchR = Array.Empty<float>();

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
                polyphase.Reset();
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
            int count = AudioSampleCodec.DecodeStereo(raw, numFrames, info, ref scratchL, ref scratchR);
            if (count > 0)
            {
                ProcessFloatBlock(scratchL, scratchR, count);
            }
        }

        internal void ProcessFloatBlock(float[] left, float[] right, int frameCount)
        {
            if (left == null || right == null || frameCount <= 0) return;

            float maxSpL = 0f, maxSpR = 0f;
            float maxTpL = 0f, maxTpR = 0f;

            for (int i = 0; i < frameCount; i++)
            {
                float sL = left[i];
                float sR = right[i];

                float absSpL = Math.Abs(sL);
                float absSpR = Math.Abs(sR);
                if (absSpL > maxSpL) maxSpL = absSpL;
                if (absSpR > maxSpR) maxSpR = absSpR;

                polyphase.ComputePeak(sL, sR, out float peakTpL, out float peakTpR);
                if (peakTpL > maxTpL) maxTpL = peakTpL;
                if (peakTpR > maxTpR) maxTpR = peakTpR;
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
        public static double ToDbfs(float peak)
        {
            if (peak < 1e-4f) return MinDbfs;
            double db = 20.0 * Math.Log10(peak);
            return db < MinDbfs ? MinDbfs : db;
        }
    }
}
