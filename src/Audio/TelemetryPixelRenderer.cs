using System;
using System.Runtime.CompilerServices;

namespace DjStudio.Core.Audio
{
    /// <summary>
    /// Pure C# BGRA32 software pixel renderer for real-time studio telemetry:
    /// 3-band spectral waveform + limiter GR ribbon, 32-band FFT spectrum,
    /// phosphor-persistence M/S vectorscope, and segmented LED studio meters.
    /// Zero WPF dependencies and zero heap allocations per frame.
    /// </summary>
    public static class TelemetryPixelRenderer
    {
        private static int BgR = 11;
        private static int BgG = 15;
        private static int BgB = 23;
        private static int BgColor = PackBgra(11, 15, 23);
        private static int GridColor = PackBgra(23, 32, 48);
        private static int GridCenterColor = PackBgra(30, 42, 62);
        private static int UnlitLedColor = PackBgra(19, 27, 41);

        public static void SetThemePalette(byte bgR, byte bgG, byte bgB, byte gridR, byte gridG, byte gridB)
        {
            BgR = bgR;
            BgG = bgG;
            BgB = bgB;
            BgColor = PackBgra(bgR, bgG, bgB);
            GridColor = PackBgra(gridR, gridG, gridB);
            GridCenterColor = PackBgra((byte)Math.Min(255, gridR + 8), (byte)Math.Min(255, gridG + 10), (byte)Math.Min(255, gridB + 14));
            UnlitLedColor = PackBgra((byte)Math.Min(255, bgR + 8), (byte)Math.Min(255, bgG + 12), (byte)Math.Min(255, bgB + 18));
        }
        private static readonly int LedRed = PackBgra(239, 68, 68);
        private static readonly int LedAmber = PackBgra(245, 158, 11);
        private static readonly int LedTeal = PackBgra(16, 217, 168);
        private static readonly int AmberLit = PackBgra(245, 158, 11);
        private static readonly int AmberHot = PackBgra(251, 191, 36);
        private static readonly int PinLineColor = PackBgra(148, 163, 184);
        private static readonly int PinHeadColor = PackBgra(34, 211, 238);
        private static readonly int ClipTipColor = PackBgra(255, 59, 92);
        private static readonly int RibbonColor = PackBgra(245, 158, 11);
        private static readonly int RefLineColor = PackBgra(100, 116, 139);

        private const int PowLutSize = 2048;
        private static readonly float[] Pow072Lut = BuildPow072Lut();
        private static readonly int[] SpectrogramLut = BuildSpectrogramLut();
        private static readonly float Off6Norm = MathF.Pow(0.5f, 0.72f);
        private static readonly float Off12Norm = MathF.Pow(0.25f, 0.72f);

        private enum WaveformVisualMode
        {
            ThreeBandRgb,
            SplitLeftRight,
            DynamicsCrest
        }

        private static readonly byte[] Spec32R;
        private static readonly byte[] Spec32G;
        private static readonly byte[] Spec32B;

        private sealed class VectorReticle
        {
            public readonly int Width;
            public readonly int Height;
            public readonly int[] Indices;
            public readonly byte[] R;
            public readonly byte[] G;
            public readonly byte[] B;

            public VectorReticle(int width, int height, int[] indices, byte[] r, byte[] g, byte[] b)
            {
                Width = width;
                Height = height;
                Indices = indices;
                R = r;
                G = g;
                B = b;
            }
        }

        private static volatile VectorReticle cachedReticle;
        private static readonly object reticleLock = new object();

        static TelemetryPixelRenderer()
        {
            const int defaultBands = TelemetrySnapshot.SpectrumBandCount;
            Spec32R = new byte[defaultBands];
            Spec32G = new byte[defaultBands];
            Spec32B = new byte[defaultBands];
            for (int b = 0; b < defaultBands; b++)
            {
                float t = defaultBands > 1 ? b / (float)(defaultBands - 1) : 0f;
                GetSpectrumColor(t, out Spec32R[b], out Spec32G[b], out Spec32B[b]);
            }
        }

        private static int[] BuildSpectrogramLut()
        {
            // 256-step cyber-thermal palette: #0B0F17 -> Indigo -> Cyan -> Emerald -> Amber -> Bright Gold
            var lut = new int[256];
            for (int i = 0; i < 256; i++)
            {
                float t = i / 255f;
                byte r, g, b;
                if (t < 0.22f)
                {
                    float u = t / 0.22f;
                    r = (byte)(11 + u * (38 - 11));
                    g = (byte)(15 + u * (28 - 15));
                    b = (byte)(23 + u * (96 - 23));
                }
                else if (t < 0.50f)
                {
                    float u = (t - 0.22f) / 0.28f;
                    r = (byte)(38 + u * (14 - 38));
                    g = (byte)(28 + u * (165 - 28));
                    b = (byte)(96 + u * (215 - 96));
                }
                else if (t < 0.75f)
                {
                    float u = (t - 0.50f) / 0.25f;
                    r = (byte)(14 + u * (16 - 14));
                    g = (byte)(165 + u * (217 - 165));
                    b = (byte)(215 + u * (140 - 215));
                }
                else
                {
                    float u = (t - 0.75f) / 0.25f;
                    r = (byte)(16 + u * (253 - 16));
                    g = (byte)(217 + u * (224 - 217));
                    b = (byte)(140 + u * (95 - 140));
                }
                lut[i] = PackBgra(r, g, b);
            }
            return lut;
        }

        private static float[] BuildPow072Lut()
        {
            var lut = new float[PowLutSize + 1];
            for (int i = 0; i <= PowLutSize; i++)
            {
                lut[i] = MathF.Pow(i / (float)PowLutSize, 0.72f);
            }
            return lut;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float FastPow072(float amp)
        {
            if (amp <= 0f) return 0f;
            if (amp >= 1f) return 1f;
            float scaled = amp * PowLutSize;
            int idx = (int)scaled;
            float frac = scaled - idx;
            float v0 = Pow072Lut[idx];
            return v0 + (Pow072Lut[idx + 1] - v0) * frac;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int PackBgra(byte r, byte g, byte b, byte a = 255)
        {
            return unchecked((a << 24) | (r << 16) | (g << 8) | b);
        }

        public static void RenderWaveform3Band(
            WaveformBucket[] buckets,
            int totalSlices,
            double windowSeconds,
            double totalDurationSeconds,
            double[] trackMarkerSeconds,
            int[] pixels,
            int width,
            int height)
        {
            RenderWaveformCore(buckets, totalSlices, windowSeconds, totalDurationSeconds, trackMarkerSeconds,
                pixels, width, height, WaveformVisualMode.ThreeBandRgb);
        }

        public static void RenderWaveformSplitLR(
            WaveformBucket[] buckets,
            int totalSlices,
            double windowSeconds,
            double totalDurationSeconds,
            double[] trackMarkerSeconds,
            int[] pixels,
            int width,
            int height)
        {
            RenderWaveformCore(buckets, totalSlices, windowSeconds, totalDurationSeconds, trackMarkerSeconds,
                pixels, width, height, WaveformVisualMode.SplitLeftRight);
        }

        public static void RenderWaveformDynamics(
            WaveformBucket[] buckets,
            int totalSlices,
            double windowSeconds,
            double totalDurationSeconds,
            double[] trackMarkerSeconds,
            int[] pixels,
            int width,
            int height)
        {
            RenderWaveformCore(buckets, totalSlices, windowSeconds, totalDurationSeconds, trackMarkerSeconds,
                pixels, width, height, WaveformVisualMode.DynamicsCrest);
        }

        private static void RenderWaveformCore(
            WaveformBucket[] buckets,
            int totalSlices,
            double windowSeconds,
            double totalDurationSeconds,
            double[] trackMarkerSeconds,
            int[] pixels,
            int width,
            int height,
            WaveformVisualMode mode)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;

            Array.Fill(pixels, BgColor, 0, width * height);

            float cy = height * 0.5f;
            float maxHalf = Math.Max(4f, height * 0.44f);

            int yCenter = (int)Math.Round(cy);
            int yTop0 = Math.Clamp((int)Math.Round(cy - maxHalf), 0, height - 1);
            int yBot0 = Math.Clamp((int)Math.Round(cy + maxHalf), 0, height - 1);
            float off6 = Off6Norm * maxHalf;
            float off12 = Off12Norm * maxHalf;
            int yTop6 = Math.Clamp((int)Math.Round(cy - off6), 0, height - 1);
            int yBot6 = Math.Clamp((int)Math.Round(cy + off6), 0, height - 1);
            int yTop12 = Math.Clamp((int)Math.Round(cy - off12), 0, height - 1);
            int yBot12 = Math.Clamp((int)Math.Round(cy + off12), 0, height - 1);

            DrawHLine(pixels, width, height, yTop0, GridColor);
            DrawHLine(pixels, width, height, yBot0, GridColor);
            DrawHLine(pixels, width, height, yTop6, GridColor);
            DrawHLine(pixels, width, height, yBot6, GridColor);
            DrawHLine(pixels, width, height, yTop12, GridColor);
            DrawHLine(pixels, width, height, yBot12, GridColor);
            DrawHLine(pixels, width, height, yCenter, GridCenterColor);

            // Vertical time grid lines
            double effectiveDuration = totalDurationSeconds > 0.0 ? totalDurationSeconds : totalSlices * 0.020;
            double tSpan = windowSeconds > 0.0 ? windowSeconds : Math.Max(1.0, effectiveDuration);
            double tStart = windowSeconds > 0.0 ? effectiveDuration - windowSeconds : 0.0;
            double gridStepSec = ChooseTimeGridStep(tSpan);
            if (gridStepSec > 0.0)
            {
                double firstTick = Math.Ceiling(tStart / gridStepSec) * gridStepSec;
                for (double t = firstTick; t < tStart + tSpan; t += gridStepSec)
                {
                    int gx = (int)Math.Round(((t - tStart) / tSpan) * (width - 1));
                    if (gx > 0 && gx < width - 1)
                    {
                        DrawVLine(pixels, width, height, gx, 0, height - 1, GridColor);
                    }
                }
            }

            // Waveform columns + Limiter GR ceiling ribbon
            int prevGrY = -1;
            float maxRibbonDepth = Math.Max(4f, height * 0.28f);
            int bucketCount = buckets != null ? buckets.Length : 0;

            if (bucketCount > 0)
            {
                for (int x = 0; x < width; x++)
                {
                    int bIdx = (int)((long)x * bucketCount / width);
                    if (bIdx >= bucketCount) bIdx = bucketCount - 1;
                    WaveformBucket b = buckets[bIdx];

                    if (mode == WaveformVisualMode.SplitLeftRight)
                    {
                        float ampL = Math.Clamp(Math.Max(Math.Abs(b.MinL), Math.Abs(b.MaxL)), 0f, 1f);
                        float ampR = Math.Clamp(Math.Max(Math.Abs(b.MinR), Math.Abs(b.MaxR)), 0f, 1f);
                        float rmsL = Math.Clamp(b.RmsL, 0f, ampL);
                        float rmsR = Math.Clamp(b.RmsR, 0f, ampR);

                        int hL = (int)Math.Round(FastPow072(ampL) * maxHalf);
                        int rL = (int)Math.Round(FastPow072(rmsL) * maxHalf);
                        int hR = (int)Math.Round(FastPow072(ampR) * maxHalf);
                        int rR = (int)Math.Round(FastPow072(rmsR) * maxHalf);

                        int outerL = b.HasClipped ? ClipTipColor : PackBgra(14, 116, 144);
                        int innerL = b.HasClipped ? ClipTipColor : PackBgra(34, 211, 238);
                        int yLTop = Math.Clamp(yCenter - hL, 0, yCenter);
                        int yLRms = Math.Clamp(yCenter - rL, 0, yCenter);
                        for (int y = yLTop; y < yLRms; y++) pixels[y * width + x] = outerL;
                        for (int y = yLRms; y < yCenter; y++) pixels[y * width + x] = innerL;

                        int outerR = b.HasClipped ? ClipTipColor : PackBgra(6, 95, 70);
                        int innerR = b.HasClipped ? ClipTipColor : PackBgra(16, 217, 168);
                        int yRBot = Math.Clamp(yCenter + hR, yCenter, height - 1);
                        int yRRms = Math.Clamp(yCenter + rR, yCenter, height - 1);
                        for (int y = yCenter + 1; y <= yRRms; y++) pixels[y * width + x] = innerR;
                        for (int y = yRRms + 1; y <= yRBot; y++) pixels[y * width + x] = outerR;
                    }
                    else
                    {
                        float baseR, baseG, baseB;
                        if (mode == WaveformVisualMode.DynamicsCrest)
                        {
                            // Violet/amber peak crest halo over bright cyan-teal RMS core
                            baseR = 139f; baseG = 92f; baseB = 246f;
                        }
                        else
                        {
                            // 3-band energy color blending: Low (crimson/orange), Mid (emerald/teal), High (sky/violet)
                            float wLow = b.LowEnergy * 1.15f;
                            float wMid = b.MidEnergy * 1.30f;
                            float wHigh = b.HighEnergy * 1.60f;
                            float wSum = wLow + wMid + wHigh;

                            if (wSum > 1e-5f)
                            {
                                float inv = 1f / wSum;
                                float nl = wLow * inv;
                                float nm = wMid * inv;
                                float nh = wHigh * inv;
                                baseR = nl * 255f + nm * 16f + nh * 120f;
                                baseG = nl * 72f + nm * 232f + nh * 168f;
                                baseB = nl * 82f + nm * 184f + nh * 255f;
                            }
                            else
                            {
                                baseR = 20f; baseG = 184f; baseB = 166f;
                            }
                        }

                        if (b.HasClipped)
                        {
                            baseR = 255f; baseG = 46f; baseB = 76f;
                        }

                        float peakAmp = Math.Max(Math.Max(Math.Abs(b.MinL), Math.Abs(b.MaxL)),
                                                 Math.Max(Math.Abs(b.MinR), Math.Abs(b.MaxR)));
                        if (mode == WaveformVisualMode.DynamicsCrest)
                        {
                            peakAmp = Math.Max(peakAmp, Math.Max(b.PeakL, b.PeakR));
                        }
                        if (peakAmp > 1f) peakAmp = 1f;
                        float rmsAmp = Math.Clamp(Math.Max(b.RmsL, b.RmsR), 0f, peakAmp);

                        float peakH = FastPow072(peakAmp) * maxHalf;
                        float rmsH = FastPow072(rmsAmp) * maxHalf;

                        if (peakH >= 0.5f)
                        {
                            int yPTop = Math.Clamp((int)Math.Floor(cy - peakH), 0, height - 1);
                            int yPBot = Math.Clamp((int)Math.Ceiling(cy + peakH), 0, height - 1);
                            int yRTop = Math.Clamp((int)Math.Floor(cy - rmsH), 0, height - 1);
                            int yRBot = Math.Clamp((int)Math.Ceiling(cy + rmsH), 0, height - 1);

                            int outerColor = PackBgra(
                                ClampByte(baseR * 0.68f),
                                ClampByte(baseG * 0.68f),
                                ClampByte(baseB * 0.68f));

                            int innerColor = mode == WaveformVisualMode.DynamicsCrest && !b.HasClipped
                                ? PackBgra(34, 211, 238)
                                : PackBgra(ClampByte(baseR + 28f), ClampByte(baseG + 28f), ClampByte(baseB + 28f));

                            for (int y = yPTop; y < yRTop; y++) pixels[y * width + x] = outerColor;
                            int rmsEnd = Math.Min(yPBot, yRBot);
                            for (int y = Math.Max(yPTop, yRTop); y <= rmsEnd; y++) pixels[y * width + x] = innerColor;
                            for (int y = rmsEnd + 1; y <= yPBot; y++) pixels[y * width + x] = outerColor;

                            if (b.HasClipped)
                            {
                                pixels[yPTop * width + x] = ClipTipColor;
                                pixels[yPBot * width + x] = ClipTipColor;
                            }
                        }
                    }

                    // Limiter Gain-Reduction ceiling ribbon dipping from top border (0..12 dB)
                    if (b.GainReductionDb > 0.05f)
                    {
                        float grNorm = Math.Clamp(b.GainReductionDb / 12f, 0f, 1f);
                        int grY = Math.Clamp(Math.Max(1, (int)Math.Round(grNorm * maxRibbonDepth)), 1, height - 1);
                        for (int y = 0; y < grY; y++)
                        {
                            int idx = y * width + x;
                            pixels[idx] = AlphaBlend(pixels[idx], 245, 158, 11, 0.24f);
                        }
                        int lineStart = prevGrY >= 0 ? Math.Min(prevGrY, grY) : grY;
                        int lineEnd = prevGrY >= 0 ? Math.Max(prevGrY, grY) : grY;
                        for (int y = lineStart; y <= lineEnd; y++)
                        {
                            pixels[y * width + x] = RibbonColor;
                        }
                        if (grY + 1 < height)
                        {
                            int idx = (grY + 1) * width + x;
                            pixels[idx] = AlphaBlend(pixels[idx], 245, 158, 11, 0.55f);
                        }
                        prevGrY = grY;
                    }
                    else
                    {
                        pixels[x] = AlphaBlend(pixels[x], 245, 158, 11, 0.22f);
                        prevGrY = 0;
                    }
                }
            }

            // Vertical track transition pins for trackMarkerSeconds inside visible window
            if (trackMarkerSeconds != null && trackMarkerSeconds.Length > 0 && tSpan > 0.0)
            {
                for (int m = 0; m < trackMarkerSeconds.Length; m++)
                {
                    double tm = trackMarkerSeconds[m];
                    if (tm < tStart || tm > tStart + tSpan) continue;
                    int mx = (int)Math.Round(((tm - tStart) / tSpan) * (width - 1));
                    if (mx < 0 || mx >= width) continue;

                    for (int y = 0; y < height; y++)
                    {
                        if ((y & 3) < 2)
                        {
                            int idx = y * width + mx;
                            pixels[idx] = AlphaBlend(pixels[idx], 148, 163, 184, 0.80f);
                        }
                    }

                    // Pin cap at top
                    for (int dy = 0; dy < 5 && dy < height; dy++)
                    {
                        int halfW = Math.Max(0, 2 - (dy / 2));
                        for (int dx = -halfW; dx <= halfW; dx++)
                        {
                            int px = mx + dx;
                            if (px >= 0 && px < width)
                            {
                                pixels[dy * width + px] = dy == 0 ? PinLineColor : PinHeadColor;
                            }
                        }
                    }
                }
            }

            // Crisp glowing cyan "JETZT" playhead near right edge
            int playheadX = Math.Max(0, width - 3);
            for (int dx = -3; dx <= 2; dx++)
            {
                int px = playheadX + dx;
                if (px < 0 || px >= width) continue;
                float alpha = dx == 0 ? 1.0f : (Math.Abs(dx) == 1 ? 0.55f : 0.18f);
                for (int y = 0; y < height; y++)
                {
                    int idx = y * width + px;
                    pixels[idx] = AlphaBlend(pixels[idx], 34, 211, 238, alpha);
                }
            }
        }

        public static void RenderFftSpectrum(
            float[] bandsDb,
            float[] peakHoldDb,
            int[] pixels,
            int width,
            int height)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;

            Array.Fill(pixels, BgColor, 0, width * height);

            // Subtle horizontal dB grid (0, -12, -24, -36, -48, -60 dB)
            for (int db = 0; db >= -60; db -= 12)
            {
                float norm = (db + 60f) / 60f;
                int gy = Math.Clamp((int)Math.Round((1f - norm) * (height - 1)), 0, height - 1);
                DrawHLine(pixels, width, height, gy, db == 0 ? GridCenterColor : GridColor);
            }

            // Subtle vertical band group dividers
            for (int i = 1; i < 8; i++)
            {
                int gx = (int)Math.Round(width * (i / 8.0));
                if (gx > 0 && gx < width - 1)
                {
                    DrawVLine(pixels, width, height, gx, 0, height - 1, GridColor);
                }
            }

            if (bandsDb == null || bandsDb.Length == 0) return;
            int bandCount = bandsDb.Length;
            float slotWidth = width / (float)bandCount;
            int gap = slotWidth >= 6f ? 2 : (slotWidth >= 3f ? 1 : 0);
            bool useLut = bandCount == Spec32R.Length;

            for (int b = 0; b < bandCount; b++)
            {
                int x0 = (int)Math.Floor(b * slotWidth);
                int x1 = (int)Math.Floor((b + 1) * slotWidth) - gap;
                if (x1 <= x0) x1 = x0 + 1;
                x0 = Math.Clamp(x0, 0, width - 1);
                x1 = Math.Clamp(x1, x0 + 1, width);
                int barW = x1 - x0;

                byte colR, colG, colB;
                if (useLut)
                {
                    colR = Spec32R[b];
                    colG = Spec32G[b];
                    colB = Spec32B[b];
                }
                else
                {
                    float tBand = bandCount > 1 ? b / (float)(bandCount - 1) : 0f;
                    GetSpectrumColor(tBand, out colR, out colG, out colB);
                }

                float db = Math.Clamp(bandsDb[b], -60f, 0f);
                float level = (db + 60f) / 60f;
                int barTop = Math.Clamp((int)Math.Round((1f - level) * (height - 1)), 0, height - 1);

                if (level > 0.005f)
                {
                    int barSpan = Math.Max(1, height - barTop);
                    float vertStep = 0.45f / barSpan;
                    float vert = 1f;
                    for (int y = barTop; y < height; y++, vert -= vertStep)
                    {
                        int barColor = PackBgra(
                            ClampByte(colR * vert),
                            ClampByte(colG * vert),
                            ClampByte(colB * vert));
                        Array.Fill(pixels, barColor, y * width + x0, barW);
                    }

                    // Bright top bar edge
                    int topEdgeColor = PackBgra(
                        ClampByte(colR + 40f),
                        ClampByte(colG + 40f),
                        ClampByte(colB + 40f));
                    Array.Fill(pixels, topEdgeColor, barTop * width + x0, barW);
                }

                // Floating peak-hold cap
                if (peakHoldDb != null && b < peakHoldDb.Length)
                {
                    float pDb = Math.Clamp(peakHoldDb[b], -60f, 0f);
                    float pLevel = (pDb + 60f) / 60f;
                    if (pLevel > 0.01f)
                    {
                        int py = Math.Clamp((int)Math.Round((1f - pLevel) * (height - 1)), 0, height - 1);
                        int capColor = PackBgra(
                            ClampByte(160f + colR * 0.4f),
                            ClampByte(200f + colG * 0.25f),
                            ClampByte(235f + colB * 0.1f));
                        for (int dy = 0; dy < 2 && py + dy < height; dy++)
                        {
                            Array.Fill(pixels, capColor, (py + dy) * width + x0, barW);
                        }
                    }
                }
            }
        }

        private static VectorReticle GetOrBuildVectorReticle(int width, int height)
        {
            var current = cachedReticle;
            if (current != null && current.Width == width && current.Height == height)
            {
                return current;
            }

            lock (reticleLock)
            {
                current = cachedReticle;
                if (current != null && current.Width == width && current.Height == height)
                {
                    return current;
                }

                float cx = (width - 1) * 0.5f;
                float cy = (height - 1) * 0.5f;
                float radius = Math.Max(8f, Math.Min(width, height) * 0.44f);
                int total = width * height;

                var colorMask = new int[total];
                DrawCircleToReticle(colorMask, width, height, cx, cy, radius * 0.5f, 24, 34, 52);
                DrawCircleToReticle(colorMask, width, height, cx, cy, radius, 28, 40, 60);

                int cxInt = (int)Math.Round(cx);
                int cyInt = (int)Math.Round(cy);
                int minX = Math.Clamp((int)Math.Round(cx - radius), 0, width - 1);
                int maxX = Math.Clamp((int)Math.Round(cx + radius), 0, width - 1);
                int minY = Math.Clamp((int)Math.Round(cy - radius), 0, height - 1);
                int maxY = Math.Clamp((int)Math.Round(cy + radius), 0, height - 1);

                for (int x = minX; x <= maxX; x++)
                {
                    BlendMaxPixel(colorMask, cyInt * width + x, 24, 34, 52);
                }
                for (int y = minY; y <= maxY; y++)
                {
                    BlendMaxPixel(colorMask, y * width + cxInt, 24, 34, 52);
                }

                int diagSteps = (int)Math.Ceiling(radius * 0.7071f);
                for (int d = -diagSteps; d <= diagSteps; d++)
                {
                    int px1 = cxInt + d;
                    int py1 = cyInt - d;
                    if (px1 >= 0 && px1 < width && py1 >= 0 && py1 < height)
                    {
                        BlendMaxPixel(colorMask, py1 * width + px1, 28, 40, 60);
                    }
                    int py2 = cyInt + d;
                    if (px1 >= 0 && px1 < width && py2 >= 0 && py2 < height)
                    {
                        BlendMaxPixel(colorMask, py2 * width + px1, 28, 40, 60);
                    }
                }

                int count = 0;
                for (int i = 0; i < total; i++)
                {
                    if (colorMask[i] != 0) count++;
                }

                var indices = new int[count];
                var rArr = new byte[count];
                var gArr = new byte[count];
                var bArr = new byte[count];
                int k = 0;
                for (int i = 0; i < total; i++)
                {
                    int c = colorMask[i];
                    if (c == 0) continue;
                    indices[k] = i;
                    rArr[k] = (byte)((c >> 16) & 0xFF);
                    gArr[k] = (byte)((c >> 8) & 0xFF);
                    bArr[k] = (byte)(c & 0xFF);
                    k++;
                }

                var built = new VectorReticle(width, height, indices, rArr, gArr, bArr);
                cachedReticle = built;
                return built;
            }
        }

        private static void DrawCircleToReticle(int[] mask, int width, int height, float cx, float cy, float radius,
            byte r, byte g, byte b)
        {
            int steps = Math.Max(48, (int)Math.Ceiling(2.0 * Math.PI * radius));
            for (int i = 0; i < steps; i++)
            {
                double ang = (2.0 * Math.PI * i) / steps;
                int px = (int)Math.Round(cx + radius * Math.Cos(ang));
                int py = (int)Math.Round(cy + radius * Math.Sin(ang));
                if (px >= 0 && px < width && py >= 0 && py < height)
                {
                    BlendMaxPixel(mask, py * width + px, r, g, b);
                }
            }
        }

        public static void RenderVectorscope(
            float[] vecX,
            float[] vecY,
            int count,
            int[] pixels,
            int width,
            int height)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;

            // Phosphor persistence decay pass toward #0B0F17
            int totalPixels = width * height;
            for (int i = 0; i < totalPixels; i++)
            {
                int px = pixels[i];
                if ((px & unchecked((int)0xFF000000)) == 0)
                {
                    pixels[i] = BgColor;
                    continue;
                }
                if (px == BgColor) continue;
                int r = (px >> 16) & 0xFF;
                int g = (px >> 8) & 0xFF;
                int b = px & 0xFF;
                int nr = BgR + (((r - BgR) * 212) >> 8);
                int ng = BgG + (((g - BgG) * 212) >> 8);
                int nb = BgB + (((b - BgB) * 212) >> 8);
                pixels[i] = unchecked((int)0xFF000000 | (nr << 16) | (ng << 8) | nb);
            }

            // Cached non-destructive polar reticle
            VectorReticle reticle = GetOrBuildVectorReticle(width, height);
            int[] rIndices = reticle.Indices;
            byte[] rR = reticle.R, rG = reticle.G, rB = reticle.B;
            for (int i = 0; i < rIndices.Length; i++)
            {
                BlendMaxPixel(pixels, rIndices[i], rR[i], rG[i], rB[i]);
            }

            if (vecX == null || vecY == null || count <= 0) return;

            float cx = (width - 1) * 0.5f;
            float cy = (height - 1) * 0.5f;
            float radius = Math.Max(8f, Math.Min(width, height) * 0.44f);
            int n = Math.Min(count, Math.Min(vecX.Length, vecY.Length));
            float scale = radius * 0.70710678f;

            int prevPx = -1;
            int prevPy = -1;
            for (int i = 0; i < n; i++)
            {
                float vx = Math.Clamp(vecX[i], -1.414f, 1.414f);
                float vy = Math.Clamp(vecY[i], -1.414f, 1.414f);
                int px = Math.Clamp((int)Math.Round(cx + vx * scale), 0, width - 1);
                int py = Math.Clamp((int)Math.Round(cy - vy * scale), 0, height - 1);

                float age = (i + 1) / (float)n;
                float intensity = 0.45f + 0.55f * age;

                if (prevPx >= 0)
                {
                    DrawAdditiveLine(pixels, width, height, prevPx, prevPy, px, py, intensity);
                }
                SplatPhosphor(pixels, width, height, px, py, intensity);
                prevPx = px;
                prevPy = py;
            }
        }

        public static void RenderStudioMeters(
            double peakL,
            double peakR,
            double tpL,
            double tpR,
            double grDb,
            int[] pixels,
            int width,
            int height)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;

            Array.Fill(pixels, BgColor, 0, width * height);

            // Layout: [pad] [L bar] [gap] [R bar] [gap] [GR bar] [pad]
            int pad = width >= 24 ? 2 : 0;
            int gap = width >= 20 ? 3 : 1;
            int usableW = Math.Max(6, width - 2 * pad - 2 * gap);
            int lrWidth = Math.Max(2, (int)Math.Round(usableW * 0.37));
            int grWidth = Math.Max(2, usableW - 2 * lrWidth);

            int xL = pad;
            int xR = xL + lrWidth + gap;
            int xGr = Math.Min(width - grWidth, xR + lrWidth + gap);

            // -1 dBTP reference line across L & R meters
            int yMinus1Db = DbfsToY(-1.0, height);
            int yMinus6Db = DbfsToY(-6.0, height);
            if (xL < width) Array.Fill(pixels, RefLineColor, yMinus1Db * width + xL, Math.Min(lrWidth, width - xL));
            if (xR < width) Array.Fill(pixels, RefLineColor, yMinus1Db * width + xR, Math.Min(lrWidth, width - xR));

            DrawSegmentedLevelBar(pixels, width, height, xL, lrWidth, peakL, tpL, yMinus1Db, yMinus6Db);
            DrawSegmentedLevelBar(pixels, width, height, xR, lrWidth, peakR, tpR, yMinus1Db, yMinus6Db);
            DrawSegmentedGrBar(pixels, width, height, xGr, grWidth, grDb);

            // Re-stamp subtle -1 dBTP reference tick on outer edges of L/R bars
            if (xL > 0) pixels[yMinus1Db * width + (xL - 1)] = RefLineColor;
            if (xR + lrWidth < width) pixels[yMinus1Db * width + (xR + lrWidth)] = RefLineColor;
        }

        private static void DrawSegmentedLevelBar(
            int[] pixels, int width, int height,
            int xStart, int barWidth, double peakDbfs, double truePeakDbfs,
            int yMinus1Db, int yMinus6Db)
        {
            double clampedPeak = Math.Clamp(peakDbfs, -60.0, 0.5);
            int litTopY = DbfsToY(clampedPeak, height);
            int tpTickY = DbfsToY(Math.Clamp(truePeakDbfs, -60.0, 0.5), height);
            int spanW = Math.Min(barWidth, width - xStart);
            if (spanW <= 0) return;

            bool isLit = clampedPeak > -59.5;
            bool skipGap = height >= 24;

            for (int y = 0; y < height; y++)
            {
                if (skipGap && (y & 3) == 3) continue;

                int color;
                if (isLit && y >= litTopY)
                {
                    color = y <= yMinus1Db ? LedRed : (y <= yMinus6Db ? LedAmber : LedTeal);
                }
                else
                {
                    color = UnlitLedColor;
                }

                Array.Fill(pixels, color, y * width + xStart, spanW);
            }

            if (truePeakDbfs > -59.5)
            {
                int tickColor = truePeakDbfs >= -1.0
                    ? PackBgra(255, 110, 120)
                    : PackBgra(224, 242, 254);
                for (int dy = 0; dy < 2 && tpTickY + dy < height; dy++)
                {
                    Array.Fill(pixels, tickColor, (tpTickY + dy) * width + xStart, spanW);
                }
            }
        }

        private static void DrawSegmentedGrBar(
            int[] pixels, int width, int height,
            int xStart, int barWidth, double grDb)
        {
            double clampedGr = Math.Clamp(grDb, 0.0, 12.0);
            int litBottomY = clampedGr > 0.05
                ? Math.Clamp((int)Math.Round((clampedGr / 12.0) * (height - 1)), 1, height - 1)
                : -1;
            int spanW = Math.Min(barWidth, width - xStart);
            if (spanW <= 0) return;

            bool skipGap = height >= 24;
            int midY = height >> 1;

            for (int y = 0; y < height; y++)
            {
                if (skipGap && (y & 3) == 3) continue;

                int color = y <= litBottomY
                    ? (y > midY ? AmberHot : AmberLit)
                    : UnlitLedColor;

                Array.Fill(pixels, color, y * width + xStart, spanW);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int DbfsToY(double dbfs, int height)
        {
            double norm = Math.Clamp((dbfs + 60.0) / 60.0, 0.0, 1.0);
            return Math.Clamp((int)Math.Round((1.0 - norm) * (height - 1)), 0, height - 1);
        }

        private static void GetSpectrumColor(float t, out byte r, out byte g, out byte b)
        {
            // Gradient: #22D3EE -> #38BDF8 -> #8B5CF6 -> #C084FC
            t = Math.Clamp(t, 0f, 1f);
            if (t < 0.33f)
            {
                float u = t / 0.33f;
                r = (byte)(34 + u * (56 - 34));
                g = (byte)(211 + u * (189 - 211));
                b = (byte)(238 + u * (248 - 238));
            }
            else if (t < 0.67f)
            {
                float u = (t - 0.33f) / 0.34f;
                r = (byte)(56 + u * (139 - 56));
                g = (byte)(189 + u * (92 - 189));
                b = (byte)(248 + u * (246 - 248));
            }
            else
            {
                float u = (t - 0.67f) / 0.33f;
                r = (byte)(139 + u * (192 - 139));
                g = (byte)(92 + u * (132 - 92));
                b = (byte)(246 + u * (252 - 246));
            }
        }

        private static double ChooseTimeGridStep(double spanSeconds)
        {
            if (spanSeconds <= 15.0) return 2.0;
            if (spanSeconds <= 45.0) return 5.0;
            if (spanSeconds <= 120.0) return 15.0;
            if (spanSeconds <= 360.0) return 60.0;
            if (spanSeconds <= 1800.0) return 300.0;
            return 600.0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void DrawHLine(int[] pixels, int width, int height, int y, int color)
        {
            if (y < 0 || y >= height) return;
            Array.Fill(pixels, color, y * width, width);
        }

        private static void DrawVLine(int[] pixels, int width, int height, int x, int y0, int y1, int color)
        {
            if (x < 0 || x >= width) return;
            int start = Math.Clamp(y0, 0, height - 1);
            int end = Math.Clamp(y1, 0, height - 1);
            for (int y = start; y <= end; y++)
            {
                pixels[y * width + x] = color;
            }
        }

        private static void DrawAdditiveLine(int[] pixels, int width, int height,
            int x0, int y0, int x1, int y1, float intensity)
        {
            DrawAdditiveColoredLine(pixels, width, height, x0, y0, x1, y1,
                (byte)(18 * intensity), (byte)(120 * intensity), (byte)(110 * intensity));
        }

        private static void SplatPhosphor(int[] pixels, int width, int height, int cx, int cy, float intensity)
        {
            int coreR = (int)(40 * intensity);
            int coreG = (int)(220 * intensity);
            int coreB = (int)(195 * intensity);
            AddClampedPixel(pixels, cy * width + cx, coreR, coreG, coreB);

            int haloR = (int)(10 * intensity);
            int haloG = (int)(75 * intensity);
            int haloB = (int)(70 * intensity);

            if (cx > 0) AddClampedPixel(pixels, cy * width + (cx - 1), haloR, haloG, haloB);
            if (cx + 1 < width) AddClampedPixel(pixels, cy * width + (cx + 1), haloR, haloG, haloB);
            if (cy > 0) AddClampedPixel(pixels, (cy - 1) * width + cx, haloR, haloG, haloB);
            if (cy + 1 < height) AddClampedPixel(pixels, (cy + 1) * width + cx, haloR, haloG, haloB);
        }

        public static void RenderSpectrogram(
            float[] historyFlatDb,
            int totalColumns,
            int headColumn,
            int filledColumns,
            int bandCount,
            int[] pixels,
            int width,
            int height)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;

            Array.Fill(pixels, BgColor, 0, width * height);
            if (historyFlatDb == null || totalColumns <= 0 || bandCount <= 0 || filledColumns <= 0)
            {
                DrawHLine(pixels, width, height, height >> 1, GridCenterColor);
                return;
            }

            int emptyW = Math.Max(0, width - (int)Math.Round((filledColumns / (double)totalColumns) * width));
            int oldestCol = (headColumn - filledColumns + totalColumns) % totalColumns;

            for (int x = emptyW; x < width; x++)
            {
                float u = (x - emptyW) / (float)Math.Max(1, width - emptyW);
                int relCol = Math.Clamp((int)(u * filledColumns), 0, filledColumns - 1);
                int ringCol = (oldestCol + relCol) % totalColumns;
                int colBase = ringCol * bandCount;

                for (int y = 0; y < height; y++)
                {
                    float freqNorm = 1f - (y / (float)Math.Max(1, height - 1));
                    float bandPos = freqNorm * (bandCount - 1);
                    int b0 = (int)bandPos;
                    int b1 = Math.Min(bandCount - 1, b0 + 1);
                    float frac = bandPos - b0;

                    float db = historyFlatDb[colBase + b0] * (1f - frac) + historyFlatDb[colBase + b1] * frac;
                    float level = Math.Clamp((db + 60f) / 60f, 0f, 1f);
                    int lutIdx = Math.Clamp((int)(level * 255f), 0, 255);
                    pixels[y * width + x] = SpectrogramLut[lutIdx];
                }
            }

            // Subtle frequency octave guide lines (25%, 50%, 75%)
            for (int i = 1; i < 4; i++)
            {
                int gy = (height * i) >> 2;
                int row = gy * width;
                for (int x = 0; x < width; x += 2)
                {
                    pixels[row + x] = AlphaBlend(pixels[row + x], 148, 163, 184, 0.25f);
                }
            }
        }

        public static void RenderOscilloscope(
            float[] scopeL,
            float[] scopeR,
            int count,
            int[] pixels,
            int width,
            int height)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;

            Array.Fill(pixels, BgColor, 0, width * height);

            int cy = height >> 1;
            int quarter = Math.Max(1, height >> 2);
            DrawHLine(pixels, width, height, Math.Max(0, cy - quarter), GridColor);
            DrawHLine(pixels, width, height, Math.Min(height - 1, cy + quarter), GridColor);
            DrawHLine(pixels, width, height, cy, GridCenterColor);
            for (int i = 1; i < 8; i++)
            {
                int gx = (width * i) >> 3;
                if (gx > 0 && gx < width - 1) DrawVLine(pixels, width, height, gx, 0, height - 1, GridColor);
            }

            if (scopeL == null || scopeR == null || count <= 1) return;
            int n = Math.Min(count, Math.Min(scopeL.Length, scopeR.Length));
            if (n <= 1) return;

            float scaleY = Math.Max(4f, height * 0.44f);
            float scaleX = (width - 1) / (float)(n - 1);

            int prevX = 0;
            int prevYL = Math.Clamp((int)Math.Round(cy - Math.Clamp(scopeL[0], -1f, 1f) * scaleY), 0, height - 1);
            int prevYR = Math.Clamp((int)Math.Round(cy - Math.Clamp(scopeR[0], -1f, 1f) * scaleY), 0, height - 1);

            for (int i = 1; i < n; i++)
            {
                int x = Math.Clamp((int)Math.Round(i * scaleX), 0, width - 1);
                int yL = Math.Clamp((int)Math.Round(cy - Math.Clamp(scopeL[i], -1f, 1f) * scaleY), 0, height - 1);
                int yR = Math.Clamp((int)Math.Round(cy - Math.Clamp(scopeR[i], -1f, 1f) * scaleY), 0, height - 1);

                DrawAdditiveColoredLine(pixels, width, height, prevX, prevYR, x, yR, 14, 185, 130);
                DrawAdditiveColoredLine(pixels, width, height, prevX, prevYL, x, yL, 34, 211, 238);

                prevX = x;
                prevYL = yL;
                prevYR = yR;
            }
        }

        public static void RenderStereoGoniometer(
            float[] panBins,
            int binCount,
            int[] pixels,
            int width,
            int height)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;

            Array.Fill(pixels, BgColor, 0, width * height);

            float cx = (width - 1) * 0.5f;
            float cy = height * 0.88f;
            float radius = Math.Max(10f, Math.Min(width * 0.45f, height * 0.78f));

            // Half-circle radar arcs (50% and 100%)
            for (int ring = 1; ring <= 2; ring++)
            {
                float r = radius * (ring * 0.5f);
                int steps = Math.Max(36, (int)Math.Ceiling(Math.PI * r));
                for (int i = 0; i <= steps; i++)
                {
                    double ang = Math.PI + (Math.PI * i) / steps; // -180 .. 0 deg (top semicircle)
                    int px = (int)Math.Round(cx + r * Math.Cos(ang));
                    int py = (int)Math.Round(cy + r * Math.Sin(ang));
                    if (px >= 0 && px < width && py >= 0 && py < height)
                    {
                        BlendMaxPixel(pixels, py * width + px, 28, 40, 60);
                    }
                }
            }

            // Center + +/-45 deg radial guide lines
            for (int deg = -90; deg <= 90; deg += 45)
            {
                double rad = (deg - 90) * (Math.PI / 180.0);
                int ex = Math.Clamp((int)Math.Round(cx + radius * Math.Cos(rad)), 0, width - 1);
                int ey = Math.Clamp((int)Math.Round(cy + radius * Math.Sin(rad)), 0, height - 1);
                DrawAdditiveColoredLine(pixels, width, height, (int)Math.Round(cx), (int)Math.Round(cy), ex, ey, 24, 34, 52);
            }

            if (panBins == null || binCount <= 0) return;
            int n = Math.Min(binCount, panBins.Length);
            int cxInt = Math.Clamp((int)Math.Round(cx), 0, width - 1);
            int cyInt = Math.Clamp((int)Math.Round(cy), 0, height - 1);

            for (int b = 0; b < n; b++)
            {
                float mag = Math.Clamp(panBins[b], 0f, 1f);
                if (mag < 0.02f) continue;

                float pan = n > 1 ? ((b / (float)(n - 1)) * 2f - 1f) : 0f; // -1 L .. +1 R
                double rad = (pan * 68.0 - 90.0) * (Math.PI / 180.0);
                float len = Math.Max(4f, mag * radius);
                int ex = Math.Clamp((int)Math.Round(cx + len * Math.Cos(rad)), 0, width - 1);
                int ey = Math.Clamp((int)Math.Round(cy + len * Math.Sin(rad)), 0, height - 1);

                byte cR = (byte)(Math.Abs(pan) > 0.55f ? 139 : 24);
                byte cG = (byte)(185 + 50 * (1f - Math.Abs(pan)));
                byte cB = (byte)(210 + 40 * mag);
                DrawAdditiveColoredLine(pixels, width, height, cxInt, cyInt, ex, ey, cR, cG, cB);
                SplatPhosphor(pixels, width, height, ex, ey, 0.55f + 0.45f * mag);
            }
        }

        public static void RenderLoudnessHistory(
            float[] shortTermLufsHist,
            float[] crestHistDb,
            int headIndex,
            int filledCount,
            int[] pixels,
            int width,
            int height)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;

            Array.Fill(pixels, BgColor, 0, width * height);

            // Range: -36 LUFS (bottom) .. -3 LUFS (top)
            const float minLufs = -36f;
            const float maxLufs = -3f;
            int yMinus14 = Math.Clamp((int)Math.Round((1f - (-14f - minLufs) / (maxLufs - minLufs)) * (height - 1)), 0, height - 1);
            int yMinus9  = Math.Clamp((int)Math.Round((1f - (-9f - minLufs) / (maxLufs - minLufs)) * (height - 1)), 0, height - 1);

            for (int x = 0; x < width; x += 3)
            {
                pixels[yMinus14 * width + x] = PackBgra(16, 125, 90);
                pixels[yMinus9 * width + x]  = PackBgra(160, 105, 16);
            }

            if (shortTermLufsHist == null || filledCount <= 1) return;
            int total = shortTermLufsHist.Length;
            int oldest = (headIndex - filledCount + total) % total;
            int emptyW = Math.Max(0, width - (int)Math.Round((filledCount / (double)total) * width));

            int prevY = -1;
            int prevCy = -1;
            for (int x = emptyW; x < width; x++)
            {
                float u = (x - emptyW) / (float)Math.Max(1, width - emptyW);
                int idx = (oldest + Math.Clamp((int)(u * filledCount), 0, filledCount - 1)) % total;

                float lufs = Math.Clamp(shortTermLufsHist[idx], minLufs, maxLufs);
                int ly = Math.Clamp((int)Math.Round((1f - (lufs - minLufs) / (maxLufs - minLufs)) * (height - 1)), 0, height - 1);

                for (int y = ly + 1; y < height; y++)
                {
                    pixels[y * width + x] = AlphaBlend(pixels[y * width + x], 34, 211, 238, 0.22f);
                }

                int segMin = prevY >= 0 ? Math.Min(prevY, ly) : ly;
                int segMax = prevY >= 0 ? Math.Max(prevY, ly) : ly;
                for (int y = segMin; y <= segMax; y++)
                {
                    pixels[y * width + x] = PinHeadColor;
                }
                prevY = ly;

                if (crestHistDb != null && crestHistDb.Length == total)
                {
                    float crestNorm = Math.Clamp(crestHistDb[idx] / 20f, 0f, 1f);
                    int cy = Math.Clamp((int)Math.Round((1f - crestNorm) * (height - 1)), 0, height - 1);
                    int cMin = prevCy >= 0 ? Math.Min(prevCy, cy) : cy;
                    int cMax = prevCy >= 0 ? Math.Max(prevCy, cy) : cy;
                    for (int y = cMin; y <= cMax; y++)
                    {
                        pixels[y * width + x] = AlphaBlend(pixels[y * width + x], 167, 139, 250, 0.85f);
                    }
                    prevCy = cy;
                }
            }
        }

        public static void RenderSetOverviewRibbon(
            WaveformBucket[] buckets,
            int totalSlices,
            double totalDurationSeconds,
            double windowSeconds,
            double[] trackMarkerSeconds,
            int[] pixels,
            int width,
            int height)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height) return;

            Array.Fill(pixels, BgColor, 0, width * height);
            int cy = height >> 1;
            DrawHLine(pixels, width, height, cy, GridCenterColor);

            double totalDur = Math.Max(1.0, totalDurationSeconds > 0.0 ? totalDurationSeconds : totalSlices * 0.020);
            float maxHalf = Math.Max(3f, height * 0.42f);

            // Tint alternating track segments
            if (trackMarkerSeconds != null && trackMarkerSeconds.Length > 0)
            {
                for (int m = 0; m < trackMarkerSeconds.Length; m++)
                {
                    double t0 = trackMarkerSeconds[m];
                    double t1 = (m + 1 < trackMarkerSeconds.Length) ? trackMarkerSeconds[m + 1] : totalDur;
                    int x0 = Math.Clamp((int)Math.Round((t0 / totalDur) * (width - 1)), 0, width - 1);
                    int x1 = Math.Clamp((int)Math.Round((t1 / totalDur) * (width - 1)), x0, width - 1);
                    byte segR = (m % 3 == 0) ? (byte)14 : ((m % 3 == 1) ? (byte)16 : (byte)139);
                    byte segG = (m % 3 == 0) ? (byte)165 : ((m % 3 == 1) ? (byte)185 : (byte)92);
                    byte segB = (m % 3 == 0) ? (byte)233 : ((m % 3 == 1) ? (byte)129 : (byte)246);

                    for (int x = x0; x <= x1; x++)
                    {
                        pixels[x] = PackBgra(segR, segG, segB);
                        if (height > 2) pixels[width + x] = PackBgra(segR, segG, segB);
                        for (int y = 2; y < height; y++)
                        {
                            pixels[y * width + x] = AlphaBlend(pixels[y * width + x], segR, segG, segB, 0.09f);
                        }
                    }
                    DrawVLine(pixels, width, height, x0, 0, height - 1, PinLineColor);
                }
            }

            // Full-mix waveform body
            int bucketCount = buckets != null ? buckets.Length : 0;
            if (bucketCount > 0 && totalSlices > 0)
            {
                for (int x = 0; x < width; x++)
                {
                    int bIdx = Math.Clamp((int)((long)x * bucketCount / width), 0, bucketCount - 1);
                    WaveformBucket b = buckets[bIdx];
                    float amp = Math.Clamp(Math.Max(Math.Max(Math.Abs(b.MinL), Math.Abs(b.MaxL)),
                                                    Math.Max(Math.Abs(b.MinR), Math.Abs(b.MaxR))), 0f, 1f);
                    int barHalf = (int)Math.Round(FastPow072(amp) * maxHalf);
                    if (barHalf > 0)
                    {
                        int y0 = Math.Clamp(cy - barHalf, 2, height - 1);
                        int y1 = Math.Clamp(cy + barHalf, 2, height - 1);
                        int col = b.HasClipped ? ClipTipColor : PinHeadColor;
                        for (int y = y0; y <= y1; y++)
                        {
                            pixels[y * width + x] = col;
                        }
                    }
                }
            }

            // Active zoom viewport bracket on the right edge
            if (windowSeconds > 0.0 && totalDur > windowSeconds)
            {
                int vx0 = Math.Clamp((int)Math.Round(((totalDur - windowSeconds) / totalDur) * (width - 1)), 0, width - 2);
                int vx1 = width - 1;
                for (int x = vx0; x <= vx1; x++)
                {
                    for (int y = 0; y < height; y++)
                    {
                        pixels[y * width + x] = AlphaBlend(pixels[y * width + x], 34, 211, 238, 0.16f);
                    }
                }
                DrawVLine(pixels, width, height, vx0, 0, height - 1, PinHeadColor);
                DrawVLine(pixels, width, height, vx1, 0, height - 1, PinHeadColor);
                for (int x = vx0; x <= vx1; x++)
                {
                    pixels[x] = PinHeadColor;
                    pixels[(height - 1) * width + x] = PinHeadColor;
                }
            }
        }

        private static void DrawAdditiveColoredLine(int[] pixels, int width, int height,
            int x0, int y0, int x1, int y1, byte addR, byte addG, byte addB)
        {
            int dx = Math.Abs(x1 - x0);
            int dy = Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;

            int maxSteps = dx + dy + 1;
            for (int step = 0; step < maxSteps; step++)
            {
                if (x0 >= 0 && x0 < width && y0 >= 0 && y0 < height)
                {
                    AddClampedPixel(pixels, y0 * width + x0, addR, addG, addB);
                }
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void AddClampedPixel(int[] pixels, int idx, int addR, int addG, int addB)
        {
            int px = pixels[idx];
            int r = Math.Min(255, ((px >> 16) & 0xFF) + addR);
            int g = Math.Min(255, ((px >> 8) & 0xFF) + addG);
            int b = Math.Min(255, (px & 0xFF) + addB);
            pixels[idx] = unchecked((int)0xFF000000 | (r << 16) | (g << 8) | b);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void BlendMaxPixel(int[] pixels, int idx, byte r, byte g, byte b)
        {
            int px = pixels[idx];
            int nr = Math.Max((px >> 16) & 0xFF, r);
            int ng = Math.Max((px >> 8) & 0xFF, g);
            int nb = Math.Max(px & 0xFF, b);
            pixels[idx] = unchecked((int)0xFF000000 | (nr << 16) | (ng << 8) | nb);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int AlphaBlend(int dst, byte srcR, byte srcG, byte srcB, float alpha)
        {
            float inv = 1f - alpha;
            int r = (int)(((dst >> 16) & 0xFF) * inv + srcR * alpha);
            int g = (int)(((dst >> 8) & 0xFF) * inv + srcG * alpha);
            int b = (int)((dst & 0xFF) * inv + srcB * alpha);
            return PackBgra((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)v;
        }
    }
}
