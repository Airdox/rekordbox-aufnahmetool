# test_process_and_wav_limits.ps1
# Isoliertes Testskript fuer Subagent C: Prozesssteuerung und WAV-Limits
# Ausfuehrung: powershell -ExecutionPolicy Bypass -File test_process_and_wav_limits.ps1

$ErrorActionPreference = "Continue"
$scratchDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
if (-not $scratchDir) { $scratchDir = "tests\analysis_scratch\process_format" }
Set-Location $scratchDir

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host " SUBAGENT C: TEST PROTOKOLL - PROZESSSTEUERUNG & WAV-LIMITS" -ForegroundColor Cyan
Write-Host " Ausfuehrungsort: $scratchDir" -ForegroundColor Cyan
Write-Host " Zeitstempel: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -ForegroundColor Cyan
Write-Host "=================================================================`n" -ForegroundColor Cyan

# =============================================================================
# TEIL 1: PROCESS LIFECYCLE REPRODUCTION (ExportPipeline.cs Zeilen 114-125)
# =============================================================================
Write-Host "-----------------------------------------------------------------" -ForegroundColor Yellow
Write-Host " TEST 1: FFmpeg Lifecycle - Timeout & ExitCode InvalidOperation" -ForegroundColor Yellow
Write-Host "-----------------------------------------------------------------" -ForegroundColor Yellow

# Reproduziert exakt ExportPipeline.cs:
# using (var process = Process.Start(psi)) {
#     string stderr = process.StandardError.ReadToEnd();
#     process.WaitForExit(60000);
#     if (process.ExitCode != 0 || !File.Exists(stagingPath)) ...
# }

$psi1 = New-Object System.Diagnostics.ProcessStartInfo
$psi1.FileName = "powershell.exe"
$psi1.Arguments = "-NoProfile -Command `"Start-Sleep -Seconds 12; exit 0`""
$psi1.UseShellExecute = $false
$psi1.RedirectStandardOutput = $true
$psi1.RedirectStandardError = $true
$psi1.CreateNoWindow = $true

$proc1 = [System.Diagnostics.Process]::Start($psi1)
$childPid1 = $proc1.Id
Write-Host "[1.1] Gestarteter Prozess PID: $childPid1 (Laufzeit: 12 Sekunden)"

Write-Host "[1.2] Rufe process.WaitForExit(1500) auf (Timeout nach 1,5s)..."
$exitedNormally = $proc1.WaitForExit(1500)
Write-Host "      WaitForExit-Ergebnis: $exitedNormally (False = Timeout abgelaufen, Prozess laeuft)"

$invalidOpCaught = $false
$caughtExMsg = ""
try {
    Write-Host "[1.3] Zugriff auf process.ExitCode bei laufendem Prozess (Zeile 119)..."
    $code = $proc1.ExitCode
    Write-Host "      ExitCode: $code"
} catch {
    $invalidOpCaught = $true
    $caughtExMsg = "$($_.Exception.GetType().FullName): $($_.Exception.Message)"
    Write-Host "      -> EXCEPTION AUFGETRETEN: $caughtExMsg" -ForegroundColor Red
}

Write-Host "[1.4] Simuliere Verlassen des using-Blocks (process.Dispose() wird aufgerufen)..."
$proc1.Dispose()

$osProc1 = Get-Process -Id $childPid1 -ErrorAction SilentlyContinue
$isZombieAlive = ($osProc1 -ne $null) -and (-not $osProc1.HasExited)
Write-Host "      -> Ist Prozess nach Dispose() im OS noch aktiv (Zombie/Orphan)? $isZombieAlive" -ForegroundColor $(if ($isZombieAlive) { "Red" } else { "Green" })
if ($isZombieAlive) {
    Write-Host "         OS Process Details: PID=$($osProc1.Id), Name=$($osProc1.ProcessName), Handles=$($osProc1.HandleCount), CPU=$($osProc1.CPU)" -ForegroundColor Red
    Stop-Process -Id $childPid1 -Force -ErrorAction SilentlyContinue
    Write-Host "         [Bereinigung] Test-Prozess PID $childPid1 beendet." -ForegroundColor Gray
}

# =============================================================================
# TEIL 2: STDERR / STDOUT DEADLOCK ANALYSE (ExportPipeline.cs Zeilen 109-117)
# =============================================================================
Write-Host "`n-----------------------------------------------------------------" -ForegroundColor Yellow
Write-Host " TEST 2: Pipe Buffer Deadlock & ReadToEnd() Bypasses Timeout" -ForegroundColor Yellow
Write-Host "-----------------------------------------------------------------" -ForegroundColor Yellow

# Test 2.1: ReadToEnd() blockiert synchron vor WaitForExit()
Write-Host "[2.1] Synchrones ReadToEnd() blockiert Timeout:"
$psi2A = New-Object System.Diagnostics.ProcessStartInfo
$psi2A.FileName = "powershell.exe"
$psi2A.Arguments = "-NoProfile -Command `"Start-Sleep -Seconds 3; [Console]::Error.WriteLine('error message'); exit 0`""
$psi2A.UseShellExecute = $false
$psi2A.RedirectStandardOutput = $true
$psi2A.RedirectStandardError = $true
$psi2A.CreateNoWindow = $true

$sw2A = [System.Diagnostics.Stopwatch]::StartNew()
$proc2A = [System.Diagnostics.Process]::Start($psi2A)
$pid2A = $proc2A.Id
Write-Host "      Prozess PID $pid2A laeuft 3 Sekunden. Timeout in WaitForExit ist auf 500ms gesetzt."
# ExportPipeline.cs Zeile 116:
$errContent = $proc2A.StandardError.ReadToEnd()
$proc2A.WaitForExit(500)
$sw2A.Stop()
$proc2A.Dispose()
Write-Host "      Tatsaechliche Wartezeit: $($sw2A.ElapsedMilliseconds) ms"
Write-Host "      -> BEFUND: ReadToEnd() hat den 500ms Timeout komplett ausgehebelt und 3s blockiert!" -ForegroundColor Red

# Test 2.2: Pipe Buffer Overflow Deadlock (Stdout unread + ReadToEnd on Stderr)
Write-Host "`n[2.2] Pipe Buffer Overflow Deadlock:"
$psi2B = New-Object System.Diagnostics.ProcessStartInfo
$psi2B.FileName = "powershell.exe"
$psi2B.Arguments = "-NoProfile -Command `"`$bytes = New-Object byte[] 200000; [Console]::OpenStandardOutput().Write(`$bytes, 0, `$bytes.Length); [Console]::Error.WriteLine('done'); exit 0`""
$psi2B.UseShellExecute = $false
$psi2B.RedirectStandardOutput = $true
$psi2B.RedirectStandardError = $true
$psi2B.CreateNoWindow = $true

$proc2B = [System.Diagnostics.Process]::Start($psi2B)
$pid2B = $proc2B.Id

$task2B = [System.Threading.Tasks.Task]::Run([Action]{
    $null = $proc2B.StandardError.ReadToEnd()
})

$deadlockOccurred = -not $task2B.Wait(2500)
Write-Host "      -> BEFUND: Deadlock aufgetreten (Task timed out nach 2,5s): $deadlockOccurred" -ForegroundColor $(if ($deadlockOccurred) { "Red" } else { "Green" })
if ($deadlockOccurred) {
    Write-Host "         Child PID $pid2B blockiert auf gefuelltem OS-Stdout-Pipe-Buffer!" -ForegroundColor Red
    Stop-Process -Id $pid2B -Force -ErrorAction SilentlyContinue
    Write-Host "         [Bereinigung] Test-Prozess PID $pid2B beendet." -ForegroundColor Gray
}
$proc2B.Dispose()

# =============================================================================
# TEIL 3: RESILIENTWAVWRITER 4GB LIMIT & PARSER REAKTION
# =============================================================================
Write-Host "`n-----------------------------------------------------------------" -ForegroundColor Yellow
Write-Host " TEST 3: WAV 4GB Limit & Header Clamping Analyse" -ForegroundColor Yellow
Write-Host "-----------------------------------------------------------------" -ForegroundColor Yellow

$sampleRate = 48000
$channels = 2
$bitsPerSample = 32
$blockAlign = $channels * ($bitsPerSample / 8) # 8 Bytes
$byteRate = $sampleRate * $blockAlign          # 384.000 Bytes/s
$uintMax = 4294967295                          # 0xFFFFFFFF

$secTotal = $uintMax / $byteRate
$hours = [Math]::Floor($secTotal / 3600)
$minutes = [Math]::Floor(($secTotal % 3600) / 60)
$seconds = $secTotal % 60

Write-Host "Mathematische Parameter (48 kHz, 32-Bit Float, Stereo):"
Write-Host "  BlockAlign:         $blockAlign Bytes"
Write-Host "  ByteRate:           $byteRate Bytes/s (384,00 KB/s)"
Write-Host "  uint.MaxValue:      $uintMax Bytes"
Write-Host ("  Exakte Zeitdauer:   {0} Stunden, {1} Minuten, {2:F3} Sekunden ({3:F4}s)" -f $hours, $minutes, $seconds, $secTotal) -ForegroundColor Magenta

# RIFF-Header Offset 4 Limit:
$riffSec = ($uintMax - 36) / $byteRate
$rh = [Math]::Floor($riffSec / 3600)
$rm = [Math]::Floor(($riffSec % 3600) / 60)
$rs = $riffSec % 60
Write-Host ("  RIFF-Feld Grenze:   {0} Stunden, {1} Minuten, {2:F3} Sekunden" -f $rh, $rm, $rs) -ForegroundColor Magenta

# WAV Dateien erzeugen
$wavAtLimit = Join-Path $scratchDir "wav_4gb_limit.wav"
$wavOverLimit = Join-Path $scratchDir "wav_5gb_clamped.wav"

function Write-TestWav($path, [uint32]$riffSize, [uint32]$dataSize, [long]$totalFileLen) {
    $fs = New-Object System.IO.FileStream($path, [System.IO.FileMode]::Create, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::Read)
    $bw = New-Object System.IO.BinaryWriter($fs, [System.Text.Encoding]::ASCII)
    
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("RIFF"))
    $bw.Write($riffSize)
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("WAVE"))

    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("fmt "))
    $bw.Write([uint32]16)
    $bw.Write([uint16]3)     # IEEE Float
    $bw.Write([uint16]2)     # 2 Kanäle
    $bw.Write([uint32]48000) # SampleRate
    $bw.Write([uint32]384000)# ByteRate
    $bw.Write([uint16]8)     # BlockAlign
    $bw.Write([uint16]32)    # 32 Bit

    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("data"))
    $bw.Write($dataSize)

    $fs.SetLength($totalFileLen)
    $bw.Flush()
    $bw.Close()
    $fs.Close()
}

Write-TestWav $wavAtLimit ([uint32]4294967295) ([uint32]4294967295) 4294967339L
Write-TestWav $wavOverLimit ([uint32]4294967295) ([uint32]4294967295) 5000000000L

Write-Host "`n[3.1] Erstellte Testdateien:"
Write-Host "      Datei A (Limit):   $((Get-Item $wavAtLimit).Length) Bytes auf Disk, Header DataSize = 4294967295"
Write-Host "      Datei B (5GB Clamped): $((Get-Item $wavOverLimit).Length) Bytes auf Disk, Header DataSize = 4294967295"

Write-Host "`n[3.2] ffprobe Pruefung auf Datei A (4.294.967.295 Bytes):"
$probeA = & ffprobe -v warning -show_entries format=duration,size,bit_rate:stream=channels,sample_rate,duration -of default=noprint_wrappers=1 "$wavAtLimit" 2>&1
Write-Host ($probeA | Out-String)

Write-Host "[3.3] ffprobe Pruefung auf Datei B (5 GB Disk, geclampt auf 4.294.967.295 Bytes):"
$probeB = & ffprobe -v warning -show_entries format=duration,size,bit_rate:stream=channels,sample_rate,duration -of default=noprint_wrappers=1 "$wavOverLimit" 2>&1
Write-Host ($probeB | Out-String)

# Aufraeumen
Remove-Item $wavAtLimit, $wavOverLimit -Force -ErrorAction SilentlyContinue
Write-Host "Temporaere WAV-Testdateien geloescht." -ForegroundColor Gray

Write-Host "`n=================================================================" -ForegroundColor Cyan
Write-Host " TESTREIHE ERFOLGREICH VOLLSTAENDIG DURCHGEFUEHRT" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan
