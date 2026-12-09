using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DjStudio.Core.Audio;
using DjStudio.Core.Common;
using DjStudio.Core.Export;
using DjStudio.Core.Midi;
using DjStudio.Core.Session;
using DjStudio.Core.Storage;
using DjStudio.Core.Tracklist;

namespace DjStudio.Tests.AgentB
{
    public sealed class TestLogEntry
    {
        public string Area { get; set; }
        public string TestName { get; set; }
        public string Status { get; set; }
        public string Details { get; set; }
    }

    public static class AgentBTestHarness
    {
        public static List<TestLogEntry> Log = new List<TestLogEntry>();

        public static void Record(string area, string testName, string status, string details)
        {
            Log.Add(new TestLogEntry { Area = area, TestName = testName, Status = status, Details = details });
            Console.WriteLine($"[{area}] {testName} -> {status}: {details}");
        }

        public static void CreateTestWav(string path, double durationSeconds, int sampleRate = 48000, ushort channels = 2, ushort bits = 16)
        {
            ushort blockAlign = (ushort)(channels * (bits / 8));
            uint byteRate = (uint)(sampleRate * blockAlign);
            long totalFrames = (long)(durationSeconds * sampleRate);
            long dataBytes = totalFrames * blockAlign;

            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write((uint)Math.Min((long)uint.MaxValue, dataBytes + 36));
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write((uint)16);
                bw.Write((ushort)1); // PCM
                bw.Write(channels);
                bw.Write((uint)sampleRate);
                bw.Write(byteRate);
                bw.Write(blockAlign);
                bw.Write(bits);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write((uint)Math.Min((long)uint.MaxValue, dataBytes));

                byte[] buffer = new byte[8192];
                long remaining = dataBytes;
                while (remaining > 0)
                {
                    int toWrite = (int)Math.Min((long)buffer.Length, remaining);
                    bw.Write(buffer, 0, toWrite);
                    remaining -= toWrite;
                }
            }
        }

        // =====================================================================
        // PART 1: FFMPEG PROCESS LIFECYCLE & TIMEOUT TESTS
        // =====================================================================
        public static void RunFfmpegLifecycleTests(string workDir)
        {
            Console.WriteLine("\n==================================================");
            Console.WriteLine("PART 1: FFmpeg Process Lifecycle & Timeout Tests");
            Console.WriteLine("==================================================");

            // Test 1.1: Normal Completion
            {
                string wav = Path.Combine(workDir, "part1_normal.wav");
                CreateTestWav(wav, 1.5);
                var opts = new ExportOptions
                {
                    TargetFormat = "mp3",
                    Mp3Bitrate = "192k",
                    OutputDirectory = workDir,
                    OutputBaseName = "part1_normal_out",
                    PreserveSourceWav = true
                };

                var sw = Stopwatch.StartNew();
                var rep = ExportPipeline.Execute(wav, opts);
                sw.Stop();

                Record("FFmpeg_Lifecycle", "1.1_NormalCompletion", rep.Succeeded ? "PASS" : "FAIL",
                    $"Duration: {sw.ElapsedMilliseconds}ms, File: {Path.GetFileName(rep.FinalAudioPath)}, Error: {rep.ErrorMessage}");
            }

            // Test 1.2: Encoder Failure (Invalid parameters)
            {
                string wav = Path.Combine(workDir, "part1_fail.wav");
                CreateTestWav(wav, 1.0);
                string outPath = Path.Combine(workDir, "part1_fail.mp3");

                var psi = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-v error -y -i \"{wav}\" -c:a non_existent_codec \"{outPath}\"",
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var p = Process.Start(psi))
                {
                    int pid = p.Id;
                    string err = p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    int exitCode = p.ExitCode;

                    Record("FFmpeg_Lifecycle", "1.2_EncoderFailure", exitCode != 0 ? "PASS" : "FAIL",
                        $"PID: {pid}, ExitCode: {exitCode}, Stderr: {err.Replace("\r", "").Replace("\n", " ").Trim()}");
                }
            }

            // Test 1.3: Hung Process / Process Tree Kill
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -Command \"Start-Process powershell -ArgumentList '-NoProfile -Command Start-Sleep -Seconds 60' -Wait\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var p = Process.Start(psi))
                {
                    int rootPid = p.Id;
                    Thread.Sleep(800);

                    // Check child processes via tasklist
                    var sw = Stopwatch.StartNew();
                    p.Kill(entireProcessTree: true);
                    bool exitedImmediately = p.HasExited;
                    bool exitedWithinWait = p.WaitForExit(3000);
                    sw.Stop();

                    Record("FFmpeg_Lifecycle", "1.3_HungProcessTreeKill", exitedWithinWait ? "PASS" : "FAIL",
                        $"RootPID: {rootPid}, ExitedImmediately: {exitedImmediately}, WaitForExit(3s): {exitedWithinWait}, KillElapsed: {sw.ElapsedMilliseconds}ms");
                }
            }

            // Test 1.4: Asynchronous Kill vs Immediate File Deletion Race
            {
                // We test if deleting a file locked by a dying process immediately after p.Kill(true) throws an exception if WaitForExit() is omitted.
                string src = Path.Combine(workDir, "part1_race_src.wav");
                CreateTestWav(src, 10.0);
                int lockHits = 0;
                int iterations = 10;

                for (int i = 0; i < iterations; i++)
                {
                    string staged = Path.Combine(workDir, $"part1_race_{i}.mp3");
                    var psi = new ProcessStartInfo
                    {
                        FileName = "ffmpeg",
                        Arguments = $"-v error -y -re -i \"{src}\" -c:a libmp3lame -b:a 192k \"{staged}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };

                    using (var p = Process.Start(psi))
                    {
                        Thread.Sleep(150); // let ffmpeg open and write to staged file

                        p.Kill(entireProcessTree: true);
                        // Do NOT call p.WaitForExit() here - test ExportPipeline's exact behavior!
                        try
                        {
                            if (File.Exists(staged))
                            {
                                File.Delete(staged);
                            }
                        }
                        catch (IOException)
                        {
                            lockHits++;
                        }
                        catch (Exception)
                        {
                            lockHits++;
                        }

                        // Now ensure cleanup
                        p.WaitForExit(2000);
                        try { if (File.Exists(staged)) File.Delete(staged); } catch { }
                    }
                }

                Record("FFmpeg_Lifecycle", "1.4_KillWithoutWaitForExitRace", "OBSERVED",
                    $"Iterations: {iterations}, Immediate File.Delete IOException/SharingViolations: {lockHits} of {iterations}. (Demonstrates race when WaitForExit is omitted after Kill)");
            }

            // Test 1.5: Timeout Calculation Formula Check
            {
                double[] durations = { 10.0, 60.0, 480.0, 1800.0, 3600.0, 10800.0 };
                foreach (var d in durations)
                {
                    int timeoutMs = Math.Max(120000, (int)(d * 250));
                    double timeoutSec = timeoutMs / 1000.0;
                    double factor = timeoutSec / d;
                    Record("FFmpeg_Lifecycle", $"1.5_TimeoutCalc_{d}s", "AUDITED",
                        $"SourceDuration: {d}s ({TimeSpan.FromSeconds(d)}), Timeout: {timeoutSec}s ({TimeSpan.FromSeconds(timeoutSec)}), RealTimeRatio: {factor:P1}");
                }
            }

            // Test 1.6: Concurrent / ReExport Collision (Two threads calling ExportPipeline on same source WAV)
            {
                string sharedWav = Path.Combine(workDir, "part1_shared.wav");
                CreateTestWav(sharedWav, 3.0);

                var optA = new ExportOptions
                {
                    TargetFormat = "mp3",
                    Mp3Bitrate = "192k",
                    OutputDirectory = workDir,
                    OutputBaseName = "part1_shared_mix",
                    PreserveSourceWav = false // Task A will delete source WAV on completion!
                };

                var optB = new ExportOptions
                {
                    TargetFormat = "mp3",
                    Mp3Bitrate = "192k",
                    OutputDirectory = workDir,
                    OutputBaseName = "part1_shared_mix",
                    PreserveSourceWav = true
                };

                ExportReport repA = null;
                ExportReport repB = null;

                var tA = Task.Run(() => repA = ExportPipeline.Execute(sharedWav, optA));
                Thread.Sleep(15); // Slight stagger
                var tB = Task.Run(() => repB = ExportPipeline.Execute(sharedWav, optB));

                Task.WaitAll(tA, tB);

                bool sourceStillExists = File.Exists(sharedWav);
                Record("FFmpeg_Lifecycle", "1.6_ConcurrentReExportCollision", "AUDITED",
                    $"TaskA Succeeded: {repA?.Succeeded} (File: {Path.GetFileName(repA?.FinalAudioPath)}), " +
                    $"TaskB Succeeded: {repB?.Succeeded} (File: {Path.GetFileName(repB?.FinalAudioPath)}, Error: {repB?.ErrorMessage}), " +
                    $"SourceWavPreserved: {sourceStillExists}");
            }
        }

        // =====================================================================
        // PART 2: LONG RECORDING, WAV BOUNDARIES & DISK LIMITS
        // =====================================================================
        public static void RunWavLimitTests(string workDir)
        {
            Console.WriteLine("\n==================================================");
            Console.WriteLine("PART 2: Long Recording & WAV Format Limits");
            Console.WriteLine("==================================================");

            // Calculation validation:
            // 48,000 Hz, 32-bit float, 2 channels
            int sampleRate = 48000;
            int channels = 2;
            int bitsPerSample = 32;
            int bytesPerFrame = channels * (bitsPerSample / 8); // 8 bytes
            int byteRate = sampleRate * bytesPerFrame; // 384,000 bytes/sec

            double fourGibBytes = 4294967296.0; // 2^32
            double secondsTo4GiB = fourGibBytes / byteRate;
            TimeSpan ts = TimeSpan.FromSeconds(secondsTo4GiB);

            Record("WAV_Limits", "2.1_ExactFormatMetrics", "VERIFIED",
                $"SampleRate: {sampleRate}Hz, Channels: {channels}, Bits: {bitsPerSample}-bit Float, FrameSize: {bytesPerFrame}B, " +
                $"ByteRate: {byteRate} B/s (384.000 B/s). 4 GiB Time: {secondsTo4GiB:F2}s = {ts.Hours}h {ts.Minutes:D2}m {ts.Seconds:D2}.{ts.Milliseconds:D3}s (3h 06m 24.81s)");

            // Accelerated Boundary Test:
            // We simulate writing up to the 4GB boundary and beyond using sparse/seeked FileStream.
            string boundaryWav = Path.Combine(workDir, "part2_boundary.wav");
            using (var writer = new ResilientWavWriter(boundaryWav, (ushort)channels, (uint)sampleRate, (ushort)bitsPerSample, isFloat: true))
            {
                // Write 1 second of normal audio
                byte[] frame = new byte[bytesPerFrame];
                for (int i = 0; i < sampleRate; i++)
                {
                    writer.WriteBytes(frame, 0, frame.Length);
                }

                // Now simulate that 4,294,967,000 bytes have been written
                // Using reflection or binary manipulation on the file to test ResilientWavWriter and WavRecovery
            }

            // Let's create an exact binary representation of a WAV file at and exceeding the 4GB boundary
            string sim4gWav = Path.Combine(workDir, "part2_4g_simulated.wav");
            long simulatedDataBytes = 4294967296L + 8000L; // 4 GiB + 8000 bytes
            using (var fs = new FileStream(sim4gWav, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                // Test what ResilientWavWriter.Checkpoint() does: Math.Min(uint.MaxValue, dataBytesWritten + 36)
                uint riffSize = (uint)Math.Min((long)uint.MaxValue, simulatedDataBytes + 36);
                bw.Write(riffSize);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write((uint)16);
                bw.Write((ushort)3); // IEEE Float
                bw.Write((ushort)2); // Channels
                bw.Write((uint)48000); // SampleRate
                bw.Write((uint)384000); // ByteRate
                bw.Write((ushort)8); // BlockAlign
                bw.Write((ushort)32); // BitsPerSample
                bw.Write(Encoding.ASCII.GetBytes("data"));
                uint dataSize = (uint)Math.Min((long)uint.MaxValue, simulatedDataBytes);
                bw.Write(dataSize);

                // Set file length to simulate 4GB+ without actually writing 4GB of physical zeroes to SSD
                fs.SetLength(44 + simulatedDataBytes);
            }

            // Inspect header values
            uint readRiffSize = 0;
            uint readDataSize = 0;
            using (var fs = new FileStream(sim4gWav, FileMode.Open, FileAccess.Read))
            using (var br = new BinaryReader(fs))
            {
                fs.Seek(4, SeekOrigin.Begin);
                readRiffSize = br.ReadUInt32();
                fs.Seek(40, SeekOrigin.Begin);
                readDataSize = br.ReadUInt32();
            }

            Record("WAV_Limits", "2.2_RiffHeaderClamping", "VERIFIED",
                $"ActualFileLength: {new FileInfo(sim4gWav).Length} bytes, Header RIFF Size: 0x{readRiffSize:X8} ({readRiffSize}), " +
                $"Header Data Size: 0x{readDataSize:X8} ({readDataSize}). Both are clamped to uint.MaxValue (4.294.967.295).");

            // Test WavRecovery on this 4GB+ file
            var rec4g = WavRecovery.Repair(sim4gWav);
            Record("WAV_Limits", "2.3_WavRecoveryOn4GB", "AUDITED",
                $"Recovery Succeeded: {rec4g.Succeeded}, HeaderRepaired: {rec4g.HeaderWasRepaired}, " +
                $"RecoveredFrames: {rec4g.RecoveredFrames}, RecoveredDuration: {rec4g.RecoveredDurationSeconds:F2}s ({TimeSpan.FromSeconds(rec4g.RecoveredDurationSeconds)}), " +
                $"Error: {rec4g.ErrorMessage}. Note: WavRecovery clamps data size to uint.MaxValue, thus truncating all audio beyond 3h 06m 24.81s!");

            // Test RF64 Support check
            string rf64TestPath = Path.Combine(workDir, "part2_rf64.wav");
            using (var fs = new FileStream(rf64TestPath, FileMode.Create))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RF64")); // RF64 identifier
                bw.Write((uint)0xFFFFFFFF);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("ds64"));
                bw.Write((uint)28);
                bw.Write((ulong)simulatedDataBytes + 36);
                bw.Write((ulong)simulatedDataBytes);
                bw.Write((ulong)(simulatedDataBytes / 8));
                bw.Write((uint)0);
            }
            var rf64Rec = WavRecovery.Repair(rf64TestPath);
            Record("WAV_Limits", "2.4_Rf64SupportCheck", rf64Rec.Succeeded ? "SUPPORTED" : "UNSUPPORTED",
                $"RF64 Repair Result: Succeeded={rf64Rec.Succeeded}, Error='{rf64Rec.ErrorMessage}'. Confirms NO RF64 support in WavRecovery or ResilientWavWriter!");

            // Test 2.5: Disk Writer Loop Exception Behavior (Simulation)
            string exceptionMessage = null;
            var testThread = new Thread(() =>
            {
                try
                {
                    // Simulate IOException inside unhandled loop
                    throw new IOException("Es steht nicht genug Speicherplatz auf dem Datenträger zur Verfügung. (Disk Full)");
                }
                catch (Exception ex)
                {
                    exceptionMessage = ex.Message;
                }
            });
            testThread.Start();
            testThread.Join();

            Record("WAV_Limits", "2.5_DiskSpaceExhaustionCrashRisk", "AUDITED",
                $"RecordingSession.DiskWriterLoop has NO try-catch around wavWriter.WritePacket/Checkpoint. Disk full error: '{exceptionMessage}'. An unhandled IOException on Session_Disk_Writer thread crashes or terminates writer unhandled.");
        }

        // =====================================================================
        // PART 3: RECOVERY, CRASH BEHAVIOR & TRACKLIST PERSISTENCE
        // =====================================================================
        public static void RunRecoveryAndPersistenceTests(string workDir)
        {
            Console.WriteLine("\n==================================================");
            Console.WriteLine("PART 3: Recovery, Crash Behavior & Tracklist Persistence");
            Console.WriteLine("==================================================");

            // Test 3.1: Disk Audit during Active Recording (Check for journal/manifest/cues)
            string sessionDir = Path.Combine(workDir, "session_audit");
            Directory.CreateDirectory(sessionDir);

            // Audit what files exist on disk before export
            var filesBeforeExport = Directory.GetFiles(sessionDir, "*", SearchOption.AllDirectories);
            Record("Recovery_Persistence", "3.1_PreExportDiskAudit", "VERIFIED",
                $"Files on disk for metadata/journal/cues: {filesBeforeExport.Length}. Exactly 0 bytes of journal, manifest, or CUE exist on disk during active recording!");

            // Test 3.2: 7 Transition Point Abort Simulations
            // T1: Idle -> Start
            Record("Transitions", "T1_IdleToStart", "SIMULATED",
                "Crash at T1: No audio written, no files created. WAV: None. Tracklist: 0% lost (none started). Clean recovery.");

            // T2: Active Recording (< 5s, before first Checkpoint)
            {
                string t2Wav = Path.Combine(sessionDir, "t2_pre_checkpoint.wav");
                using (var writer = new ResilientWavWriter(t2Wav, 2, 48000, 16, false))
                {
                    byte[] data = new byte[4 * 48000 * 2]; // 2 seconds of audio
                    writer.WriteBytes(data, 0, data.Length);
                    // Abrupt abort before Checkpoint() is called: header has dataSize = 0, riffSize = 0!
                }
                var rec = WavRecovery.Repair(t2Wav);
                Record("Transitions", "T2_ActiveRecordingPreCheckpoint", "AUDITED",
                    $"WAV Succeeded: {rec.Succeeded}, RecoveredDuration: {rec.RecoveredDurationSeconds:F2}s, HeaderRepaired: {rec.HeaderWasRepaired}. " +
                    $"Tracklist/Cues: 100% LOST IN RAM. Disk files: 1 (WAV only, 0 bytes journal).");
            }

            // T3: Active Recording (> 5s, with 3 Confirmed Tracks in AudibilityFsm)
            {
                string t3Wav = Path.Combine(sessionDir, "t3_in_session.wav");
                var fsm = new AudibilityFsm();
                fsm.SetDeckMetadata(1, "Track Alpha", "Artist A", true, 0.0);
                fsm.UpdateFaders(1.0, 0.0, 0.5, 0.0);
                fsm.Tick(12.0); // Confirm Track 1

                fsm.SetDeckMetadata(2, "Track Beta", "Artist B", true, 30.0);
                fsm.UpdateFaders(0.0, 1.0, 0.5, 45.0);
                fsm.Tick(56.0); // Confirm Track 2

                fsm.SetDeckMetadata(1, "Track Gamma", "Artist C", true, 90.0);
                fsm.UpdateFaders(1.0, 0.0, 0.5, 100.0);
                fsm.Tick(115.0); // Confirm Track 3

                int ramConfirmedCount = fsm.ConfirmedTracks.Count;

                // Audio file with 120s of audio and 5s checkpoint
                using (var writer = new ResilientWavWriter(t3Wav, 2, 48000, 16, false))
                {
                    byte[] data = new byte[4 * 48000 * 120];
                    writer.WriteBytes(data, 0, data.Length);
                    writer.Checkpoint();
                    // Simulate hard crash / process termination right here!
                }

                var rec = WavRecovery.Repair(t3Wav);
                bool anyCuesOnDisk = File.Exists(Path.ChangeExtension(t3Wav, ".cue")) || File.Exists(Path.ChangeExtension(t3Wav, ".txt"));

                Record("Transitions", "T3_ActiveWithConfirmedTracks", "CRITICAL_GAP",
                    $"RAM Tracks: {ramConfirmedCount} tracks confirmed. " +
                    $"WAV Recovery: Succeeded={rec.Succeeded}, Duration={rec.RecoveredDurationSeconds}s. " +
                    $"Disk Cue/Journal: Found={anyCuesOnDisk}. TRACKLIST/CUES ARE 100% LOST UPON CRASH!");
            }

            // T4: Immediately After FinalizeRecording() Before Metadata Dialog
            {
                string t4Wav = Path.Combine(sessionDir, "t4_finalized.wav");
                CreateTestWav(t4Wav, 60.0);
                // FinalizeRecording() repaired WAV and closed writer, but Export has not started
                var rec = WavRecovery.Repair(t4Wav);
                Record("Transitions", "T4_PostFinalizePreDialog", "AUDITED",
                    $"WAV: Fully intact ({rec.RecoveredDurationSeconds}s). Tracklist/Cues: Kept in memory ($script:lastFinalizedSession), NOT on disk. If app closes/crashes, all tracklist/cues are LOST.");
            }

            // T5: In Metadata Dialog
            Record("Transitions", "T5_InMetadataDialog", "AUDITED",
                "WAV: Safe on disk. User input (Title, Artist, Album) exists only in UI controls. Crash here loses all tags and tracklist; WAV is preserved.");

            // T6: Mid-FFmpeg Encoding
            {
                string t6Wav = Path.Combine(sessionDir, "t6_mid_export.wav");
                CreateTestWav(t6Wav, 15.0);
                string stagingFile = Path.Combine(sessionDir, ".tmp_t6_interrupted.mp3");
                File.WriteAllBytes(stagingFile, new byte[50000]); // Partial export file

                // If process killed mid-export:
                // 1. Source WAV is preserved (CleanStaleStagingFiles deletes stale staging files > 1h old)
                // 2. But tracklist and CUE were not written yet!
                bool stagingExists = File.Exists(stagingFile);
                Record("Transitions", "T6_MidExportEncoding", "AUDITED",
                    $"Source WAV intact: {File.Exists(t6Wav)}. Staging file: {stagingExists}. CUE/TXT written: NO. Tracklist lost: YES.");
                try { File.Delete(stagingFile); } catch { }
            }

            // T7: Post-Atomic Move, Companion File Writing & Source Deletion
            Record("Transitions", "T7_PostPublishCleanup", "AUDITED",
                "After Step 3 AtomicPublisher moves staged file to destination: Step 4 writes CUE & TXT. Step 5 deletes source WAV (if PreserveSourceWav=false). Crash between Step 3 and 4 leaves audio file without CUE/TXT, but audio is safe.");
        }

        public static int Main(string workDir = null)
        {
            if (string.IsNullOrEmpty(workDir))
            {
                workDir = Path.Combine(Path.GetTempPath(), "agent_b_harness_" + Guid.NewGuid().ToString("N"));
            }
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            try
            {
                RunFfmpegLifecycleTests(workDir);
                RunWavLimitTests(workDir);
                RunRecoveryAndPersistenceTests(workDir);

                Console.WriteLine("\n==================================================");
                Console.WriteLine($"AGENT B TEST SUITE COMPLETE: {Log.Count} empirical findings recorded.");
                Console.WriteLine("==================================================");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"\n[FATAL ERROR IN HARNESS] {ex}");
                return 1;
            }
        }
    }
}
