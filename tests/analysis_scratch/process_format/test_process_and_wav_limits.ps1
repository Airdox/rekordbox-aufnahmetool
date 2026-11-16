# test_process_and_wav_limits.ps1
# Isoliertes Testskript fuer Subagent C (Prozesssteuerung und Aufnahmeformat)
# Prueft:
# 1. Process Lifecycle in ExportPipeline.cs (WaitForExit, ExitCode bei Timeout, Zombie-Prozess, Pipe-Deadlock)
# 2. ResilientWavWriter 4GB Limit (Header Clamping mit uint.MaxValue, ffprobe/ffmpeg Verhalten)

$ErrorActionPreference = "Continue"
$scratchDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
if (-not $scratchDir) { $scratchDir = "tests\analysis_scratch\process_format" }
Set-Location $scratchDir

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host " STARTING PROCESS CONTROL & WAV LIMIT ANALYSIS TEST SUITE" -ForegroundColor Cyan
Write-Host " Scratch Dir: $scratchDir" -ForegroundColor Cyan
Write-Host "=================================================================`n" -ForegroundColor Cyan

# -----------------------------------------------------------------------------
# TEST 1: Process Lifecycle - Timeout, InvalidOperationException & Zombie Process
# -----------------------------------------------------------------------------
Write-Host "--- TEST 1: FFmpeg Lifecycle Reproduction (Timeout & ExitCode) ---" -ForegroundColor Yellow

# We simulate the exact C# code pattern from ExportPipeline.cs:
# psi.RedirectStandardOutput = true;
# psi.RedirectStandardError = true;
# using (var process = Process.Start(psi)) {
#     string stderr = process.StandardError.ReadToEnd();
#     process.WaitForExit(timeout);
#     if (process.ExitCode != 0 ...) ...
# }

$childScript = @"
Start-Sleep -Seconds 15
exit 0
"@
$childScriptPath = Join-Path $scratchDir "slow_child.ps1"
Set-Content -Path $childScriptPath -Value $childScript

$csharpCode = @"
using System;
using System.Diagnostics;
using System.IO;

public class ProcessLifecycleTest
{
    public static void RunTimeoutTest(string scriptPath, int timeoutMs, out int childPid, out bool threwInvalidOp, out string exceptionMessage, out bool isStillRunningAfterDispose)
    {
        childPid = -1;
        threwInvalidOp = false;
        exceptionMessage = "";
        isStillRunningAfterDispose = false;

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\"",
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

                // Emulate ExportPipeline.cs lines 116-119:
                // Note: StandardError.ReadToEnd() would block if process hasn't closed stderr.
                // In ExportPipeline it precedes WaitForExit!
                // Here we test what happens when WaitForExit times out and ExitCode is read:
                bool exited = process.WaitForExit(timeoutMs);

                // ExportPipeline line 119:
                // if (process.ExitCode != 0 || !File.Exists(stagingPath))
                int code = process.ExitCode;
            }
        }
        catch (InvalidOperationException ex)
        {
            threwInvalidOp = true;
            exceptionMessage = ex.GetType().FullName + ": " + ex.Message;
        }
        catch (Exception ex)
        {
            exceptionMessage = ex.GetType().FullName + ": " + ex.Message;
        }

        // Check if child is still running after using block (Dispose)
        if (childPid > 0)
        {
            try
            {
                var checkProc = Process.GetProcessById(childPid);
                isStillRunningAfterDispose = !checkProc.HasExited;
            }
            catch
            {
                isStillRunningAfterDispose = false;
            }
        }
    }
}
"@

Add-Type -TypeDefinition $csharpCode -Language CSharp

$pidOut = 0
$threwEx = $false
$exMsg = ""
$stillRunning = $false

[ProcessLifecycleTest]::RunTimeoutTest($childScriptPath, 2000, [ref]$pidOut, [ref]$threwEx, [ref]$exMsg, [ref]$stillRunning)

Write-Host "Spawned Child PID: $pidOut"
Write-Host "Timeout ms: 2000 (Child takes 15s)"
Write-Host "Threw InvalidOperationException on process.ExitCode: $threwEx" -ForegroundColor $(if ($threwEx) { "Green" } else { "Red" })
Write-Host "Exception Message: $exMsg" -ForegroundColor Magenta
Write-Host "Is process still running after Dispose() (Zombie/Orphan): $stillRunning" -ForegroundColor $(if ($stillRunning) { "Red" } else { "Green" })

if ($stillRunning -and $pidOut -gt 0) {
    Write-Host "Verifying running process from OS:"
    $proc = Get-Process -Id $pidOut -ErrorAction SilentlyContinue
    if ($proc) {
        Write-Host "  OS Process Info: ID=$($proc.Id), Name=$($proc.ProcessName), Responding=$($proc.Responding)" -ForegroundColor Red
        Stop-Process -Id $pidOut -Force -ErrorAction SilentlyContinue
        Write-Host "  Cleaned up test process PID $pidOut" -ForegroundColor Gray
    }
}

# -----------------------------------------------------------------------------
# TEST 2: Process Lifecycle - Pipe Deadlock (RedirectStandardOutput + ReadToEnd)
# -----------------------------------------------------------------------------
Write-Host "`n--- TEST 2: Pipe Buffer Deadlock Reproduction ---" -ForegroundColor Yellow

# Script writes 128KB to stdout (exceeding 4KB Windows pipe buffer), nothing to stderr
$deadlockScript = @"
[Console]::Out.Write(New-Object string ('A', 131072))
[Console]::Error.WriteLine('Finished stderr')
"@
$deadlockScriptPath = Join-Path $scratchDir "deadlock_child.ps1"
Set-Content -Path $deadlockScriptPath -Value $deadlockScript

$csharpDeadlock = @"
using System;
using System.Diagnostics;
using System.Threading;

public class PipeDeadlockTest
{
    public static void RunDeadlockTest(string scriptPath, out bool timedOut, out int childPid)
    {
        timedOut = false;
        childPid = -1;

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        var proc = Process.Start(psi);
        childPid = proc.Id;

        // Run ReadToEnd in a separate thread with a 5-second watchdog
        Thread worker = new Thread(() =>
        {
            try
            {
                // ExportPipeline.cs line 116:
                string err = proc.StandardError.ReadToEnd();
                proc.WaitForExit(5000);
            }
            catch {}
        });

        worker.Start();
        bool completedInTime = worker.Join(4000);

        if (!completedInTime)
        {
            timedOut = true;
            worker.Abort();
            try { proc.Kill(); } catch {}
        }
        else
        {
            try { proc.Dispose(); } catch {}
        }
    }
}
"@

Add-Type -TypeDefinition $csharpDeadlock -Language CSharp

$deadlockTimeout = $false
$deadlockPid = -1
[PipeDeadlockTest]::RunDeadlockTest($deadlockScriptPath, [ref]$deadlockTimeout, [ref]$deadlockPid)

Write-Host "Pipe Deadlock Test Result: TimedOut = $deadlockTimeout (Child PID: $deadlockPid)" -ForegroundColor $(if ($deadlockTimeout) { "Red" } else { "Green" })
if ($deadlockTimeout) {
    Write-Host "  -> DEADLOCK CONFIRMED: Child process blocked on unread Stdout pipe buffer!" -ForegroundColor Red
    Write-Host "  -> ExportPipeline's synchronous 'process.StandardError.ReadToEnd()' hung indefinitely!" -ForegroundColor Red
}

# -----------------------------------------------------------------------------
# TEST 3: WAV 4GB Limit & Header Clamping Simulation
# -----------------------------------------------------------------------------
Write-Host "`n--- TEST 3: ResilientWavWriter 4GB Limit & Header Clamping ---" -ForegroundColor Yellow

# Exact calculations for 48kHz, 32-bit Float, Stereo:
$sampleRate = 48000
$channels = 2
$bitsPerSample = 32
$blockAlign = $channels * ($bitsPerSample / 8) # 8 bytes
$byteRate = $sampleRate * $blockAlign          # 384,000 bytes/s
$uintMax = [uint32]::MaxValue                  # 4,294,967,295 bytes

$totalSeconds = $uintMax / $byteRate
$hours = [Math]::Floor($totalSeconds / 3600)
$remainderSec = $totalSeconds - ($hours * 3600)
$minutes = [Math]::Floor($remainderSec / 60)
$seconds = $remainderSec - ($minutes * 60)

Write-Host "Audio Format: 48 kHz, 32-bit Float, Stereo"
Write-Host "BlockAlign: $blockAlign bytes/frame"
Write-Host "ByteRate: $byteRate bytes/s (384 KB/s)"
Write-Host "uint.MaxValue: $uintMax bytes (0xFFFFFFFF)"
Write-Host ("Exakte Zeit bis uint.MaxValue im data-Chunk: {0}h {1}m {2:F2}s ({3:F4} Sekunden)" -f $hours, $minutes, $seconds, $totalSeconds) -ForegroundColor Magenta

# RIFF size calculation
# RIFF size = dataBytesWritten + (dataChunkPosition - 8)
# dataChunkPosition is 44, so RIFF size = dataBytesWritten + 36
$riffLimitDataBytes = $uintMax - 36
$riffTotalSeconds = $riffLimitDataBytes / $byteRate
$rH = [Math]::Floor($riffTotalSeconds / 3600)
$rRem = $riffTotalSeconds - ($rH * 3600)
$rM = [Math]::Floor($rRem / 60)
$rS = $rRem - ($rM * 60)
Write-Host ("Exakte Zeit bis uint.MaxValue im RIFF-Header (Offset 4): {0}h {1}m {2:F2}s" -f $rH, $rM, $rS) -ForegroundColor Magenta

# -----------------------------------------------------------------------------
# TEST 4: Generate Simulated WAV Headers & Test with ffprobe
# -----------------------------------------------------------------------------
Write-Host "`n--- TEST 4: ffprobe Evaluation of Clamped 4GB Header vs Over-4GB File ---" -ForegroundColor Yellow

$ffprobePath = (Get-Command ffprobe -ErrorAction SilentlyContinue).Source
if (-not $ffprobePath) {
    Write-Host "ffprobe not found in PATH!" -ForegroundColor Red
} else {
    Write-Host "Found ffprobe: $ffprobePath"

    # We will generate a sparse/virtual WAV file with:
    # 1. Standard header where data size is clamped to uint.MaxValue (4,294,967,295)
    # 2. Total physical file size is set to 5,000,000,000 bytes (5 GB)
    # Using SetLength on Windows FileStream allocates sparse/file size instantly without writing 5GB of actual zeroes!

    $wavClampedPath = Join-Path $scratchDir "clamped_5gb.wav"
    
    $fs = [System.IO.File]::Create($wavClampedPath)
    $bw = New-Object System.IO.BinaryWriter($fs, [System.Text.Encoding]::ASCII)
    
    # RIFF header
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("RIFF"))
    $bw.Write([uint32]0xFFFFFFFF) # Clamped RIFF size
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("WAVE"))

    # fmt chunk (IEEE Float, 48kHz, Stereo, 32-bit)
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("fmt "))
    $bw.Write([uint32]16)
    $bw.Write([uint16]3) # IEEE Float
    $bw.Write([uint16]2) # Channels
    $bw.Write([uint32]48000) # SampleRate
    $bw.Write([uint32]384000) # ByteRate
    $bw.Write([uint16]8) # BlockAlign
    $bw.Write([uint16]32) # BitsPerSample

    # data chunk header
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("data"))
    $bw.Write([uint32]0xFFFFFFFF) # Clamped Data size (4,294,967,295)

    # Now extend file to 5,000,000,000 bytes (representing a recording that ran to 5GB)
    $targetLength = 5000000000L
    $fs.SetLength($targetLength)
    $bw.Flush()
    $fs.Close()
    $bw.Dispose()
    $fs.Dispose()

    $realSize = (Get-Item $wavClampedPath).Length
    Write-Host "Created test file: $wavClampedPath"
    Write-Host "Actual File Length on Disk: $realSize bytes ($([Math]::Round($realSize / 1GB, 3)) GB)"
    Write-Host "Header Data Chunk Size: 4,294,967,295 bytes (0xFFFFFFFF)"

    # Run ffprobe to see how it interprets this file
    Write-Host "Running ffprobe on clamped WAV file..." -ForegroundColor Cyan
    $ffprobeOut = & ffprobe -v error -show_entries format=duration,size,bit_rate:stream=channels,sample_rate,duration,nb_samples -of json "$wavClampedPath" 2>&1
    Write-Host "ffprobe Output:"
    Write-Host ($ffprobeOut | Out-String)

    # Also run ffmpeg to check warnings/errors
    $ffmpegOut = & ffmpeg -v warning -i "$wavClampedPath" -f null - 2>&1
    Write-Host "ffmpeg check warnings:" -ForegroundColor Cyan
    Write-Host ($ffmpegOut | Out-String)

    # Cleanup large sparse file
    Remove-Item $wavClampedPath -Force -ErrorAction SilentlyContinue
}

Write-Host "`n=================================================================" -ForegroundColor Cyan
Write-Host " TEST SUITE COMPLETE" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan
