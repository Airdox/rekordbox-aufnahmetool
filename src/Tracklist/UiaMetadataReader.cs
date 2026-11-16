using System;

namespace DjStudio.Core.Tracklist
{
    public sealed class DeckMetadata
    {
        public int DeckNumber { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public bool? IsPlaying { get; set; }
        public double? ChannelFader { get; set; }
        public double? Crossfader { get; set; }
        public bool IsLoaded => !string.IsNullOrWhiteSpace(Title) && !Title.Equals("Not Loaded.", StringComparison.OrdinalIgnoreCase);
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

        public override string ToString() => IsLoaded ? $"Deck {DeckNumber}: {Artist} - {Title}" : $"Deck {DeckNumber}: [Not Loaded]";
    }

    public interface IMetadataReader
    {
        DeckMetadata ReadDeck(int deckNumber);
        void UpdateAudibilityFsm(AudibilityFsm fsm);
    }

    public sealed class ManualMetadataProvider : IMetadataReader
    {
        private DeckMetadata deck1 = new DeckMetadata { DeckNumber = 1 };
        private DeckMetadata deck2 = new DeckMetadata { DeckNumber = 2 };

        public void SetDeck(int deckNumber, string title, string artist)
        {
            var deck = deckNumber == 2 ? deck2 : deck1;
            deck.Title = title;
            deck.Artist = artist;
            deck.TimestampUtc = DateTime.UtcNow;
        }

        public DeckMetadata ReadDeck(int deckNumber)
        {
            return deckNumber == 2 ? deck2 : deck1;
        }

        public void UpdateAudibilityFsm(AudibilityFsm fsm)
        {
            if (fsm == null) return;
            if (deck1.IsLoaded) fsm.SetDeckMetadata(1, deck1.Title, deck1.Artist);
            if (deck2.IsLoaded) fsm.SetDeckMetadata(2, deck2.Title, deck2.Artist);
        }
    }
}
