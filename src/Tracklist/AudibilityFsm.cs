using System;
using System.Collections.Generic;
using DjStudio.Core.Common;
using DjStudio.Core.Midi;

namespace DjStudio.Core.Tracklist
{
    public enum DeckPlayState
    {
        Inactive,
        Candidate,
        ActivePlaying,
        GapPending
    }

    public sealed class DeckTrackTracker
    {
        public int DeckNumber { get; }
        public DeckPlayState State { get; private set; } = DeckPlayState.Inactive;

        public double CandidateStartSeconds { get; private set; }
        public double ActiveStartSeconds { get; private set; }
        public double LastAudibleSeconds { get; private set; }

        public string CurrentTitle { get; set; }
        public string CurrentArtist { get; set; }
        public bool? IsPlaying { get; internal set; }

        public TrackEntry CurrentEntry { get; private set; }

        public DeckTrackTracker(int deckNumber)
        {
            DeckNumber = deckNumber;
        }

        public void Reset()
        {
            State = DeckPlayState.Inactive;
            CandidateStartSeconds = 0;
            ActiveStartSeconds = 0;
            LastAudibleSeconds = 0;
            CurrentEntry = null;
        }

        internal void StartCandidate(double currentTime)
        {
            State = DeckPlayState.Candidate;
            CandidateStartSeconds = currentTime;
            LastAudibleSeconds = currentTime;
        }

        internal void ConfirmActive(double currentTime, int nextId)
        {
            State = DeckPlayState.ActivePlaying;
            ActiveStartSeconds = CandidateStartSeconds;
            LastAudibleSeconds = currentTime;

            CurrentEntry = new TrackEntry
            {
                Id = nextId,
                DeckNumber = DeckNumber,
                Title = string.IsNullOrWhiteSpace(CurrentTitle) ? $"Track {nextId}" : CurrentTitle,
                Artist = string.IsNullOrWhiteSpace(CurrentArtist) ? "Unknown Artist" : CurrentArtist,
                StartSeconds = ActiveStartSeconds,
                EndSeconds = currentTime,
                IsConfident = !string.IsNullOrWhiteSpace(CurrentTitle)
            };
        }

        internal void ConfirmActiveSuppressed(double currentTime)
        {
            State = DeckPlayState.ActivePlaying;
            ActiveStartSeconds = CandidateStartSeconds;
            LastAudibleSeconds = currentTime;
            CurrentEntry = null;
        }

        internal void TouchAudible(double currentTime)
        {
            LastAudibleSeconds = currentTime;
            if (CurrentEntry != null)
            {
                CurrentEntry.EndSeconds = currentTime;
            }
        }

        internal void EnterGap(double currentTime)
        {
            State = DeckPlayState.GapPending;
        }

        internal void ResumeActive(double currentTime)
        {
            State = DeckPlayState.ActivePlaying;
            LastAudibleSeconds = currentTime;
            if (CurrentEntry != null)
            {
                CurrentEntry.EndSeconds = currentTime;
            }
        }

        internal TrackEntry Terminate(double currentTime)
        {
            State = DeckPlayState.Inactive;
            if (CurrentEntry != null)
            {
                CurrentEntry.EndSeconds = LastAudibleSeconds;
                var finished = CurrentEntry;
                CurrentEntry = null;
                return finished;
            }
            return null;
        }
    }

    public sealed class AudibilityFsm
    {
        public const double DefaultChannelThreshold = 0.80; // 80%
        public const double DefaultMinAudibleDuration = 10.0; // 10s
        public const double DefaultMergeWindow = 15.0; // 15s
        public const double DefaultDuplicateCooldown = 300.0; // 5 minutes duplicate suppression

        private readonly double channelThreshold;
        private readonly double minAudibleDuration;
        private readonly double mergeWindow;
        private readonly double duplicateCooldownSeconds;

        private readonly DeckTrackTracker deck1 = new DeckTrackTracker(1);
        private readonly DeckTrackTracker deck2 = new DeckTrackTracker(2);
        private readonly List<TrackEntry> confirmedTracks = new List<TrackEntry>();
        private readonly Dictionary<string, double> confirmedTrackTimes = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private int nextTrackId = 1;
        private long structuralVersion;

        public long StructuralVersion => System.Threading.Interlocked.Read(ref structuralVersion);

        public double Channel1Fader { get; private set; }
        public double Channel2Fader { get; private set; }
        public double Crossfader { get; private set; } = 0.50; // Center

        public IReadOnlyList<TrackEntry> ConfirmedTracks => confirmedTracks.AsReadOnly();
        public DeckTrackTracker Deck1 => deck1;
        public DeckTrackTracker Deck2 => deck2;
        public double DuplicateCooldownSeconds => duplicateCooldownSeconds;
        public IReadOnlyDictionary<string, double> ConfirmedTrackAnchors => confirmedTrackTimes;

        public event Action<TrackEntry> OnTrackConfirmed;
        public event Action<TrackEntry> OnTrackUpdated;
        public event Action<TrackEntry> OnTrackCompleted;

        public AudibilityFsm(
            double channelThreshold = DefaultChannelThreshold,
            double minAudibleDuration = DefaultMinAudibleDuration,
            double mergeWindow = DefaultMergeWindow,
            double duplicateCooldown = DefaultDuplicateCooldown)
        {
            this.channelThreshold = channelThreshold;
            this.minAudibleDuration = minAudibleDuration;
            this.mergeWindow = mergeWindow;
            this.duplicateCooldownSeconds = duplicateCooldown;
        }

        public static string GetTrackKey(string artist, string title)
        {
            string a = (artist ?? "").Trim();
            string t = (title ?? "").Trim();
            if (string.IsNullOrEmpty(t)) return string.Empty;
            return $"{a}|{t}".ToLowerInvariant();
        }

        public void BindMidiParser(Midi14BitParser parser, Func<double> currentTimeProvider = null)
        {
            if (parser == null) throw new ArgumentNullException(nameof(parser));
            parser.FaderMoved += (s, e) =>
            {
                double currentTime = currentTimeProvider != null
                    ? currentTimeProvider()
                    : QpcClock.TicksToSeconds(e.QpcTicks);

                if (e.Fader == FlxFader.Channel1)
                {
                    UpdateFaders(e.Normalized, Channel2Fader, Crossfader, currentTime);
                }
                else if (e.Fader == FlxFader.Channel2)
                {
                    UpdateFaders(Channel1Fader, e.Normalized, Crossfader, currentTime);
                }
                else if (e.Fader == FlxFader.Crossfader)
                {
                    UpdateFaders(Channel1Fader, Channel2Fader, e.Normalized, currentTime);
                }
            };
        }

        public void ResetRecording()
        {
            deck1.Reset();
            deck2.Reset();
            confirmedTracks.Clear();
            confirmedTrackTimes.Clear();
            nextTrackId = 1;
            System.Threading.Interlocked.Increment(ref structuralVersion);
        }

        public void SetDeckMetadata(int deckNumber, string title, string artist, bool? isPlaying = null,
            double currentTime = 0.0)
        {
            var deck = deckNumber == 2 ? deck2 : deck1;
            if (deck.CurrentTitle == title && deck.CurrentArtist == artist && deck.IsPlaying == isPlaying) return;

            bool trackChanged = !string.IsNullOrWhiteSpace(deck.CurrentTitle) &&
                (!string.Equals(deck.CurrentTitle, title, StringComparison.Ordinal) ||
                 (!string.IsNullOrWhiteSpace(deck.CurrentArtist) && !string.IsNullOrWhiteSpace(artist) &&
                  !string.Equals(deck.CurrentArtist, artist, StringComparison.Ordinal)));
            if (trackChanged)
            {
                var finished = deck.Terminate(currentTime);
                if (finished != null)
                {
                    System.Threading.Interlocked.Increment(ref structuralVersion);
                    OnTrackCompleted?.Invoke(finished);
                }
            }

            deck.CurrentTitle = title;
            deck.CurrentArtist = artist;
            deck.IsPlaying = isPlaying;

            if (deck.CurrentEntry != null && !string.IsNullOrWhiteSpace(title))
            {
                string oldKey = GetTrackKey(deck.CurrentEntry.Artist, deck.CurrentEntry.Title);
                string newKey = GetTrackKey(artist, title);
                if (!string.IsNullOrEmpty(oldKey) && !string.IsNullOrEmpty(newKey) &&
                    !string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase))
                {
                    if (confirmedTrackTimes.TryGetValue(oldKey, out double t))
                    {
                        confirmedTrackTimes.Remove(oldKey);
                        if (!confirmedTrackTimes.ContainsKey(newKey))
                        {
                            confirmedTrackTimes[newKey] = t;
                        }
                    }
                }

                deck.CurrentEntry.Title = title;
                if (!string.IsNullOrWhiteSpace(artist)) deck.CurrentEntry.Artist = artist;
                deck.CurrentEntry.IsConfident = true;
                System.Threading.Interlocked.Increment(ref structuralVersion);
                OnTrackUpdated?.Invoke(deck.CurrentEntry);
            }
        }

        public void UpdateFaders(double ch1, double ch2, double xfader, double currentTime)
        {
            Channel1Fader = Math.Clamp(ch1, 0.0, 1.0);
            Channel2Fader = Math.Clamp(ch2, 0.0, 1.0);
            Crossfader = Math.Clamp(xfader, 0.0, 1.0);
            Tick(currentTime);
        }

        public void Tick(double currentTime)
        {
            bool deck1Audible = IsDeckAudible(Channel1Fader, Crossfader, isDeck1: true);
            bool deck2Audible = IsDeckAudible(Channel2Fader, Crossfader, isDeck1: false);

            ProcessDeck(deck1, deck1Audible && deck1.IsPlaying != false, currentTime);
            ProcessDeck(deck2, deck2Audible && deck2.IsPlaying != false, currentTime);
        }

        private bool IsDeckAudible(double chFader, double xfader, bool isDeck1)
        {
            if (chFader < channelThreshold) return false;

            // Crossfader check: 0.0 = hard left (Deck 1), 1.0 = hard right (Deck 2)
            if (isDeck1)
            {
                return xfader <= 0.90; // Deck 1 audible unless crossfader is hard right > 90%
            }
            else
            {
                return xfader >= 0.10; // Deck 2 audible unless crossfader is hard left < 10%
            }
        }

        private void ConfirmDeckCandidate(DeckTrackTracker deck, double currentTime)
        {
            string key = GetTrackKey(deck.CurrentArtist, deck.CurrentTitle);
            bool isDuplicate = false;

            if (!string.IsNullOrWhiteSpace(deck.CurrentTitle) && !string.IsNullOrWhiteSpace(key))
            {
                if (confirmedTrackTimes.TryGetValue(key, out double firstConfirmedTime))
                {
                    if (currentTime - firstConfirmedTime < duplicateCooldownSeconds)
                    {
                        // Duplicate played within 5-minute cooldown: suppress duplicate entry
                        isDuplicate = true;
                    }
                    else
                    {
                        // Cooldown expired: allow re-addition and update anchor to this play
                        confirmedTrackTimes[key] = currentTime;
                    }
                }
                else
                {
                    // First time this track is confirmed
                    confirmedTrackTimes[key] = currentTime;
                }
            }

            if (isDuplicate)
            {
                deck.ConfirmActiveSuppressed(currentTime);
            }
            else
            {
                deck.ConfirmActive(currentTime, nextTrackId++);
                confirmedTracks.Add(deck.CurrentEntry);
                System.Threading.Interlocked.Increment(ref structuralVersion);
                OnTrackConfirmed?.Invoke(deck.CurrentEntry);
            }
        }

        private void ProcessDeck(DeckTrackTracker deck, bool isAudible, double currentTime)
        {
            switch (deck.State)
            {
                case DeckPlayState.Inactive:
                    if (isAudible)
                    {
                        deck.StartCandidate(currentTime);
                    }
                    break;

                case DeckPlayState.Candidate:
                    if (isAudible)
                    {
                        if (currentTime - deck.CandidateStartSeconds >= minAudibleDuration)
                        {
                            ConfirmDeckCandidate(deck, currentTime);
                        }
                    }
                    else
                    {
                        deck.Reset(); // Drop candidate if fader lowered before 10s
                    }
                    break;

                case DeckPlayState.ActivePlaying:
                    if (isAudible)
                    {
                        deck.TouchAudible(currentTime);
                        OnTrackUpdated?.Invoke(deck.CurrentEntry);
                    }
                    else
                    {
                        deck.EnterGap(currentTime);
                    }
                    break;

                case DeckPlayState.GapPending:
                    if (isAudible)
                    {
                        deck.ResumeActive(currentTime);
                        OnTrackUpdated?.Invoke(deck.CurrentEntry);
                    }
                    else if (currentTime - deck.LastAudibleSeconds >= mergeWindow)
                    {
                        var finished = deck.Terminate(currentTime);
                        if (finished != null)
                        {
                            System.Threading.Interlocked.Increment(ref structuralVersion);
                            OnTrackCompleted?.Invoke(finished);
                        }
                    }
                    break;
            }
        }

        public void StopAll(double currentTime)
        {
            if (deck1.State == DeckPlayState.Candidate && (currentTime - deck1.CandidateStartSeconds >= minAudibleDuration))
            {
                ConfirmDeckCandidate(deck1, currentTime);
            }
            if (deck2.State == DeckPlayState.Candidate && (currentTime - deck2.CandidateStartSeconds >= minAudibleDuration))
            {
                ConfirmDeckCandidate(deck2, currentTime);
            }

            var t1 = deck1.Terminate(currentTime);
            if (t1 != null)
            {
                System.Threading.Interlocked.Increment(ref structuralVersion);
                OnTrackCompleted?.Invoke(t1);
            }

            var t2 = deck2.Terminate(currentTime);
            if (t2 != null)
            {
                System.Threading.Interlocked.Increment(ref structuralVersion);
                OnTrackCompleted?.Invoke(t2);
            }
        }
    }
}
