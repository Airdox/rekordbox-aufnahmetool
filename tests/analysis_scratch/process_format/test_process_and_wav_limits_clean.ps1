# test_process_and_wav_limits_clean.ps1
$ErrorActionPreference = "Continue"
$scratchDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
if (-not $scratchDir) { $scratchDir = "tests\analysis_scratch\process_format" }
Set-Location $scratchDir

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host " SUBAGENT C: PROZESSSTEUERUNG & AUFNAHMEFORMAT ANALYSE" -ForegroundColor Cyan
Write-Host " Arbeitsverzeichnis: $scratchDir" -ForegroundColor Cyan
Write-Host "=================================================================`n" -ForegroundColor Cyan

# =============================================================================
# TEIL 1: FFMPEG-LEBENSZYKLUS IN EXPORTPIPELINE.CS (ZEILEN 114-125)
# =============================================================================
Write-Host "--- TEST 1: FFmpeg Lifecycle (Timeout, ExitCode & Zombie Process) ---" -ForegroundColor Yellow

$psi1 = New-Object System.Diagnostics.ProcessStartInfo
$psi1.FileName = "powershell.exe"
$psi1.Arguments = "-NoProfile -Command `"Start-Sleep -Seconds 10; exit 0`""
$psi1.UseShellExecute = $false
$psi1.RedirectStandardOutput = $true
$psi1.RedirectStandardError = $true
$psi1.CreateNoWindow = $true

$proc1 = [System.Diagnostics.Process]::Start($psi1)
$childPid1 = $proc1.Id
Write-Host "1. Prozess gestartet mit PID: $childPid1"

# Reproduktion ExportPipeline Zeile 117:
# process.WaitForExit(60000);
# Wir simulieren den Fall: Timeout tritt ein (hier 1500ms statt 60s)
Write-Host "2. Aufruf von process.WaitForExit(1500) [Timeout = 1.5s, Laufzeit = 10s]..."
$hasExited1 = $proc1.WaitForExit(1500)
Write-Host "   WaitForExit Rueckgabewert: $hasExited1 (False = Timeout abgelaufen, Prozess laeuft noch)" -ForegroundColor $(if (-not $hasExited1) { "Green" } else { "Red" })

# Reproduktion ExportPipeline Zeile 119:
# if (process.ExitCode != 0 || !File.Exists(stagingPath))
$threwInvalidOp = $false
$exDetails = ""
try {
    Write-Host "3. Zugriff auf process.ExitCode bei laufendem Prozess..."
    $code = $proc1.ExitCode
    Write-Host "   ExitCode erfolgreich gelesen: $code"
} catch {
    $threwInvalidOp = $true
    $exDetails = "$($_.Exception.GetType().FullName): $($_.Exception.Message)"
    Write-Host "   [BEFUND] Exception aufgetreten: $exDetails" -ForegroundColor Red
}

# Reproduktion ExportPipeline using-Block Ende (Zeile 125):
# using (var process = Process.Start(psi)) { ... }
# Ruft process.Dispose() auf.
Write-Host "4. Simulation 'using'-Block Ende: process.Dispose() wird aufgerufen..."
$proc1.Dispose()

# Pruefen, ob Betriebssystem-Prozess noch laeuft:
$osProc = Get-Process -Id $childPid1 -ErrorAction SilentlyContinue
$isZombie = ($osProc -ne $null) -and (-not $osProc.HasExited)
Write-Host "   [BEFUND] Prozess laeuft nach Dispose() im Betriebssystem weiter (Zombie/Orphan): $isZombie" -ForegroundColor $(if ($isZombie) { "Red" } else { "Green" })
if ($isZombie) {
    Write-Host "   -> OS Prozessdetails: PID=$($osProc.Id), Name=$($osProc.ProcessName), Handles=$($osProc.HandleCount), CPU=$($osProc.CPU)" -ForegroundColor Red
    Stop-Process -Id $childPid1 -Force -ErrorAction SilentlyContinue
    Write-Host "   -> Testprozess PID $childPid1 beendet." -ForegroundColor Gray
}

# =============================================================================
# TEIL 2: STDERR/STDOUT PIPE-DEADLOCK IN EXPORTPIPELINE.CS
# =============================================================================
Write-Host "`n--- TEST 2: Pipe-Buffer Deadlock & ReadToEnd() Blocking ---" -ForegroundColor Yellow

# In ExportPipeline.cs:
# psi.RedirectStandardOutput = true;
# psi.RedirectStandardError = true;
# string stderr = process.StandardError.ReadToEnd();
# process.WaitForExit(60000);

# Test A: ReadToEnd() blockiert den Timeout
Write-Host "2.1 Test: Synchrones ReadToEnd() blockiert vor WaitForExit..."
$psi2A = New-Object System.Diagnostics.ProcessStartInfo
$psi2A.FileName = "powershell.exe"
$psi2A.Arguments = "-NoProfile -Command `"Start-Sleep -Seconds 4; [Console]::Error.WriteLine('error occurred'); exit 0`""
$psi2A.UseShellExecute = $false
$psi2A.RedirectStandardOutput = $true
$psi2A.RedirectStandardError = $true
$psi2A.CreateNoWindow = $true

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$proc2A = [System.Diagnostics.Process]::Start($psi2A)
$pid2A = $proc2A.Id
Write-Host "    Prozess PID $pid2A gestartet (Laufzeit: 4s). Timeout soll 1s sein."
# ExportPipeline.cs Zeile 116:
$errContent = $proc2A.StandardError.ReadToEnd() # synchrones Blockieren!
$proc2A.WaitForExit(1000)
$sw.Stop()
$proc2A.Dispose()
Write-Host "    Gemessene Dauer: $($sw.ElapsedMilliseconds) ms"
Write-Host "    [BEFUND] Der 1000ms Timeout wurde komplett ignoriert, weil ReadToEnd() $($sw.ElapsedMilliseconds) ms blockierte!" -ForegroundColor Red

# Test B: Pipe Buffer Overflow Deadlock
Write-Host "`n2.2 Test: Pipe-Buffer Overflow auf unread stdout..."
# Child schreibt 128KB auf Stdout (Windows Pipe-Buffer ist 4KB bis 64KB).
# Da ExportPipeline niemals StandardOutput liest, blockiert Child beim Schreiben auf Stdout.
# Dadurch schliesst Child stderr nie und beendet sich nie. ReadToEnd() haengt fuer immer!
$psi2B = New-Object System.Diagnostics.ProcessStartInfo
$psi2B.FileName = "powershell.exe"
$psi2B.Arguments = "-NoProfile -Command `"`$buf = New-Object byte[] 200000; [Console]::OpenStandardOutput().Write(`$buf, 0, `$buf.Length); [Console]::Error.WriteLine('Finished'); exit 0`""
$psi2B.UseShellExecute = $false
$psi2B.RedirectStandardOutput = $true
$psi2B.RedirectStandardError = $true
$psi2B.CreateNoWindow = $true

$proc2B = [System.Diagnostics.Process]::Start($psi2B)
$pid2B = $proc2B.Id

# Starte ReadToEnd mit asynchronem Timeout-Watchdog
$readTask = [System.Threading.Tasks.Task]::Run([Action]{
    $null = $proc2B.StandardError.ReadToEnd()
})

$deadlockDetected = -not $readTask.Wait(3000) # Wartet max 3s
Write-Host "    [BEFUND] Deadlock aufgetreten (ReadToEnd blockiert, Task timed out): $deadlockDetected" -ForegroundColor $(if ($deadlockDetected) { "Red" } else { "Green" })
if ($deadlockDetected) {
    Write-Host "    -> Child PID $pid2B haengt im System-Pipe-Buffer fest, ReadToEnd() kehrt nie zurueck!" -ForegroundColor Red
    Stop-Process -Id $pid2B -Force -ErrorAction SilentlyContinue
}
$proc2B.Dispose()

# =============================================================================
# TEIL 3: RESILIENTWAVWRITER 4GB LIMIT & HEADER CLAMPING
# =============================================================================
Write-Host "`n=================================================================" -ForegroundColor Cyan
Write-Host " TEIL 3: RESILIENTWAVWRITER 4GB LIMIT & PARSER REAKTION" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan

# Exakte mathematische Berechnung
$sampleRate = 48000
$channels = 2
$bitsPerSample = 32
$blockAlign = $channels * ($bitsPerSample / 8) # 8 Bytes pro Frame
$byteRate = $sampleRate * $blockAlign          # 384.000 Bytes pro Sekunde
$uintMax = 4294967295                          # uint.MaxValue (0xFFFFFFFF)

$totalSec = $uintMax / $byteRate
$h = [Math]::Floor($totalSec / 3600)
$m = [Math]::Floor(($totalSec % 3600) / 60)
$s = $totalSec % 60

Write-Host "Berechnungsgrundlagen:"
Write-Host "  Sample Rate:     48.000 Hz"
Write-Host "  Format:          32-Bit Float Stereo"
Write-Host "  Bytes pro Frame: $blockAlign Bytes"
Write-Host "  Byte-Rate:       $byteRate Bytes/s (384 kB/s)"
Write-Host "  uint.MaxValue:   $uintMax Bytes (0xFFFFFFFF)"
Write-Host ("  Exakte Zeit bis Clamping-Grenze: {0}h {1}m {2:F2}s ({3:F4} Sekunden)" -f $h, $m, $s, $totalSec) -ForegroundColor Magenta

# RIFF Header Limit (Offset 4)
# riffSize = dataBytesWritten + (dataChunkPosition - 8) = dataBytesWritten + 36
$riffSec = ($uintMax - 36) / $byteRate
$rh = [Math]::Floor($riffSec / 3600)
$rm = [Math]::Floor(($riffSec % 3600) / 60)
$rs = $riffSec % 60
Write-Host ("  Exakte Zeit bis RIFF-Size Grenze: {0}h {1}m {2:F2}s" -f $rh, $rm, $rs) -ForegroundColor Magenta

# Simulation und Pruefung mit ffprobe und ffmpeg
Write-Host "`nErstelle simulierte WAV-Dateien (mit echtem BinaryWriter):"
$wavAtLimit = Join-Path $scratchDir "simulated_4gb_limit.wav"
$wavOverLimit = Join-Path $scratchDir "simulated_5gb_clamped.wav"

function Create-WavFile($path, [uint32]$riffSize, [uint32]$dataSize, [long]$fileLength) {
    $fs = New-Object System.IO.FileStream($path, [System.IO.FileMode]::Create, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::Read)
    $bw = New-Object System.IO.BinaryWriter($fs, [System.Text.Encoding]::ASCII)
    
    # RIFF header
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("RIFF"))
    $bw.Write($riffSize)
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("WAVE"))

    # fmt chunk
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("fmt "))
    $bw.Write([uint32]16)
    $bw.Write([uint16]3)     # IEEE Float
    $bw.Write([uint16]2)     # Channels
    $bw.Write([uint32]48000) # SampleRate
    $bw.Write([uint32]384000)# ByteRate
    $bw.Write([uint16]8)     # BlockAlign
    $bw.Write([uint16]32)    # BitsPerSample

    # data chunk
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("data"))
    $bw.Write($dataSize)

    $fs.SetLength($fileLength)
    $bw.Flush()
    $bw.Close()
    $fs.Close()
}

# 1. Datei an der Grenze: 4.294.967.295 Bytes Daten + 44 Bytes Header = 4.294.967.339 Bytes
Create-WavFile $wavAtLimit ([uint32]4294967295) ([uint32]4294967295) 4294967339L
Write-Host "  Datei 1 erstellt: $wavAtLimit (Laenge: $((Get-Item $wavAtLimit).Length) Bytes)"

# 2. Datei ueber der Grenze: 5.000.000.000 Bytes physisch, Header geclampt auf 4.294.967.295
Create-WavFile $wavOverLimit ([uint32]4294967295) ([uint32]4294967295) 5000000000L
Write-Host "  Datei 2 erstellt: $wavOverLimit (Laenge: $((Get-Item $wavOverLimit).Length) Bytes)"

# Analyse mit ffprobe
Write-Host "`n--- ffprobe Analyse: Datei 1 (Exakt an 4GB Grenze) ---" -ForegroundColor Yellow
$probe1 = & ffprobe -v error -show_entries format=duration,size,bit_rate:stream=channels,sample_rate,duration,nb_samples -of default=noprint_wrappers=1 "$wavAtLimit" 2>&1
Write-Host ($probe1 | Out-String)

Write-Host "--- ffprobe Analyse: Datei 2 (5GB auf Platte, Header geclampt auf 4GB) ---" -ForegroundColor Yellow
$probe2 = & ffprobe -v warning -show_entries format=duration,size,bit_rate:stream=channels,sample_rate,duration,nb_samples -of default=noprint_wrappers=1 "$wavOverLimit" 2>&1
Write-Host ($probe2 | Out-String)

Write-Host "--- ffmpeg Leseverhalten bei Datei 2 (5GB) ---" -ForegroundColor Yellow
$ffmpegOut = & ffmpeg -v info -i "$wavOverLimit" -f null - 2>&1
$lastLines = $ffmpegOut | Select-Object -Last 10
Write-Host ($lastLines | Out-String)

# Aufraeumen
Remove-Item $wavAtLimit, $wavOverLimit -Force -ErrorAction SilentlyContinue
Write-Host "Temporaere Testdateien aufgeraeumt." -ForegroundColor Gray

Write-Host "`n=================================================================" -ForegroundColor Cyan
Write-Host " ANALYSE ABGESCHLOSSEN" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan
