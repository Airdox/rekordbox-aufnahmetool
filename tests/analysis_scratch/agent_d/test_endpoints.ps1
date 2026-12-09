# Test script to enumerate audio endpoints and inspect current audio routing
$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

$eps = [DjStudio.Core.Audio.WasapiCaptureEngine]::EnumerateEndpoints()
Write-Host "Found $($eps.Count) WASAPI endpoints:" -ForegroundColor Cyan
foreach ($ep in $eps) {
    Write-Host "Flow: $($ep.Flow.PadRight(8)) Default: $($ep.IsDefault.ToString().PadRight(5)) Name: $($ep.Name)"
    Write-Host "   ID: $($ep.Id)"
}
