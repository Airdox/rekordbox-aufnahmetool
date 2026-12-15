using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace DjStudio.Core.Tracklist
{
    public sealed class RekordboxMetadataPoller : IDisposable
    {
        private static readonly Regex TitleSplitRegex = new Regex(@"^(.+?)(?:\s{2,}|\s+-\s+)(.+)$", RegexOptions.Compiled);
        private static readonly Regex PercentRegex = new Regex(@"(\d+)\s*%", RegexOptions.Compiled);

        private sealed class DeckControls
        {
            public AutomationElement Title, Artist, Seconds, Tenths, Fader;
            public string PreviousTitle, PreviousArtist;
            public double? PreviousPosition;
            public long LastProgress;
        }

        private sealed class Reading
        {
            public long Timestamp;
            public DeckMetadata[] Decks;
        }

        private readonly Thread worker;
        private volatile bool stopping;
        private volatile Reading reading;

        public RekordboxMetadataPoller()
        {
            enumWindowsCallback = EnumWindowCallback;
            worker = new Thread(Poll) { IsBackground = true, Name = "Rekordbox_UIA" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        public DeckMetadata[] ReadDecks()
        {
            var current = reading;
            return current != null && Environment.TickCount64 - current.Timestamp < 2500 ? current.Decks : null;
        }

        private void Poll()
        {
            var decks = new List<DeckControls>();
            AutomationElement crossfader = null;
            IntPtr currentWindow = IntPtr.Zero;
            long scanAgain = 0, previousPoll = 0;
            while (!stopping)
            {
                long now = Environment.TickCount64;
                try
                {
                    if (now >= scanAgain)
                    {
                        var handle = FindRekordboxWindow();
                        if (handle != currentWindow || (handle != IntPtr.Zero && decks.Count != 2))
                        {
                            currentWindow = handle;
                            decks.Clear();
                            crossfader = null;
                            if (handle != IntPtr.Zero) Discover(handle, decks, out crossfader);
                        }
                        scanAgain = now + (handle == IntPtr.Zero ? 3000 : 1800);
                    }
                    if (decks.Count == 2)
                    {
                        double? crossfaderPosition = ReadFader(crossfader);
                        var values = new DeckMetadata[decks.Count];
                        for (int i = 0; i < decks.Count; i++)
                        {
                            var deck = decks[i];
                            string title = deck.Title.Current.Name;
                            string artist = deck.Artist.Current.Name;
                            if (string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(title))
                            {
                                var splitMatch = TitleSplitRegex.Match(title);
                                if (splitMatch.Success)
                                {
                                    artist = splitMatch.Groups[1].Value.Trim();
                                    title = splitMatch.Groups[2].Value.Trim();
                                }
                            }
                            var position = RekordboxDeckLayout.ReadPosition(deck.Seconds.Current.Name, deck.Tenths.Current.Name);
                            bool sameTrack = title == deck.PreviousTitle && artist == deck.PreviousArtist;
                            if (!sameTrack) deck.LastProgress = 0;
                            var progress = position - deck.PreviousPosition;
                            bool moved = sameTrack && progress >= 0.05 && progress <= (now - previousPoll) / 400.0 + 0.35;
                            if (moved) deck.LastProgress = now;
                            var metadata = new DeckMetadata
                            {
                                DeckNumber = i + 1,
                                Title = title,
                                Artist = artist,
                                ChannelFader = ReadFader(deck.Fader),
                                Crossfader = crossfaderPosition,
                                IsPlaying = deck.LastProgress != 0 && now - deck.LastProgress <= 1100
                            };
                            if (!metadata.IsLoaded)
                            {
                                metadata.Title = null;
                                metadata.Artist = null;
                                metadata.IsPlaying = false;
                            }
                            values[i] = metadata;
                            deck.PreviousTitle = title;
                            deck.PreviousArtist = artist;
                            deck.PreviousPosition = position;
                        }
                        reading = new Reading { Timestamp = now, Decks = values };
                    }
                    else
                    {
                        reading = null;
                    }
                    previousPoll = now;
                }
                catch (Exception ex) when (ex is ElementNotAvailableException || ex is COMException ||
                    ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                {
                    currentWindow = IntPtr.Zero;
                    decks.Clear();
                    scanAgain = now + 1500;
                }
                Thread.Sleep(currentWindow == IntPtr.Zero ? 600 : 350);
            }
        }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        private IntPtr FindRekordboxWindow()
        {
            var processes = Process.GetProcessesByName("rekordbox");
            if (processes.Length == 0) return IntPtr.Zero;

            rekordboxPids.Clear();
            foreach (var process in processes)
            {
                rekordboxPids.Add((uint)process.Id);
                process.Dispose();
            }

            foundWindow = IntPtr.Zero;
            EnumWindows(enumWindowsCallback, IntPtr.Zero);
            return foundWindow;
        }

        private readonly HashSet<uint> rekordboxPids = new HashSet<uint>();
        private readonly System.Text.StringBuilder windowTitleSb = new System.Text.StringBuilder(256);
        private EnumWindowsProc enumWindowsCallback;
        private IntPtr foundWindow;

        private bool EnumWindowCallback(IntPtr hWnd, IntPtr lParam)
        {
            if (IsWindowVisible(hWnd))
            {
                GetWindowThreadProcessId(hWnd, out uint pid);
                if (rekordboxPids.Contains(pid))
                {
                    windowTitleSb.Clear();
                    GetWindowText(hWnd, windowTitleSb, 256);
                    if (windowTitleSb.Length >= 9 &&
                        windowTitleSb.ToString().StartsWith("rekordbox", StringComparison.OrdinalIgnoreCase))
                    {
                        foundWindow = hWnd;
                        return false;
                    }
                }
            }
            return true;
        }

        private static void Discover(IntPtr handle, List<DeckControls> decks, out AutomationElement crossfader)
        {
            crossfader = null;
            var root = AutomationElement.FromHandle(handle);
            var type = AutomationElement.ControlTypeProperty;
            var condition = new OrCondition(new PropertyCondition(type, ControlType.Text),
                new PropertyCondition(type, ControlType.Slider));
            var cache = new CacheRequest { TreeFilter = Automation.RawViewCondition };
            cache.Add(type);
            cache.Add(AutomationElement.NameProperty);
            cache.Add(AutomationElement.HelpTextProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);
            var labels = new List<RekordboxText>();
            var elements = new List<AutomationElement>();
            var faders = new List<AutomationElement>();
            using (cache.Activate())
            {
                foreach (AutomationElement element in root.FindAll(TreeScope.Descendants, condition))
                {
                    var field = element.Cached;
                    var rect = field.BoundingRectangle;
                    if (field.ControlType == ControlType.Text)
                    {
                        elements.Add(element);
                        labels.Add(new RekordboxText { Name = field.Name, HelpText = field.HelpText, X = rect.X });
                        continue;
                    }
                    string description = field.Name + " " + field.HelpText;
                    if (description.IndexOf("crossfader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        description.IndexOf("cross fader", StringComparison.OrdinalIgnoreCase) >= 0)
                        crossfader = element;
                    else if (description.IndexOf("kanalfader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        description.IndexOf("channel fader", StringComparison.OrdinalIgnoreCase) >= 0)
                        faders.Add(element);
                }
            }
            var indexes = RekordboxDeckLayout.FindDecks(labels);
            if (indexes.Count != 2) return;
            faders.Sort((left, right) => left.Cached.BoundingRectangle.X.CompareTo(right.Cached.BoundingRectangle.X));
            for (int i = 0; i < indexes.Count; i++)
            {
                int index = indexes[i];
                decks.Add(new DeckControls
                {
                    Title = elements[index - 3],
                    Artist = elements[index - 2],
                    Seconds = elements[index + 3],
                    Tenths = elements[index + 4],
                    Fader = faders.Count == 2 ? faders[i] : null
                });
            }
        }

        private static double? ReadFader(AutomationElement element)
        {
            if (element == null) return null;
            if (element.TryGetCurrentPattern(RangeValuePattern.Pattern, out object pattern))
            {
                var range = ((RangeValuePattern)pattern).Current;
                if (range.Maximum > range.Minimum)
                    return Math.Clamp((range.Value - range.Minimum) / (range.Maximum - range.Minimum), 0, 1);
            }
            string text = element.Current.Name;
            var match = PercentRegex.Match(text ?? "");
            if (match.Success && int.TryParse(match.Groups[1].Value, out int percent))
                return Math.Clamp(percent / 100.0, 0, 1);
            return null;
        }

        public void Dispose()
        {
            stopping = true;
        }
    }
}
