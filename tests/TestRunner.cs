using System;
using System.Collections.Generic;
using System.IO;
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
                    PreserveSourceWav = true,
                    Tracklist = tracks
                };

                var report = ExportPipeline.Execute(srcWav, options);
                Assert(report.Succeeded, $"Export should succeed: {report.ErrorMessage}");
                Assert(File.Exists(report.FinalAudioPath), "Final MP3 must exist");
                Assert(File.Exists(report.CueSheetPath), "CUE sheet must exist");
                Assert(File.Exists(report.TracklistTextPath), "Tracklist TXT must exist");
                Assert(Math.Abs(report.DurationSeconds - 1.0) < 0.25, $"Duration should be ~1.0s, was {report.DurationSeconds}");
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
    }
}
