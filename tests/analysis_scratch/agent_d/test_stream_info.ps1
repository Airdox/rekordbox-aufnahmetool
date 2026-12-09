$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

$eps = [DjStudio.Core.Audio.WasapiCaptureEngine]::EnumerateEndpoints()
$renderEp = $eps | Where-Object { $_.Flow -eq 'Render' -and $_.Name -match 'Synaptics' } | Select-Object -First 1

$session = New-Object DjStudio.Core.Session.RecordingSession
$session.StartMonitoring($renderEp.Id, $false)
Start-Sleep -Milliseconds 300

$info = $session.Audio.StreamInfo
if ($info) {
    Write-Host "SampleRate:         $($info.SampleRate)"
    Write-Host "Channels:           $($info.Channels)"
    Write-Host "BitsPerSample:      $($info.BitsPerSample)"
    Write-Host "ValidBitsPerSample: $($info.ValidBitsPerSample)"
    Write-Host "BlockAlign:         $($info.BlockAlign)"
    Write-Host "SubFormat:          $($info.SubFormat)"
} else {
    Write-Host "StreamInfo is null!"
}

$session.StopMonitoring()
$session.Dispose()
