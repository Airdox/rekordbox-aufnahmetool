using System;

namespace DjStudio.Core.Tracklist
{
    public sealed class TrackEntry
    {
        internal TrackEntry Copy() => (TrackEntry)MemberwiseClone();

        public int Id { get; set; }
        public int DeckNumber { get; set; } // 1 or 2
        public string Title { get; set; }
        public string Artist { get; set; }
        public double StartSeconds { get; set; }
        public double EndSeconds { get; set; }
        public double DurationSeconds => Math.Max(0.0, EndSeconds - StartSeconds);
        public bool IsConfident { get; set; } = true;
        public string UncertaintyReason { get; set; }

        public override string ToString()
        {
            var ts = TimeSpan.FromSeconds(StartSeconds);
            string timeStr = ts.TotalHours >= 1.0 ? ts.ToString(@"hh\:mm\:ss") : ts.ToString(@"mm\:ss");
            string artistStr = string.IsNullOrWhiteSpace(Artist) ? "" : $"{Artist} - ";
            string titleStr = string.IsNullOrWhiteSpace(Title) ? $"Deck {DeckNumber} Track" : Title;
            return $"[{timeStr}] {artistStr}{titleStr} (Deck {DeckNumber})";
        }
    }
}
