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
    [int] $Seconds = 20,
    [switch] $CaptureInput
)

$ErrorActionPreference = 'Stop'
$srcDir = $PSScriptRoot

& (Join-Path $srcDir 'Import-DjStudioCore.ps1')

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
$session.add_SessionCompleted({
    param($src, $e)
    if ($e.Succeeded) {
        Write-Host "`nExport Succeeded!" -ForegroundColor Green
        Write-Host "  Final File: $($e.FinalAudioPath)" -ForegroundColor Green
        Write-Host "  Duration:   $($e.DurationSeconds.ToString('F1')) s" -ForegroundColor Green
        Write-Host "  CUE Sheet:  $($e.CueSheetPath)" -ForegroundColor Green
        Write-Host "  Tracks:     $($e.TrackCount)" -ForegroundColor Green
    } else {
        Write-Host "`n[EXPORT FAILED] $($e.ErrorMessage)" -ForegroundColor Red
    }
})
$lastTrackCount = 0

$metadata = [DjStudio.Core.Tracklist.RekordboxMetadataPoller]::new()
$session.UpdateRekordboxDecks($metadata.ReadDecks())
$started = $session.Start($Endpoint, $OutputDir, $SessionName, $options, $CaptureInput.IsPresent)
if (-not $started) {
    $metadata.Dispose()
    $session.Dispose()
    throw "Failed to start recording session: $($session.LastError)"
}

Write-Host "Recording started! Move faders on DDJ-FLX4 or play tracks in rekordbox..." -ForegroundColor Yellow

$timer = [Diagnostics.Stopwatch]::StartNew()
try {
    while ($timer.Elapsed.TotalSeconds -lt $Seconds) {
        $session.UpdateRekordboxDecks($metadata.ReadDecks())
        $ch1 = [int]($session.Channel1Fader * 100)
        $ch2 = [int]($session.Channel2Fader * 100)
        $xf = [int]($session.Crossfader * 100)
        $recTime = [TimeSpan]::FromSeconds($session.CurrentRecordingSeconds).ToString('mm\:ss')
        $entries = $session.GetConfirmedTracks()
        $tracks = $entries.Count

        Write-Host -NoNewline "`rRec: $recTime | Ch1: $ch1% | Ch2: $ch2% | Cross: $xf% | Tracks: $tracks | Drops: $($session.DroppedAudioPackets)   "
        if ($tracks -gt $lastTrackCount) {
            $newTrack = $entries[-1]
            Write-Host "`n[TRACK CONFIRMED] $($newTrack.ToString())" -ForegroundColor Green
            $lastTrackCount = $tracks
        }
        Start-Sleep -Milliseconds 250
    }
}
finally {
    Write-Host "`nStopping recording and processing export..." -ForegroundColor Yellow
    $session.Stop()
    $metadata.Dispose()
    $session.Dispose()
}

Write-Host "==================================================" -ForegroundColor Green
Write-Host "RECORDING & EXPORT COMPLETED SUCCESSFULLY!" -ForegroundColor Green
Write-Host "==================================================" -ForegroundColor Green
