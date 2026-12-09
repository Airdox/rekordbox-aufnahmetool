using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DjStudio.Core.Audio;
using DjStudio.Core.Common;
using DjStudio.Core.Export;
using DjStudio.Core.Midi;
using DjStudio.Core.Storage;
using DjStudio.Core.Tracklist;

namespace DjStudio.Tests
{
    public static class TestRunner
    {
        private static int passed = 0;
        private static int failed = 0;

        public static int Main()
        {
            Console.WriteLine("==================================================");
            Console.WriteLine("DJ RECORDING STUDIO · UNIT & INTEGRATION TEST SUITE");
            Console.WriteLine("==================================================");

            RunTest("RingBuffer: Enqueue, Dequeue and Capacity", TestRingBuffer);
            RunTest("Storage: ResilientWavWriter and Checkpoints", TestWavWriter);
            RunTest("Storage: WavRecovery after Process Interruption", TestWavRecovery);
            RunTest("Storage: DiskSpaceMonitor", TestDiskSpace);
            RunTest("MIDI: 14-Bit Parser and Hysteresis", TestMidiParser);
            RunTest("Tracklist: Audibility FSM 80/50/10 and 15s Merge Window", TestAudibilityFsm);
            RunTest("Tracklist: Crossfader Suppression", TestCrossfaderSuppression);
            RunTest("Export: AtomicPublisher Collision Protection", TestAtomicPublisher);
            RunTest("Export: Pipeline to MP3 & FLAC with CUE Sheet", TestExportPipeline);
            RunTest("Session: RecordingSession Lifecycle & Integration", TestRecordingSession);
            RunTest("Tracklist: Metadata Provider & FSM Integration", TestMetadataProvider);
            RunTest("Tracklist: Rekordbox deck labels, playback, switch and reset", TestRekordboxTrackSwitch);
            RunTest("Tracklist: Track confirmation thread-safety past 10s (Bug 1 regression)", TestTrackConfirmationThreadSafety);
            RunTest("Tracklist: 5-Minute Duplicate Suppression and Cooldown Expiry (Prio 4)", TestDuplicateTrackSuppression);
            RunTest("Audio: ITU-R BS.1770 True Peak 4x Oversampling & Waveform History (Prio 5)", TestTruePeakAndWaveformHistory);
            RunTest("Export: CUE Sheet Cumulative Minutes > 60min & Track Formatting", TestLongTrackCueSheet);
            RunTest("Export: Codec-Specific Integrity & Duration Asymmetry Validation", TestExportValidatorIntegrity);
            RunTest("Export: Protection of Source WAV for WAV Target and Failure Scenarios", TestExportPipelineSourceWavProtection);

            Console.WriteLine("--------------------------------------------------");
            Console.WriteLine($"RESULTS: {passed} passed, {failed} failed. Total: {passed + failed}");
            Console.WriteLine("==================================================");

            return failed == 0 ? 0 : 1;
        }

        private static void RunTest(string name, Action testAction)
        {
            try
            {
                testAction();
                Console.WriteLine($"[PASS] {name}");
                passed++;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[FAIL] {name}: {ex.Message}");
                failed++;
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void TestRingBuffer()
        {
            var ring = new AudioRingBuffer(16);
            Assert(ring.Capacity == 16, "Capacity should be 16");
            Assert(ring.Count == 0, "Initial count should be 0");

            byte[] dummy = new byte[8];
            for (int i = 0; i < 16; i++)
            {
                bool ok = ring.TryEnqueue(new AudioPacket(dummy, 1, 1000 + i, (ulong)i, 0));
                Assert(ok, $"Enqueue failed at {i}");
            }
            Assert(ring.Count == 16, "Buffer should be full (16)");

            // Overflow attempt
            bool overflow = ring.TryEnqueue(new AudioPacket(dummy, 1, 2000, 16, 0));
            Assert(!overflow, "Overflow packet should not be enqueued");
            Assert(ring.DroppedPackets == 1, "Dropped packets should be 1");

            // Dequeue all
            for (int i = 0; i < 16; i++)
            {
                bool ok = ring.TryDequeue(out AudioPacket p);
                Assert(ok, $"Dequeue failed at {i}");
                Assert(p.DevicePosition == (ulong)i, "Device position mismatch");
            }
            Assert(ring.Count == 0, "Buffer should be empty");
        }

        private static void TestWavWriter()
        {
            string tempWav = Path.Combine(Path.GetTempPath(), $"test_writer_{Guid.NewGuid():N}.wav");
            try
            {
                using (var writer = new ResilientWavWriter(tempWav, 2, 48000, 16, false))
                {
                    byte[] frame = new byte[4]; // 2 channels * 2 bytes = 4 bytes/frame
                    for (int i = 0; i < 4800; i++) // 0.1s
                    {
                        writer.WriteBytes(frame, 0, frame.Length);
                    }
                    Assert(writer.FramesWritten == 4800, "FramesWritten should be 4800");
                    writer.Checkpoint();
                }

                Assert(File.Exists(tempWav), "File must exist");
                var fi = new FileInfo(tempWav);
                Assert(fi.Length == 44 + 4800 * 4, $"File size mismatch: {fi.Length}");
            }
            finally
            {
                if (File.Exists(tempWav)) File.Delete(tempWav);
            }
        }

        private static void TestWavRecovery()
        {
            string crashWav = Path.Combine(Path.GetTempPath(), $"test_crash_{Guid.NewGuid():N}.wav");
            try
            {
                // Write a file simulating a crash: header says 0 frames, trailing 2 incomplete bytes
                using (var fs = new FileStream(crashWav, FileMode.Create))
                using (var bw = new BinaryWriter(fs))
                {
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write((uint)0); // Unfinalized RIFF size
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                    bw.Write((uint)16);
                    bw.Write((ushort)1); // PCM
                    bw.Write((ushort)2); // 2 channels
                    bw.Write((uint)48000);
                    bw.Write((uint)(48000 * 4));
                    bw.Write((ushort)4); // blockAlign
                    bw.Write((ushort)16); // bits
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                    bw.Write((uint)0); // Unfinalized data size

                    // Write 100 complete frames (400 bytes) + 2 incomplete bytes (402 bytes total)
                    byte[] pcm = new byte[402];
                    bw.Write(pcm);
                }

                var result = WavRecovery.Repair(crashWav);
                Assert(result.Succeeded, "Recovery should succeed");
                Assert(result.HeaderWasRepaired, "Header must be marked repaired");
                Assert(result.RecoveredFrames == 100, $"Expected 100 frames, recovered {result.RecoveredFrames}");
                Assert(result.DiscardedIncompleteBytes == 2, $"Expected 2 discarded bytes, got {result.DiscardedIncompleteBytes}");
                Assert(new FileInfo(crashWav).Length == 44 + 400, "Repaired file length should be 444 bytes");
            }
            finally
            {
                if (File.Exists(crashWav)) File.Delete(crashWav);
            }
        }

        private static void TestDiskSpace()
        {
            var info = DiskSpaceMonitor.Check(".");
            Assert(info.TotalBytes > 0, "Total bytes must be > 0");
            Assert(info.FreeBytesAvailable > 0, "Free bytes must be > 0");
            Assert(DiskSpaceMonitor.HasSufficientSpace(".", 0.1), "Should have >= 100MB");
        }

        private static void TestMidiParser()
        {
            var parser = new Midi14BitParser(hysteresisThreshold: 0);
            int lastCh1 = -1;
            int lastCh2 = -1;
            int lastXf = -1;

            parser.FaderMoved += (s, e) =>
            {
                if (e.Fader == FlxFader.Channel1) lastCh1 = e.Raw14BitValue;
                if (e.Fader == FlxFader.Channel2) lastCh2 = e.Raw14BitValue;
                if (e.Fader == FlxFader.Crossfader) lastXf = e.Raw14BitValue;
            };

            // Feed Channel 1: MSB 127, LSB 127 -> 16383 (100%)
            parser.ProcessMessage(0xB0, 0x13, 127);
            parser.ProcessMessage(0xB0, 0x33, 127);
            Assert(lastCh1 == 16383, $"Ch1 should be 16383, got {lastCh1}");
            Assert(Math.Abs(parser.Channel1Normalized - 1.0) < 0.001, "Normalized should be 1.0");

            // Feed Channel 1: MSB 0, LSB 0 -> 0 (0%)
            parser.ProcessMessage(0xB0, 0x13, 0);
            parser.ProcessMessage(0xB0, 0x33, 0);
            Assert(lastCh1 == 0, $"Ch1 should be 0, got {lastCh1}");

            // Feed Channel 2: MSB 64, LSB 0 -> 8192 (50%)
            parser.ProcessMessage(0xB1, 0x13, 64);
            parser.ProcessMessage(0xB1, 0x33, 0);
            Assert(lastCh2 == 8192, $"Ch2 should be 8192, got {lastCh2}");

            // Feed Crossfader: MSB 127, LSB 127 -> 16383
            parser.ProcessMessage(0xB6, 0x1F, 127);
            parser.ProcessMessage(0xB6, 0x3F, 127);
            Assert(lastXf == 16383, $"Xfader should be 16383, got {lastXf}");
        }

        private static void TestAudibilityFsm()
        {
            var fsm = new AudibilityFsm(channelThreshold: 0.80, minAudibleDuration: 10.0, mergeWindow: 15.0);
            fsm.SetDeckMetadata(1, "Test Track A", "Artist A");

            int confirmedCount = 0;
            TrackEntry confirmedEntry = null;
            fsm.OnTrackConfirmed += e => { confirmedCount++; confirmedEntry = e; };

            // At t = 0s: Fader at 79% (below 80% threshold)
            fsm.UpdateFaders(0.79, 0.0, 0.50, 0.0);
            Assert(fsm.Deck1.State == DeckPlayState.Inactive, "Should be Inactive at 79%");

            // At t = 1s: Fader raised to 85% -> becomes Candidate
            fsm.UpdateFaders(0.85, 0.0, 0.50, 1.0);
            Assert(fsm.Deck1.State == DeckPlayState.Candidate, "Should be Candidate at 85%");

            // At t = 9s: 8 seconds elapsed -> still Candidate
            fsm.Tick(9.0);
            Assert(fsm.Deck1.State == DeckPlayState.Candidate, "Should still be Candidate at 8s elapsed");
            Assert(confirmedCount == 0, "Should not be confirmed yet");

            // At t = 11.1s: 10.1s elapsed -> CONFIRMED!
            fsm.Tick(11.1);
            Assert(fsm.Deck1.State == DeckPlayState.ActivePlaying, "Should be ActivePlaying");
            Assert(confirmedCount == 1, "Track should be confirmed");
            Assert(confirmedEntry.StartSeconds == 1.0, "StartSeconds must retroactively point to t = 1.0s");
            Assert(confirmedEntry.Title == "Test Track A", "Title should match metadata");

            // At t = 20s: Drop fader for 5s (quick cut)
            fsm.UpdateFaders(0.0, 0.0, 0.50, 20.0);
            Assert(fsm.Deck1.State == DeckPlayState.GapPending, "Should be GapPending");

            // At t = 24s: Raise fader back before 15s window expires
            fsm.UpdateFaders(0.85, 0.0, 0.50, 24.0);
            Assert(fsm.Deck1.State == DeckPlayState.ActivePlaying, "Should resume ActivePlaying");
            Assert(confirmedCount == 1, "Must NOT create a duplicate track on quick fader drop");

            // At t = 40s: Drop fader again
            fsm.UpdateFaders(0.0, 0.0, 0.50, 40.0);
            // At t = 56s: 16s elapsed in gap (> 15s merge window) -> Terminated!
            fsm.Tick(56.0);
            Assert(fsm.Deck1.State == DeckPlayState.Inactive, "Should be Inactive after 15s gap");
        }

        private static void TestCrossfaderSuppression()
        {
            var fsm = new AudibilityFsm(channelThreshold: 0.80, minAudibleDuration: 10.0, mergeWindow: 15.0);

            // Channel 2 is 100%, but Crossfader is hard left 0.0 (Deck 1 only)
            fsm.UpdateFaders(0.0, 1.0, 0.0, 0.0);
            Assert(fsm.Deck2.State == DeckPlayState.Inactive, "Deck 2 should be inactive when crossfader is hard left");

            // Move Crossfader to center (0.50) -> Deck 2 becomes candidate
            fsm.UpdateFaders(0.0, 1.0, 0.50, 1.0);
            Assert(fsm.Deck2.State == DeckPlayState.Candidate, "Deck 2 should become Candidate when crossfader opened");
        }

        private static void TestDuplicateTrackSuppression()
        {
            // Cooldown of 300.0s (5 minutes), 10s minimum audibility
            var fsm = new AudibilityFsm(channelThreshold: 0.80, minAudibleDuration: 10.0, mergeWindow: 15.0, duplicateCooldown: 300.0);
            fsm.SetDeckMetadata(1, "Deep In The Night", "Serge Devant");
            fsm.SetDeckMetadata(2, "Strobe", "deadmau5");

            // 1. Play Track A on Deck 1 at t = 0s
            fsm.UpdateFaders(1.0, 0.0, 0.50, 0.0);
            Assert(fsm.Deck1.State == DeckPlayState.Candidate, "Deck 1 should be Candidate at t=0");

            // At t = 10.5s: Confirmed!
            fsm.Tick(10.5);
            Assert(fsm.Deck1.State == DeckPlayState.ActivePlaying, "Deck 1 should be ActivePlaying");
            Assert(fsm.ConfirmedTracks.Count == 1, "Track A should be confirmed (count=1)");
            Assert(fsm.ConfirmedTracks[0].Title == "Deep In The Night", "First track should be Track A");

            // At t = 30s: Fade out Deck 1
            fsm.UpdateFaders(0.0, 0.0, 0.50, 30.0);
            // At t = 46s: 16s elapsed in gap (> 15s merge window) -> Terminated
            fsm.Tick(46.0);
            Assert(fsm.Deck1.State == DeckPlayState.Inactive, "Deck 1 should be Inactive after gap");

            // 2. Play Track B on Deck 2 at t = 50s
            fsm.UpdateFaders(0.0, 1.0, 0.50, 50.0);
            Assert(fsm.Deck2.State == DeckPlayState.Candidate, "Deck 2 should be Candidate");
            // At t = 60.5s: Confirmed!
            fsm.Tick(60.5);
            Assert(fsm.ConfirmedTracks.Count == 2, "Track B should be confirmed (count=2)");
            Assert(fsm.ConfirmedTracks[1].Title == "Strobe", "Second track should be Track B");

            // 3. Play Track A AGAIN on Deck 1 at t = 70s (< 300s since 10.5s initial confirmation)
            fsm.UpdateFaders(1.0, 1.0, 0.50, 70.0);
            Assert(fsm.Deck1.State == DeckPlayState.Candidate, "Deck 1 should be Candidate");
            // At t = 81.0s: 11s elapsed -> eligible for confirmation, but within 300s cooldown!
            fsm.Tick(81.0);
            Assert(fsm.Deck1.State == DeckPlayState.ActivePlaying, "Deck 1 state should still be ActivePlaying");
            Assert(fsm.ConfirmedTracks.Count == 2, "Track A must be SUPPRESSED as duplicate! Count must remain 2");

            // Fade out Deck 1 at t = 100s
            fsm.UpdateFaders(0.0, 1.0, 0.50, 100.0);
            fsm.Tick(116.0); // Terminated

            // 4. Play Track A AGAIN at t = 280s (280 - 10.5 = 269.5 < 300s)
            fsm.UpdateFaders(1.0, 0.0, 0.50, 280.0);
            fsm.Tick(291.0); // 11s elapsed
            Assert(fsm.ConfirmedTracks.Count == 2, "Track A still within 5-min cooldown! Count must remain 2");
            fsm.UpdateFaders(0.0, 0.0, 0.50, 300.0);
            fsm.Tick(316.0); // Terminated

            // 5. Cooldown expiration test: At t = 312s, 312 - 10.5 = 301.5 >= 300s!
            fsm.UpdateFaders(1.0, 0.0, 0.50, 312.0);
            Assert(fsm.Deck1.State == DeckPlayState.Candidate, "Deck 1 Candidate for re-play after cooldown");
            // At t = 323.0s: 11s elapsed -> Cooldown expired -> CONFIRMED as new track!
            fsm.Tick(323.0);
            Assert(fsm.ConfirmedTracks.Count == 3, "Track A must be CONFIRMED after 5-min cooldown expired! Count must be 3");
            Assert(fsm.ConfirmedTracks[2].Title == "Deep In The Night", "Third track must be Track A re-added");

            // 6. Provisional play test: Track C fader up for only 5s (< 10s min audibility)
            fsm.SetDeckMetadata(2, "Ghosts 'n' Stuff", "deadmau5");
            fsm.UpdateFaders(1.0, 1.0, 0.50, 330.0);
            fsm.Tick(335.0); // only 5s
            fsm.UpdateFaders(1.0, 0.0, 0.50, 335.1); // Deck 2 lowered before 10s
            fsm.Tick(336.0);
            Assert(fsm.Deck2.State == DeckPlayState.Inactive, "Deck 2 provisional candidate must be dropped");
            Assert(fsm.ConfirmedTracks.Count == 3, "Provisional play must not confirm track");

            // Now play Track C properly at t = 340s
            fsm.UpdateFaders(1.0, 1.0, 0.50, 340.0);
            fsm.Tick(351.0); // 11s elapsed -> CONFIRMED!
            Assert(fsm.ConfirmedTracks.Count == 4, "Track C must be confirmed (provisional play did not block it)");
            Assert(fsm.ConfirmedTracks[3].Title == "Ghosts 'n' Stuff", "Fourth track must be Track C");
        }

        private static void TestAtomicPublisher()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"test_pub_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            string staging = Path.Combine(dir, "temp.partial");
            string dest = Path.Combine(dir, "final.mp3");

            try
            {
                File.WriteAllText(staging, "sample data");
                AtomicPublisher.Publish(staging, dest);

                Assert(!File.Exists(staging), "Staging file should be moved");
                Assert(File.Exists(dest), "Destination file should exist");
                Assert(File.ReadAllText(dest) == "sample data", "Content should match");

                // Collision test: publishing to existing destination must throw
                File.WriteAllText(staging, "new data");
                bool caught = false;
                try
                {
                    AtomicPublisher.Publish(staging, dest);
                }
                catch (IOException)
                {
                    caught = true;
                }
                Assert(caught, "Collision should throw IOException");
                Assert(File.ReadAllText(dest) == "sample data", "Destination should remain untouched");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestExportPipeline()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"test_export_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            string srcWav = Path.Combine(dir, "record.wav");

            try
            {
                // Create 1.0s synthetic 48kHz stereo 16-bit WAV
                using (var writer = new ResilientWavWriter(srcWav, 2, 48000, 16, false))
                {
                    byte[] pcm = new byte[48000 * 4];
                    // Fill simple sine tone
                    for (int i = 0; i < 48000; i++)
                    {
                        short val = (short)(Math.Sin(2 * Math.PI * 440 * i / 48000) * 16000);
                        byte b1 = (byte)(val & 0xFF);
                        byte b2 = (byte)((val >> 8) & 0xFF);
                        pcm[i * 4] = b1;
                        pcm[i * 4 + 1] = b2;
                        pcm[i * 4 + 2] = b1;
                        pcm[i * 4 + 3] = b2;
                    }
                    writer.WriteBytes(pcm, 0, pcm.Length);
                }

                var tracks = new List<TrackEntry>
                {
                    new TrackEntry { Id = 1, DeckNumber = 1, Title = "Intro Track", Artist = "DJ Antigravity", StartSeconds = 0.0, EndSeconds = 1.0 }
                };

                var options = new ExportOptions
                {
                    TargetFormat = "mp3",
                    Mp3Bitrate = "192k",
                    OutputDirectory = dir,
                    OutputBaseName = "set_20261115",
                    PreserveSourceWav = false, // Verify one final audio file rule!
                    Tracklist = tracks,
                    Title = "Live at Club",
                    Artist = "DJ Antigravity",
                    Album = "Tour 2026",
                    Genre = "Techno",
                    Year = "2026",
                    Date = "2026-11-16",
                    Comment = "Recorded with DJ Recording Studio"
                };

                var report = ExportPipeline.Execute(srcWav, options);
                Assert(report.Succeeded, $"Export should succeed: {report.ErrorMessage}");
                Assert(File.Exists(report.FinalAudioPath), "Final MP3 must exist");
                Assert(File.Exists(report.CueSheetPath), "CUE sheet must exist");
                Assert(File.Exists(report.TracklistTextPath), "Tracklist TXT must exist");
                Assert(Math.Abs(report.DurationSeconds - 1.0) < 0.25, $"Duration should be ~1.0s, was {report.DurationSeconds}");

                // One final audio file rule: Source WAV must be deleted!
                Assert(!File.Exists(srcWav), "Temporary source WAV must be deleted upon successful export");

                // No partial or staging files left behind
                var partials = Directory.GetFiles(dir, "*.partial");
                Assert(partials.Length == 0, "No .partial files may remain in export directory");
                var tmps = Directory.GetFiles(dir, ".tmp_*");
                Assert(tmps.Length == 0, "No .tmp_* staging files may remain in export directory");

                // Check CUE content
                string cueText = File.ReadAllText(report.CueSheetPath);
                Assert(cueText.Contains("PERFORMER \"DJ Antigravity\""), "CUE sheet must contain PERFORMER");
                Assert(cueText.Contains("TITLE \"Live at Club\""), "CUE sheet must contain TITLE");
                Assert(cueText.Contains("REM GENRE \"Techno\""), "CUE sheet must contain REM GENRE");
                Assert(cueText.Contains("FILE \"set_20261115.mp3\" MP3"), "CUE sheet must reference MP3 audio file");

                // Check TXT content
                string txtText = File.ReadAllText(report.TracklistTextPath);
                Assert(txtText.Contains("Mix:      Live at Club"), "TXT must contain Mix Title");
                Assert(txtText.Contains("DJ:       DJ Antigravity"), "TXT must contain DJ");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestRecordingSession()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"test_sess_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);

            try
            {
                using (var session = new DjStudio.Core.Session.RecordingSession())
                {
                    Assert(!session.IsRecording, "Should not be recording initially");
                    Assert(session.Tracklist != null, "Tracklist FSM must not be null");
                    Assert(session.Midi != null, "MIDI parser must not be null");
                    Assert(session.Audio != null, "Audio engine must not be null");

                    // Feed synthetic MIDI events into session's parser
                    session.Midi.ProcessMessage(0xB0, 0x13, 127);
                    session.Midi.ProcessMessage(0xB0, 0x33, 127);
                    Assert(session.Midi.Channel1Value == 16383, "Ch1 should be 100%");
                }
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestRekordboxTrackSwitch()
        {
            var labels = new List<RekordboxText>();
            labels.Add(new RekordboxText { Name = "Unrelated library text", X = 100 });
            foreach (var source in new[]
            {
                (Title: "Second track", Artist: "Second artist", Anchor: "Key: Am", X: 1800),
                (Title: "First track", Artist: "First artist", Anchor: "Tonart: C", X: 1100)
            })
            {
                labels.Add(new RekordboxText { Name = source.Title });
                labels.Add(new RekordboxText { Name = source.Artist });
                labels.Add(new RekordboxText { Name = "125.00" });
                labels.Add(new RekordboxText { HelpText = source.Anchor, X = source.X });
                labels.Add(new RekordboxText { Name = "-04:12" });
                labels.Add(new RekordboxText { Name = ".1" });
                labels.Add(new RekordboxText { Name = "00:02" });
                labels.Add(new RekordboxText { Name = ",5" });
            }
            var decks = RekordboxDeckLayout.FindDecks(labels);
            Assert(decks.Count == 2 && decks[0] > decks[1], "Deck slots must be ordered left to right");
            Assert(RekordboxDeckLayout.ReadPosition("02:14", ",5") == 134.5, "Deck elapsed clock parsing");

            var fsm = new AudibilityFsm();
            for (int i = 0; i < decks.Count; i++)
            {
                int index = decks[i];
                fsm.SetDeckMetadata(i + 1, labels[index - 3].Name, labels[index - 2].Name, i == 0);
            }
            fsm.UpdateFaders(1, 1, 0.5, 0);
            fsm.Tick(10.5);
            Assert(fsm.ConfirmedTracks.Count == 1, "A loaded but paused deck must not be listed");
            fsm.SetDeckMetadata(1, "First track", "First artist", false, 15);
            fsm.SetDeckMetadata(2, "Second track", "Second artist", true, 15);
            fsm.Tick(15);
            fsm.Tick(26);
            var tracks = fsm.ConfirmedTracks;
            Assert(tracks.Count == 2 && tracks[0].DeckNumber == 1 && tracks[1].DeckNumber == 2, "Switch order");
            Assert(tracks[0].Title == "First track" && tracks[0].Artist == "First artist", "Deck 1 metadata");
            Assert(tracks[1].Title == "Second track" && tracks[1].Artist == "Second artist", "Deck 2 metadata");

            fsm.SetDeckMetadata(2, "Reloaded track", "New artist", true, 27);
            fsm.Tick(27);
            fsm.Tick(37.1);
            Assert(tracks.Count == 3 && tracks[1].Title == "Second track", "Reloading must preserve previous metadata");
            Assert(tracks[2].Title == "Reloaded track", "Reload should start a new entry");
            fsm.ResetRecording();
            Assert(fsm.ConfirmedTracks.Count == 0, "Next recording must start with an empty tracklist");
        }

        private static void TestMetadataProvider()
        {
            var provider = new DjStudio.Core.Tracklist.ManualMetadataProvider();
            provider.SetDeck(1, "Seven Cities", "Solarstone");
            
            var meta1 = provider.ReadDeck(1);
            Assert(meta1.IsLoaded, "Deck 1 should report loaded");
            Assert(meta1.Title == "Seven Cities", "Deck 1 title match");
            Assert(meta1.Artist == "Solarstone", "Deck 1 artist match");

            var meta2 = provider.ReadDeck(2);
            Assert(!meta2.IsLoaded, "Deck 2 should report not loaded");

            var fsm = new DjStudio.Core.Tracklist.AudibilityFsm();
            provider.UpdateAudibilityFsm(fsm);
            Assert(fsm.Deck1.CurrentTitle == "Seven Cities", "FSM Deck 1 title should update");
            Assert(fsm.Deck1.CurrentArtist == "Solarstone", "FSM Deck 1 artist should update");
        }

        private static void TestTrackConfirmationThreadSafety()
        {
            var fsm = new DjStudio.Core.Tracklist.AudibilityFsm();
            fsm.SetDeckMetadata(1, "Safety Track A", "Artist A", true, 0.0);
            fsm.UpdateFaders(1.0, 0.0, 0.5, 0.0);

            Assert(fsm.ConfirmedTracks.Count == 0, "No tracks confirmed initially");

            // Simulate background worker thread ticking past 10 seconds (the crash threshold in Bug 1)
            Exception threadEx = null;
            int confirmedEventCount = 0;
            fsm.OnTrackConfirmed += (track) =>
            {
                Interlocked.Increment(ref confirmedEventCount);
            };

            var worker = new Thread(() =>
            {
                try
                {
                    for (double t = 0.5; t <= 12.0; t += 0.5)
                    {
                        fsm.Tick(t);
                        Thread.Sleep(5);
                    }
                }
                catch (Exception ex)
                {
                    threadEx = ex;
                }
            });

            worker.Start();

            // Concurrently read confirmed tracks from simulated UI thread
            for (int i = 0; i < 30; i++)
            {
                var count = fsm.ConfirmedTracks.Count;
                Thread.Sleep(5);
            }

            worker.Join();
            Assert(threadEx == null, $"Background thread threw exception: {threadEx?.Message}");
            Assert(fsm.ConfirmedTracks.Count == 1, "Track A must be confirmed after >= 10 seconds");
            Assert(fsm.ConfirmedTracks[0].Title == "Safety Track A", "Title match on confirmed track");
            Assert(confirmedEventCount == 1, "OnTrackConfirmed event must be fired exactly once");
        }

        private static void TestTruePeakAndWaveformHistory()
        {
            var meter = new AudioTruePeakMeter();
            var info = new AudioStreamInfo { SampleRate = 48000, Channels = 2, BitsPerSample = 32 };

            // Test 1: Generate an Inter-Sample Peak signal where samples are at 0.7071 (-3.01 dBFS),
            // but inter-sample reconstructed peak is higher due to 4x polyphase interpolation.
            int frames = 24;
            byte[] raw = new byte[frames * 2 * 4];
            for (int i = 0; i < frames; i++)
            {
                // Invert every 2 samples: +0.7071, +0.7071, -0.7071, -0.7071 (f = fs / 4)
                float s = ((i / 2) % 2 == 0) ? 0.7071f : -0.7071f;
                byte[] b = BitConverter.GetBytes(s);
                Buffer.BlockCopy(b, 0, raw, i * 8, 4);     // Left
                Buffer.BlockCopy(b, 0, raw, i * 8 + 4, 4); // Right
            }

            meter.ProcessBlock(raw, frames, info);

            // Sample Peak should be ~0.7071 (~ -3.01 dBFS)
            Assert(meter.SamplePeakL >= 0.70f && meter.SamplePeakL <= 0.72f, $"SamplePeakL should be ~0.7071, got {meter.SamplePeakL}");
            Assert(meter.SamplePeakLeftDbfs >= -3.1 && meter.SamplePeakLeftDbfs <= -2.9, $"SamplePeakLeftDbfs should be ~ -3.0 dBFS, got {meter.SamplePeakLeftDbfs:F2}");

            // True Peak (4x Oversampled Inter-Sample Peak) must be strictly greater than Sample Peak!
            Assert(meter.TruePeakL > meter.SamplePeakL, $"TruePeakL ({meter.TruePeakL:F4}) must be > SamplePeakL ({meter.SamplePeakL:F4}) due to 4x interpolation");
            Assert(meter.TruePeakLeftDbfs > meter.SamplePeakLeftDbfs, "TruePeak dBFS must exceed SamplePeak dBFS for 4x ISP");

            // Test 2: Clipping detection
            byte[] clipRaw = new byte[8];
            Buffer.BlockCopy(BitConverter.GetBytes(1.05f), 0, clipRaw, 0, 4); // Clip Left
            Buffer.BlockCopy(BitConverter.GetBytes(0.50f), 0, clipRaw, 4, 4);
            meter.ProcessBlock(clipRaw, 1, info);

            Assert(meter.IsClipping, "IsClipping must be true when TruePeak exceeds 1.000");

            // Test 3: WaveformHistoryBuffer min/max aggregation
            var hist = new WaveformHistoryBuffer();
            for (int i = 0; i < 100; i++)
            {
                // Normal quiet baseline
                hist.AddSlice(-0.1f, 0.1f, -0.1f, 0.1f, 0.1f, 0.1f, false);
            }
            // Insert single transient kick drum spike with clipping at slice 50
            hist.AddSlice(-0.99f, 0.99f, -0.99f, 0.99f, 1.05f, 1.05f, true);

            var buckets = hist.GetBuckets(10, 0); // Aggregate 101 slices into 10 buckets
            Assert(buckets.Length == 10, "Bucket count match");

            // Check that the transient kick spike was NOT averaged away
            bool foundSpike = false;
            for (int i = 0; i < buckets.Length; i++)
            {
                if (buckets[i].MaxL >= 0.95f && buckets[i].HasClipped)
                {
                    foundSpike = true;
                    break;
                }
            }
            Assert(foundSpike, "Transient peak and clipping flag must be preserved in aggregated buckets");
        }

        private static void TestLongTrackCueSheet()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), $"cue_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                string cuePath = Path.Combine(tmpDir, "test.cue");
                string txtPath = Path.Combine(tmpDir, "test.txt");

                var track1 = new TrackEntry { Id = 1, DeckNumber = 1, Title = "Opener", Artist = "DJ 1", StartSeconds = 30.0 };
                var track2 = new TrackEntry { Id = 2, DeckNumber = 2, Title = "Past One Hour", Artist = "DJ 2", StartSeconds = 4530.5 }; // 75 min 30.5 sec

                var opts = new ExportOptions
                {
                    Title = "Epic 2-Hour Mix",
                    Artist = "Resident DJ",
                    Comment = "Tested for cumulative minutes",
                    Tracklist = new[] { track1, track2 }
                };

                ExportPipeline.WriteCueSheet(cuePath, "EpicMix.mp3", opts.Tracklist, opts);
                ExportPipeline.WriteTracklistText(txtPath, opts.Tracklist, opts);

                string cueContent = File.ReadAllText(cuePath);
                Assert(cueContent.Contains("INDEX 01 75:30:37"), "CUE sheet must format 4530.5s as cumulative minutes 75:30:37, not 15:30:37");
                Assert(!cueContent.Contains("INDEX 01 15:30:37"), "CUE sheet must NOT wrap minutes to 15:30:37");

                string txtContent = File.ReadAllText(txtPath);
                Assert(txtContent.Contains("[01:15:30]"), "TrackEntry.ToString() must format > 60m as hh:mm:ss, e.g. [01:15:30]");
                Assert(txtContent.Contains("Kommentar: Tested for cumulative minutes"), "Tracklist text must contain Kommentar header");
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            }
        }

        private static void TestExportValidatorIntegrity()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), $"validator_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                // 1. Test Truncation Detection: Generate 1.80s MP3 when 2.0s expected (200ms missing)
                string truncMp3 = Path.Combine(tmpDir, "trunc.mp3");
                var psiTrunc = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-v error -y -f lavfi -i \"sine=f=440:r=48000:d=1.80\" -c:a libmp3lame -b:a 192k \"{truncMp3}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psiTrunc)) p.WaitForExit();

                var valTrunc = ExportValidator.Validate(truncMp3, "mp3", 2.0, 48000);
                Assert(!valTrunc.IsValid, "Validator must reject truncated MP3 that is shorter than expected duration!");
                Assert(valTrunc.ErrorMessage.Contains("truncated"), $"Error message must state truncation: {valTrunc.ErrorMessage}");

                // 2. Test Normal LAME Padding: Generate 2.0s MP3 when 2.0s expected (padding is ~24ms)
                string normMp3 = Path.Combine(tmpDir, "norm.mp3");
                var psiNorm = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-v error -y -f lavfi -i \"sine=f=440:r=48000:d=2.0\" -c:a libmp3lame -b:a 192k \"{normMp3}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psiNorm)) p.WaitForExit();

                var valNorm = ExportValidator.Validate(normMp3, "mp3", 2.0, 48000);
                Assert(valNorm.IsValid, $"Validator must accept valid MP3 with normal LAME padding: {valNorm.ErrorMessage}");

                // 3. Test Excessive Padding / Elongation: Generate 2.30s MP3 when 2.0s expected (+300ms)
                string longMp3 = Path.Combine(tmpDir, "long.mp3");
                var psiLong = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-v error -y -f lavfi -i \"sine=f=440:r=48000:d=2.30\" -c:a libmp3lame -b:a 192k \"{longMp3}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psiLong)) p.WaitForExit();

                var valLong = ExportValidator.Validate(longMp3, "mp3", 2.0, 48000);
                Assert(!valLong.IsValid, "Validator must reject MP3 exceeding allowed encoder padding ceiling!");

                // 4. Test Lossless Sample-Exact Rule for WAV
                string exactWav = Path.Combine(tmpDir, "exact.wav");
                var psiWav = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-v error -y -f lavfi -i \"sine=f=440:r=48000:d=2.0\" -c:a pcm_s16le \"{exactWav}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psiWav)) p.WaitForExit();

                var valWavPass = ExportValidator.Validate(exactWav, "wav", 2.0, 48000);
                Assert(valWavPass.IsValid, $"WAV validation must succeed for exact match: {valWavPass.ErrorMessage}");

                var valWavFail = ExportValidator.Validate(exactWav, "wav", 2.05, 48000);
                Assert(!valWavFail.IsValid, "WAV validation must fail if lossless duration deviates by > 10ms!");
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            }
        }

        private static void TestExportPipelineSourceWavProtection()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), $"source_prot_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                // 1. Generate synthetic source WAV
                string srcWav = Path.Combine(tmpDir, "ClubSet_Master.wav");
                var psi = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-v error -y -f lavfi -i \"sine=f=440:r=48000:d=1.5\" -c:a pcm_s16le \"{srcWav}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi)) p.WaitForExit();

                // 2. Export with TargetFormat = "wav" and PreserveSourceWav = false
                var optsWav = new ExportOptions
                {
                    TargetFormat = "wav",
                    OutputDirectory = tmpDir,
                    OutputBaseName = "ClubSet_Master",
                    PreserveSourceWav = false // even if false, target is WAV -> MUST NEVER DELETE SOURCE!
                };

                var report = ExportPipeline.Execute(srcWav, optsWav);
                Assert(report.Succeeded, $"WAV export should succeed: {report.ErrorMessage}");
                Assert(File.Exists(srcWav), "Source WAV must NEVER be deleted when target format is WAV!");
                Assert(File.Exists(report.FinalAudioPath), "Published target WAV must exist!");
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            }
        }
    }
}
