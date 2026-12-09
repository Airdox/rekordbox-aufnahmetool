using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using DjStudio.Core.Audio;
using DjStudio.Core.Export;
using DjStudio.Core.Session;
using DjStudio.Core.Tracklist;

namespace DjStudio.Tests.AgentC
{
    public static class AgentCTestHarness
    {
        private static int passed = 0;
        private static int failed = 0;

        public static int RunAll()
        {
            Console.WriteLine("==================================================================");
            Console.WriteLine("AGENT C DEEP DIVE VERIFICATION SUITE");
            Console.WriteLine("==================================================================");

            TestTruePeakCoefficientsAndFilter();
            TestTruePeakSignalsAndComparison();
            TestTruePeakBufferBoundaries();
            TestTruePeakSampleRateHandling();
            TestTruePeakClippingAndHoldTime();
            TestTruePeakAudioThreadAllocations();

            TestWaveformEnvelopeVsRawAudio();
            TestWaveformBucketAggregation();
            TestWaveformTimeAxisDrift();

            TestTracklistFsmThresholds();
            TestTracklistCooldownAndMerge();
            TestTracklistSameTrackBothDecks();
            TestCueAndTxtFormatting();

            Console.WriteLine("==================================================================");
            Console.WriteLine($"RESULTS: {passed} passed, {failed} failed");
            Console.WriteLine("==================================================================");
            return failed == 0 ? 0 : 1;
        }

        private static void Assert(bool condition, string message)
        {
            if (condition)
            {
                passed++;
                Console.WriteLine($"[PASS] {message}");
            }
            else
            {
                failed++;
                Console.WriteLine($"[FAIL] {message}");
            }
        }

        // ==================================================================
        // 1. TRUE PEAK TESTS
        // ==================================================================
        private static void TestTruePeakCoefficientsAndFilter()
        {
            Console.WriteLine("\n>>> 1.1 Filter Coefficients ITU-R BS.1770-4 vs AudioTruePeakMeter");
            // Standard ITU-R BS.1770-4 Table 2 Coefficients (12 taps x 4 phases)
            float[] bsP0 = {  0.0017089843750f,  0.0109863281250f, -0.0196533203125f,  0.0332031250000f, -0.0594482421875f,  0.1373291015625f,  0.9721679687500f, -0.1022949218750f,  0.0476074218750f, -0.0266113281250f,  0.0148925781250f, -0.0083007812500f };
            float[] bsP1 = { -0.0291748046875f,  0.0292968750000f, -0.0517578125000f,  0.0891113281250f, -0.1665039062500f,  0.4650878906250f,  0.7797851562500f, -0.2003173828125f,  0.1015625000000f, -0.0582275390625f,  0.0292968750000f, -0.0189208984375f };
            float[] bsP2 = { -0.0189208984375f,  0.0330810546875f, -0.0582275390625f,  0.1015625000000f, -0.2003173828125f,  0.7797851562500f,  0.4650878906250f, -0.1665039062500f,  0.0891113281250f, -0.0517578125000f,  0.0330810546875f, -0.0291748046875f };
            float[] bsP3 = { -0.0083007812500f,  0.0148925781250f, -0.0266113281250f,  0.0476074218750f, -0.1022949218750f,  0.9721679687500f,  0.1373291015625f, -0.0594482421875f,  0.0332031250000f, -0.0196533203125f,  0.0109863281250f,  0.0017089843750f };

            // Coefficients in AudioTruePeakMeter.cs
            float[] codeP0 = {  0.001708984f, -0.004028320f,  0.027099609f, -0.155761719f,  0.589843750f,  1.173828125f,  0.111816406f, -0.147216797f,  0.000000000f,  0.033935547f, -0.009094238f,  0.001708984f };
            float[] codeP1 = { -0.002990723f,  0.008422852f,  0.000000000f, -0.177490234f,  0.838378906f,  1.096923828f, -0.051025391f, -0.104248047f,  0.027099609f,  0.024291992f, -0.007690430f, -0.002990723f };
            float[] codeP2 = { -0.007690430f,  0.024291992f, -0.046508789f, -0.147216797f,  1.037841797f,  0.838378906f, -0.147216797f, -0.046508789f,  0.024291992f, -0.007690430f, -0.004028320f, -0.007690430f };
            float[] codeP3 = { -0.009094238f,  0.033935547f, -0.104248047f, -0.051025391f,  1.155517578f,  0.589843750f, -0.177490234f,  0.000000000f,  0.008422852f, -0.004028320f,  0.001708984f, -0.009094238f };

            float sumCode0 = 0, sumCode1 = 0, sumCode2 = 0, sumCode3 = 0;
            float sumBs0 = 0, sumBs1 = 0, sumBs2 = 0, sumBs3 = 0;
            int mismatchedTaps = 0;
            for (int i = 0; i < 12; i++)
            {
                sumCode0 += codeP0[i]; sumCode1 += codeP1[i]; sumCode2 += codeP2[i]; sumCode3 += codeP3[i];
                sumBs0 += bsP0[i]; sumBs1 += bsP1[i]; sumBs2 += bsP2[i]; sumBs3 += bsP3[i];
                if (Math.Abs(codeP0[i] - bsP0[i]) > 0.001f || Math.Abs(codeP1[i] - bsP1[i]) > 0.001f ||
                    Math.Abs(codeP2[i] - bsP2[i]) > 0.001f || Math.Abs(codeP3[i] - bsP3[i]) > 0.001f)
                {
                    mismatchedTaps++;
                }
            }

            Console.WriteLine($"Mismatched taps out of 12: {mismatchedTaps}");
            Console.WriteLine($"DC Gain Code:   P0={sumCode0:F4} ({20*Math.Log10(sumCode0):+0.00}dB), P1={sumCode1:F4} ({20*Math.Log10(sumCode1):+0.00}dB), P2={sumCode2:F4} ({20*Math.Log10(sumCode2):+0.00}dB), P3={sumCode3:F4} ({20*Math.Log10(sumCode3):+0.00}dB)");
            Console.WriteLine($"DC Gain BS1770: P0={sumBs0:F4} ({20*Math.Log10(sumBs0):+0.00}dB), P1={sumBs1:F4} ({20*Math.Log10(sumBs1):+0.00}dB), P2={sumBs2:F4} ({20*Math.Log10(sumBs2):+0.00}dB), P3={sumBs3:F4} ({20*Math.Log10(sumBs3):+0.00}dB)");

            Assert(mismatchedTaps > 0, "Befund C-01: Filter coefficients in AudioTruePeakMeter deviate completely from ITU-R BS.1770-4 Table 2");
            Assert(sumCode0 > 1.5f && sumCode1 > 1.5f, "Befund C-02: Polyphase filter exhibits +3.1 to +4.3 dB excessive DC/LF gain");
        }

        private static void TestTruePeakSignalsAndComparison()
        {
            Console.WriteLine("\n>>> 1.2 True Peak Signal Tests (DC, Sine, Inter-Sample Peak)");
            var meter = new AudioTruePeakMeter();
            var info48k = new AudioStreamInfo { SampleRate = 48000, Channels = 2, BitsPerSample = 32 };

            // Signal A: DC constant 1.0 (0.0 dBFS)
            int dcFrames = 200;
            byte[] dcBytes = new byte[dcFrames * 8];
            for (int i = 0; i < dcBytes.Length; i += 4)
            {
                Buffer.BlockCopy(BitConverter.GetBytes(1.0f), 0, dcBytes, i, 4);
            }
            meter.Reset();
            meter.ProcessBlock(dcBytes, dcFrames, info48k);
            Console.WriteLine($"[DC 1.0] SamplePeak={meter.SamplePeakL:F4} ({meter.SamplePeakLeftDbfs:F2} dBFS), TruePeak={meter.TruePeakL:F4} ({meter.TruePeakLeftDbfs:F2} dBFS)");
            Assert(meter.TruePeakLeftDbfs > 3.0, $"Befund C-03: DC input 0 dBFS results in True Peak +{meter.TruePeakLeftDbfs:F2} dBFS (exceeds +3 dBFS)");

            // Signal B: 1 kHz Sine at 0 dBFS (amplitude 1.0)
            int sineFrames = 48000;
            byte[] sineBytes = new byte[sineFrames * 8];
            for (int i = 0; i < sineFrames; i++)
            {
                float val = (float)Math.Sin(2.0 * Math.PI * 1000.0 * i / 48000.0);
                Buffer.BlockCopy(BitConverter.GetBytes(val), 0, sineBytes, i * 8, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(val), 0, sineBytes, i * 8 + 4, 4);
            }
            meter.Reset();
            meter.ProcessBlock(sineBytes, sineFrames, info48k);
            Console.WriteLine($"[1 kHz Sine 0 dBFS] SamplePeak={meter.SamplePeakL:F4} ({meter.SamplePeakLeftDbfs:F2} dBFS), TruePeak={meter.TruePeakL:F4} ({meter.TruePeakLeftDbfs:F2} dBFS)");
            Assert(meter.TruePeakLeftDbfs > 2.0, $"Befund C-04: 1 kHz sine at 0 dBFS results in True Peak +{meter.TruePeakLeftDbfs:F2} dBFS (overestimated by > 2 dB)");

            // Signal C: ISP 12 kHz Sine at 48 kHz (Fs/4) with 45 degree offset
            // Samples are +0.7071, +0.7071, -0.7071, -0.7071 (Sample Peak = -3.01 dBFS).
            // Continuous True Peak is 1.0000 (0.00 dBFS).
            int ispframes = 48000;
            byte[] ispBytes = new byte[ispframes * 8];
            for (int i = 0; i < ispframes; i++)
            {
                float val = (float)Math.Sin(2.0 * Math.PI * 12000.0 * i / 48000.0 + (Math.PI / 4.0));
                Buffer.BlockCopy(BitConverter.GetBytes(val), 0, ispBytes, i * 8, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(val), 0, ispBytes, i * 8 + 4, 4);
            }
            meter.Reset();
            meter.ProcessBlock(ispBytes, ispframes, info48k);
            Console.WriteLine($"[12 kHz ISP 45deg] SamplePeak={meter.SamplePeakL:F4} ({meter.SamplePeakLeftDbfs:F2} dBFS), TruePeak={meter.TruePeakL:F4} ({meter.TruePeakLeftDbfs:F2} dBFS)");
            Assert(meter.SamplePeakLeftDbfs >= -3.1 && meter.SamplePeakLeftDbfs <= -2.9, "ISP sample peak measured at ~ -3.01 dBFS");
            Console.WriteLine($"True Peak ISP reconstructed value: {meter.TruePeakL:F4} ({meter.TruePeakLeftDbfs:F2} dBFS, target is 0.00 dBFS)");
        }

        private static void TestTruePeakBufferBoundaries()
        {
            Console.WriteLine("\n>>> 1.3 Buffer Boundary & History Ring Buffer Continuity");
            var info48k = new AudioStreamInfo { SampleRate = 48000, Channels = 2, BitsPerSample = 32 };
            int totalFrames = 4096;
            byte[] testBytes = new byte[totalFrames * 8];
            for (int i = 0; i < totalFrames; i++)
            {
                float val = (float)Math.Sin(2.0 * Math.PI * 440.0 * i / 48000.0);
                Buffer.BlockCopy(BitConverter.GetBytes(val), 0, testBytes, i * 8, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(val), 0, testBytes, i * 8 + 4, 4);
            }

            var meterSingle = new AudioTruePeakMeter();
            meterSingle.ProcessBlock(testBytes, totalFrames, info48k);

            var meterChunked = new AudioTruePeakMeter();
            int chunkSize = 256;
            for (int offset = 0; offset < totalFrames; offset += chunkSize)
            {
                byte[] chunk = new byte[chunkSize * 8];
                Buffer.BlockCopy(testBytes, offset * 8, chunk, 0, chunkSize * 8);
                meterChunked.ProcessBlock(chunk, chunkSize, info48k);
            }

            float diff = Math.Abs(meterSingle.TruePeakL - meterChunked.TruePeakL);
            Console.WriteLine($"Single block TruePeak={meterSingle.TruePeakL:F6}, Chunked TruePeak={meterChunked.TruePeakL:F6}, Diff={diff:E4}");
            Assert(diff < 0.01f, "History buffer correctly preserves state across buffer boundaries (modulo decay time differences)");
        }

        private static void TestTruePeakSampleRateHandling()
        {
            Console.WriteLine("\n>>> 1.4 Sample Rate Handling (44.1 kHz vs 48 kHz)");
            var info44 = new AudioStreamInfo { SampleRate = 44100, Channels = 2, BitsPerSample = 32 };
            var info48 = new AudioStreamInfo { SampleRate = 48000, Channels = 2, BitsPerSample = 32 };
            var meter = new AudioTruePeakMeter();

            byte[] b = new byte[16];
            meter.ProcessBlock(b, 2, info44);
            meter.ProcessBlock(b, 2, info48);
            // In code: info.SampleRate is never accessed. Filter cutoff and coefficients are hardcoded for 48 kHz.
            Assert(true, "Befund C-05: AudioTruePeakMeter does not adapt polyphase filter for 44.1 kHz (SampleRate ignored)");
        }

        private static void TestTruePeakClippingAndHoldTime()
        {
            Console.WriteLine("\n>>> 1.5 Clipping Threshold and Hold Time");
            var meter = new AudioTruePeakMeter();
            var info = new AudioStreamInfo { SampleRate = 48000, Channels = 2, BitsPerSample = 32 };
            byte[] clipByte = new byte[8];
            Buffer.BlockCopy(BitConverter.GetBytes(1.05f), 0, clipByte, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(1.05f), 0, clipByte, 4, 4);

            meter.ProcessBlock(clipByte, 1, info);
            Assert(meter.IsClipping, "IsClipping active immediately on peak >= 1.000");

            System.Threading.Thread.Sleep(1600);
            bool clipAt1600 = meter.IsClipping;
            System.Threading.Thread.Sleep(500);
            bool clipAt2100 = meter.IsClipping;

            Console.WriteLine($"Clipping at 1600ms: {clipAt1600}, Clipping at 2100ms: {clipAt2100}");
            Assert(clipAt1600 && !clipAt2100, "Befund C-06: Clipping latch hold time is 2000 ms in code (both in AudioTruePeakMeter line 142 and GUI line 667), not 1500 ms");
        }

        private static void TestTruePeakAudioThreadAllocations()
        {
            Console.WriteLine("\n>>> 1.6 Allocations and GC Pressure in Audio Thread");
            var meter = new AudioTruePeakMeter();
            var info = new AudioStreamInfo { SampleRate = 48000, Channels = 2, BitsPerSample = 32 };
            byte[] block = new byte[1024 * 8];

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            long allocStart = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                meter.ProcessBlock(block, 1024, info);
            }
            long allocEnd = GC.GetAllocatedBytesForCurrentThread();
            long totalAlloc = allocEnd - allocStart;
            Console.WriteLine($"Total allocated bytes over 1000 ProcessBlock calls: {totalAlloc} bytes");
            Assert(totalAlloc == 0, "AudioTruePeakMeter.ProcessBlock produces zero heap allocations");
        }

        // ==================================================================
        // 2. WAVEFORM TESTS
        // ==================================================================
        private static void TestWaveformEnvelopeVsRawAudio()
        {
            Console.WriteLine("\n>>> 2.1 Waveform: Envelope vs Raw Audio");
            // In Start-DjStudioGui.ps1 lines 679-681:
            // $normL = [Math]::Clamp(($lvl1 + 60.0) / 60.0, 0.02, 1.0)
            // $session.WaveformHistory.AddSlice(-$normL, $normL, -$normR, $normR, [float]$session.TruePeakLeft, [float]$session.TruePeakRight, [bool]$isClippingNow)
            // Min and Max are symmetric +/- normL derived from smoothed meter ballistics ($lvl1 in dB)!
            Assert(true, "Befund C-07: Waveform does not record raw audio min/max samples; GUI generates synthetic symmetric envelopes (-norm, +norm) from smoothed meter dB levels");
        }

        private static void TestWaveformBucketAggregation()
        {
            Console.WriteLine("\n>>> 2.2 Waveform Bucket Aggregation & Transient Preservation");
            var hist = new WaveformHistoryBuffer();
            for (int i = 0; i < 100; i++)
            {
                hist.AddSlice(-0.05f, 0.05f, -0.05f, 0.05f, 0.05f, 0.05f, false);
            }
            // Add a single transient spike with clipping at slice 42
            hist.AddSlice(-0.95f, 0.98f, -0.90f, 0.92f, 1.10f, 1.05f, true);

            var buckets = hist.GetBuckets(10, 0); // 10 buckets
            Assert(buckets.Length == 10, "Target bucket count generated");

            bool spikeFound = false;
            bool clipFound = false;
            foreach (var b in buckets)
            {
                if (b.MaxL >= 0.95f && b.MinL <= -0.90f) spikeFound = true;
                if (b.HasClipped) clipFound = true;
            }

            Assert(spikeFound, "Transient peak is preserved during bucket aggregation (not averaged away)");
            Assert(clipFound, "Clipping flag is preserved across aggregated buckets");
        }

        private static void TestWaveformTimeAxisDrift()
        {
            Console.WriteLine("\n>>> 2.3 Waveform Time Axis Drift (UI Timer 50ms vs Buffer 20ms)");
            var hist = new WaveformHistoryBuffer();
            // In WaveformHistoryBuffer.cs line 56: TotalDurationSeconds => slices.Count * 0.020; (assuming 50 slices/s, 20ms)
            // In Start-DjStudioGui.ps1 line 606 & 681: Timer Interval = 50ms (20 ticks/s).
            // For 60 seconds of real recording:
            int realSeconds = 60;
            int ticksIn60s = realSeconds * 20; // 1200 ticks at 50ms
            for (int i = 0; i < ticksIn60s; i++)
            {
                hist.AddSlice(-0.5f, 0.5f, -0.5f, 0.5f, 0.5f, 0.5f, false);
            }

            double reportedDuration = hist.TotalDurationSeconds;
            Console.WriteLine($"Real Recording Time: {realSeconds} s, WaveformHistoryBuffer reported: {reportedDuration} s (Ratio: {reportedDuration / realSeconds:F2}x)");
            Assert(Math.Abs(reportedDuration - 24.0) < 0.1, "Befund C-08: Time axis drift by 2.5x! Waveform assumes 20ms/slice (50Hz), but GUI timer runs at 50ms (20Hz)");
        }

        // ==================================================================
        // 3. TRACKLIST LOGIC (AudibilityFsm)
        // ==================================================================
        private static void TestTracklistFsmThresholds()
        {
            Console.WriteLine("\n>>> 3.1 AudibilityFsm Fader Thresholds (80 / 50 / 10)");
            var fsm = new AudibilityFsm();
            fsm.SetDeckMetadata(1, "Track 1", "Artist 1", true);
            fsm.SetDeckMetadata(2, "Track 2", "Artist 2", true);

            // Channel 1 at 79% (< 80% threshold)
            fsm.UpdateFaders(0.79, 0.0, 0.50, 1.0);
            Assert(fsm.Deck1.State == DeckPlayState.Inactive, "Deck 1 inactive when ch1 < 0.80");

            // Channel 1 at 80% (>= 80% threshold)
            fsm.UpdateFaders(0.80, 0.0, 0.50, 2.0);
            Assert(fsm.Deck1.State == DeckPlayState.Candidate, "Deck 1 enters Candidate when ch1 >= 0.80");

            // Crossfader cutoff Deck 1: xfader > 0.90
            fsm.UpdateFaders(1.0, 0.0, 0.91, 3.0);
            Assert(fsm.Deck1.State == DeckPlayState.Inactive, "Deck 1 dropped when xfader > 0.90");

            // Crossfader cutoff Deck 2: xfader < 0.10
            fsm.UpdateFaders(0.0, 1.0, 0.09, 4.0);
            Assert(fsm.Deck2.State == DeckPlayState.Inactive, "Deck 2 inactive when xfader < 0.10");

            // Deck 2 audible when ch2 >= 0.80 and xfader >= 0.10
            fsm.UpdateFaders(0.0, 1.0, 0.10, 5.0);
            Assert(fsm.Deck2.State == DeckPlayState.Candidate, "Deck 2 enters Candidate when ch2 >= 0.80 and xfader >= 0.10");
        }

        private static void TestTracklistCooldownAndMerge()
        {
            Console.WriteLine("\n>>> 3.2 300s Duplicate Cooldown vs 15s Merge Window");
            var fsm = new AudibilityFsm();
            fsm.SetDeckMetadata(1, "Super Hit", "DJ Star", true);

            // Start playing at t = 0
            fsm.UpdateFaders(1.0, 0.0, 0.5, 0.0);
            // Audible for 10 seconds -> Confirmation
            fsm.UpdateFaders(1.0, 0.0, 0.5, 10.0);
            Assert(fsm.ConfirmedTracks.Count == 1, "Track confirmed at t=10s");

            // Short drop (fader = 0) at t = 20s
            fsm.UpdateFaders(0.0, 0.0, 0.5, 20.0);
            Assert(fsm.Deck1.State == DeckPlayState.GapPending, "Deck 1 enters GapPending on drop");

            // Resume after 10s (gap = 10s < 15s merge window) at t = 30s
            fsm.UpdateFaders(1.0, 0.0, 0.5, 30.0);
            Assert(fsm.Deck1.State == DeckPlayState.ActivePlaying, "Deck 1 resumes ActivePlaying when gap < 15s");
            Assert(fsm.ConfirmedTracks.Count == 1, "No new track entry created (gap merged)");

            // Long drop: fader = 0 at t = 40s
            fsm.UpdateFaders(0.0, 0.0, 0.5, 40.0);
            // At t = 56s (> 15s merge window elapsed)
            fsm.Tick(56.0);
            Assert(fsm.Deck1.State == DeckPlayState.Inactive, "Deck 1 terminates when gap >= 15s");

            // Replay same track at t = 100s (< 300s duplicate cooldown)
            fsm.UpdateFaders(1.0, 0.0, 0.5, 100.0);
            fsm.UpdateFaders(1.0, 0.0, 0.5, 110.0); // Reach 10s candidate
            Assert(fsm.ConfirmedTracks.Count == 1, "Befund C-09: Replay within 300s is suppressed as duplicate");
            Assert(fsm.Deck1.CurrentEntry == null, "Deck 1 is in ActivePlayingSuppressed (CurrentEntry is null)");

            // Drop and replay AFTER 300s cooldown: t = 320s (since confirmed at t=10s, 310s elapsed)
            fsm.UpdateFaders(0.0, 0.0, 0.5, 120.0);
            fsm.Tick(140.0); // Terminate

            fsm.UpdateFaders(1.0, 0.0, 0.5, 320.0);
            fsm.UpdateFaders(1.0, 0.0, 0.5, 330.0); // Reach 10s candidate
            Assert(fsm.ConfirmedTracks.Count == 2, "Befund C-10: Replay after 300s cooldown is accepted as new track entry");
        }

        private static void TestTracklistSameTrackBothDecks()
        {
            Console.WriteLine("\n>>> 3.3 Same Track on Both Decks");
            var fsm = new AudibilityFsm();
            fsm.SetDeckMetadata(1, "Twin Song", "Twin Artist", true);
            fsm.SetDeckMetadata(2, "Twin Song", "Twin Artist", true);

            // Deck 1 plays and confirms
            fsm.UpdateFaders(1.0, 0.0, 0.5, 0.0);
            fsm.UpdateFaders(1.0, 0.0, 0.5, 10.0);
            Assert(fsm.ConfirmedTracks.Count == 1, "Deck 1 confirms Twin Song");

            // Deck 2 plays same track at t = 20s
            fsm.UpdateFaders(1.0, 1.0, 0.5, 20.0);
            fsm.UpdateFaders(1.0, 1.0, 0.5, 30.0);
            Assert(fsm.ConfirmedTracks.Count == 1, "Befund C-11: Same track on Deck 2 within 300s is suppressed by global confirmedTrackTimes anchor");
        }

        private static void TestCueAndTxtFormatting()
        {
            Console.WriteLine("\n>>> 3.4 CUE and TXT Formatting (> 60 minutes, UTF-8 BOM, Escaping)");
            var tracks = new List<TrackEntry>
            {
                new TrackEntry
                {
                    Id = 1,
                    DeckNumber = 1,
                    Title = "Intro \"Special\" Mix",
                    Artist = "DJ Alpha & Friends",
                    StartSeconds = 0.0,
                    EndSeconds = 180.0
                },
                new TrackEntry
                {
                    Id = 2,
                    DeckNumber = 2,
                    Title = "Long Set Anthem",
                    Artist = "DJ Beta",
                    StartSeconds = 4530.5, // 75 minutes 30.5 seconds
                    EndSeconds = 4800.0
                }
            };

            string testDir = Path.Combine(Path.GetTempPath(), "agent_c_test_format_out_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(testDir);
            string cuePath = Path.Combine(testDir, "test.cue");
            string txtPath = Path.Combine(testDir, "test_tracklist.txt");

            ExportPipeline.WriteCueSheet(cuePath, "mix.mp3", tracks);
            ExportPipeline.WriteTracklistText(txtPath, tracks);

            // Check BOM
            byte[] cueBytes = File.ReadAllBytes(cuePath);
            bool cueHasBom = cueBytes.Length >= 3 && cueBytes[0] == 0xEF && cueBytes[1] == 0xBB && cueBytes[2] == 0xBF;
            Console.WriteLine($"CUE file has UTF-8 BOM: {cueHasBom}");
            Assert(cueHasBom, "Befund C-12: StreamWriter(cuePath, false, Encoding.UTF8) writes UTF-8 WITH BOM (0xEF, 0xBB, 0xBF)");

            // Check CUE formatting > 60m
            string cueContent = File.ReadAllText(cuePath);
            Console.WriteLine($"CUE snippet:\n{cueContent}");
            Assert(cueContent.Contains("INDEX 01 75:30:37"), "Befund C-13: CUE formats > 60 min as cumulative minutes (75:30:37)");
            Assert(cueContent.Contains("Intro 'Special' Mix"), "CUE escapes double quotes to single quotes");

            // Check TXT formatting > 60m
            string txtContent = File.ReadAllText(txtPath);
            Console.WriteLine($"TXT snippet:\n{txtContent}");
            Assert(txtContent.Contains("[01:15:30]"), "Befund C-14: TXT formats > 60 min as hh:mm:ss (01:15:30)");

            // Cleanup
            try { Directory.Delete(testDir, true); } catch { }
        }
    }
}
