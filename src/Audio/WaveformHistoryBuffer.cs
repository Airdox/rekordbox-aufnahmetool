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
        public float TruePeakL;
        public float TruePeakR;
        public bool HasClipped;

        public WaveformSlice(float minL, float maxL, float minR, float maxR, float tpL, float tpR, bool clipped)
        {
            MinL = minL;
            MaxL = maxL;
            MinR = minR;
            MaxR = maxR;
            TruePeakL = tpL;
            TruePeakR = tpR;
            HasClipped = clipped;
        }
    }

    public struct WaveformBucket
    {
        public float MinL;
        public float MaxL;
        public float MinR;
        public float MaxR;
        public float PeakL;
        public float PeakR;
        public bool HasClipped;
    }

    /// <summary>
    /// Thread-safe, high-resolution history buffer for recording sessions.
    /// Captures ~50 slices/sec (20ms intervals) across multi-hour DJ sets with minimal RAM usage (~5 MB/hour).
    /// Provides bucket-aggregation that guarantees min/max transient and clipping preservation at any zoom level.
    /// </summary>
    public sealed class WaveformHistoryBuffer
    {
        private readonly List<WaveformSlice> slices = new List<WaveformSlice>(72000); // Pre-allocate for ~24 min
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
            lock (syncRoot)
            {
                slices.Add(new WaveformSlice(minL, maxL, minR, maxR, tpL, tpR, clipped));
            }
        }

        /// <summary>
        /// Aggregates slices into a specified number of pixel buckets across a time window.
        /// Preserves signal extremes (min/max) and clipping flags without averaging away transients.
        /// </summary>
        /// <param name="bucketCount">Target pixel width of the display canvas.</param>
        /// <param name="windowSeconds">Visible window in seconds (e.g. 15, 30, 60, 180, or 0 for All).</param>
        public WaveformBucket[] GetBuckets(int bucketCount, double windowSeconds = 0)
        {
            if (bucketCount <= 0) return Array.Empty<WaveformBucket>();

            var buckets = new WaveformBucket[bucketCount];
            lock (syncRoot)
            {
                int totalSlices = slices.Count;
                if (totalSlices == 0) return buckets;

                int startSlice = 0;
                int endSlice = totalSlices;

                if (windowSeconds > 0)
                {
                    int windowSlices = (int)Math.Ceiling(windowSeconds / 0.020);
                    startSlice = Math.Max(0, totalSlices - windowSlices);
                }

                int sliceCount = endSlice - startSlice;
                if (sliceCount <= 0) return buckets;

                double slicesPerBucket = (double)sliceCount / bucketCount;

                for (int b = 0; b < bucketCount; b++)
                {
                    int sStart = startSlice + (int)(b * slicesPerBucket);
                    int sEnd = startSlice + (int)((b + 1) * slicesPerBucket);
                    if (sEnd <= sStart) sEnd = sStart + 1;
                    if (sEnd > totalSlices) sEnd = totalSlices;

                    float minL = 0f, maxL = 0f;
                    float minR = 0f, maxR = 0f;
                    float peakL = 0f, peakR = 0f;
                    bool clipped = false;

                    for (int s = sStart; s < sEnd && s < totalSlices; s++)
                    {
                        var slice = slices[s];
                        if (slice.MinL < minL) minL = slice.MinL;
                        if (slice.MaxL > maxL) maxL = slice.MaxL;
                        if (slice.MinR < minR) minR = slice.MinR;
                        if (slice.MaxR > maxR) maxR = slice.MaxR;
                        if (slice.TruePeakL > peakL) peakL = slice.TruePeakL;
                        if (slice.TruePeakR > peakR) peakR = slice.TruePeakR;
                        if (slice.HasClipped) clipped = true;
                    }

                    buckets[b] = new WaveformBucket
                    {
                        MinL = minL,
                        MaxL = maxL,
                        MinR = minR,
                        MaxR = maxR,
                        PeakL = peakL,
                        PeakR = peakR,
                        HasClipped = clipped
                    };
                }
            }

            return buckets;
        }
    }
}
