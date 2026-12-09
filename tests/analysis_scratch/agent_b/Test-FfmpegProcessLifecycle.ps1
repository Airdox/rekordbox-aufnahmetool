#requires -Version 7.0
param()

$ErrorActionPreference = 'Stop'
$testDir = $PSScriptRoot
$repoRoot = (Resolve-Path "$testDir\..\..\..").Path
$scratchDir = Join-Path $testDir "workspace"
if (Test-Path $scratchDir) { Remove-Item -Recurse -Force $scratchDir }
New-Item -ItemType Directory -Force -Path $scratchDir | Out-Null

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "AGENT B: FFmpeg-Prozesssteuerung & Timeout-Analyse" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

# Load Core types
& (Join-Path $repoRoot 'src\Import-DjStudioCore.ps1')

$log = [System.Collections.Generic.List[PSCustomObject]]::new()

function Record-Log {
    param([string]$Scenario, [string]$Step, [string]$Result, [string]$Details)
    $entry = [PSCustomObject]@{
        Timestamp = [DateTime]::UtcNow.ToString("o")
        Scenario  = $Scenario
        Step      = $Step
        Result    = $Result
        Details   = $Details
    }
    $log.Add($entry)
    Write-Host "[$Scenario] $Step -> $Result ($Details)"
}

# Helper to create a clean test WAV
function New-TestWav {
    param([string]$Path, [double]$DurationSeconds = 2.0, [int]$SampleRate = 48000)
    $channels = 2
    $bits = 16
    $blockAlign = $channels * ($bits / 8) # 4 bytes
    $byteRate = $sampleRate * $blockAlign
    $totalFrames = [long]($DurationSeconds * $sampleRate)
    $dataBytes = $totalFrames * $blockAlign

    $fs = [System.IO.File]::Create($Path)
    $bw = [System.IO.BinaryWriter]::new($fs)
    try {
        $bw.Write([System.Text.Encoding]::ASCII.GetBytes("RIFF"))
        $bw.Write([uint32]($dataBytes + 36))
        $bw.Write([System.Text.Encoding]::ASCII.GetBytes("WAVE"))
        $bw.Write([System.Text.Encoding]::ASCII.GetBytes("fmt "))
        $bw.Write([uint32]16)
        $bw.Write([uint16]1) # PCM
        $bw.Write([uint16]$channels)
        $bw.Write([uint32]$sampleRate)
        $bw.Write([uint32]$byteRate)
        $bw.Write([uint16]$blockAlign)
        $bw.Write([uint16]$bits)
        $bw.Write([System.Text.Encoding]::ASCII.GetBytes("data"))
        $bw.Write([uint32]$dataBytes)

        $buffer = [byte[]]::new(4096)
        $remaining = $dataBytes
        while ($remaining -gt 0) {
            $toWrite = [int][Math]::Min($remaining, $buffer.Length)
            $bw.Write($buffer, 0, $toWrite)
            $remaining -= $toWrite
        }
    }
    finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

# ------------------------------------------------------------------------------
# Test 1: Normaler Abschluss (ExitCode 0, Process termination, PID check)
# ------------------------------------------------------------------------------
Write-Host "`n--- TEST 1: Normaler FFmpeg-Abschluss ---" -ForegroundColor Yellow
$wav1 = Join-Path $scratchDir "test1_normal.wav"
New-TestWav -Path $wav1 -DurationSeconds 1.5
$opts1 = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    Mp3Bitrate = "192k"
    OutputDirectory = $scratchDir
    OutputBaseName = "export1_normal"
    PreserveSourceWav = $true
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$report1 = [DjStudio.Core.Export.ExportPipeline]::Execute($wav1, $opts1)
$sw.Stop()

Record-Log -Scenario "1_Normal" -Step "Execution" -Result ($report1.Succeeded ? "SUCCESS" : "FAIL") `
    -Details "Elapsed: $($sw.ElapsedMilliseconds)ms, OutFile: $([System.IO.Path]::GetFileName($report1.FinalAudioPath))"
if (-not $report1.Succeeded) {
    Record-Log -Scenario "1_Normal" -Step "Error" -Result "ERROR" -Details $report1.ErrorMessage
}

# ------------------------------------------------------------------------------
# Test 2: Encoder-Fehler (Ungültiger Codec / Fehlerhafte Parameter)
# ------------------------------------------------------------------------------
Write-Host "`n--- TEST 2: Encoder-Fehler (Fehlgeschlagener FFmpeg-Aufruf) ---" -ForegroundColor Yellow
$wav2 = Join-Path $scratchDir "test2_err.wav"
New-TestWav -Path $wav2 -DurationSeconds 1.0

# Execute manual process with invalid arguments like ExportPipeline does
$psi2 = [System.Diagnostics.ProcessStartInfo]@{
    FileName = "ffmpeg"
    Arguments = "-v error -y -i `"$wav2`" -c:a invalid_codec_name `"$scratchDir\test2_fail.mp3`""
    UseShellExecute = $false
    RedirectStandardError = $true
    CreateNoWindow = $true
}
$proc2 = [System.Diagnostics.Process]::Start($psi2)
$pid2 = $proc2.Id
$stderr2 = $proc2.StandardError.ReadToEnd()
$proc2.WaitForExit()
$exit2 = $proc2.ExitCode
$proc2.Dispose()

Record-Log -Scenario "2_EncoderError" -Step "Execution" -Result ($exit2 -ne 0 ? "CAUGHT_ERROR" : "UNEXPECTED_ZERO") `
    -Details "PID: $pid2, ExitCode: $exit2, Stderr: $($stderr2.Trim())"

# ------------------------------------------------------------------------------
# Test 3: Hängender Prozess / Deadlock & Timeout-Tötung
# ------------------------------------------------------------------------------
Write-Host "`n--- TEST 3: Hängender Prozess (Simulation & Process Tree Kill) ---" -ForegroundColor Yellow
# We launch a hanging process tree: powershell.exe launching a child cmd.exe that sleeps
$psi3 = [System.Diagnostics.ProcessStartInfo]@{
    FileName = "powershell.exe"
    Arguments = "-NoProfile -Command `"Start-Process powershell -ArgumentList '-NoProfile -Command Start-Sleep -Seconds 120' -Wait`""
    UseShellExecute = $false
    CreateNoWindow = $true
}
$proc3 = [System.Diagnostics.Process]::Start($psi3)
$pid3 = $proc3.Id
Start-Sleep -Milliseconds 800

# Get child processes
$children = Get-CimInstance Win32_Process | Where-Object { $_.ParentProcessId -eq $pid3 }
$childPids = $children.ProcessId -join ","
Record-Log -Scenario "3_HungProcess" -Step "StartTree" -Result "RUNNING" -Details "RootPID: $pid3, ChildPIDs: $childPids"

# Now simulate ExportPipeline timeout logic:
# process.Kill(entireProcessTree: true)
$killSw = [System.Diagnostics.Stopwatch]::StartNew()
$proc3.Kill($true) # Kill entire process tree
$hasExitedImmediately = $proc3.HasExited
$waitResult = $proc3.WaitForExit(3000)
$killSw.Stop()

# Check if root or children remain
$remainingChildren = Get-CimInstance Win32_Process | Where-Object { $_.ParentProcessId -eq $pid3 }
Record-Log -Scenario "3_HungProcess" -Step "TreeKill" `
    -Result ($waitResult -and $remainingChildren.Count -eq 0 ? "TREE_KILLED" : "LEAKED_CHILDREN") `
    -Details "RootHasExitedImmediately: $hasExitedImmediately, WaitForExit: $waitResult, Elapsed: $($killSw.ElapsedMilliseconds)ms, RemainingChildren: $($remainingChildren.Count)"

# ------------------------------------------------------------------------------
# Test 4: File Lock & Deletion Race after Kill (without WaitForExit)
# ------------------------------------------------------------------------------
Write-Host "`n--- TEST 4: Dateisperre & Cleanup-Race bei Kill ohne WaitForExit ---" -ForegroundColor Yellow
$lockedFile = Join-Path $scratchDir "test4_locked.tmp"
$sourceWav4 = Join-Path $scratchDir "test4_source.wav"
New-TestWav -Path $sourceWav4 -DurationSeconds 30.0

# Start FFmpeg in a very slow mode holding the output file open
$psi4 = [System.Diagnostics.ProcessStartInfo]@{
    FileName = "ffmpeg"
    Arguments = "-v error -y -re -i `"$sourceWav4`" -c:a libmp3lame -b:a 192k `"$lockedFile`""
    UseShellExecute = $false
    CreateNoWindow = $true
}
$proc4 = [System.Diagnostics.Process]::Start($psi4)
$pid4 = $proc4.Id
Start-Sleep -Milliseconds 500

# Now kill process without WaitForExit, and IMMEDIATELY attempt File.Delete (exactly as ExportPipeline.cs line 134-139)
$proc4.Kill($true)
# Note: ExportPipeline does NOT do proc4.WaitForExit() here! It calls TryDeleteFile(stagingPath) immediately!
$deleteSucceeded = $false
$deleteExMessage = $null
try {
    [System.IO.File]::Delete($lockedFile)
    $deleteSucceeded = $true
}
catch {
    $deleteExMessage = $_.Exception.Message
}

# Now check after WaitForExit
$proc4.WaitForExit(5000)
$deleteAfterWaitSucceeded = $false
if (Test-Path $lockedFile) {
    try {
        [System.IO.File]::Delete($lockedFile)
        $deleteAfterWaitSucceeded = $true
    }
    catch {
        $deleteAfterWaitMessage = $_.Exception.Message
    }
} else {
    $deleteAfterWaitSucceeded = $true
}

Record-Log -Scenario "4_FileLockRace" -Step "ImmediateDeleteWithoutWait" `
    -Result ($deleteSucceeded ? "DELETE_SUCCESS" : "LOCKED_FILE_OR_RACE") `
    -Details "PID: $pid4, ImmediateSuccess: $deleteSucceeded, Error: $deleteExMessage, DeleteAfterWait: $deleteAfterWaitSucceeded"

# ------------------------------------------------------------------------------
# Test 5: Langsame Verarbeitung vs. Timeout-Berechnung
# ------------------------------------------------------------------------------
Write-Host "`n--- TEST 5: Timeout-Berechnung in ExportPipeline ---" -ForegroundColor Yellow
# Dynamic timeout in ExportPipeline.cs line 127: Math.Max(120000, (int)(sourceDuration * 250))
# Let's evaluate the formula across different audio durations:
$durationsToTest = @(
    10,         # 10s -> max(120s, 2.5s) = 120s
    60,         # 1 min -> max(120s, 15s) = 120s
    480,        # 8 min -> max(120s, 120s) = 120s
    1800,       # 30 min -> max(120s, 450s) = 450s (7.5 min)
    3600,       # 1 hour -> max(120s, 900s) = 900s (15 min)
    10800       # 3 hours -> max(120s, 2700s) = 2700s (45 min)
)
foreach ($d in $durationsToTest) {
    $calculatedTimeoutMs = [Math]::Max(120000, [int]($d * 250))
    $timeoutSec = $calculatedTimeoutMs / 1000
    $ratio = $timeoutSec / $d
    Record-Log -Scenario "5_TimeoutFormula" -Step "Calc_${d}s" -Result "OK" `
        -Details "Duration: ${d}s ($([TimeSpan]::FromSeconds($d))), Timeout: ${timeoutSec}s ($([TimeSpan]::FromSeconds($timeoutSec))), Ratio: $($ratio.ToString('P1')) of real-time"
}

# ------------------------------------------------------------------------------
# Test 6: Kollision & Parallele Exporte (ReExport while first is active)
# ------------------------------------------------------------------------------
Write-Host "`n--- TEST 6: Parallele Exporte / Kollision auf gleicher Quell-WAV ---" -ForegroundColor Yellow
$wav6 = Join-Path $scratchDir "test6_shared.wav"
New-TestWav -Path $wav6 -DurationSeconds 3.0

$opts6a = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    Mp3Bitrate = "192k"
    OutputDirectory = $scratchDir
    OutputBaseName = "export6_set"
    PreserveSourceWav = $false  # First export will delete source WAV!
}
$opts6b = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    Mp3Bitrate = "192k"
    OutputDirectory = $scratchDir
    OutputBaseName = "export6_set"
    PreserveSourceWav = $true
}

# Launch two exports concurrently in parallel tasks
$task6a = [System.Threading.Tasks.Task]::Run([Func[DjStudio.Core.Export.ExportReport]]{
    [DjStudio.Core.Export.ExportPipeline]::Execute($wav6, $opts6a)
})
Start-Sleep -Milliseconds 10 # Slight offset like rapid user double-click
$task6b = [System.Threading.Tasks.Task]::Run([Func[DjStudio.Core.Export.ExportReport]]{
    [DjStudio.Core.Export.ExportPipeline]::Execute($wav6, $opts6b)
})

[System.Threading.Tasks.Task]::WaitAll($task6a, $task6b)
$rep6a = $task6a.Result
$rep6b = $task6b.Result

Record-Log -Scenario "6_ConcurrentExport" -Step "TaskA" -Result ($rep6a.Succeeded ? "SUCCESS" : "FAIL") `
    -Details "Out: $([System.IO.Path]::GetFileName($rep6a.FinalAudioPath)), Error: $($rep6a.ErrorMessage)"
Record-Log -Scenario "6_ConcurrentExport" -Step "TaskB" -Result ($rep6b.Succeeded ? "SUCCESS" : "FAIL") `
    -Details "Out: $([System.IO.Path]::GetFileName($rep6b.FinalAudioPath)), Error: $($rep6b.ErrorMessage)"
Record-Log -Scenario "6_ConcurrentExport" -Step "SourceWavPreserved" -Result (Test-Path $wav6 ? "EXISTS" : "DELETED") `
    -Details "SourceWav: $(Test-Path $wav6)"

# Export summary JSON
$summaryPath = Join-Path $testDir "ffmpeg_lifecycle_results.json"
$log | ConvertTo-Json -Depth 5 | Set-Content -Path $summaryPath -Encoding UTF8
Write-Host "`nTest results saved to: $summaryPath" -ForegroundColor Green
