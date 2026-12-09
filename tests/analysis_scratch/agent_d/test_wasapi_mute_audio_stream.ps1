# Rigorous Test: WASAPI Loopback PCM Data under Muted vs Unmuted Conditions
$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

$testWav = "C:\Windows\Media\Windows Background.wav"
$eps = [DjStudio.Core.Audio.WasapiCaptureEngine]::EnumerateEndpoints()
$renderEp = $eps | Where-Object { $_.Flow -eq 'Render' -and $_.Name -match 'Synaptics' } | Select-Object -First 1
if (-not $renderEp) { $renderEp = $eps | Where-Object { $_.Flow -eq 'Render' -and $_.IsDefault } | Select-Object -First 1 }

Write-Host "Target Endpoint: $($renderEp.Name)" -ForegroundColor Cyan

# Start a continuous audio generator with ffmpeg/ffplay
# Generates a 440 Hz continuous tone
$ffplayArgs = "-f lavfi -i sine=frequency=440:sample_rate=48000 -nodisp -loglevel quiet"
$playProc = Start-Process -FilePath "ffplay.exe" -ArgumentList $ffplayArgs -PassThru
Write-Host "Started ffplay continuous 440Hz tone (PID: $($playProc.Id))"

# Give ffplay 1.5 seconds to settle into WASAPI audio engine
Start-Sleep -Milliseconds 1500

$session = New-Object DjStudio.Core.Session.RecordingSession
$session.StartMonitoring($renderEp.Id, $false)
Start-Sleep -Milliseconds 300

try {
    Write-Host "`n--- [Phase 1: UNMUTED] (Speakers active, should hear sound) ---" -ForegroundColor Yellow
    for ($i = 0; $i -lt 10; $i++) {
        Start-Sleep -Milliseconds 200
        Write-Host "UNMUTED [$i]: PeakL=$($session.PeakLeftDbfs.ToString('F1')) dBFS, PeakR=$($session.PeakRightDbfs.ToString('F1')) dBFS, Packets=$($session.Audio.TotalPackets), Discont=$($session.Audio.TotalDiscontinuities)"
    }

    Write-Host "`n--- [Phase 2: MUTING via MuteLoopbackOutput] (Speakers should be quiet) ---" -ForegroundColor Yellow
    $lease = [DjStudio.Core.Audio.WasapiCaptureEngine]::MuteLoopbackOutput($renderEp)
    Write-Host "Lease acquired (Endpoint muted via IAudioEndpointVolume.SetMute(true))"

    for ($i = 0; $i -lt 10; $i++) {
        Start-Sleep -Milliseconds 200
        Write-Host "MUTED   [$i]: PeakL=$($session.PeakLeftDbfs.ToString('F1')) dBFS, PeakR=$($session.PeakRightDbfs.ToString('F1')) dBFS, Packets=$($session.Audio.TotalPackets), Discont=$($session.Audio.TotalDiscontinuities)"
    }

    Write-Host "`n--- [Phase 3: UNMUTED AGAIN via Lease.Dispose()] ---" -ForegroundColor Yellow
    $lease.Dispose()
    $lease = $null
    Write-Host "Lease disposed (unmuted)."

    for ($i = 0; $i -lt 10; $i++) {
        Start-Sleep -Milliseconds 200
        Write-Host "RESTORE [$i]: PeakL=$($session.PeakLeftDbfs.ToString('F1')) dBFS, PeakR=$($session.PeakRightDbfs.ToString('F1')) dBFS, Packets=$($session.Audio.TotalPackets), Discont=$($session.Audio.TotalDiscontinuities)"
    }
}
finally {
    if ($null -ne $lease) { $lease.Dispose() }
    $session.StopMonitoring()
    $session.Dispose()
    try { Stop-Process -Id $playProc.Id -Force -ErrorAction SilentlyContinue } catch {}
}
