using System;
using System.Runtime.CompilerServices;

namespace DjStudio.Core.Audio
{
    /// <summary>
    /// Stereo-linked, 4x True-Peak-aware lookahead brickwall limiter.
    /// Prevents digital sample clipping and inter-sample peaks (ISP) from ever being recorded.
    /// Zero heap allocations in the real-time processing loop.
    /// </summary>
    public sealed class AudioLimiter
    {
        private const int MaxLookaheadFrames = 512;
        private const int DequeMask = MaxLookaheadFrames - 1;

        // Lookahead delay buffers (pre-allocated)
        private readonly float[] delayL = new float[MaxLookaheadFrames];
        private readonly float[] delayR = new float[MaxLookaheadFrames];
        private readonly float[] gainQueue = new float[MaxLookaheadFrames];

        // Monotonic deque indices into gainQueue for O(1) sliding minimum
        private readonly int[] minDeque = new int[MaxLookaheadFrames];
        private int dequeHead = 0;
        private int dequeTail = 0;

        // Polyphase history for lookahead ISP detection
        private readonly StereoPolyphaseTruePeak4x polyphase = new StereoPolyphaseTruePeak4x();

        // Reusable scratch buffers for standalone ProcessBlock(byte[]) calls
        private float[] scratchL = Array.Empty<float>();
        private float[] scratchR = Array.Empty<float>();

        private int delayPos = 0;
        private int lookaheadFrames = 120; // ~2.5 ms @ 48 kHz
        private uint configuredSampleRate = 48000;
        private float attackCoeff = 0.94f;
        private float releaseCoeff = 0.9998f;
        private float currentGain = 1.0f;

        private volatile bool enabled = true;
        private volatile float ceilingLinear = 0.8912509f; // -1.0 dBFS (ITU-R BS.1770 / MP3-safe ceiling)
        private double ceilingDbfs = -1.0;

        // Lightweight ~10 Hz DC-blocker state per channel (removes DC offset eating limiter headroom)
        private float dcPrevInL, dcPrevOutL;
        private float dcPrevInR, dcPrevOutR;
        private float dcCoeff = 0.9987f;

        private readonly object syncRoot = new object();
        private float displayGainReductionDb = 0f;
        private float lastBlockGrDb = 0f;
        private long limitingUntilTicks = 0;
        private long lastMeterTicks = 0;

        public bool Enabled
        {
            get => enabled;
            set => enabled = value;
        }

        public double CeilingDbfs
        {
            get => ceilingDbfs;
            set
            {
                double clamped = Math.Clamp(value, -6.0, -0.1);
                ceilingDbfs = clamped;
                ceilingLinear = (float)Math.Pow(10.0, clamped / 20.0);
            }
        }

        public float CeilingLinear => ceilingLinear;

        public double GainReductionDb
        {
            get { lock (syncRoot) return displayGainReductionDb; }
        }

        public float LastBlockGainReductionDb
        {
            get { lock (syncRoot) return lastBlockGrDb; }
        }

        public bool IsLimiting
        {
            get { lock (syncRoot) return Environment.TickCount64 < limitingUntilTicks; }
        }

        public AudioLimiter(double ceilingDbfs = -1.0)
        {
            CeilingDbfs = ceilingDbfs;
            configuredSampleRate = 48000;
            ConfigureSampleRate(48000);
            Reset();
        }

        public void Reset()
        {
            Array.Clear(delayL, 0, MaxLookaheadFrames);
            Array.Clear(delayR, 0, MaxLookaheadFrames);
            Array.Fill(gainQueue, 1.0f);
            polyphase.Reset();
            delayPos = 0;
            dequeHead = 0;
            dequeTail = 0;
            currentGain = 1.0f;
            dcPrevInL = 0f; dcPrevOutL = 0f;
            dcPrevInR = 0f; dcPrevOutR = 0f;

            lock (syncRoot)
            {
                displayGainReductionDb = 0f;
                lastBlockGrDb = 0f;
                limitingUntilTicks = 0;
                lastMeterTicks = 0;
            }
        }

        private void ConfigureSampleRate(uint sampleRate)
        {
            if (sampleRate == 0) sampleRate = 48000;
            bool changed = configuredSampleRate != sampleRate;
            configuredSampleRate = sampleRate;
            lookaheadFrames = Math.Clamp((int)Math.Round(sampleRate * 0.0025), 32, MaxLookaheadFrames - 1);
            // Exponential attack reaches ~99.9% within lookaheadFrames (e^-6.9)
            attackCoeff = (float)Math.Exp(-6.9 / lookaheadFrames);
            // Smooth ~100ms musical release
            releaseCoeff = (float)Math.Exp(-1.0 / (0.100 * sampleRate));
            // ~10 Hz DC-blocking high-pass pole
            dcCoeff = (float)Math.Exp(-2.0 * Math.PI * 10.0 / sampleRate);
            if (changed) Reset();
        }

        public void ProcessBlock(byte[] raw, int numFrames, AudioStreamInfo info)
        {
            if (!enabled || raw == null || raw.Length == 0 || info == null || numFrames <= 0)
            {
                if (!enabled)
                {
                    lock (syncRoot) lastBlockGrDb = 0f;
                }
                return;
            }

            int count = AudioSampleCodec.DecodeStereo(raw, numFrames, info, ref scratchL, ref scratchR);
            if (count <= 0) return;

            ProcessFloatBlock(scratchL, scratchR, count, info.SampleRate);
            AudioSampleCodec.EncodeStereo(scratchL, scratchR, count, info, raw);
        }

        internal bool ProcessFloatBlock(float[] left, float[] right, int frameCount, uint sampleRate)
        {
            if (!enabled || left == null || right == null || frameCount <= 0)
            {
                if (!enabled)
                {
                    lock (syncRoot) lastBlockGrDb = 0f;
                }
                return false;
            }

            if (sampleRate != configuredSampleRate && sampleRate > 0)
            {
                ConfigureSampleRate(sampleRate);
            }

            float maxGrLinear = 1.0f;
            float ceil = ceilingLinear;
            float dcC = dcCoeff;
            float atk = attackCoeff;
            float rel = releaseCoeff;
            int laFrames = lookaheadFrames;

            for (int i = 0; i < frameCount; i++)
            {
                float inL = left[i];
                float inR = right[i];

                // 0. Remove DC offset (~10 Hz 1st-order blocker) so subsonic DC never wastes limiter headroom
                float cleanL = inL - dcPrevInL + dcC * dcPrevOutL;
                dcPrevInL = inL;
                dcPrevOutL = cleanL;
                float cleanR = inR - dcPrevInR + dcC * dcPrevOutR;
                dcPrevInR = inR;
                dcPrevOutR = cleanR;

                // 1. Estimate true peak (sample + 4x polyphase ISP) of incoming sample
                polyphase.ComputePeak(cleanL, cleanR, out float tpL, out float tpR);
                float peak = Math.Max(Math.Max(Math.Abs(cleanL), Math.Abs(cleanR)), Math.Max(tpL, tpR));
                float reqGain = peak > ceil ? (ceil / peak) : 1.0f;

                // 2. Read delayed sample exiting the lookahead buffer & compute window minimum
                int slot = delayPos;
                float delL = delayL[slot];
                float delR = delayR[slot];
                float windowMin = dequeHead != dequeTail ? gainQueue[minDeque[dequeHead]] : 1.0f;
                float targetGain = Math.Min(windowMin, reqGain);

                // 3. Smooth gain envelope (fast lookahead attack, smooth release)
                if (targetGain < currentGain)
                {
                    currentGain = targetGain + atk * (currentGain - targetGain);
                }
                else
                {
                    currentGain = targetGain + rel * (currentGain - targetGain);
                }

                // 4. Hard brickwall safety guard on delayed output so nothing can ever exceed ceiling
                float delayedPeak = Math.Max(Math.Abs(delL), Math.Abs(delR));
                float appliedGain = currentGain;
                if (delayedPeak * appliedGain > ceil)
                {
                    appliedGain = ceil / delayedPeak;
                    currentGain = Math.Min(currentGain, appliedGain);
                }

                if (appliedGain < maxGrLinear) maxGrLinear = appliedGain;

                left[i] = delL * appliedGain;
                right[i] = delR * appliedGain;

                // 5. Expire exiting slot from deque, then push incoming sample into slot
                if (dequeHead != dequeTail && minDeque[dequeHead] == slot)
                {
                    dequeHead = (dequeHead + 1) & DequeMask;
                }

                delayL[slot] = cleanL;
                delayR[slot] = cleanR;
                gainQueue[slot] = reqGain;

                while (dequeHead != dequeTail)
                {
                    int prevIdx = minDeque[(dequeTail - 1) & DequeMask];
                    if (gainQueue[prevIdx] >= reqGain)
                        dequeTail = (dequeTail - 1) & DequeMask;
                    else
                        break;
                }
                minDeque[dequeTail] = slot;
                dequeTail = (dequeTail + 1) & DequeMask;

                delayPos = slot + 1;
                if (delayPos >= laFrames) delayPos = 0;
            }

            float blockGrDb = maxGrLinear < 0.9999f ? (float)(-20.0 * Math.Log10(Math.Max(1e-6f, maxGrLinear))) : 0f;
            long now = Environment.TickCount64;
            float dt = lastMeterTicks > 0 ? (float)(now - lastMeterTicks) / 1000f : 0.02f;
            lastMeterTicks = now;
            float meterDecay = (float)Math.Max(0.0, 12.0 * dt);

            lock (syncRoot)
            {
                lastBlockGrDb = blockGrDb;
                displayGainReductionDb = Math.Max(blockGrDb, Math.Max(0f, displayGainReductionDb - meterDecay));
                if (blockGrDb > 0.1f)
                {
                    limitingUntilTicks = now + 1500;
                }
            }

            return true;
        }
    }
}
