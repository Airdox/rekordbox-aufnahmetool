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
            RunTest("Audio: True-Peak Lookahead Brickwall Limiter Protection & DC Blocker", TestAudioLimiterProtection);
            RunTest("Audio: True-Peak Meter Right-Channel Symmetry & ISP Detection", TestAudioTruePeakMeterRightChannelSymmetry);
            RunTest("Audio: WaveformAudioSampler 50fps Framing & Monitoring Cap", TestWaveformAudioSamplerAndCapping);
            RunTest("Audio: 3-Band Spectral Crossover & Limiter GR Slice Tracking", TestWaveformThreeBandSpectralAndGr);
            RunTest("Audio: RealtimeTelemetryAnalyzer FFT, Vectorscope, Correlation & BS.1770 LUFS", TestRealtimeTelemetryAnalyzer);
            RunTest("Audio: TelemetryPixelRenderer BGRA32 Waveform, FFT, Vectorscope & Meters", TestTelemetryPixelRenderer);
            RunTest("Audio: Silence Idle Gate, PCM32 Codec & Structural Versioning", TestOptimizationInvariants);
            RunTest("Export: CUE Sheet Cumulative Minutes > 60min & Track Formatting", TestLongTrackCueSheet);
            RunTest("Export: Codec-Specific Integrity & Duration Asymmetry Validation", TestExportValidatorIntegrity);
            RunTest("Export: Protection of Source WAV for WAV Target and Failure Scenarios", TestExportPipelineSourceWavProtection);
            RunTest("Export: No-Overwrite Collision Protection & CSV Tracklist", TestExportPipelineNoOverwriteAndCsv);
            RunTest("Export: Per-Set Subfolder Isolation & GetUniqueFilePath", TestExportPipelineSetSubfolder);
            RunTest("Storage: RecordingHistoryStore Load, Add, Cap, Corrupt Fallback & Clear", TestRecordingHistoryStore);
            RunTest("Export: LoudnessOptimizer.ComputePlan Linear, Cap, Limiter & Silence", TestLoudnessOptimizerComputePlan);
            RunTest("Export: Two-Pass Loudness Optimization End-to-End", TestExportPipelineLoudnessOptimizationEndToEnd);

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

        private static void CreateSyntheticWav(string path, double durationSeconds = 1.0)
        {
            uint sampleRate = 48000;
            int totalFrames = Math.Max(1, (int)Math.Round(sampleRate * durationSeconds));
            using (var writer = new ResilientWavWriter(path, 2, sampleRate, 16, false))
            {
                byte[] pcm = new byte[totalFrames * 4];
                for (int i = 0; i < totalFrames; i++)
                {
                    short val = (short)(Math.Sin(2 * Math.PI * 440 * i / sampleRate) * 16000);
                    byte b1 = (byte)(val & 0xFF);
                    byte b2 = (byte)((val >> 8) & 0xFF);
                    pcm[i * 4] = b1;
                    pcm[i * 4 + 1] = b2;
                    pcm[i * 4 + 2] = b1;
                    pcm[i * 4 + 3] = b2;
                }
                writer.WriteBytes(pcm, 0, pcm.Length);
            }
        }

        private static void TestExportPipelineNoOverwriteAndCsv()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"test_export_no_overwrite_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);

            try
            {
                string srcWav1 = Path.Combine(dir, "rec1.wav");
                string srcWav2 = Path.Combine(dir, "rec2.wav");
                CreateSyntheticWav(srcWav1, 1.0);
                CreateSyntheticWav(srcWav2, 1.0);

                var tracks1 = new List<TrackEntry>
                {
                    new TrackEntry
                    {
                        Id = 1,
                        DeckNumber = 1,
                        Title = "Hello, \"World\" Mix",
                        Artist = "DJ \"Alpha\", Beta",
                        StartSeconds = 0.0,
                        EndSeconds = 1.0,
                        IsConfident = true
                    }
                };

                var opt1 = new ExportOptions
                {
                    TargetFormat = "mp3",
                    Mp3Bitrate = "192k",
                    OutputDirectory = dir,
                    OutputBaseName = "Same_Base_Set",
                    PreserveSourceWav = false,
                    CreateSetSubfolder = false,
                    Tracklist = tracks1,
                    Title = "First Set",
                    Artist = "DJ One"
                };

                var report1 = ExportPipeline.Execute(srcWav1, opt1);
                Assert(report1.Succeeded, $"First export failed: {report1.ErrorMessage}");
                Assert(Path.GetFileName(report1.FinalAudioPath) == "Same_Base_Set.mp3", $"Unexpected first audio filename: {report1.FinalAudioPath}");
                Assert(Path.GetFileName(report1.CueSheetPath) == "Same_Base_Set.cue", $"Unexpected first CUE filename: {report1.CueSheetPath}");
                Assert(Path.GetFileName(report1.TracklistTextPath) == "Same_Base_Set_tracklist.txt", $"Unexpected first TXT filename: {report1.TracklistTextPath}");
                Assert(Path.GetFileName(report1.CsvTracklistPath) == "Same_Base_Set_tracklist.csv", $"Unexpected first CSV filename: {report1.CsvTracklistPath}");
                Assert(File.Exists(report1.FinalAudioPath) && File.Exists(report1.CueSheetPath) && File.Exists(report1.TracklistTextPath) && File.Exists(report1.CsvTracklistPath),
                    "All four artifacts from first export must exist");

                string originalCue = File.ReadAllText(report1.CueSheetPath);
                string originalTxt = File.ReadAllText(report1.TracklistTextPath);
                string originalCsv = File.ReadAllText(report1.CsvTracklistPath);

                // Verify UTF-8 BOM, headers, and RFC-4180 CSV escaping for commas & quotes
                byte[] csvBytes = File.ReadAllBytes(report1.CsvTracklistPath);
                Assert(csvBytes.Length >= 3 && csvBytes[0] == 0xEF && csvBytes[1] == 0xBB && csvBytes[2] == 0xBF,
                    "CSV tracklist must start with UTF-8 BOM");
                string csvText = System.Text.Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3);
                Assert(csvText.Contains("Index,StartTime,StartSeconds,EndTime,EndSeconds,DurationSeconds,Deck,Title,Artist,Confidence"),
                    "CSV must contain expected header row");
                Assert(csvText.Contains("\"Hello, \"\"World\"\" Mix\""),
                    $"CSV must properly escape commas and double quotes in Title. Actual CSV:\n{csvText}");
                Assert(csvText.Contains("\"DJ \"\"Alpha\"\", Beta\""),
                    $"CSV must properly escape commas and double quotes in Artist. Actual CSV:\n{csvText}");

                // Cross-format export with the SAME OutputBaseName into the SAME directory must NOT overwrite companion files
                var tracks2 = new List<TrackEntry>
                {
                    new TrackEntry
                    {
                        Id = 1,
                        DeckNumber = 2,
                        Title = "Second Set Track",
                        Artist = "DJ Two",
                        StartSeconds = 0.0,
                        EndSeconds = 1.0,
                        IsConfident = true
                    }
                };

                var opt2 = new ExportOptions
                {
                    TargetFormat = "flac",
                    OutputDirectory = dir,
                    OutputBaseName = "Same_Base_Set",
                    PreserveSourceWav = false,
                    CreateSetSubfolder = false,
                    Tracklist = tracks2,
                    Title = "Second Set",
                    Artist = "DJ Two"
                };

                var report2 = ExportPipeline.Execute(srcWav2, opt2);
                Assert(report2.Succeeded, $"Second export failed: {report2.ErrorMessage}");
                Assert(Path.GetFileName(report2.FinalAudioPath) == "Same_Base_Set_01.flac", $"Second audio must have _01 suffix, got {report2.FinalAudioPath}");
                Assert(Path.GetFileName(report2.CueSheetPath) == "Same_Base_Set_01.cue", $"Second CUE must have _01 suffix, got {report2.CueSheetPath}");
                Assert(Path.GetFileName(report2.TracklistTextPath) == "Same_Base_Set_01_tracklist.txt", $"Second TXT must have _01 suffix, got {report2.TracklistTextPath}");
                Assert(Path.GetFileName(report2.CsvTracklistPath) == "Same_Base_Set_01_tracklist.csv", $"Second CSV must have _01 suffix, got {report2.CsvTracklistPath}");

                // Verify first set's companion files were NOT overwritten
                Assert(File.ReadAllText(report1.CueSheetPath) == originalCue, "First CUE file was overwritten!");
                Assert(File.ReadAllText(report1.TracklistTextPath) == originalTxt, "First TXT file was overwritten!");
                Assert(File.ReadAllText(report1.CsvTracklistPath) == originalCsv, "First CSV file was overwritten!");
                Assert(File.ReadAllText(report2.CueSheetPath).Contains("FILE \"Same_Base_Set_01.flac\" FLAC"),
                    "Second CUE sheet must reference Same_Base_Set_01.flac");
                Assert(File.ReadAllText(report2.CsvTracklistPath).Contains("Second Set Track"),
                    "Second CSV must contain second set track title");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestExportPipelineSetSubfolder()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"test_export_subfolder_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);

            try
            {
                string srcWav1 = Path.Combine(dir, "rec1.wav");
                string srcWav2 = Path.Combine(dir, "rec2.wav");
                CreateSyntheticWav(srcWav1, 1.0);
                CreateSyntheticWav(srcWav2, 1.0);

                var opt1 = new ExportOptions
                {
                    TargetFormat = "mp3",
                    Mp3Bitrate = "192k",
                    OutputDirectory = dir,
                    OutputBaseName = "Club_Night",
                    PreserveSourceWav = false,
                    CreateSetSubfolder = true,
                    Tracklist = new List<TrackEntry>
                    {
                        new TrackEntry { Id = 1, DeckNumber = 1, Title = "Folder One Track", Artist = "Artist One", StartSeconds = 0.0, EndSeconds = 1.0, IsConfident = true }
                    },
                    Title = "Club Night 1",
                    Artist = "DJ One"
                };

                var report1 = ExportPipeline.Execute(srcWav1, opt1);
                Assert(report1.Succeeded, $"Subfolder export 1 failed: {report1.ErrorMessage}");
                string expectedDir1 = Path.Combine(dir, "Club_Night");
                Assert(string.Equals(Path.GetFullPath(report1.SetDirectory), Path.GetFullPath(expectedDir1), StringComparison.OrdinalIgnoreCase),
                    $"Expected SetDirectory '{expectedDir1}', got '{report1.SetDirectory}'");
                Assert(Directory.Exists(expectedDir1), "First set subfolder must exist");
                Assert(File.Exists(Path.Combine(expectedDir1, "Club_Night.mp3")), "Audio file must exist inside first set subfolder");
                Assert(File.Exists(Path.Combine(expectedDir1, "Club_Night.cue")), "CUE file must exist inside first set subfolder");
                Assert(File.Exists(Path.Combine(expectedDir1, "Club_Night_tracklist.txt")), "TXT file must exist inside first set subfolder");
                Assert(File.Exists(Path.Combine(expectedDir1, "Club_Night_tracklist.csv")), "CSV file must exist inside first set subfolder");

                string folder1CueBefore = File.ReadAllText(report1.CueSheetPath);
                string folder1CsvBefore = File.ReadAllText(report1.CsvTracklistPath);

                var opt2 = new ExportOptions
                {
                    TargetFormat = "mp3",
                    Mp3Bitrate = "192k",
                    OutputDirectory = dir,
                    OutputBaseName = "Club_Night",
                    PreserveSourceWav = false,
                    CreateSetSubfolder = true,
                    Tracklist = new List<TrackEntry>
                    {
                        new TrackEntry { Id = 1, DeckNumber = 2, Title = "Folder Two Track", Artist = "Artist Two", StartSeconds = 0.0, EndSeconds = 1.0, IsConfident = true }
                    },
                    Title = "Club Night 2",
                    Artist = "DJ Two"
                };

                var report2 = ExportPipeline.Execute(srcWav2, opt2);
                Assert(report2.Succeeded, $"Subfolder export 2 failed: {report2.ErrorMessage}");
                string expectedDir2 = Path.Combine(dir, "Club_Night_01");
                Assert(string.Equals(Path.GetFullPath(report2.SetDirectory), Path.GetFullPath(expectedDir2), StringComparison.OrdinalIgnoreCase),
                    $"Expected second SetDirectory '{expectedDir2}', got '{report2.SetDirectory}'");
                Assert(Directory.Exists(expectedDir2), "Second set subfolder (_01) must exist");
                Assert(File.Exists(Path.Combine(expectedDir2, "Club_Night.mp3")), "Audio file must exist inside second set subfolder");
                Assert(File.Exists(Path.Combine(expectedDir2, "Club_Night.cue")), "CUE file must exist inside second set subfolder");
                Assert(File.Exists(Path.Combine(expectedDir2, "Club_Night_tracklist.txt")), "TXT file must exist inside second set subfolder");
                Assert(File.Exists(Path.Combine(expectedDir2, "Club_Night_tracklist.csv")), "CSV file must exist inside second set subfolder");

                // First folder must remain untouched
                Assert(File.ReadAllText(report1.CueSheetPath) == folder1CueBefore, "First subfolder CUE must remain untouched");
                Assert(File.ReadAllText(report1.CsvTracklistPath) == folder1CsvBefore, "First subfolder CSV must remain untouched");
                Assert(File.ReadAllText(report2.CsvTracklistPath).Contains("Folder Two Track"), "Second subfolder CSV must contain second track");

                // Verify ExportPipeline.GetUniqueFilePath creates _01, _02 without overwriting
                string uniqueDir = Path.Combine(dir, "unique_check");
                Directory.CreateDirectory(uniqueDir);
                string p0 = ExportPipeline.GetUniqueFilePath(uniqueDir, "custom_export", ".csv");
                Assert(Path.GetFileName(p0) == "custom_export.csv", $"Expected custom_export.csv, got {p0}");
                File.WriteAllText(p0, "original");

                string p1 = ExportPipeline.GetUniqueFilePath(uniqueDir, "custom_export", ".csv");
                Assert(Path.GetFileName(p1) == "custom_export_01.csv", $"Expected custom_export_01.csv, got {p1}");
                File.WriteAllText(p1, "second");

                string p2 = ExportPipeline.GetUniqueFilePath(uniqueDir, "custom_export", "csv");
                Assert(Path.GetFileName(p2) == "custom_export_02.csv", $"Expected custom_export_02.csv, got {p2}");
                Assert(File.ReadAllText(p0) == "original", "GetUniqueFilePath must not overwrite existing files");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestRecordingHistoryStore()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"test_history_{Guid.NewGuid():N}");
            string historyPath = Path.Combine(dir, "nested", "history.json");

            try
            {
                // 1. Load on non-existent path returns empty list
                var initial = RecordingHistoryStore.Load(historyPath);
                Assert(initial != null && initial.Count == 0, "Load on missing file must return empty list");

                // 2. Add entries and verify newest-first ordering + persistence across reloads
                RecordingHistoryStore.Add(new RecordingHistoryEntry
                {
                    Title = "First Set",
                    Artist = "DJ A",
                    Format = "MP3 320k",
                    DurationSeconds = 125.0,
                    TrackCount = 3,
                    SetDirectory = Path.Combine(dir, "Set1"),
                    ExportFilePath = Path.Combine(dir, "Set1", "set1.mp3"),
                    CueSheetPath = Path.Combine(dir, "Set1", "set1.cue"),
                    TracklistTextPath = Path.Combine(dir, "Set1", "set1_tracklist.txt"),
                    CsvTracklistPath = Path.Combine(dir, "Set1", "set1_tracklist.csv")
                }, historyPath, maxEntries: 5);

                RecordingHistoryStore.Add(new RecordingHistoryEntry
                {
                    Title = "Second Set",
                    Artist = "DJ B",
                    Format = "FLAC",
                    DurationSeconds = 240.0,
                    TrackCount = 5
                }, historyPath, maxEntries: 5);

                RecordingHistoryStore.Add(new RecordingHistoryEntry
                {
                    Title = "Third Set",
                    Artist = "DJ C",
                    Format = "WAV",
                    DurationSeconds = 3661.0,
                    TrackCount = 10
                }, historyPath, maxEntries: 5);

                var loaded = RecordingHistoryStore.Load(historyPath);
                Assert(loaded.Count == 3, $"Expected 3 entries, got {loaded.Count}");
                Assert(loaded[0].Title == "Third Set" && loaded[1].Title == "Second Set" && loaded[2].Title == "First Set",
                    "Entries must be ordered newest-first");
                Assert(!string.IsNullOrWhiteSpace(loaded[0].Id), "Id must be auto-populated");
                Assert(!string.IsNullOrWhiteSpace(loaded[0].RecordedAtUtc), "RecordedAtUtc must be auto-populated");
                Assert(!string.IsNullOrWhiteSpace(loaded[0].RecordedAtLocal), "RecordedAtLocal must be auto-populated");
                Assert(loaded[0].DurationDisplay == "01:01:01", $"Expected 01:01:01, got {loaded[0].DurationDisplay}");
                Assert(loaded[2].ExportFileName == "set1.mp3", $"Expected set1.mp3, got {loaded[2].ExportFileName}");
                Assert(loaded[2].SetDisplayTitle == "DJ A \u2013 First Set", $"Unexpected SetDisplayTitle: {loaded[2].SetDisplayTitle}");
                Assert(loaded[2].CompanionFilesDisplay == "CSV \u00B7 TXT \u00B7 CUE", $"Unexpected CompanionFilesDisplay: {loaded[2].CompanionFilesDisplay}");

                // 3. maxEntries cap enforcement + persistence
                RecordingHistoryStore.Add(new RecordingHistoryEntry
                {
                    Title = "Fourth Set",
                    Artist = "DJ D",
                    Format = "MP3 192k",
                    DurationSeconds = 60.0,
                    TrackCount = 1
                }, historyPath, maxEntries: 2);

                var capped = RecordingHistoryStore.Load(historyPath);
                Assert(capped.Count == 2, $"Expected capped count 2, got {capped.Count}");
                Assert(capped[0].Title == "Fourth Set" && capped[1].Title == "Third Set",
                    "Capping must retain the 2 newest entries in newest-first order");

                // 4. Corrupt JSON graceful fallback
                File.WriteAllText(historyPath, "{ invalid json [ broken");
                var corruptFallback = RecordingHistoryStore.Load(historyPath);
                Assert(corruptFallback != null && corruptFallback.Count == 0, "Corrupt JSON must fall back gracefully to empty list");

                File.WriteAllText(historyPath, "null");
                var nullFallback = RecordingHistoryStore.Load(historyPath);
                Assert(nullFallback != null && nullFallback.Count == 0, "Null JSON must fall back gracefully to empty list");

                // Adding after corrupt JSON recovers cleanly
                RecordingHistoryStore.Add(new RecordingHistoryEntry { Title = "Recovered Set" }, historyPath);
                var recovered = RecordingHistoryStore.Load(historyPath);
                Assert(recovered.Count == 1 && recovered[0].Title == "Recovered Set", "Add after corrupt JSON must recover");

                // 5. Clear
                RecordingHistoryStore.Clear(historyPath);
                Assert(File.Exists(historyPath), "History file should exist after Clear");
                var cleared = RecordingHistoryStore.Load(historyPath);
                Assert(cleared != null && cleared.Count == 0, "Clear must empty all history entries");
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

        private static void TestAudioLimiterProtection()
        {
            const int sampleRate = 48000;
            const int blockFrames = 480;
            var floatInfo = new AudioStreamInfo { SampleRate = sampleRate, Channels = 2, BitsPerSample = 32 };

            // (a) Hot +6 dBFS (amplitude = 2.0f) stereo 32-bit float sine wave through AudioLimiter (-1.0 dBTP)
            var limiter = new AudioLimiter(-1.0);
            var postMeter = new AudioTruePeakMeter();
            int totalBlocks = 50; // 24,000 frames = 0.5s
            byte[] block = new byte[blockFrames * 2 * 4];
            float maxObservedSample = 0f;

            for (int b = 0; b < totalBlocks; b++)
            {
                for (int i = 0; i < blockFrames; i++)
                {
                    int frameIdx = b * blockFrames + i;
                    float s = 2.0f * (float)Math.Sin(2.0 * Math.PI * 1000.0 * frameIdx / sampleRate);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), s);
                }

                limiter.ProcessBlock(block, blockFrames, floatInfo);

                for (int i = 0; i < blockFrames; i++)
                {
                    float outL = Math.Abs(BitConverter.ToSingle(block, i * 8));
                    float outR = Math.Abs(BitConverter.ToSingle(block, i * 8 + 4));
                    if (outL > maxObservedSample) maxObservedSample = outL;
                    if (outR > maxObservedSample) maxObservedSample = outR;
                    Assert(outL <= 1.0f && outR <= 1.0f,
                        $"Hot +6 dBFS output exceeded 1.0f at block {b}, frame {i}: L={outL}, R={outR}");
                }

                postMeter.ProcessBlock(block, blockFrames, floatInfo);
            }

            Assert(maxObservedSample > 0.5f, $"Limiter output should contain attenuated audio, got max={maxObservedSample}");
            Assert(postMeter.TruePeakLeftDbfs <= -0.8,
                $"Post-limiter TruePeakLeftDbfs should be <= -0.8 dBTP, got {postMeter.TruePeakLeftDbfs:F2}");
            Assert(postMeter.TruePeakRightDbfs <= -0.8,
                $"Post-limiter TruePeakRightDbfs should be <= -0.8 dBTP, got {postMeter.TruePeakRightDbfs:F2}");
            Assert(!postMeter.IsClipping, "Post-limiter IsClipping must be false on +6 dBFS input");
            Assert(limiter.GainReductionDb > 4.0,
                $"Limiter GainReductionDb should be > 4.0 dB for +6 dBFS input, got {limiter.GainReductionDb:F2}");

            // (b) Normal -6 dBFS (amplitude = 0.5f) stereo 32-bit float sine wave: clean pass, RMS within 1%
            limiter.Reset();
            int rmsBlocks = 100; // 48,000 frames = 1.0s (120-frame lookahead is only 0.25% of 48,000 frames)
            double sumSqIn = 0.0;
            double sumSqOut = 0.0;

            for (int b = 0; b < rmsBlocks; b++)
            {
                for (int i = 0; i < blockFrames; i++)
                {
                    int frameIdx = b * blockFrames + i;
                    float s = 0.5f * (float)Math.Sin(2.0 * Math.PI * 1000.0 * frameIdx / sampleRate);
                    sumSqIn += s * s;
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), s);
                }

                limiter.ProcessBlock(block, blockFrames, floatInfo);

                for (int i = 0; i < blockFrames; i++)
                {
                    float outL = BitConverter.ToSingle(block, i * 8);
                    sumSqOut += outL * outL;
                }
            }

            double inRms = Math.Sqrt(sumSqIn / (rmsBlocks * blockFrames));
            double outRms = Math.Sqrt(sumSqOut / (rmsBlocks * blockFrames));
            double rmsRelError = Math.Abs(outRms - inRms) / inRms;
            Assert(limiter.GainReductionDb < 0.05,
                $"Normal -6 dBFS signal should have GainReductionDb < 0.05, got {limiter.GainReductionDb:F4}");
            Assert(rmsRelError < 0.01,
                $"Normal -6 dBFS RMS should be preserved within 1% (in={inRms:F4}, out={outRms:F4}, err={rmsRelError:P2})");

            // (c) Inter-Sample Peak (fs/4 alternating pair +0.88f, +0.88f, -0.88f, -0.88f)
            // Sample peak is -1.11 dBFS (below -1.0 ceiling), 4x True Peak is ~+1.9 dBTP
            limiter.Reset();
            postMeter.Reset();
            var preMeter = new AudioTruePeakMeter();
            for (int b = 0; b < 10; b++)
            {
                for (int i = 0; i < blockFrames; i++)
                {
                    float s = ((i / 2) % 2 == 0) ? 0.88f : -0.88f;
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), s);
                }

                preMeter.ProcessBlock(block, blockFrames, floatInfo);
                limiter.ProcessBlock(block, blockFrames, floatInfo);
                postMeter.ProcessBlock(block, blockFrames, floatInfo);
            }

            Assert(preMeter.TruePeakL > 1.0f && preMeter.IsClipping,
                $"Pre-limiter fs/4 ISP signal should exceed 1.0 True Peak, got {preMeter.TruePeakL:F4}");
            Assert(postMeter.TruePeakL < 1.0f && postMeter.TruePeakR < 1.0f,
                $"Post-limiter TruePeak must be < 1.0f for fs/4 ISP, got L={postMeter.TruePeakL:F4}, R={postMeter.TruePeakR:F4}");
            Assert(!postMeter.IsClipping, "Post-limiter IsClipping must be false on fs/4 ISP signal");

            // (d) 16-bit PCM (hot signal with DC offset) & 24-bit PCM without overflow/wraparound
            limiter.Reset();
            postMeter.Reset();
            var pcm16Info = new AudioStreamInfo { SampleRate = sampleRate, Channels = 2, BitsPerSample = 16 };
            byte[] block16 = new byte[blockFrames * 2 * 2];
            for (int b = 0; b < 20; b++)
            {
                for (int i = 0; i < blockFrames; i++)
                {
                    int frameIdx = b * blockFrames + i;
                    int val = Math.Clamp((int)Math.Round(28000.0 * Math.Sin(2.0 * Math.PI * 1000.0 * frameIdx / sampleRate) + 4767.0), -32768, 32767);
                    short s16 = (short)val;
                    block16[i * 4] = (byte)(s16 & 0xFF);
                    block16[i * 4 + 1] = (byte)((s16 >> 8) & 0xFF);
                    block16[i * 4 + 2] = block16[i * 4];
                    block16[i * 4 + 3] = block16[i * 4 + 1];
                }

                limiter.ProcessBlock(block16, blockFrames, pcm16Info);

                // After lookahead + DC settle, verify no sample hits rail or wraps sign
                if (b >= 10)
                {
                    for (int i = 0; i < blockFrames; i++)
                    {
                        short outL = BitConverter.ToInt16(block16, i * 4);
                        short outR = BitConverter.ToInt16(block16, i * 4 + 2);
                        Assert(Math.Abs((int)outL) <= 30500 && Math.Abs((int)outR) <= 30500,
                            $"16-bit PCM output exceeded safe ceiling at block {b}, frame {i}: L={outL}, R={outR}");
                    }
                }
                postMeter.ProcessBlock(block16, blockFrames, pcm16Info);
            }
            Assert(postMeter.TruePeakL < 1.0f && !postMeter.IsClipping,
                $"16-bit PCM post-limiter TruePeakL should be < 1.0f without clipping, got {postMeter.TruePeakL:F4}");

            limiter.Reset();
            postMeter.Reset();
            var pcm24Info = new AudioStreamInfo { SampleRate = sampleRate, Channels = 2, BitsPerSample = 24 };
            byte[] block24 = new byte[blockFrames * 2 * 3];
            for (int b = 0; b < 20; b++)
            {
                for (int i = 0; i < blockFrames; i++)
                {
                    int frameIdx = b * blockFrames + i;
                    int val = Math.Clamp((int)Math.Round(8388607.0 * Math.Sin(2.0 * Math.PI * 1000.0 * frameIdx / sampleRate)), -8388608, 8388607);
                    block24[i * 6] = (byte)(val & 0xFF);
                    block24[i * 6 + 1] = (byte)((val >> 8) & 0xFF);
                    block24[i * 6 + 2] = (byte)((val >> 16) & 0xFF);
                    block24[i * 6 + 3] = block24[i * 6];
                    block24[i * 6 + 4] = block24[i * 6 + 1];
                    block24[i * 6 + 5] = block24[i * 6 + 2];
                }

                limiter.ProcessBlock(block24, blockFrames, pcm24Info);

                if (b >= 5)
                {
                    for (int i = 0; i < blockFrames; i++)
                    {
                        int outL = ((block24[i * 6 + 2] << 24) | (block24[i * 6 + 1] << 16) | (block24[i * 6] << 8)) >> 8;
                        int outR = ((block24[i * 6 + 5] << 24) | (block24[i * 6 + 4] << 16) | (block24[i * 6 + 3] << 8)) >> 8;
                        Assert(Math.Abs(outL) <= 7800000 && Math.Abs(outR) <= 7800000,
                            $"24-bit PCM output exceeded safe ceiling at block {b}, frame {i}: L={outL}, R={outR}");
                    }
                }
                postMeter.ProcessBlock(block24, blockFrames, pcm24Info);
            }
            Assert(postMeter.TruePeakL < 1.0f && !postMeter.IsClipping,
                $"24-bit PCM post-limiter TruePeakL should be < 1.0f without clipping, got {postMeter.TruePeakL:F4}");

            // (e) DC-offset removal test: feed 0.5f DC + 0.2f sine wave and verify DC mean decays toward 0
            limiter.Reset();
            double sumOutTail = 0.0;
            int tailCount = 0;
            for (int b = 0; b < 100; b++) // 1.0s
            {
                for (int i = 0; i < blockFrames; i++)
                {
                    int frameIdx = b * blockFrames + i;
                    float s = 0.5f + 0.2f * (float)Math.Sin(2.0 * Math.PI * 1000.0 * frameIdx / sampleRate);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), s);
                }

                limiter.ProcessBlock(block, blockFrames, floatInfo);

                if (b >= 75) // last 0.25s = integer number of 1 kHz cycles
                {
                    for (int i = 0; i < blockFrames; i++)
                    {
                        sumOutTail += BitConverter.ToSingle(block, i * 8);
                        tailCount++;
                    }
                }
            }

            double dcMean = Math.Abs(sumOutTail / tailCount);
            Assert(dcMean < 0.01, $"DC-blocker should decay 0.5f DC offset toward 0, got mean={dcMean:F6}");
        }

        private static void TestAudioTruePeakMeterRightChannelSymmetry()
        {
            var info = new AudioStreamInfo { SampleRate = 48000, Channels = 2, BitsPerSample = 32 };
            int frames = 48;
            byte[] raw = new byte[frames * 2 * 4];

            // 1. Identical L and R fs/4 ISP signal -> TruePeakL and TruePeakR must match identically
            for (int i = 0; i < frames; i++)
            {
                float s = ((i / 2) % 2 == 0) ? 0.7071f : -0.7071f;
                BitConverter.TryWriteBytes(raw.AsSpan(i * 8, 4), s);
                BitConverter.TryWriteBytes(raw.AsSpan(i * 8 + 4, 4), s);
            }

            var symMeter = new AudioTruePeakMeter();
            symMeter.ProcessBlock(raw, frames, info);
            Assert(Math.Abs(symMeter.SamplePeakL - symMeter.SamplePeakR) < 1e-6f,
                $"SamplePeak L/R mismatch: L={symMeter.SamplePeakL}, R={symMeter.SamplePeakR}");
            Assert(Math.Abs(symMeter.TruePeakL - symMeter.TruePeakR) < 1e-6f,
                $"TruePeak L/R mismatch on identical stereo signal: L={symMeter.TruePeakL}, R={symMeter.TruePeakR}");
            Assert(symMeter.TruePeakR > symMeter.SamplePeakR,
                $"Right channel TruePeak ({symMeter.TruePeakR:F4}) must exceed SamplePeak ({symMeter.SamplePeakR:F4})");

            // 2. fs/4 ISP pattern on Right channel alone with Left silent (confirms valR fix)
            byte[] rightOnlyRaw = new byte[frames * 2 * 4];
            byte[] leftOnlyRaw = new byte[frames * 2 * 4];
            for (int i = 0; i < frames; i++)
            {
                float s = ((i / 2) % 2 == 0) ? 0.88f : -0.88f;
                BitConverter.TryWriteBytes(rightOnlyRaw.AsSpan(i * 8, 4), 0.0f);
                BitConverter.TryWriteBytes(rightOnlyRaw.AsSpan(i * 8 + 4, 4), s);

                BitConverter.TryWriteBytes(leftOnlyRaw.AsSpan(i * 8, 4), s);
                BitConverter.TryWriteBytes(leftOnlyRaw.AsSpan(i * 8 + 4, 4), 0.0f);
            }

            var rightOnlyMeter = new AudioTruePeakMeter();
            rightOnlyMeter.ProcessBlock(rightOnlyRaw, frames, info);

            var leftOnlyMeter = new AudioTruePeakMeter();
            leftOnlyMeter.ProcessBlock(leftOnlyRaw, frames, info);

            Assert(rightOnlyMeter.SamplePeakL == 0f && rightOnlyMeter.TruePeakL == 0f,
                $"Silent Left channel must stay 0, got SP={rightOnlyMeter.SamplePeakL}, TP={rightOnlyMeter.TruePeakL}");
            Assert(rightOnlyMeter.TruePeakR > 1.0f && rightOnlyMeter.IsClipping,
                $"Right-only fs/4 ISP (0.88f) must exceed 1.0 TruePeak and trigger IsClipping, got TP_R={rightOnlyMeter.TruePeakR:F4}");
            Assert(Math.Abs(rightOnlyMeter.TruePeakR - leftOnlyMeter.TruePeakL) < 1e-6f,
                $"Right-only TruePeakR ({rightOnlyMeter.TruePeakR:F6}) must match Left-only TruePeakL ({leftOnlyMeter.TruePeakL:F6})");
        }

        private static void TestWaveformAudioSamplerAndCapping()
        {
            const int sampleRate = 48000;
            const int packetFrames = 480; // 10 ms per packet -> 2 packets per 20 ms slice
            var info = new AudioStreamInfo { SampleRate = sampleRate, Channels = 2, BitsPerSample = 32 };
            var sampler = new WaveformAudioSampler();
            var history = new WaveformHistoryBuffer();
            byte[] packet = new byte[packetFrames * 2 * 4];

            // Feed 48,000 frames (1 second @ 48 kHz) in 100 x 480-frame packets
            for (int p = 0; p < 100; p++)
            {
                bool injectClip = (p == 98); // slice 49 (packets 98 and 99)
                for (int i = 0; i < packetFrames; i++)
                {
                    int frameIdx = p * packetFrames + i;
                    float sL = 0.5f * (float)Math.Sin(2.0 * Math.PI * 1000.0 * frameIdx / sampleRate);
                    float sR = 0.25f * (float)Math.Sin(2.0 * Math.PI * 1000.0 * frameIdx / sampleRate);
                    if (injectClip && i == 100) sL = 1.05f;

                    BitConverter.TryWriteBytes(packet.AsSpan(i * 8, 4), sL);
                    BitConverter.TryWriteBytes(packet.AsSpan(i * 8 + 4, 4), sR);
                }

                float tpL = injectClip ? 1.05f : 0.5f;
                sampler.ProcessBlock(packet, packetFrames, info, history, tpL, 0.25f, injectClip);
            }

            Assert(history.Count == 50, $"Expected exactly 50 slices for 1s @ 48kHz, got {history.Count}");
            Assert(Math.Abs(history.TotalDurationSeconds - 1.0) < 1e-6,
                $"Expected TotalDurationSeconds == 1.0, got {history.TotalDurationSeconds}");

            var buckets = history.GetBuckets(50, 0); // 1:1 mapping: 50 slices -> 50 buckets
            Assert(buckets.Length == 50, "Expected 50 buckets");

            // Verify clean sine slice (slice 10)
            double expectedRmsL = 0.5 / Math.Sqrt(2.0);
            Assert(Math.Abs(buckets[10].MaxL - 0.5f) < 0.01f, $"Slice 10 MaxL should be ~0.5, got {buckets[10].MaxL}");
            Assert(Math.Abs(buckets[10].MinL - (-0.5f)) < 0.01f, $"Slice 10 MinL should be ~-0.5, got {buckets[10].MinL}");
            Assert(Math.Abs(buckets[10].RmsL - expectedRmsL) < 0.01f, $"Slice 10 RmsL should be ~{expectedRmsL:F4}, got {buckets[10].RmsL}");
            Assert(!buckets[10].HasClipped, "Slice 10 should not have HasClipped set");

            // Verify clipped slice (slice 49)
            Assert(buckets[49].MaxL >= 1.0f, $"Slice 49 MaxL should preserve clip spike >= 1.0, got {buckets[49].MaxL}");
            Assert(buckets[49].HasClipped, "Slice 49 must have HasClipped == true");

            // Verify maxRetainedSlices cap during monitoring prevents unbounded growth
            sampler.Reset();
            history.Clear();
            const int cap = 100;
            byte[] slicePacket = new byte[960 * 2 * 4]; // 20 ms = 1 slice per call
            for (int i = 0; i < 960; i++)
            {
                float s = 0.2f * (float)Math.Sin(2.0 * Math.PI * 1000.0 * i / sampleRate);
                BitConverter.TryWriteBytes(slicePacket.AsSpan(i * 8, 4), s);
                BitConverter.TryWriteBytes(slicePacket.AsSpan(i * 8 + 4, 4), s);
            }

            for (int sIdx = 0; sIdx < 700; sIdx++)
            {
                sampler.ProcessBlock(slicePacket, 960, info, history, 0.2f, 0.2f, false, maxRetainedSlices: cap);
                Assert(history.Count <= cap + 500,
                    $"WaveformHistoryBuffer exceeded cap+500 ({cap + 500}) at slice {sIdx}: Count={history.Count}");
            }

            Assert(history.Count < 700 && history.Count >= cap,
                $"After 700 slices with cap={cap}, Count should be trimmed below 700 and >= {cap}, got {history.Count}");
        }

        private static void TestWaveformThreeBandSpectralAndGr()
        {
            const uint sampleRate = 48000;
            var info = new AudioStreamInfo { SampleRate = sampleRate, Channels = 2, BitsPerSample = 32 };
            var sampler = new WaveformAudioSampler();
            var history = new WaveformHistoryBuffer();
            byte[] block = new byte[960 * 2 * 4]; // 20 ms

            // 1. Low band (80 Hz @ 0.5 amp) -> LowEnergy dominant
            for (int f = 0; f < 5; f++)
            {
                for (int i = 0; i < 960; i++)
                {
                    int idx = f * 960 + i;
                    float s = 0.5f * (float)Math.Sin(2.0 * Math.PI * 80.0 * idx / sampleRate);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), s);
                }
                sampler.ProcessBlock(block, 960, info, history, 0.5f, 0.5f, false, 0, blockGrDb: 2.5f);
            }
            var lowBucket = history.GetBuckets(1, 0)[0];
            Assert(lowBucket.LowEnergy > lowBucket.MidEnergy * 3f && lowBucket.LowEnergy > lowBucket.HighEnergy * 5f,
                $"80Hz should dominate LowEnergy: L={lowBucket.LowEnergy:F3}, M={lowBucket.MidEnergy:F3}, H={lowBucket.HighEnergy:F3}");
            Assert(Math.Abs(lowBucket.GainReductionDb - 2.5f) < 0.01f, $"GainReductionDb should be 2.5, got {lowBucket.GainReductionDb}");

            // 2. Mid band (1 kHz @ 0.5 amp) -> MidEnergy dominant
            sampler.Reset();
            history.Clear();
            for (int f = 0; f < 5; f++)
            {
                for (int i = 0; i < 960; i++)
                {
                    int idx = f * 960 + i;
                    float s = 0.5f * (float)Math.Sin(2.0 * Math.PI * 1000.0 * idx / sampleRate);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), s);
                }
                sampler.ProcessBlock(block, 960, info, history, 0.5f, 0.5f, false, 0, blockGrDb: 0f);
            }
            var midBucket = history.GetBuckets(1, 0)[0];
            Assert(midBucket.MidEnergy > midBucket.LowEnergy * 3f && midBucket.MidEnergy > midBucket.HighEnergy * 3f,
                $"1kHz should dominate MidEnergy: L={midBucket.LowEnergy:F3}, M={midBucket.MidEnergy:F3}, H={midBucket.HighEnergy:F3}");

            // 3. High band (10 kHz @ 0.5 amp) -> HighEnergy dominant
            sampler.Reset();
            history.Clear();
            for (int f = 0; f < 5; f++)
            {
                for (int i = 0; i < 960; i++)
                {
                    int idx = f * 960 + i;
                    float s = 0.5f * (float)Math.Sin(2.0 * Math.PI * 10000.0 * idx / sampleRate);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), s);
                }
                sampler.ProcessBlock(block, 960, info, history, 0.5f, 0.5f, false, 0, blockGrDb: 0f);
            }
            var highBucket = history.GetBuckets(1, 0)[0];
            Assert(highBucket.HighEnergy > highBucket.LowEnergy * 5f && highBucket.HighEnergy > highBucket.MidEnergy * 3f,
                $"10kHz should dominate HighEnergy: L={highBucket.LowEnergy:F3}, M={highBucket.MidEnergy:F3}, H={highBucket.HighEnergy:F3}");
        }

        private static void TestRealtimeTelemetryAnalyzer()
        {
            const uint sampleRate = 48000;
            var info = new AudioStreamInfo { SampleRate = sampleRate, Channels = 2, BitsPerSample = 32 };
            var telemetry = new RealtimeTelemetryAnalyzer();
            var snap = new TelemetrySnapshot();
            byte[] block = new byte[480 * 2 * 4]; // 10 ms

            // 1. Feed 1.0s of -23 dBFS (peak = 0.1) mono-identical 1 kHz stereo sine
            float amp23 = (float)Math.Pow(10.0, -23.0 / 20.0) * (float)Math.Sqrt(2.0); // RMS = -23 dBFS per channel
            for (int b = 0; b < 100; b++)
            {
                for (int i = 0; i < 480; i++)
                {
                    int idx = b * 480 + i;
                    float s = amp23 * (float)Math.Sin(2.0 * Math.PI * 1000.0 * idx / sampleRate);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), s);
                }
                telemetry.PushBlock(block, 480, info);
            }
            telemetry.ComputeSnapshot(snap);

            Assert(snap.PhaseCorrelation > 0.95f, $"Identical stereo sine should have correlation ~+1.0, got {snap.PhaseCorrelation:F3}");
            Assert(snap.VectorCount == TelemetrySnapshot.VectorPointCount, $"Expected {TelemetrySnapshot.VectorPointCount} vector points, got {snap.VectorCount}");
            // Dual-channel BS.1770-4 power sum of -23.0 dBFS RMS on both L and R = -23.0 + 10*log10(2) = -19.99 LUFS
            Assert(Math.Abs(snap.MomentaryLufs - (-19.99)) < 0.6, $"BS.1770 Momentary LUFS for dual -23 dBFS RMS sine should be ~-19.99 LUFS, got {snap.MomentaryLufs:F2}");
            Assert(Math.Abs(snap.IntegratedLufs - (-19.99)) < 0.6, $"BS.1770 Integrated LUFS should be ~-19.99 LUFS, got {snap.IntegratedLufs:F2}");

            // Check FFT peak band corresponds to ~1 kHz (middle bands ~16..20, higher than sub-bass band 0..5)
            int peakBand = 0;
            float maxBandDb = -120f;
            for (int i = 0; i < snap.SpectrumBandsDb.Length; i++)
            {
                if (snap.SpectrumBandsDb[i] > maxBandDb) { maxBandDb = snap.SpectrumBandsDb[i]; peakBand = i; }
            }
            Assert(peakBand >= 15 && peakBand <= 21, $"1kHz FFT peak should fall in mid band 15..21, got band {peakBand} ({maxBandDb:F1} dB)");

            // 2. Inverted L/R (-1.0 phase correlation) + ResetIntegrated() check
            telemetry.ResetIntegrated();
            telemetry.ComputeSnapshot(snap);
            Assert(snap.IntegratedLufs <= -69.0, $"ResetIntegrated() must reset IntegratedLufs to -70, got {snap.IntegratedLufs:F2}");

            for (int b = 0; b < 50; b++)
            {
                for (int i = 0; i < 480; i++)
                {
                    int idx = b * 480 + i;
                    float s = 0.25f * (float)Math.Sin(2.0 * Math.PI * 500.0 * idx / sampleRate);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                    BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), -s);
                }
                telemetry.PushBlock(block, 480, info);
            }
            for (int tick = 0; tick < 12; tick++)
            {
                Thread.Sleep(25);
                telemetry.ComputeSnapshot(snap);
            }
            Assert(snap.PhaseCorrelation < -0.8f, $"Inverted L/R sine should yield negative correlation < -0.8, got {snap.PhaseCorrelation:F3}");
        }

        private static void TestTelemetryPixelRenderer()
        {
            int bgColor = TelemetryPixelRenderer.PackBgra(11, 15, 23);

            // 1. RenderWaveform3Band with 3-band slices, GR ribbon, and track pins
            var buckets = new WaveformBucket[100];
            for (int i = 0; i < buckets.Length; i++)
            {
                buckets[i] = new WaveformBucket
                {
                    MinL = -0.6f, MaxL = 0.6f, MinR = -0.55f, MaxR = 0.55f,
                    RmsL = 0.35f, RmsR = 0.32f,
                    LowEnergy = i < 33 ? 0.5f : 0.05f,
                    MidEnergy = (i >= 33 && i < 66) ? 0.5f : 0.05f,
                    HighEnergy = i >= 66 ? 0.5f : 0.05f,
                    GainReductionDb = (i >= 40 && i <= 50) ? 4.0f : 0f,
                    HasClipped = (i == 45)
                };
            }
            int wfW = 320, wfH = 120;
            int[] wfPixels = new int[wfW * wfH];
            TelemetryPixelRenderer.RenderWaveform3Band(buckets, 500, 10.0, 10.0, new[] { 2.0, 6.5 }, wfPixels, wfW, wfH);
            int wfLit = 0;
            for (int i = 0; i < wfPixels.Length; i++) if (wfPixels[i] != bgColor) wfLit++;
            Assert(wfLit > 2000, $"Expected > 2000 non-background pixels in 3-band waveform, got {wfLit}");

            // 2. RenderFftSpectrum
            float[] bands = new float[32];
            float[] peaks = new float[32];
            for (int b = 0; b < 32; b++) { bands[b] = -10f - b * 1.2f; peaks[b] = bands[b] + 4f; }
            int fftW = 256, fftH = 110;
            int[] fftPixels = new int[fftW * fftH];
            TelemetryPixelRenderer.RenderFftSpectrum(bands, peaks, fftPixels, fftW, fftH);
            int fftLit = 0;
            for (int i = 0; i < fftPixels.Length; i++) if (fftPixels[i] != bgColor) fftLit++;
            Assert(fftLit > 1500, $"Expected > 1500 non-background pixels in FFT spectrum, got {fftLit}");

            // 3. RenderVectorscope
            float[] vx = new float[64], vy = new float[64];
            for (int i = 0; i < 64; i++) { vx[i] = 0.4f * (float)Math.Cos(i * 0.2); vy[i] = 0.6f * (float)Math.Sin(i * 0.2); }
            int vecW = 160, vecH = 120;
            int[] vecPixels = new int[vecW * vecH];
            TelemetryPixelRenderer.RenderVectorscope(vx, vy, 64, vecPixels, vecW, vecH);
            int vecLit = 0;
            for (int i = 0; i < vecPixels.Length; i++) if (vecPixels[i] != bgColor) vecLit++;
            Assert(vecLit > 400, $"Expected > 400 non-background pixels in Vectorscope, got {vecLit}");

            // 4. RenderStudioMeters
            int mtrW = 96, mtrH = 110;
            int[] mtrPixels = new int[mtrW * mtrH];
            TelemetryPixelRenderer.RenderStudioMeters(-3.0, -3.5, -1.2, -1.5, 3.2, mtrPixels, mtrW, mtrH);
            int mtrLit = 0;
            for (int i = 0; i < mtrPixels.Length; i++) if (mtrPixels[i] != bgColor) mtrLit++;
            Assert(mtrLit > 1000, $"Expected > 1000 non-background pixels in StudioMeters, got {mtrLit}");

            // 5. Split L/R & Dynamics Waveform Modes + Spectrogram + Oscilloscope + Goniometer + LoudnessHistory
            TelemetryPixelRenderer.RenderWaveformSplitLR(buckets, 500, 10.0, 10.0, new[] { 2.0 }, wfPixels, wfW, wfH);
            int splitLit = 0;
            for (int i = 0; i < wfPixels.Length; i++) if (wfPixels[i] != bgColor) splitLit++;
            Assert(splitLit > 2000, $"Expected > 2000 lit pixels in Split L/R waveform, got {splitLit}");

            TelemetryPixelRenderer.RenderWaveformDynamics(buckets, 500, 10.0, 10.0, new[] { 2.0 }, wfPixels, wfW, wfH);
            int dynLit = 0;
            for (int i = 0; i < wfPixels.Length; i++) if (wfPixels[i] != bgColor) dynLit++;
            Assert(dynLit > 2000, $"Expected > 2000 lit pixels in Dynamics waveform, got {dynLit}");

            float[] specHist = new float[128 * 32];
            for (int i = 0; i < specHist.Length; i++) specHist[i] = -25f + (i % 32) * 0.6f;
            TelemetryPixelRenderer.RenderSpectrogram(specHist, 128, 32, 32, 32, fftPixels, fftW, fftH);
            int sgLit = 0;
            for (int i = 0; i < fftPixels.Length; i++) if (fftPixels[i] != bgColor) sgLit++;
            Assert(sgLit > 1000, $"Expected > 1000 lit pixels in Spectrogram, got {sgLit}");

            float[] scL = new float[256], scR = new float[256];
            for (int i = 0; i < 256; i++) { scL[i] = 0.7f * (float)Math.Sin(i * 0.15); scR[i] = 0.5f * (float)Math.Cos(i * 0.15); }
            TelemetryPixelRenderer.RenderOscilloscope(scL, scR, 256, vecPixels, vecW, vecH);
            int oscLit = 0;
            for (int i = 0; i < vecPixels.Length; i++) if (vecPixels[i] != bgColor) oscLit++;
            Assert(oscLit > 400, $"Expected > 400 lit pixels in Oscilloscope, got {oscLit}");

            float[] panBins = new float[33];
            for (int i = 0; i < 33; i++) panBins[i] = i == 16 ? 0.9f : 0.35f;
            TelemetryPixelRenderer.RenderStereoGoniometer(panBins, 33, vecPixels, vecW, vecH);
            int gonLit = 0;
            for (int i = 0; i < vecPixels.Length; i++) if (vecPixels[i] != bgColor) gonLit++;
            Assert(gonLit > 400, $"Expected > 400 lit pixels in Stereo Goniometer, got {gonLit}");

            float[] lHist = new float[120], cHist = new float[120];
            for (int i = 0; i < 120; i++) { lHist[i] = -14f + (float)Math.Sin(i * 0.2) * 3f; cHist[i] = 9f; }
            TelemetryPixelRenderer.RenderLoudnessHistory(lHist, cHist, 40, 40, mtrPixels, mtrW, mtrH);
            int lhLit = 0;
            for (int i = 0; i < mtrPixels.Length; i++) if (mtrPixels[i] != bgColor) lhLit++;
            Assert(lhLit > 200, $"Expected > 200 lit pixels in Loudness History, got {lhLit}");

            TelemetryPixelRenderer.RenderSetOverviewRibbon(buckets, 500, 120.0, 30.0, new[] { 20.0, 75.0 }, wfPixels, wfW, 36);
            int ovLit = 0;
            for (int i = 0; i < wfPixels.Length; i++) if (wfPixels[i] != bgColor) ovLit++;
            Assert(ovLit > 500, $"Expected > 500 lit pixels in Set Overview Ribbon, got {ovLit}");

            TelemetryPixelRenderer.SetThemePalette(5, 7, 10, 18, 26, 40);
            int oledBg = TelemetryPixelRenderer.PackBgra(5, 7, 10);
            TelemetryPixelRenderer.RenderFftSpectrum(bands, peaks, fftPixels, fftW, fftH);
            bool hasOledBg = false;
            for (int i = 0; i < fftPixels.Length; i++) if (fftPixels[i] == oledBg) { hasOledBg = true; break; }
            Assert(hasOledBg, "SetThemePalette should update background pixels cleanly");
            TelemetryPixelRenderer.SetThemePalette(11, 15, 23, 23, 32, 48); // restore default
        }

        private static void TestOptimizationInvariants()
        {
            // 1. Telemetry silence detection + wake-up + IntegratedLUFS cache consistency
            var info = new AudioStreamInfo { SampleRate = 48000, Channels = 2, BitsPerSample = 32 };
            var telemetry = new RealtimeTelemetryAnalyzer();
            var snap = new TelemetrySnapshot();

            byte[] block = new byte[480 * 2 * 4];
            for (int i = 0; i < 480; i++)
            {
                float s = 0.5f * (float)Math.Sin(2.0 * Math.PI * 1000.0 * i / 48000.0);
                BitConverter.TryWriteBytes(block.AsSpan(i * 8, 4), s);
                BitConverter.TryWriteBytes(block.AsSpan(i * 8 + 4, 4), s);
            }
            telemetry.PushBlock(block, 480, info);
            telemetry.ComputeSnapshot(snap);
            Assert(snap.SpectrumActive, "Active sine should set SpectrumActive = true");
            Assert(snap.VectorSignalActive, "Active sine should set VectorSignalActive = true");

            // Push >= 4096 frames of silence (9 x 480 = 4320 frames) and decay snapshot until settled
            Array.Clear(block, 0, block.Length);
            for (int b = 0; b < 10; b++) telemetry.PushBlock(block, 480, info);
            for (int tick = 0; tick < 35; tick++)
            {
                Thread.Sleep(110);
                telemetry.ComputeSnapshot(snap);
                if (!snap.SpectrumActive) break;
            }
            Assert(!snap.VectorSignalActive, "Sustained silence should set VectorSignalActive = false");
            Assert(!snap.SpectrumActive, "Sustained silence after decay should settle SpectrumActive = false");

            // 2. WaveformHistoryBuffer.Version and AudibilityFsm.StructuralVersion
            var wf = new WaveformHistoryBuffer();
            long v0 = wf.Version;
            wf.AddSlice(-0.2f, 0.2f, -0.2f, 0.2f, 0.2f, 0.2f, false);
            Assert(wf.Version > v0, "WaveformHistoryBuffer.Version must increment on AddSlice");
            long v1 = wf.Version;
            wf.Clear();
            Assert(wf.Version > v1, "WaveformHistoryBuffer.Version must increment on Clear");

            var fsm = new AudibilityFsm();
            long fv0 = fsm.StructuralVersion;
            fsm.SetDeckMetadata(1, "Track X", "Artist Y", true, 0.0);
            fsm.UpdateFaders(1.0, 0.0, 0.5, 0.0);
            fsm.Tick(10.5);
            Assert(fsm.StructuralVersion > fv0, "AudibilityFsm.StructuralVersion must increment when track confirmed");

            // 3. PCM 32-bit int limiter roundtrip check
            var pcm32Info = new AudioStreamInfo
            {
                SampleRate = 48000,
                Channels = 2,
                BitsPerSample = 32,
                RawWaveFormat = new byte[] { 1, 0 } // tag = 1 (PCM integer)
            };
            var limiter = new AudioLimiter(-1.0);
            byte[] pcm32 = new byte[480 * 8];
            for (int b = 0; b < 5; b++)
            {
                for (int i = 0; i < 480; i++)
                {
                    int v = (int)(1800000000.0 * Math.Sin(2.0 * Math.PI * 1000.0 * i / 48000.0));
                    BitConverter.TryWriteBytes(pcm32.AsSpan(i * 8, 4), v);
                    BitConverter.TryWriteBytes(pcm32.AsSpan(i * 8 + 4, 4), v);
                }
                limiter.ProcessBlock(pcm32, 480, pcm32Info);
            }
            Assert(limiter.GainReductionDb >= 0.0, "PCM32 limiter block should complete without errors");
        }

        private static void TestLoudnessOptimizerComputePlan()
        {
            // 1. Quiet signal -> Linear boost without limiter (-12 dBTP + 10 dB = -2 dBTP <= -1.0 dBTP ceiling)
            var quiet = new LoudnessMeasurement
            {
                Succeeded = true,
                InputIntegratedLufs = -24.0,
                InputTruePeakDbtp = -12.0,
                InputLra = 6.0,
                InputThresholdLufs = -34.0,
                IsSilenceOrBelowThreshold = false
            };
            var quietPlan = LoudnessOptimizer.ComputePlan(
                quiet,
                targetLufs: -14.0,
                truePeakCeilingDbtp: -1.0,
                maxBoostDb: 12.0,
                enableHighPass20Hz: true);
            Assert(quietPlan.ShouldApplyFilter, "Quiet signal should apply filter");
            Assert(quietPlan.Mode == "Linear", $"Expected Mode 'Linear', got '{quietPlan.Mode}'");
            Assert(Math.Abs(quietPlan.AppliedGainDb - 10.0) < 0.01, $"Expected AppliedGainDb ~10.0, got {quietPlan.AppliedGainDb}");
            Assert(!quietPlan.RequiresLimiter, "Quiet signal should not require limiter");
            Assert(quietPlan.FilterGraph != null && quietPlan.FilterGraph.Contains("highpass=f=20:p=2"),
                $"FilterGraph should contain highpass=f=20:p=2, got '{quietPlan.FilterGraph}'");
            Assert(quietPlan.FilterGraph.Contains("volume=10.00dB"),
                $"FilterGraph should contain volume=10.00dB, got '{quietPlan.FilterGraph}'");
            Assert(!quietPlan.FilterGraph.Contains("alimiter"),
                $"FilterGraph should NOT contain alimiter, got '{quietPlan.FilterGraph}'");

            // 2. Too-quiet signal capped by maxBoostDb
            var tooQuiet = new LoudnessMeasurement
            {
                Succeeded = true,
                InputIntegratedLufs = -35.0,
                InputTruePeakDbtp = -20.0,
                InputLra = 5.0,
                InputThresholdLufs = -45.0,
                IsSilenceOrBelowThreshold = false
            };
            var tooQuietPlan = LoudnessOptimizer.ComputePlan(
                tooQuiet,
                targetLufs: -14.0,
                truePeakCeilingDbtp: -1.0,
                maxBoostDb: 12.0,
                enableHighPass20Hz: true);
            Assert(tooQuietPlan.AppliedGainDb <= 12.0, $"AppliedGainDb must be capped at 12.0, got {tooQuietPlan.AppliedGainDb}");
            Assert(Math.Abs(tooQuietPlan.AppliedGainDb - 12.0) < 0.01, $"Expected AppliedGainDb == 12.0, got {tooQuietPlan.AppliedGainDb}");
            Assert(tooQuietPlan.Mode == "Linear", $"Expected Mode 'Linear', got '{tooQuietPlan.Mode}'");

            // 3. High-crest signal -> capped by headroom + maxLimiterGrDb and enables limiter
            var highCrest = new LoudnessMeasurement
            {
                Succeeded = true,
                InputIntegratedLufs = -22.0,
                InputTruePeakDbtp = -2.0,
                InputLra = 9.0,
                InputThresholdLufs = -32.0,
                IsSilenceOrBelowThreshold = false
            };
            var highCrestPlan = LoudnessOptimizer.ComputePlan(
                highCrest,
                targetLufs: -14.0,
                truePeakCeilingDbtp: -1.0,
                maxBoostDb: 12.0,
                enableHighPass20Hz: true,
                maxLimiterGrDb: 6.0);
            Assert(highCrestPlan.Mode == "Linear + True-Peak Limiter",
                $"Expected Mode 'Linear + True-Peak Limiter', got '{highCrestPlan.Mode}'");
            Assert(highCrestPlan.RequiresLimiter, "High-crest signal should require limiter");
            Assert(Math.Abs(highCrestPlan.AppliedGainDb - 7.0) < 0.01,
                $"Expected AppliedGainDb == 7.0 ((-1.0 - (-2.0)) + 6.0), got {highCrestPlan.AppliedGainDb}");
            Assert(highCrestPlan.FilterGraph != null && highCrestPlan.FilterGraph.Contains("alimiter="),
                $"FilterGraph should contain alimiter=, got '{highCrestPlan.FilterGraph}'");

            // 4. Silence / below threshold -> skipped with 0 dB gain
            var belowThreshold = new LoudnessMeasurement
            {
                Succeeded = true,
                InputIntegratedLufs = -62.0,
                InputTruePeakDbtp = -50.0,
                IsSilenceOrBelowThreshold = false
            };
            var belowPlan = LoudnessOptimizer.ComputePlan(belowThreshold);
            Assert(belowPlan.Mode == "Skipped (Signal zu leise)",
                $"Expected 'Skipped (Signal zu leise)' for -62 LUFS, got '{belowPlan.Mode}'");
            Assert(belowPlan.AppliedGainDb == 0.0, $"Expected AppliedGainDb == 0.0, got {belowPlan.AppliedGainDb}");

            var silenceFlag = new LoudnessMeasurement
            {
                Succeeded = true,
                InputIntegratedLufs = -30.0,
                InputTruePeakDbtp = -20.0,
                IsSilenceOrBelowThreshold = true
            };
            var silencePlan = LoudnessOptimizer.ComputePlan(silenceFlag);
            Assert(silencePlan.Mode == "Skipped (Signal zu leise)",
                $"Expected 'Skipped (Signal zu leise)' when IsSilenceOrBelowThreshold=true, got '{silencePlan.Mode}'");
            Assert(silencePlan.AppliedGainDb == 0.0, $"Expected AppliedGainDb == 0.0, got {silencePlan.AppliedGainDb}");
        }

        private static void TestExportPipelineLoudnessOptimizationEndToEnd()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"test_loudness_e2e_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            string srcWav = Path.Combine(dir, "quiet_source.wav");

            try
            {
                const int sampleRate = 48000;
                const int totalFrames = 72000; // 1.5s
                using (var writer = new ResilientWavWriter(srcWav, 2, sampleRate, 16, false))
                {
                    byte[] pcm = new byte[totalFrames * 4];
                    double amp = 0.05 * 32767.0; // ~ -26 dBFS peak, ~ -26.7 to -29 LUFS
                    for (int i = 0; i < totalFrames; i++)
                    {
                        short val = (short)Math.Round(Math.Sin(2.0 * Math.PI * 1000.0 * i / sampleRate) * amp);
                        byte lo = (byte)(val & 0xFF);
                        byte hi = (byte)((val >> 8) & 0xFF);
                        int offset = i * 4;
                        pcm[offset] = lo;
                        pcm[offset + 1] = hi;
                        pcm[offset + 2] = lo;
                        pcm[offset + 3] = hi;
                    }
                    writer.WriteBytes(pcm, 0, pcm.Length);
                }

                var options = new ExportOptions
                {
                    TargetFormat = "mp3",
                    Mp3Bitrate = "320k",
                    OutputDirectory = dir,
                    OutputBaseName = "quiet_set_optimized",
                    PreserveSourceWav = false,
                    EnableLoudnessOptimization = true,
                    TargetLufs = -14.0,
                    TruePeakCeilingDbtp = -1.0,
                    MaxBoostDb = 12.0,
                    EnableSubBassHighPass = true
                };

                var report = ExportPipeline.Execute(srcWav, options);
                Assert(report.Succeeded, $"Export should succeed: {report.ErrorMessage}");
                Assert(report.LoudnessOptimized, "report.LoudnessOptimized should be true");
                Assert(report.InputIntegratedLufs.HasValue, "report.InputIntegratedLufs should have a value");
                Assert(report.AppliedGainDb >= 11.0 && report.AppliedGainDb <= 12.05,
                    $"Expected AppliedGainDb in [11.0, 12.05], got {report.AppliedGainDb}");
                Assert(report.LoudnessOptimizationMode == "Linear",
                    $"Expected LoudnessOptimizationMode == 'Linear', got '{report.LoudnessOptimizationMode}'");
                Assert(File.Exists(report.FinalAudioPath), $"Final audio file missing: {report.FinalAudioPath}");

                var outputMeasure = LoudnessOptimizer.Measure(report.FinalAudioPath, enableHighPass20Hz: false, sourceDurationSeconds: report.DurationSeconds);
                Assert(outputMeasure.Succeeded, $"Output measurement failed: {outputMeasure.ErrorMessage}");

                double deltaLufs = outputMeasure.InputIntegratedLufs - report.InputIntegratedLufs.Value;
                Assert(deltaLufs >= 10.5 && deltaLufs <= 13.0,
                    $"Expected output audio to be ~11-12 dB louder than input ({report.InputIntegratedLufs.Value:F2} -> {outputMeasure.InputIntegratedLufs:F2}, delta {deltaLufs:F2} dB)");
                Assert(outputMeasure.InputTruePeakDbtp <= -1.0,
                    $"Expected output True Peak <= -1.0 dBTP, got {outputMeasure.InputTruePeakDbtp:F2}");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
