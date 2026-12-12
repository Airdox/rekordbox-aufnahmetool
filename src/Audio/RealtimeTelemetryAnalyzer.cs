using System;
using System.Runtime.CompilerServices;

namespace DjStudio.Core.Audio
{
    public sealed class TelemetrySnapshot
    {
        public const int FftSize = 2048;
        public const int SpectrumBandCount = 32;
        public const int VectorPointCount = 256;

        public float[] SpectrumBandsDb { get; } = new float[SpectrumBandCount];
        public float[] SpectrumPeakHoldDb { get; } = new float[SpectrumBandCount];
        public float[] VectorX { get; } = new float[VectorPointCount];
        public float[] VectorY { get; } = new float[VectorPointCount];
        public int VectorCount { get; set; }
        public float PhaseCorrelation { get; set; }
        public double MomentaryLufs { get; set; } = -70.0;
        public double ShortTermLufs { get; set; } = -70.0;
        public double IntegratedLufs { get; set; } = -70.0;
        public uint SampleRate { get; set; } = 48000;
    }

    /// <summary>
    /// Thread-safe, zero-heap-allocation audio telemetry analyzer.
    /// Fed on the WASAPI capture thread via PushBlock; computes FFT spectrum, M/S vectorscope,
    /// phase correlation, and ITU-R BS.1770-4 K-weighted LUFS on demand on the UI thread.
    /// </summary>
    public sealed class RealtimeTelemetryAnalyzer
    {
        private const int RingCapacity = 4096;
        private const int RingMask = RingCapacity - 1;
        private const int FftSize = TelemetrySnapshot.FftSize;
        private const int BandCount = TelemetrySnapshot.SpectrumBandCount;
        private const int VectorSize = TelemetrySnapshot.VectorPointCount;
        private const int LufsBinCount = 30; // 30 x 100ms = 3.0s Short-Term window
        private const int HistBins = 801;    // -70.0 to +10.0 LUFS in 0.1 LU steps
        private const float MinSpectrumDb = -60f;
        private const double MinLufs = -70.0;

        private static readonly Guid IeeeFloatSubFormat = new Guid("00000003-0000-0010-8000-00aa00389b71");

        private readonly object syncRoot = new object();

        // Audio-thread circular buffer (4096 stereo frames)
        private readonly float[] ringL = new float[RingCapacity];
        private readonly float[] ringR = new float[RingCapacity];
        private int ringWritePos;
        private int ringFilled;

        // ITU-R BS.1770-4 K-weighting biquads (Stage 1: High-shelf, Stage 2: High-pass RLB)
        private uint configuredSampleRate;
        private double hsB0, hsB1, hsB2, hsA1, hsA2;
        private double hpB0, hpB1, hpB2, hpA1, hpA2;
        private double hsZ1L, hsZ2L, hsZ1R, hsZ2R;
        private double hpZ1L, hpZ2L, hpZ1R, hpZ2R;

        // 100ms circular energy bins for Momentary (400ms) & Short-Term (3.0s)
        private readonly double[] binEnergies = new double[LufsBinCount];
        private int binWriteIdx;
        private int binsFilled;
        private double currentBinSumSq;
        private int currentBinFrames;
        private int framesPerBin = 4800; // 100ms @ 48 kHz

        // Session-wide BS.1770-4 gated loudness histogram (zero-alloc)
        private readonly double[] histSum = new double[HistBins];
        private readonly int[] histCount = new int[HistBins];

        // Pre-allocated UI-thread FFT & snapshot scratch buffers (never touched by audio thread)
        private readonly float[] snapL = new float[FftSize];
        private readonly float[] snapR = new float[FftSize];
        private readonly float[] fftWindow = new float[FftSize];
        private readonly float[] fftReal = new float[FftSize];
        private readonly float[] fftImag = new float[FftSize];
        private readonly float[] fftPower = new float[(FftSize / 2) + 1];
        private readonly int[] fftBitRev = new int[FftSize];
        private readonly float[] fftCos = new float[FftSize / 2];
        private readonly float[] fftSin = new float[FftSize / 2];
        private readonly float[] bandLowHz = new float[BandCount];
        private readonly float[] bandHighHz = new float[BandCount];
        private readonly float[] bandTiltDb = new float[BandCount];
        private readonly float[] smoothedBandsDb = new float[BandCount];
        private readonly float[] peakHoldDb = new float[BandCount];
        private readonly long[] peakHoldUntilTicks = new long[BandCount];
        private readonly double[] snapBinEnergies = new double[LufsBinCount];
        private readonly double[] snapHistSum = new double[HistBins];
        private readonly int[] snapHistCount = new int[HistBins];
        private float smoothedCorrelation;
        private bool hasCorrelationSample;
        private long lastSnapshotTicks;

        public RealtimeTelemetryAnalyzer()
        {
            InitFftTables();
            InitBandTables();
            ConfigureSampleRate(48000);
            Reset();
        }

        private void InitFftTables()
        {
            int bits = 11; // 2^11 = 2048
            for (int i = 0; i < FftSize; i++)
            {
                fftWindow[i] = 0.5f * (1f - (float)Math.Cos(2.0 * Math.PI * i / (FftSize - 1)));
                int rev = 0;
                int v = i;
                for (int b = 0; b < bits; b++)
                {
                    rev = (rev << 1) | (v & 1);
                    v >>= 1;
                }
                fftBitRev[i] = rev;
            }

            for (int i = 0; i < FftSize / 2; i++)
            {
                double angle = -2.0 * Math.PI * i / FftSize;
                fftCos[i] = (float)Math.Cos(angle);
                fftSin[i] = (float)Math.Sin(angle);
            }
        }

        private void InitBandTables()
        {
            for (int b = 0; b < BandCount; b++)
            {
                double fLow = 20.0 * Math.Pow(1000.0, b / (double)BandCount);
                double fHigh = 20.0 * Math.Pow(1000.0, (b + 1) / (double)BandCount);
                double fCenter = Math.Sqrt(fLow * fHigh);
                bandLowHz[b] = (float)fLow;
                bandHighHz[b] = (float)fHigh;
                // Constant-Q log integration adds +3.0 dB/oct; +1.5 dB/oct compensates -4.5 dB/oct pink/music tilt
                bandTiltDb[b] = (float)(1.5 * Math.Log(fCenter / 1000.0, 2.0));
                smoothedBandsDb[b] = MinSpectrumDb;
                peakHoldDb[b] = MinSpectrumDb;
            }
        }

        private void ConfigureSampleRate(uint sampleRate)
        {
            if (sampleRate == 0) sampleRate = 48000;
            configuredSampleRate = sampleRate;
            framesPerBin = Math.Max(1, (int)Math.Round(sampleRate * 0.100));

            if (sampleRate == 48000)
            {
                // Exact ITU-R BS.1770-4 coefficients @ 48 kHz
                hsB0 = 1.53512485958697;
                hsB1 = -2.69169618940638;
                hsB2 = 1.19839281085285;
                hsA1 = -1.69065929318241;
                hsA2 = 0.73248077421585;

                hpB0 = 1.0;
                hpB1 = -2.0;
                hpB2 = 1.0;
                hpA1 = -1.99004745483398;
                hpA2 = 0.99007225036621;
            }
            else
            {
                double fs = sampleRate;

                // Stage 1: High-shelf pre-filter
                const double f0Shelf = 1681.974450955533;
                const double gainDb = 3.999843853973347;
                const double qShelf = 0.7071752369554196;
                double kShelf = Math.Tan(Math.PI * f0Shelf / fs);
                double vh = Math.Pow(10.0, gainDb / 20.0);
                double vb = Math.Pow(vh, 0.4996667741545416);
                double a0Shelf = 1.0 + kShelf / qShelf + kShelf * kShelf;
                hsB0 = (vh + vb * kShelf / qShelf + kShelf * kShelf) / a0Shelf;
                hsB1 = 2.0 * (kShelf * kShelf - vh) / a0Shelf;
                hsB2 = (vh - vb * kShelf / qShelf + kShelf * kShelf) / a0Shelf;
                hsA1 = 2.0 * (kShelf * kShelf - 1.0) / a0Shelf;
                hsA2 = (1.0 - kShelf / qShelf + kShelf * kShelf) / a0Shelf;

                // Stage 2: RLB high-pass filter
                const double f0Hp = 38.13547087602444;
                const double qHp = 0.5003270373238773;
                double kHp = Math.Tan(Math.PI * f0Hp / fs);
                double a0Hp = 1.0 + kHp / qHp + kHp * kHp;
                hpB0 = 1.0 / a0Hp;
                hpB1 = -2.0 / a0Hp;
                hpB2 = 1.0 / a0Hp;
                hpA1 = 2.0 * (kHp * kHp - 1.0) / a0Hp;
                hpA2 = (1.0 - kHp / qHp + kHp * kHp) / a0Hp;
            }

            hsZ1L = hsZ2L = hsZ1R = hsZ2R = 0.0;
            hpZ1L = hpZ2L = hpZ1R = hpZ2R = 0.0;
        }

        public void Reset()
        {
            lock (syncRoot)
            {
                Array.Clear(ringL, 0, RingCapacity);
                Array.Clear(ringR, 0, RingCapacity);
                ringWritePos = 0;
                ringFilled = 0;

                hsZ1L = hsZ2L = hsZ1R = hsZ2R = 0.0;
                hpZ1L = hpZ2L = hpZ1R = hpZ2R = 0.0;

                Array.Clear(binEnergies, 0, LufsBinCount);
                binWriteIdx = 0;
                binsFilled = 0;
                currentBinSumSq = 0.0;
                currentBinFrames = 0;

                Array.Clear(histSum, 0, HistBins);
                Array.Clear(histCount, 0, HistBins);
            }

            for (int b = 0; b < BandCount; b++)
            {
                smoothedBandsDb[b] = MinSpectrumDb;
                peakHoldDb[b] = MinSpectrumDb;
                peakHoldUntilTicks[b] = 0;
            }
            smoothedCorrelation = 0f;
            hasCorrelationSample = false;
            lastSnapshotTicks = 0;
        }

        public void ResetIntegrated()
        {
            lock (syncRoot)
            {
                Array.Clear(histSum, 0, HistBins);
                Array.Clear(histCount, 0, HistBins);
                Array.Clear(binEnergies, 0, LufsBinCount);
                binWriteIdx = 0;
                binsFilled = 0;
                currentBinSumSq = 0.0;
                currentBinFrames = 0;
            }
        }

        public void PushBlock(byte[] raw, int numFrames, AudioStreamInfo info)
        {
            if (raw == null || raw.Length == 0 || info == null || numFrames <= 0) return;

            int channels = info.Channels;
            int bits = info.BitsPerSample;
            bool isFloat32 = bits == 32 && (info.SubFormat == IeeeFloatSubFormat ||
                (info.SubFormat == Guid.Empty && (info.RawWaveFormat == null || info.RawWaveFormat.Length < 2 || BitConverter.ToUInt16(info.RawWaveFormat, 0) != 1)));

            lock (syncRoot)
            {
                if (info.SampleRate > 0 && info.SampleRate != configuredSampleRate)
                {
                    ConfigureSampleRate(info.SampleRate);
                }

                if (bits == 32 && isFloat32)
                {
                    int step = channels * 4;
                    int limit = Math.Min(raw.Length, numFrames * step) - step;
                    for (int i = 0; i <= limit; i += step)
                    {
                        float sL = BitConverter.ToSingle(raw, i);
                        float sR = channels > 1 ? BitConverter.ToSingle(raw, i + 4) : sL;
                        PushSampleLocked(sL, sR);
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
                        PushSampleLocked(sL, sR);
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
                        PushSampleLocked(sL, sR);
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
                        PushSampleLocked(sL, sR);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void PushSampleLocked(float sL, float sR)
        {
            if (!float.IsFinite(sL)) sL = 0f;
            if (!float.IsFinite(sR)) sR = 0f;

            ringL[ringWritePos] = sL;
            ringR[ringWritePos] = sR;
            ringWritePos = (ringWritePos + 1) & RingMask;
            if (ringFilled < RingCapacity) ringFilled++;

            // ITU-R BS.1770-4 K-Weighting (Direct Form II Transposed biquads)
            double y1L = hsB0 * sL + hsZ1L;
            hsZ1L = hsB1 * sL - hsA1 * y1L + hsZ2L;
            hsZ2L = hsB2 * sL - hsA2 * y1L;

            double kL = hpB0 * y1L + hpZ1L;
            hpZ1L = hpB1 * y1L - hpA1 * kL + hpZ2L;
            hpZ2L = hpB2 * y1L - hpA2 * kL;

            double y1R = hsB0 * sR + hsZ1R;
            hsZ1R = hsB1 * sR - hsA1 * y1R + hsZ2R;
            hsZ2R = hsB2 * sR - hsA2 * y1R;

            double kR = hpB0 * y1R + hpZ1R;
            hpZ1R = hpB1 * y1R - hpA1 * kR + hpZ2R;
            hpZ2R = hpB2 * y1R - hpA2 * kR;

            currentBinSumSq += kL * kL + kR * kR;
            currentBinFrames++;

            if (currentBinFrames >= framesPerBin)
            {
                double meanSq = currentBinSumSq / currentBinFrames;
                binEnergies[binWriteIdx] = meanSq;
                binWriteIdx = (binWriteIdx + 1) % LufsBinCount;
                if (binsFilled < LufsBinCount) binsFilled++;

                if (binsFilled >= 4)
                {
                    double sum400 = 0.0;
                    for (int k = 1; k <= 4; k++)
                    {
                        int idx = (binWriteIdx - k + LufsBinCount) % LufsBinCount;
                        sum400 += binEnergies[idx];
                    }
                    double z400 = sum400 * 0.25;
                    if (z400 > 1e-12)
                    {
                        double lufs400 = -0.691 + 10.0 * Math.Log10(z400);
                        if (lufs400 >= MinLufs)
                        {
                            int hBin = Math.Clamp((int)Math.Floor((lufs400 - MinLufs) * 10.0), 0, HistBins - 1);
                            histSum[hBin] += z400;
                            histCount[hBin]++;
                        }
                    }
                }

                currentBinSumSq = 0.0;
                currentBinFrames = 0;
            }
        }

        public void ComputeSnapshot(TelemetrySnapshot target)
        {
            if (target == null) return;

            int availableFrames;
            uint sampleRate;
            int snapBinsFilled;
            int snapBinWriteIdx;
            double snapCurBinSumSq;
            int snapCurBinFrames;

            lock (syncRoot)
            {
                availableFrames = ringFilled;
                sampleRate = configuredSampleRate;
                int count = Math.Min(FftSize, availableFrames);
                if (count > 0)
                {
                    int startPos = (ringWritePos - count) & RingMask;
                    int leadZeros = FftSize - count;
                    if (leadZeros > 0)
                    {
                        Array.Clear(snapL, 0, leadZeros);
                        Array.Clear(snapR, 0, leadZeros);
                    }
                    for (int i = 0; i < count; i++)
                    {
                        int idx = (startPos + i) & RingMask;
                        snapL[leadZeros + i] = ringL[idx];
                        snapR[leadZeros + i] = ringR[idx];
                    }
                }
                else
                {
                    Array.Clear(snapL, 0, FftSize);
                    Array.Clear(snapR, 0, FftSize);
                }

                snapBinsFilled = binsFilled;
                snapBinWriteIdx = binWriteIdx;
                snapCurBinSumSq = currentBinSumSq;
                snapCurBinFrames = currentBinFrames;
                Array.Copy(binEnergies, snapBinEnergies, LufsBinCount);
                Array.Copy(histSum, snapHistSum, HistBins);
                Array.Copy(histCount, snapHistCount, HistBins);
            }

            target.SampleRate = sampleRate;

            long now = Environment.TickCount64;
            float dt = lastSnapshotTicks > 0 ? Math.Clamp((now - lastSnapshotTicks) / 1000f, 0.005f, 0.25f) : 0.016f;
            lastSnapshotTicks = now;

            ComputeSpectrum(target, availableFrames, sampleRate, now, dt);
            ComputeVectorscopeAndCorrelation(target, availableFrames, dt);
            ComputeLufs(target, snapBinsFilled, snapBinWriteIdx, snapCurBinSumSq, snapCurBinFrames);
        }

        private void ComputeSpectrum(TelemetrySnapshot target, int availableFrames, uint sampleRate, long now, float dt)
        {
            if (availableFrames == 0)
            {
                float decayDb = 24f * dt;
                float peakDecayDb = 18f * dt;
                for (int b = 0; b < BandCount; b++)
                {
                    smoothedBandsDb[b] = Math.Max(MinSpectrumDb, smoothedBandsDb[b] - decayDb);
                    if (now >= peakHoldUntilTicks[b])
                    {
                        peakHoldDb[b] = Math.Max(smoothedBandsDb[b], peakHoldDb[b] - peakDecayDb);
                    }
                    target.SpectrumBandsDb[b] = smoothedBandsDb[b];
                    target.SpectrumPeakHoldDb[b] = peakHoldDb[b];
                }
                return;
            }

            // Prepare bit-reversed windowed mono samples
            for (int i = 0; i < FftSize; i++)
            {
                float mono = 0.5f * (snapL[i] + snapR[i]) * fftWindow[i];
                int rev = fftBitRev[i];
                fftReal[rev] = mono;
                fftImag[rev] = 0f;
            }

            // Iterative in-place Radix-2 Cooley-Tukey FFT
            for (int size = 2; size <= FftSize; size <<= 1)
            {
                int half = size >> 1;
                int step = FftSize / size;
                for (int i = 0; i < FftSize; i += size)
                {
                    int tableIdx = 0;
                    for (int j = 0; j < half; j++)
                    {
                        float cos = fftCos[tableIdx];
                        float sin = fftSin[tableIdx];
                        tableIdx += step;

                        int even = i + j;
                        int odd = even + half;

                        float oRe = fftReal[odd];
                        float oIm = fftImag[odd];
                        float tRe = oRe * cos - oIm * sin;
                        float tIm = oRe * sin + oIm * cos;

                        float eRe = fftReal[even];
                        float eIm = fftImag[even];
                        fftReal[odd] = eRe - tRe;
                        fftImag[odd] = eIm - tIm;
                        fftReal[even] = eRe + tRe;
                        fftImag[even] = eIm + tIm;
                    }
                }
            }

            const float powerScaleSum = 16f / (1.5f * FftSize * FftSize);
            const float powerScaleInterp = 16f / (FftSize * FftSize);
            int halfBins = FftSize / 2;
            for (int k = 0; k <= halfBins; k++)
            {
                float re = fftReal[k];
                float im = fftImag[k];
                fftPower[k] = re * re + im * im;
            }

            double binHz = sampleRate / (double)FftSize;
            float releaseFactor = (float)Math.Exp(-dt / 0.085);
            float peakDecay = 18f * dt;

            for (int b = 0; b < BandCount; b++)
            {
                double bLow = bandLowHz[b] / binHz;
                double bHigh = bandHighHz[b] / binHz;
                double bandPower;

                if (bHigh - bLow < 1.0)
                {
                    double bCenter = 0.5 * (bLow + bHigh);
                    int idx0 = Math.Clamp((int)Math.Floor(bCenter), 1, halfBins - 1);
                    double frac = Math.Clamp(bCenter - idx0, 0.0, 1.0);
                    double rawPow = fftPower[idx0] * (1.0 - frac) + fftPower[idx0 + 1] * frac;
                    bandPower = rawPow * powerScaleInterp;
                }
                else
                {
                    int startBin = Math.Clamp((int)Math.Floor(bLow), 1, halfBins);
                    int endBin = Math.Clamp((int)Math.Ceiling(bHigh), startBin, halfBins);
                    double sumPow = 0.0;
                    for (int k = startBin; k <= endBin; k++)
                    {
                        double lo = Math.Max(bLow, k - 0.5);
                        double hi = Math.Min(bHigh, k + 0.5);
                        double weight = hi > lo ? (hi - lo) : 0.0;
                        sumPow += fftPower[k] * weight;
                    }
                    bandPower = sumPow * powerScaleSum;
                }

                float db = bandPower > 1e-12
                    ? (float)(10.0 * Math.Log10(bandPower)) + bandTiltDb[b]
                    : MinSpectrumDb;
                db = Math.Clamp(db, MinSpectrumDb, 0f);

                // Smooth attack/release in linear-feel dB space
                float prev = smoothedBandsDb[b];
                if (db >= prev)
                {
                    smoothedBandsDb[b] = prev + 0.65f * (db - prev);
                }
                else
                {
                    smoothedBandsDb[b] = db + releaseFactor * (prev - db);
                }
                smoothedBandsDb[b] = Math.Clamp(smoothedBandsDb[b], MinSpectrumDb, 0f);

                if (smoothedBandsDb[b] >= peakHoldDb[b])
                {
                    peakHoldDb[b] = smoothedBandsDb[b];
                    peakHoldUntilTicks[b] = now + 750;
                }
                else if (now >= peakHoldUntilTicks[b])
                {
                    peakHoldDb[b] = Math.Max(smoothedBandsDb[b], peakHoldDb[b] - peakDecay);
                }

                target.SpectrumBandsDb[b] = smoothedBandsDb[b];
                target.SpectrumPeakHoldDb[b] = peakHoldDb[b];
            }
        }

        private void ComputeVectorscopeAndCorrelation(TelemetrySnapshot target, int availableFrames, float dt)
        {
            int vecCount = Math.Min(VectorSize, availableFrames);
            target.VectorCount = vecCount;

            if (vecCount > 0)
            {
                int vecStart = FftSize - vecCount;
                const float invSqrt2 = 0.70710678f;
                for (int i = 0; i < vecCount; i++)
                {
                    float l = snapL[vecStart + i];
                    float r = snapR[vecStart + i];
                    target.VectorX[i] = (l - r) * invSqrt2;
                    target.VectorY[i] = (l + r) * invSqrt2;
                }
            }

            // Pearson correlation across available samples (up to 2048 frames)
            int corrCount = Math.Min(FftSize, availableFrames);
            float corr = 0f;
            if (corrCount > 1)
            {
                int start = FftSize - corrCount;
                double sumL = 0.0, sumR = 0.0;
                for (int i = start; i < FftSize; i++)
                {
                    sumL += snapL[i];
                    sumR += snapR[i];
                }
                double meanL = sumL / corrCount;
                double meanR = sumR / corrCount;

                double cov = 0.0, varL = 0.0, varR = 0.0;
                for (int i = start; i < FftSize; i++)
                {
                    double dl = snapL[i] - meanL;
                    double dr = snapR[i] - meanR;
                    cov += dl * dr;
                    varL += dl * dl;
                    varR += dr * dr;
                }

                double denom = Math.Sqrt(varL * varR);
                if (denom > 1e-10)
                {
                    corr = (float)Math.Clamp(cov / denom, -1.0, 1.0);
                    if (!hasCorrelationSample)
                    {
                        hasCorrelationSample = true;
                        smoothedCorrelation = corr;
                        target.PhaseCorrelation = smoothedCorrelation;
                        return;
                    }
                }
            }

            float corrAlpha = 1f - (float)Math.Exp(-dt / 0.10);
            smoothedCorrelation = Math.Clamp(smoothedCorrelation + corrAlpha * (corr - smoothedCorrelation), -1f, 1f);
            target.PhaseCorrelation = smoothedCorrelation;
        }

        private void ComputeLufs(TelemetrySnapshot target, int snapBinsFilled, int snapBinWriteIdx,
            double snapCurBinSumSq, int snapCurBinFrames)
        {
            // 1. Momentary (400ms = 4 bins)
            double momentaryMean = 0.0;
            if (snapBinsFilled > 0)
            {
                int mBins = Math.Min(4, snapBinsFilled);
                double sum = 0.0;
                for (int k = 1; k <= mBins; k++)
                {
                    int idx = (snapBinWriteIdx - k + LufsBinCount) % LufsBinCount;
                    sum += snapBinEnergies[idx];
                }
                momentaryMean = sum / mBins;
            }
            else if (snapCurBinFrames > 0)
            {
                momentaryMean = snapCurBinSumSq / snapCurBinFrames;
            }
            target.MomentaryLufs = EnergyToLufs(momentaryMean);

            // 2. Short-Term (3.0s = 30 bins)
            double shortTermMean = 0.0;
            if (snapBinsFilled > 0)
            {
                int sBins = Math.Min(LufsBinCount, snapBinsFilled);
                double sum = 0.0;
                for (int k = 1; k <= sBins; k++)
                {
                    int idx = (snapBinWriteIdx - k + LufsBinCount) % LufsBinCount;
                    sum += snapBinEnergies[idx];
                }
                shortTermMean = sum / sBins;
            }
            else if (snapCurBinFrames > 0)
            {
                shortTermMean = snapCurBinSumSq / snapCurBinFrames;
            }
            target.ShortTermLufs = EnergyToLufs(shortTermMean);

            // 3. Integrated (ITU-R BS.1770-4 two-stage gated loudness)
            double absSum = 0.0;
            int absCount = 0;
            for (int i = 0; i < HistBins; i++)
            {
                int c = snapHistCount[i];
                if (c > 0)
                {
                    absSum += snapHistSum[i];
                    absCount += c;
                }
            }

            if (absCount == 0 || absSum <= 1e-12)
            {
                target.IntegratedLufs = MinLufs;
                return;
            }

            double absMean = absSum / absCount;
            double relThresholdLufs = -0.691 + 10.0 * Math.Log10(absMean) - 10.0;
            double relThresholdEnergy = Math.Pow(10.0, (relThresholdLufs + 0.691) / 10.0);

            double gatedSum = 0.0;
            int gatedCount = 0;
            int startHistIdx = Math.Clamp((int)Math.Floor((relThresholdLufs - MinLufs) * 10.0), 0, HistBins - 1);
            for (int i = startHistIdx; i < HistBins; i++)
            {
                int c = snapHistCount[i];
                if (c <= 0) continue;
                double binMean = snapHistSum[i] / c;
                if (binMean >= relThresholdEnergy)
                {
                    gatedSum += snapHistSum[i];
                    gatedCount += c;
                }
            }

            if (gatedCount == 0 || gatedSum <= 1e-12)
            {
                target.IntegratedLufs = MinLufs;
                return;
            }

            target.IntegratedLufs = EnergyToLufs(gatedSum / gatedCount);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double EnergyToLufs(double meanSq)
        {
            if (meanSq <= 1e-12) return MinLufs;
            double lufs = -0.691 + 10.0 * Math.Log10(meanSq);
            return Math.Clamp(lufs, MinLufs, 6.0);
        }
    }
}
