#requires -Version 7.0
[CmdletBinding()]
param(
    [string] $Endpoint = 'Lautsprecher (Synaptics SmartAudio HD)',
    [ValidateSet('mp3', 'flac', 'wav')]
    [string] $Format = 'mp3',
    [string] $Bitrate = '192k',
    [string] $OutputDir = './artifacts/recordings',
    [string] $SessionName = 'DJ_Set',
    [ValidateRange(5, 7200)]
    [int] $Seconds = 20
)

$ErrorActionPreference = 'Stop'
$srcDir = $PSScriptRoot

$files = Get-ChildItem -Path $srcDir -Filter *.cs -Recurse | Select-Object -ExpandProperty FullName
Add-Type -Path $files

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "DJ RECORDING STUDIO · LIVE RECORDING HARNESS" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "Endpoint:      $Endpoint"
Write-Host "Target Format: $Format ($Bitrate)"
Write-Host "Output Dir:    $OutputDir"
Write-Host "Duration:      $Seconds s"
Write-Host "--------------------------------------------------"

$options = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = $Format
    Mp3Bitrate = $Bitrate
    OutputDirectory = $OutputDir
    OutputBaseName = $SessionName
    PreserveSourceWav = $true
}

$session = New-Object DjStudio.Core.Session.RecordingSession
$session.add_OnSessionError({
    param($err)
    Write-Host "[ERROR] $err" -ForegroundColor Red
})
$session.Tracklist.add_OnTrackConfirmed({
    param($track)
    Write-Host "[TRACK DETECTED] $($track.ToString())" -ForegroundColor Green
})

$started = $session.Start($Endpoint, $OutputDir, $SessionName, $options)
if (-not $started) {
    throw "Failed to start recording session: $($session.LastError)"
}

Write-Host "Recording started! Move faders on DDJ-FLX4 or play tracks in rekordbox..." -ForegroundColor Yellow

$timer = [Diagnostics.Stopwatch]::StartNew()
try {
    while ($timer.Elapsed.TotalSeconds -lt $Seconds) {
        $ch1 = [int]($session.Midi.Channel1Normalized * 100)
        $ch2 = [int]($session.Midi.Channel2Normalized * 100)
        $xf = [int]($session.Midi.CrossfaderNormalized * 100)
        $recTime = [TimeSpan]::FromSeconds($session.CurrentRecordingSeconds).ToString('mm\:ss')
        $tracks = $session.Tracklist.ConfirmedTracks.Count

        Write-Host -NoNewline "`rRec: $recTime | Ch1: $ch1% | Ch2: $ch2% | Cross: $xf% | Tracks: $tracks | Drops: $($session.DroppedAudioPackets)   "
        Start-Sleep -Milliseconds 250
    }
}
finally {
    Write-Host "`nStopping recording and processing export..." -ForegroundColor Yellow
    $session.Stop()
}

Write-Host "==================================================" -ForegroundColor Green
Write-Host "RECORDING & EXPORT COMPLETED SUCCESSFULLY!" -ForegroundColor Green
Write-Host "==================================================" -ForegroundColor Green
