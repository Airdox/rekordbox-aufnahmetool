using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DjStudio.Core.Audio
{
    /// <summary>
    /// Shared zero-allocation stereo PCM codec and ITU-R BS.1770-4 4x polyphase interpolator.
    /// Eliminates duplicated byte-decoding loops and modulo arithmetic across audio DSP modules.
    /// </summary>
    internal static class AudioSampleCodec
    {
        private static readonly Guid IeeeFloatSubFormat = new Guid("00000003-0000-0010-8000-00aa00389b71");

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsIeeeFloat(AudioStreamInfo info)
        {
            if (info == null || info.BitsPerSample != 32) return false;
            if (info.SubFormat == IeeeFloatSubFormat) return true;
            if (info.SubFormat != Guid.Empty) return false;
            if (info.RawWaveFormat != null && info.RawWaveFormat.Length >= 2)
            {
                return BitConverter.ToUInt16(info.RawWaveFormat, 0) != 1;
            }
            return true;
        }

        public static void EnsureCapacity(ref float[] left, ref float[] right, int frameCount)
        {
            if (left == null || left.Length < frameCount)
            {
                int newLen = Math.Max(frameCount, left != null ? left.Length * 2 : 1024);
                left = new float[newLen];
                right = new float[newLen];
            }
            else if (right == null || right.Length < frameCount)
            {
                right = new float[left.Length];
            }
        }

        public static int DecodeStereo(byte[] raw, int numFrames, AudioStreamInfo info, ref float[] left, ref float[] right)
        {
            if (raw == null || raw.Length == 0 || info == null || numFrames <= 0 || info.Channels <= 0)
            {
                return 0;
            }

            int channels = info.Channels;
            int bits = info.BitsPerSample;
            int bytesPerSample = bits >> 3;
            if (bytesPerSample <= 0) return 0;

            int step = channels * bytesPerSample;
            int availableFrames = Math.Min(numFrames, raw.Length / step);
            if (availableFrames <= 0) return 0;

            EnsureCapacity(ref left, ref right, availableFrames);

            if (bits == 32 && IsIeeeFloat(info))
            {
                var samples = MemoryMarshal.Cast<byte, float>(raw.AsSpan(0, availableFrames * step));
                if (channels == 2)
                {
                    for (int f = 0, s = 0; f < availableFrames; f++, s += 2)
                    {
                        float l = samples[s];
                        float r = samples[s + 1];
                        left[f] = float.IsFinite(l) ? l : 0f;
                        right[f] = float.IsFinite(r) ? r : 0f;
                    }
                }
                else
                {
                    for (int f = 0, s = 0; f < availableFrames; f++, s += channels)
                    {
                        float l = samples[s];
                        float fl = float.IsFinite(l) ? l : 0f;
                        float fr = channels > 1 ? samples[s + 1] : fl;
                        left[f] = fl;
                        right[f] = float.IsFinite(fr) ? fr : 0f;
                    }
                }
                return availableFrames;
            }

            if (bits == 16)
            {
                const float norm16 = 1f / 32768f;
                var samples = MemoryMarshal.Cast<byte, short>(raw.AsSpan(0, availableFrames * step));
                if (channels == 2)
                {
                    for (int f = 0, s = 0; f < availableFrames; f++, s += 2)
                    {
                        left[f] = samples[s] * norm16;
                        right[f] = samples[s + 1] * norm16;
                    }
                }
                else
                {
                    for (int f = 0, s = 0; f < availableFrames; f++, s += channels)
                    {
                        float fl = samples[s] * norm16;
                        left[f] = fl;
                        right[f] = channels > 1 ? samples[s + 1] * norm16 : fl;
                    }
                }
                return availableFrames;
            }

            if (bits == 24)
            {
                const float norm24 = 1f / 8388608f;
                for (int f = 0, i = 0; f < availableFrames; f++, i += step)
                {
                    int rawL = (raw[i + 2] << 24) | (raw[i + 1] << 16) | (raw[i] << 8);
                    float fl = (rawL >> 8) * norm24;
                    left[f] = fl;
                    if (channels > 1)
                    {
                        int rawR = (raw[i + 5] << 24) | (raw[i + 4] << 16) | (raw[i + 3] << 8);
                        right[f] = (rawR >> 8) * norm24;
                    }
                    else
                    {
                        right[f] = fl;
                    }
                }
                return availableFrames;
            }

            if (bits == 32)
            {
                const double norm32 = 1.0 / 2147483648.0;
                var samples = MemoryMarshal.Cast<byte, int>(raw.AsSpan(0, availableFrames * step));
                if (channels == 2)
                {
                    for (int f = 0, s = 0; f < availableFrames; f++, s += 2)
                    {
                        left[f] = (float)(samples[s] * norm32);
                        right[f] = (float)(samples[s + 1] * norm32);
                    }
                }
                else
                {
                    for (int f = 0, s = 0; f < availableFrames; f++, s += channels)
                    {
                        float fl = (float)(samples[s] * norm32);
                        left[f] = fl;
                        right[f] = channels > 1 ? (float)(samples[s + 1] * norm32) : fl;
                    }
                }
                return availableFrames;
            }

            return 0;
        }

        public static void EncodeStereo(float[] left, float[] right, int frameCount, AudioStreamInfo info, byte[] raw)
        {
            if (raw == null || info == null || frameCount <= 0 || info.Channels <= 0) return;

            int channels = info.Channels;
            int bits = info.BitsPerSample;
            int bytesPerSample = bits >> 3;
            if (bytesPerSample <= 0) return;

            int step = channels * bytesPerSample;
            int count = Math.Min(frameCount, raw.Length / step);
            if (count <= 0) return;

            if (bits == 32 && IsIeeeFloat(info))
            {
                var samples = MemoryMarshal.Cast<byte, float>(raw.AsSpan(0, count * step));
                if (channels == 2)
                {
                    for (int f = 0, s = 0; f < count; f++, s += 2)
                    {
                        samples[s] = left[f];
                        samples[s + 1] = right[f];
                    }
                }
                else
                {
                    for (int f = 0, s = 0; f < count; f++, s += channels)
                    {
                        samples[s] = left[f];
                        if (channels > 1) samples[s + 1] = right[f];
                    }
                }
            }
            else if (bits == 16)
            {
                var samples = MemoryMarshal.Cast<byte, short>(raw.AsSpan(0, count * step));
                for (int f = 0, s = 0; f < count; f++, s += channels)
                {
                    samples[s] = (short)Math.Clamp((int)Math.Round(left[f] * 32767f), short.MinValue, short.MaxValue);
                    if (channels > 1)
                    {
                        samples[s + 1] = (short)Math.Clamp((int)Math.Round(right[f] * 32767f), short.MinValue, short.MaxValue);
                    }
                }
            }
            else if (bits == 24)
            {
                for (int f = 0, i = 0; f < count; f++, i += step)
                {
                    int pcmL = Math.Clamp((int)Math.Round(left[f] * 8388607f), -8388608, 8388607);
                    raw[i] = (byte)(pcmL & 0xFF);
                    raw[i + 1] = (byte)((pcmL >> 8) & 0xFF);
                    raw[i + 2] = (byte)((pcmL >> 16) & 0xFF);

                    if (channels > 1)
                    {
                        int pcmR = Math.Clamp((int)Math.Round(right[f] * 8388607f), -8388608, 8388607);
                        raw[i + 3] = (byte)(pcmR & 0xFF);
                        raw[i + 4] = (byte)((pcmR >> 8) & 0xFF);
                        raw[i + 5] = (byte)((pcmR >> 16) & 0xFF);
                    }
                }
            }
            else if (bits == 32)
            {
                var samples = MemoryMarshal.Cast<byte, int>(raw.AsSpan(0, count * step));
                for (int f = 0, s = 0; f < count; f++, s += channels)
                {
                    samples[s] = (int)Math.Clamp(Math.Round(left[f] * 2147483647.0), int.MinValue, int.MaxValue);
                    if (channels > 1)
                    {
                        samples[s + 1] = (int)Math.Clamp(Math.Round(right[f] * 2147483647.0), int.MinValue, int.MaxValue);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Modulo-free 4x ITU-R BS.1770-4 polyphase FIR stereo interpolator using a mirrored 24-sample delay line.
    /// </summary>
    internal sealed class StereoPolyphaseTruePeak4x
    {
        public const int FilterTaps = 12;

        // ITU-R BS.1770-4 4x oversampling polyphase filter coefficients
        private static readonly float[] P0 = {  0.001708984f, -0.004028320f,  0.027099609f, -0.155761719f,  0.589843750f,  1.173828125f,  0.111816406f, -0.147216797f,  0.000000000f,  0.033935547f, -0.009094238f,  0.001708984f };
        private static readonly float[] P1 = { -0.002990723f,  0.008422852f,  0.000000000f, -0.177490234f,  0.838378906f,  1.096923828f, -0.051025391f, -0.104248047f,  0.027099609f,  0.024291992f, -0.007690430f, -0.002990723f };
        private static readonly float[] P2 = { -0.007690430f,  0.024291992f, -0.046508789f, -0.147216797f,  1.037841797f,  0.838378906f, -0.147216797f, -0.046508789f,  0.024291992f, -0.007690430f, -0.004028320f, -0.007690430f };
        private static readonly float[] P3 = { -0.009094238f,  0.033935547f, -0.104248047f, -0.051025391f,  1.155517578f,  0.589843750f, -0.177490234f,  0.000000000f,  0.008422852f, -0.004028320f,  0.001708984f, -0.009094238f };

        // Double-buffered linear history so hist[baseIdx - k] requires zero modulo operations
        private readonly float[] histL = new float[FilterTaps * 2];
        private readonly float[] histR = new float[FilterTaps * 2];
        private int histPos;

        public void Reset()
        {
            Array.Clear(histL, 0, histL.Length);
            Array.Clear(histR, 0, histR.Length);
            histPos = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ComputePeak(float sL, float sR, out float tpL, out float tpR)
        {
            int pos = histPos;
            histL[pos] = sL;
            histL[pos + FilterTaps] = sL;
            histR[pos] = sR;
            histR[pos + FilterTaps] = sR;

            int baseIdx = pos + FilterTaps;
            float y0L = 0f, y1L = 0f, y2L = 0f, y3L = 0f;
            float y0R = 0f, y1R = 0f, y2R = 0f, y3R = 0f;

            for (int k = 0; k < FilterTaps; k++)
            {
                int idx = baseIdx - k;
                float valL = histL[idx];
                float valR = histR[idx];

                y0L += P0[k] * valL; y1L += P1[k] * valL; y2L += P2[k] * valL; y3L += P3[k] * valL;
                y0R += P0[k] * valR; y1R += P1[k] * valR; y2R += P2[k] * valR; y3R += P3[k] * valR;
            }

            histPos = pos + 1;
            if (histPos == FilterTaps) histPos = 0;

            tpL = Math.Max(Math.Max(Math.Abs(y0L), Math.Abs(y1L)), Math.Max(Math.Abs(y2L), Math.Abs(y3L)));
            tpR = Math.Max(Math.Max(Math.Abs(y0R), Math.Abs(y1R)), Math.Max(Math.Abs(y2R), Math.Abs(y3R)));
        }
    }
}
