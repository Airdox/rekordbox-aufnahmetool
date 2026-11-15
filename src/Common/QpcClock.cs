using System;
using System.Diagnostics;

namespace DjStudio.Core.Common
{
    public static class QpcClock
    {
        public static readonly long Frequency = Stopwatch.Frequency;

        public static long NowTicks => Stopwatch.GetTimestamp();

        public static double NowSeconds => (double)Stopwatch.GetTimestamp() / Frequency;

        public static double TicksToSeconds(long ticks)
        {
            return (double)ticks / Frequency;
        }

        public static long SecondsToTicks(double seconds)
        {
            return (long)(seconds * Frequency);
        }
    }
}
