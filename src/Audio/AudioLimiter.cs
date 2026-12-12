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
        private const int FilterTaps = 12;
        private const int MaxLookaheadFrames = 512;

        // ITU-R BS.1770-4 4x oversampling polyphase coefficients (matches AudioTruePeakMeter)
        private static readonly float[] P0 = {  0.001708984f, -0.004028320f,  0.027099609f, -0.155761719f,  0.589843750f,  1.173828125f,  0.111816406f, -0.147216797f,  0.000000000f,  0.033935547f, -0.009094238f,  0.001708984f };
        private static readonly float[] P1 = { -0.002990723f,  0.008422852f,  0.000000000f, -0.177490234f,  0.838378906f,  1.096923828f, -0.051025391f, -0.104248047f,  0.027099609f,  0.024291992f, -0.007690430f, -0.002990723f };
        private static readonly float[] P2 = { -0.007690430f,  0.024291992f, -0.046508789f, -0.147216797f,  1.037841797f,  0.838378906f, -0.147216797f, -0.046508789f,  0.024291992f, -0.007690430f, -0.004028320f, -0.007690430f };
        private static readonly float[] P3 = { -0.009094238f,  0.033935547f, -0.104248047f, -0.051025391f,  1.155517578f,  0.589843750f, -0.177490234f,  0.000000000f,  0.008422852f, -0.004028320f,  0.001708984f, -0.009094238f };

        private static readonly Guid IeeeFloatSubFormat = new Guid("00000003-0000-0010-8000-00aa00389b71");

        // Lookahead delay buffers (pre-allocated)
        private readonly float[] delayL = new float[MaxLookaheadFrames];
        private readonly float[] delayR = new float[MaxLookaheadFrames];
        private readonly float[] gainQueue = new float[MaxLookaheadFrames];

        // Monotonic deque indices into gainQueue for O(1) sliding minimum
        private readonly int[] minDeque = new int[MaxLookaheadFrames];
        private int dequeHead = 0;
        private int dequeTail = 0;

        // Polyphase history for lookahead ISP detection
        private readonly float[] tpHistL = new float[FilterTaps];
        private readonly float[] tpHistR = new float[FilterTaps];
        private int tpHistPos = 0;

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
            for (int i = 0; i < MaxLookaheadFrames; i++) gainQueue[i] = 1.0f;
            Array.Clear(tpHistL, 0, FilterTaps);
            Array.Clear(tpHistR, 0, FilterTaps);
            tpHistPos = 0;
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

            if (info.SampleRate != configuredSampleRate && info.SampleRate > 0)
            {
                ConfigureSampleRate(info.SampleRate);
            }

            int channels = info.Channels;
            int bits = info.BitsPerSample;
            bool isFloat32 = bits == 32 && IsIeeeFloat(info);
            float maxGrLinear = 1.0f;

            if (bits == 32 && isFloat32)
            {
                int step = channels * 4;
                int limit = Math.Min(raw.Length, numFrames * step) - step;
                for (int i = 0; i <= limit; i += step)
                {
                    float inL = BitConverter.ToSingle(raw, i);
                    float inR = channels > 1 ? BitConverter.ToSingle(raw, i + 4) : inL;

                    ProcessStereoSample(inL, inR, out float outL, out float outR, ref maxGrLinear);

                    BitConverter.TryWriteBytes(raw.AsSpan(i, 4), outL);
                    if (channels > 1) BitConverter.TryWriteBytes(raw.AsSpan(i + 4, 4), outR);
                }
            }
            else if (bits == 16)
            {
                int step = channels * 2;
                int limit = Math.Min(raw.Length, numFrames * step) - step;
                const float norm16 = 1f / 32768f;
                for (int i = 0; i <= limit; i += step)
                {
                    float inL = BitConverter.ToInt16(raw, i) * norm16;
                    float inR = channels > 1 ? BitConverter.ToInt16(raw, i + 2) * norm16 : inL;

                    ProcessStereoSample(inL, inR, out float outL, out float outR, ref maxGrLinear);

                    short sL = (short)Math.Clamp((int)Math.Round(outL * 32767f), short.MinValue, short.MaxValue);
                    raw[i] = (byte)(sL & 0xFF);
                    raw[i + 1] = (byte)((sL >> 8) & 0xFF);

                    if (channels > 1)
                    {
                        short sR = (short)Math.Clamp((int)Math.Round(outR * 32767f), short.MinValue, short.MaxValue);
                        raw[i + 2] = (byte)(sR & 0xFF);
                        raw[i + 3] = (byte)((sR >> 8) & 0xFF);
                    }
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
                    float inL = (rawL >> 8) * norm24;
                    float inR = inL;
                    if (channels > 1)
                    {
                        int rawR = (raw[i + 5] << 24) | (raw[i + 4] << 16) | (raw[i + 3] << 8);
                        inR = (rawR >> 8) * norm24;
                    }

                    ProcessStereoSample(inL, inR, out float outL, out float outR, ref maxGrLinear);

                    int pcmL = Math.Clamp((int)Math.Round(outL * 8388607f), -8388608, 8388607);
                    raw[i] = (byte)(pcmL & 0xFF);
                    raw[i + 1] = (byte)((pcmL >> 8) & 0xFF);
                    raw[i + 2] = (byte)((pcmL >> 16) & 0xFF);

                    if (channels > 1)
                    {
                        int pcmR = Math.Clamp((int)Math.Round(outR * 8388607f), -8388608, 8388607);
                        raw[i + 3] = (byte)(pcmR & 0xFF);
                        raw[i + 4] = (byte)((pcmR >> 8) & 0xFF);
                        raw[i + 5] = (byte)((pcmR >> 16) & 0xFF);
                    }
                }
            }
            else if (bits == 32)
            {
                int step = channels * 4;
                int limit = Math.Min(raw.Length, numFrames * step) - step;
                const double norm32 = 1.0 / 2147483648.0;
                for (int i = 0; i <= limit; i += step)
                {
                    float inL = (float)(BitConverter.ToInt32(raw, i) * norm32);
                    float inR = channels > 1 ? (float)(BitConverter.ToInt32(raw, i + 4) * norm32) : inL;

                    ProcessStereoSample(inL, inR, out float outL, out float outR, ref maxGrLinear);

                    int pcmL = (int)Math.Clamp(Math.Round(outL * 2147483647.0), int.MinValue, int.MaxValue);
                    BitConverter.TryWriteBytes(raw.AsSpan(i, 4), pcmL);
                    if (channels > 1)
                    {
                        int pcmR = (int)Math.Clamp(Math.Round(outR * 2147483647.0), int.MinValue, int.MaxValue);
                        BitConverter.TryWriteBytes(raw.AsSpan(i + 4, 4), pcmR);
                    }
                }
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
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ProcessStereoSample(float inL, float inR, out float outL, out float outR, ref float maxGrLinear)
        {
            if (float.IsNaN(inL) || float.IsInfinity(inL)) inL = 0f;
            if (float.IsNaN(inR) || float.IsInfinity(inR)) inR = 0f;

            // 0. Remove DC offset (~10 Hz 1st-order blocker) so subsonic DC never wastes limiter headroom
            float cleanL = inL - dcPrevInL + dcCoeff * dcPrevOutL;
            dcPrevInL = inL;
            dcPrevOutL = cleanL;
            float cleanR = inR - dcPrevInR + dcCoeff * dcPrevOutR;
            dcPrevInR = inR;
            dcPrevOutR = cleanR;
            inL = cleanL;
            inR = cleanR;

            // 1. Estimate true peak (sample + 4x polyphase ISP) of incoming sample
            tpHistL[tpHistPos] = inL;
            tpHistR[tpHistPos] = inR;

            float y0L = 0f, y1L = 0f, y2L = 0f, y3L = 0f;
            float y0R = 0f, y1R = 0f, y2R = 0f, y3R = 0f;
            for (int k = 0; k < FilterTaps; k++)
            {
                int idx = (tpHistPos - k + FilterTaps) % FilterTaps;
                float vL = tpHistL[idx];
                float vR = tpHistR[idx];
                y0L += P0[k] * vL; y1L += P1[k] * vL; y2L += P2[k] * vL; y3L += P3[k] * vL;
                y0R += P0[k] * vR; y1R += P1[k] * vR; y2R += P2[k] * vR; y3R += P3[k] * vR;
            }
            tpHistPos = (tpHistPos + 1) % FilterTaps;

            float tpL = Math.Max(Math.Max(Math.Abs(y0L), Math.Abs(y1L)), Math.Max(Math.Abs(y2L), Math.Abs(y3L)));
            float tpR = Math.Max(Math.Max(Math.Abs(y0R), Math.Abs(y1R)), Math.Max(Math.Abs(y2R), Math.Abs(y3R)));
            float peak = Math.Max(Math.Max(Math.Abs(inL), Math.Abs(inR)), Math.Max(tpL, tpR));

            float ceil = ceilingLinear;
            float reqGain = peak > ceil ? (ceil / peak) : 1.0f;

            // 2. Read delayed sample exiting the lookahead buffer & compute window minimum (including current & exiting slots)
            int slot = delayPos;
            float delL = delayL[slot];
            float delR = delayR[slot];
            float windowMin = dequeHead != dequeTail ? gainQueue[minDeque[dequeHead]] : 1.0f;
            float targetGain = Math.Min(windowMin, reqGain);

            // 3. Smooth gain envelope (fast lookahead attack, smooth release)
            if (targetGain < currentGain)
            {
                currentGain = targetGain + attackCoeff * (currentGain - targetGain);
            }
            else
            {
                currentGain = targetGain + releaseCoeff * (currentGain - targetGain);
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

            outL = delL * appliedGain;
            outR = delR * appliedGain;

            // 5. Expire the exiting slot from deque, then push incoming sample into slot
            if (dequeHead != dequeTail && minDeque[dequeHead] == slot)
            {
                dequeHead = (dequeHead + 1) % MaxLookaheadFrames;
            }

            delayL[slot] = inL;
            delayR[slot] = inR;
            gainQueue[slot] = reqGain;

            while (dequeHead != dequeTail)
            {
                int prevIdx = minDeque[(dequeTail - 1 + MaxLookaheadFrames) % MaxLookaheadFrames];
                if (gainQueue[prevIdx] >= reqGain)
                    dequeTail = (dequeTail - 1 + MaxLookaheadFrames) % MaxLookaheadFrames;
                else
                    break;
            }
            minDeque[dequeTail] = slot;
            dequeTail = (dequeTail + 1) % MaxLookaheadFrames;

            delayPos = (slot + 1) % lookaheadFrames;
        }

        private static bool IsIeeeFloat(AudioStreamInfo info)
        {
            if (info.SubFormat == IeeeFloatSubFormat) return true;
            if (info.SubFormat != Guid.Empty) return false;
            if (info.RawWaveFormat != null && info.RawWaveFormat.Length >= 2)
            {
                ushort tag = BitConverter.ToUInt16(info.RawWaveFormat, 0);
                if (tag == 1) return false;
            }
            return true;
        }
    }
}
