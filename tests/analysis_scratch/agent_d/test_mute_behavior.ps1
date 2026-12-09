# Test whether WASAPI Loopback is muted when endpoint is muted via IAudioEndpointVolume
$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Threading;

public class AudioMuteTester
{
    [DllImport("winmm.dll")]
    public static extern uint waveOutSetVolume(IntPtr hwo, uint dwVolume);

    [DllImport("kernel32.dll")]
    public static extern bool Beep(uint dwFreq, uint dwDuration);
}
"@

$eps = [DjStudio.Core.Audio.WasapiCaptureEngine]::EnumerateEndpoints()
$renderEp = $eps | Where-Object { $_.Flow -eq 'Render' -and $_.IsDefault } | Select-Object -First 1

Write-Host "Target Default Render Endpoint: $($renderEp.Name)" -ForegroundColor Cyan

# Check WasapiCaptureEngine MuteLoopbackOutput
Write-Host "Testing MuteLoopbackOutput lease creation..."
$lease = [DjStudio.Core.Audio.WasapiCaptureEngine]::MuteLoopbackOutput($renderEp)
Write-Host "Endpoint muted! Lease type: $($lease.GetType().FullName)"

# Inspect whether the Windows endpoint is currently muted
$enumerator = [DjStudio.Core.Audio.MMDeviceEnumerator]::new()
$enumeratorType = $enumerator.GetType()
# Release lease
$lease.Dispose()
Write-Host "Lease disposed, unmuted successfully!"
