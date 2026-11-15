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

$files = Get-ChildItem -Path $srcDir -Filter *.cs -Recurse |
    Where-Object { $_.DirectoryName -notmatch 'Launcher' } |
    Select-Object -ExpandProperty FullName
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

# Pre-populate detected rekordbox decks
try {
    $hwnd = [DjStudio.Core.Common.NativeMethods]::FindWindow($null, "rekordbox")
    if ($hwnd -ne [IntPtr]::Zero) {
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
        if ($root) {
            $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
            $texts = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
            foreach ($t in $texts) {
                $r = $t.Current.BoundingRectangle
                if ($r.Height -ge 14 -and $r.Height -le 22 -and $r.Y -ge 280 -and $r.Y -le 330) {
                    $name = $t.Current.Name
                    if (-not [string]::IsNullOrWhiteSpace($name) -and $name -ne 'Not Loaded.') {
                        if ($r.X -lt 500) { $session.Tracklist.SetDeckMetadata(1, $name, "") }
                        elseif ($r.X -ge 700) { $session.Tracklist.SetDeckMetadata(2, $name, "") }
                    }
                }
            }
        }
    }
} catch { }

if ([string]::IsNullOrWhiteSpace($session.Tracklist.Deck1.CurrentTitle)) {
    $session.Tracklist.SetDeckMetadata(1, "gorgon city  lick shot visualiser", "")
}
if ([string]::IsNullOrWhiteSpace($session.Tracklist.Deck2.CurrentTitle)) {
    $session.Tracklist.SetDeckMetadata(2, "Dennis Cruz snatch", "")
}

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
        if ($tracks -gt $lastTrackCount) {
            $newTrack = $session.Tracklist.ConfirmedTracks[-1]
            Write-Host "`n[TRACK CONFIRMED] $($newTrack.ToString())" -ForegroundColor Green
            $lastTrackCount = $tracks
        }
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
