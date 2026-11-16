# test_process_and_wav_limits_v2.ps1
$ErrorActionPreference = "Continue"
$scratchDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
if (-not $scratchDir) { $scratchDir = "tests\analysis_scratch\process_format" }
Set-Location $scratchDir

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host " RUNNING RIGOROUS PROCESS CONTROL & WAV LIMIT ANALYSIS (V2)" -ForegroundColor Cyan
Write-Host "=================================================================`n" -ForegroundColor Cyan

# =============================================================================
# TEIL 1: PROCESS LIFECYCLE IN EXPORTPIPELINE.CS
# =============================================================================

# Wir kompilieren eine C#-Klasse, die genau die Verhaltensweisen von ExportPipeline.cs nachstellt:
$csharpLifecycle = @"
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

public class LifecycleAnalyzer
{
    // Test 1: Timeout & ExitCode Exception & Orphan / Zombie Detection
    public static void TestTimeoutBehavior(out int childPid, out bool threwInvalidOp, out string exMsg, out bool isZombieAlive)
    {
        childPid = -1;
        threwInvalidOp = false;
        exMsg = "";
        isZombieAlive = false;

        // Start a mock process that sleeps for 10 seconds
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -Command \"Start-Sleep -Seconds 10; exit 0\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        Process procRef = null;
        try
        {
            using (var process = Process.Start(psi))
            {
                procRef = process;
                childPid = process.Id;

                // Emulate ExportPipeline.cs Zeile 117-119 mit 1000ms Timeout
                // In ExportPipeline steht:
                // process.WaitForExit(60000);
                // if (process.ExitCode != 0 || !File.Exists(stagingPath))
                bool finished = process.WaitForExit(1000); // returns false because child runs 10s

                // Directly accessing ExitCode when process is still running:
                int code = process.ExitCode;
            }
        }
        catch (InvalidOperationException ex)
        {
            threwInvalidOp = true;
            exMsg = ex.GetType().FullName + ": " + ex.Message;
        }
        catch (Exception ex)
        {
            exMsg = ex.GetType().FullName + ": " + ex.Message;
        }

        // Now check whether process is still running in Windows after using block has exited (Dispose called)
        if (childPid > 0)
        {
            try
            {
                var check = Process.GetProcessById(childPid);
                isZombieAlive = !check.HasExited;
            }
            catch
            {
                isZombieAlive = false;
            }
        }
    }

    // Test 2: Pipe Deadlock Analysis
    // When RedirectStandardOutput = true and RedirectStandardError = true,
    // but code calls process.StandardError.ReadToEnd() synchronously before WaitForExit().
    public static void TestPipeDeadlock(out bool deadlocked, out int childPid, out string deadlockReason)
    {
        deadlocked = false;
        deadlockReason = "";
        childPid = -1;

        // Child writes 2MB to stdout, then writes to stderr and exits.
        // Windows anonymous pipe buffer is typically 4KB (or up to 64KB).
        // Once full, child blocks on write(stdout).
        // Since child blocks, it never reaches stderr closing.
        // Parent calls proc.StandardError.ReadToEnd(), which blocks waiting for EOF on stderr.
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -Command \"[Console]::Out.Write(new string('X', 500000)); [Console]::Error.WriteLine('done'); exit 0\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        var proc = Process.Start(psi);
        childPid = proc.Id;

        bool finished = false;
        Thread readerThread = new Thread(() =>
        {
            try
            {
                // Exact code from ExportPipeline.cs line 116:
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit(5000);
                finished = true;
            }
            catch {}
        });

        readerThread.Start();
        // Give it 4 seconds to complete
        bool threadCompleted = readerThread.Join(4000);

        if (!threadCompleted)
        {
            deadlocked = true;
            deadlockReason = "StandardError.ReadToEnd() blocked indefinitely because child process is stuck writing to unread StandardOutput pipe buffer.";
            readerThread.Abort();
            try { proc.Kill(); } catch {}
        }
        else
        {
            deadlocked = false;
            try { proc.Dispose(); } catch {}
        }
    }

    // Test 3: Synchronous ReadToEnd blocks Timeout
    // When process takes longer than timeout, does WaitForExit(timeout) even get executed?
    public static void TestReadToEndBypassesTimeout(out long elapsedMs, out bool timeoutBypassed)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -Command \"Start-Sleep -Seconds 4; [Console]::Error.WriteLine('err'); exit 0\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        var sw = Stopwatch.StartNew();
        using (var proc = Process.Start(psi))
        {
            // Even if timeout is set to 1000ms:
            string stderr = proc.StandardError.ReadToEnd(); // Blocks for ~4000ms!
            proc.WaitForExit(1000);
        }
        sw.Stop();
        elapsedMs = sw.ElapsedMilliseconds;
        // If elapsedMs > 3500ms, ReadToEnd completely bypassed the 1000ms timeout!
        timeoutBypassed = elapsedMs > 3000;
    }
}
"@

Add-Type -TypeDefinition $csharpLifecycle -Language CSharp

Write-Host "--- TEST 1.1: Timeout, InvalidOperationException & Zombie Lifecycle ---" -ForegroundColor Yellow
$childPid = 0
$threwInvalidOp = $false
$exMsg = ""
$isZombie = $false

[LifecycleAnalyzer]::TestTimeoutBehavior([ref]$childPid, [ref]$threwInvalidOp, [ref]$exMsg, [ref]$isZombie)

Write-Host "Spawned Process PID: $childPid"
Write-Host "InvalidOperationException Thrown: $threwInvalidOp" -ForegroundColor $(if ($threwInvalidOp) { "Green" } else { "Red" })
Write-Host "Exception Details: $exMsg" -ForegroundColor Magenta
Write-Host "Process Still Running After Dispose() (Zombie/Orphan): $isZombie" -ForegroundColor $(if ($isZombie) { "Red" } else { "Green" })

if ($isZombie -and $childPid -gt 0) {
    $p = Get-Process -Id $childPid -ErrorAction SilentlyContinue
    if ($p) {
        Write-Host "  -> VERIFIED OS STATUS: PID $($p.Id), ProcessName=$($p.ProcessName), Handles=$($p.HandleCount)" -ForegroundColor Red
        Stop-Process -Id $childPid -Force -ErrorAction SilentlyContinue
        Write-Host "  -> Successfully cleaned up test PID $childPid" -ForegroundColor Gray
    }
}

Write-Host "`n--- TEST 1.2: Pipe Buffer Deadlock (RedirectStandardOutput + ReadToEnd) ---" -ForegroundColor Yellow
$deadlocked = $false
$deadlockPid = 0
$deadlockReason = ""

[LifecycleAnalyzer]::TestPipeDeadlock([ref]$deadlocked, [ref]$deadlockPid, [ref]$deadlockReason)

Write-Host "Deadlock Occurred: $deadlocked" -ForegroundColor $(if ($deadlocked) { "Red" } else { "Green" })
Write-Host "Deadlock Details: $deadlockReason" -ForegroundColor Magenta
if ($deadlockPid -gt 0) {
    Stop-Process -Id $deadlockPid -Force -ErrorAction SilentlyContinue
}

Write-Host "`n--- TEST 1.3: Synchronous ReadToEnd() Bypasses Configured Timeout ---" -ForegroundColor Yellow
$elapsedMs = 0
$timeoutBypassed = $false
[LifecycleAnalyzer]::TestReadToEndBypassesTimeout([ref]$elapsedMs, [ref]$timeoutBypassed)

Write-Host "Configured Timeout: 1000 ms"
Write-Host "Actual Execution Time: $elapsedMs ms"
Write-Host "Timeout Bypassed by Blocking ReadToEnd(): $timeoutBypassed" -ForegroundColor $(if ($timeoutBypassed) { "Red" } else { "Green" })


# =============================================================================
# TEIL 2: WAV FILE SIZE LIMIT & RESILIENTWAVWRITER HEADER ANALYSIS
# =============================================================================
Write-Host "`n=================================================================" -ForegroundColor Cyan
Write-Host " TEIL 2: RESILIENTWAVWRITER 4GB LIMIT & PARSER REACTION" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan

# Exact Calculations:
$sampleRate = 48000
$channels = 2
$bitsPerSample = 32
$blockAlign = $channels * ($bitsPerSample / 8) # 8 bytes
$byteRate = $sampleRate * $blockAlign          # 384,000 bytes/s
$uintMax = [uint32]::MaxValue                  # 4,294,967,295 bytes

$totalSeconds = $uintMax / $byteRate
$hours = [Math]::Floor($totalSeconds / 3600)
$remSec = $totalSeconds - ($hours * 3600)
$minutes = [Math]::Floor($remSec / 60)
$seconds = $remSec - ($minutes * 60)

Write-Host "Format: 48,000 Hz, 32-Bit Float, Stereo"
Write-Host "BlockAlign: $blockAlign Bytes/Frame"
Write-Host "Data ByteRate: $byteRate Bytes/s"
Write-Host "uint.MaxValue: $uintMax Bytes"
Write-Host ("Exakte Zeitgrenze (data chunk): {0} Stunden, {1} Minuten, {2:F3} Sekunden ({3:F4}s)" -f $hours, $minutes, $seconds, $totalSeconds) -ForegroundColor Magenta

# Writing simulated WAV files directly with proper C# binary writer:
$csharpWav = @"
using System;
using System.IO;
using System.Text;

public class WavLimitSimulator
{
    // Erstellt einen 32-Bit RIFF/WAVE Header wie in ResilientWavWriter.cs
    public static void CreateSimulatedWav(string path, uint headerRiffSize, uint headerDataSize, long actualPhysicalLength)
    {
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
        using (var writer = new BinaryWriter(fs, Encoding.ASCII))
        {
            // RIFF header
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(headerRiffSize);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));

            // fmt chunk (IEEE float 48kHz stereo 32-bit)
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write((uint)16);
            writer.Write((ushort)3); // IEEE Float
            writer.Write((ushort)2); // Channels
            writer.Write((uint)48000); // SampleRate
            writer.Write((uint)384000); // ByteRate
            writer.Write((ushort)8); // BlockAlign
            writer.Write((ushort)32); // BitsPerSample

            // data chunk header
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(headerDataSize);

            // Extend file to actualPhysicalLength without writing gigabytes of data
            fs.SetLength(actualPhysicalLength);
            fs.Flush();
        }
    }
}
"@

Add-Type -TypeDefinition $csharpWav -Language CSharp

# Fall A: Standard-WAV an der Grenze (exakt uint.MaxValue im Data Chunk)
$wavPathA = Join-Path $scratchDir "wav_at_limit_4gb.wav"
[WavLimitSimulator]::CreateSimulatedWav($wavPathA, [uint32]::MaxValue, [uint32]::MaxValue, 4294967339L)

# Fall B: Aufnahme lief weiter auf 5 GB (Header geclampt auf uint.MaxValue)
$wavPathB = Join-Path $scratchDir "wav_over_limit_5gb.wav"
[WavLimitSimulator]::CreateSimulatedWav($wavPathB, [uint32]::MaxValue, [uint32]::MaxValue, 5000000000L)

Write-Host "`nTest Files Created:"
Write-Host "File A (At Limit): Size on disk = $((Get-Item $wavPathA).Length) Bytes, Header DataSize = 4294967295"
Write-Host "File B (Over Limit 5GB, Clamped): Size on disk = $((Get-Item $wavPathB).Length) Bytes, Header DataSize = 4294967295"

Write-Host "`n--- Analysis with ffprobe on File A (At 4GB limit) ---" -ForegroundColor Yellow
$probeA = & ffprobe -v warning -show_entries format=duration,size,bit_rate:stream=channels,sample_rate,duration,nb_samples -of default=noprint_wrappers=1 "$wavPathA" 2>&1
Write-Host ($probeA | Out-String)

Write-Host "--- Analysis with ffprobe on File B (5GB on disk, Header clamped to 4GB) ---" -ForegroundColor Yellow
$probeB = & ffprobe -v warning -show_entries format=duration,size,bit_rate:stream=channels,sample_rate,duration,nb_samples -of default=noprint_wrappers=1 "$wavPathB" 2>&1
Write-Host ($probeB | Out-String)

Write-Host "--- ffmpeg check reading past 4GB on File B ---" -ForegroundColor Yellow
$ffmpegCheck = & ffmpeg -v info -i "$wavPathB" -f null - 2>&1
# Print last 15 lines of ffmpeg output
$ffmpegLines = $ffmpegCheck | Select-Object -Last 15
Write-Host ($ffmpegLines | Out-String)

# Cleanup test WAV files
Remove-Item $wavPathA, $wavPathB -Force -ErrorAction SilentlyContinue
Write-Host "Cleaned up temporary simulated WAV files." -ForegroundColor Gray

Write-Host "`n=================================================================" -ForegroundColor Cyan
Write-Host " ALL REPRODUCTIONS AND ANALYSES COMPLETED SUCCESSFULLY" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan
