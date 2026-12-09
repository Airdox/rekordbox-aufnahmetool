# Live Audio Routing and Loopback Mute Test
$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

$eps = [DjStudio.Core.Audio.WasapiCaptureEngine]::EnumerateEndpoints()
$renderEp = $eps | Where-Object { $_.Flow -eq 'Render' -and $_.Name -match 'Synaptics' } | Select-Object -First 1
if (-not $renderEp) {
    $renderEp = $eps | Where-Object { $_.Flow -eq 'Render' -and $_.IsDefault } | Select-Object -First 1
}

Write-Host "Selected Render Endpoint for test: $($renderEp.Name) ($($renderEp.Id))" -ForegroundColor Cyan

# Create a session and start live monitoring on this endpoint
$session = New-Object DjStudio.Core.Session.RecordingSession
$monStarted = $session.StartMonitoring($renderEp.Id, $false)
Write-Host "Monitoring started: $monStarted"

# Let's read peak levels before mute
$initialPeakL = $session.PeakLeftDbfs
$initialPeakR = $session.PeakRightDbfs
Write-Host "Initial Peaks: L=$initialPeakL dBFS, R=$initialPeakR dBFS"

# Test Muting
Write-Host "`nMuting endpoint via WasapiCaptureEngine::MuteLoopbackOutput..."
$lease = [DjStudio.Core.Audio.WasapiCaptureEngine]::MuteLoopbackOutput($renderEp)
Write-Host "Endpoint muted. Testing readings while muted..."

Start-Sleep -Milliseconds 500
Write-Host "Muted Peaks: L=$($session.PeakLeftDbfs) dBFS, R=$($session.PeakRightDbfs) dBFS"
Write-Host "Is Running: $($session.Audio.IsRunning)"
Write-Host "Total Packets: $($session.Audio.TotalPackets), Discontinuities: $($session.Audio.TotalDiscontinuities)"

# Unmute
$lease.Dispose()
Write-Host "`nEndpoint unmuted via Lease.Dispose()."

$session.StopMonitoring()
$session.Dispose()
Write-Host "Monitoring stopped."
