# Test WASAPI Loopback behavior using ffplay when endpoint is muted vs unmuted
$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

$testWav = "C:\Windows\Media\Windows Background.wav"
Write-Host "Using test WAV: $testWav" -ForegroundColor Cyan

$eps = [DjStudio.Core.Audio.WasapiCaptureEngine]::EnumerateEndpoints()
$renderEp = $eps | Where-Object { $_.Flow -eq 'Render' -and $_.Name -match 'Synaptics' } | Select-Object -First 1
if (-not $renderEp) {
    $renderEp = $eps | Where-Object { $_.Flow -eq 'Render' -and $_.IsDefault } | Select-Object -First 1
}
Write-Host "Target Render Endpoint: $($renderEp.Name)"

function Start-FfplayLoop {
    return Start-Process -FilePath "ffplay.exe" -ArgumentList "-nodisp -loop 0 -loglevel quiet `"$testWav`"" -PassThru
}

$session = New-Object DjStudio.Core.Session.RecordingSession
$monStarted = $session.StartMonitoring($renderEp.Id, $false)
Write-Host "Monitoring started: $monStarted"

# 1. Test UNMUTED playback
Write-Host "`n[Step 1] Starting ffplay while UNMUTED..."
$proc1 = Start-FfplayLoop
$unmutedMaxPeak = -999.0
$unmutedPackets = 0
for ($i = 0; $i -lt 15; $i++) {
    Start-Sleep -Milliseconds 100
    $p = $session.PeakLeftDbfs
    if ($p -gt $unmutedMaxPeak) { $unmutedMaxPeak = $p }
    $unmutedPackets = $session.Audio.TotalPackets
    Write-Host "Unmuted t=$($i*100)ms: PeakL=$($p.ToString('F1')) dBFS, Packets=$unmutedPackets"
}
try { Stop-Process -Id $proc1.Id -Force -ErrorAction SilentlyContinue } catch {}

# 2. Test MUTED playback
Write-Host "`n[Step 2] Muting endpoint via MuteLoopbackOutput..."
$lease = [DjStudio.Core.Audio.WasapiCaptureEngine]::MuteLoopbackOutput($renderEp)
Write-Host "Endpoint is MUTED. Starting ffplay while MUTED..."
$proc2 = Start-FfplayLoop
$mutedMaxPeak = -999.0
$mutedStartPackets = $session.Audio.TotalPackets
$mutedPacketsDelta = 0
for ($i = 0; $i -lt 15; $i++) {
    Start-Sleep -Milliseconds 100
    $p = $session.PeakLeftDbfs
    if ($p -gt $mutedMaxPeak) { $mutedMaxPeak = $p }
    $mutedPacketsDelta = $session.Audio.TotalPackets - $mutedStartPackets
    Write-Host "MUTED   t=$($i*100)ms: PeakL=$($p.ToString('F1')) dBFS, DeltaPackets=$mutedPacketsDelta"
}
try { Stop-Process -Id $proc2.Id -Force -ErrorAction SilentlyContinue } catch {}

# 3. Unmute
$lease.Dispose()
Write-Host "`n[Step 3] Endpoint unmuted."

$session.StopMonitoring()
$session.Dispose()

Write-Host "`n================ TEST RESULTS ================" -ForegroundColor Yellow
Write-Host "Unmuted Max Peak: $unmutedMaxPeak dBFS (Total Packets: $unmutedPackets)"
Write-Host "Muted Max Peak:   $mutedMaxPeak dBFS (Delta Packets: $mutedPacketsDelta)"
if ($unmutedMaxPeak -gt -50.0 -and $mutedMaxPeak -le -59.0) {
    Write-Host "CRITICAL RESULT: Windows Loopback IS MUTED (pure silence) when endpoint is muted!" -ForegroundColor Red
} elseif ($unmutedMaxPeak -gt -50.0 -and $mutedMaxPeak -gt -50.0) {
    Write-Host "RESULT: Windows Loopback CONTINUES TO RECEIVE AUDIO at full volume even when endpoint is muted!" -ForegroundColor Green
} else {
    Write-Host "INCONCLUSIVE: Unmuted did not capture audio ($unmutedMaxPeak dBFS)." -ForegroundColor Yellow
}
