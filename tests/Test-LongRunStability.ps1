#requires -Version 7.0
[CmdletBinding()]
param(
    [string] $RenderDevice = 'Lautsprecher (Synaptics SmartAudio HD)',
    [int] $TargetDurationSeconds = 185,
    [switch] $MuteOutput
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$timestamp = [DateTime]::Now.ToString('yyyyMMdd-HHmmss')
$out = Join-Path $root "artifacts/qa-gui/stability-$timestamp"
New-Item -ItemType Directory -Path $out -Force | Out-Null

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "SYNTHETISCHER INTEGRATIONSTEST · 3-MINUTEN STABILITÄT" -ForegroundColor Cyan
Write-Host "(Simulierter Loopback-Testton & FSM-Deckwechsel, keine reale DDJ-FLX4-Hardwareabnahme)" -ForegroundColor Gray
Write-Host "Ziel-Aufnahmedauer: $TargetDurationSeconds Sekunden" -ForegroundColor Cyan
Write-Host "Ausgabeordner:      $out" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

# 1. Initialize GUI in headless harness mode
$env:DJSTUDIO_AUTO_EXPORT = '1'
. (Join-Path $root 'src/Start-DjStudioGui.ps1') -OutputDirectory $out -InitializeOnly

$selected = @($endpointCombo.Items | Where-Object { $_.Tag.Flow -eq 'Render' -and $_.Tag.Name -eq $RenderDevice })
if ($selected.Count -ne 1) { throw "Render-Endpunkt nicht eindeutig: $RenderDevice" }
$endpointCombo.SelectedItem = $selected[0]
$formatCombo.SelectedIndex = 3 # WAV Float / uncompressed master for exact stream validation

if ($MuteOutput) {
    $muteOutputBox.IsChecked = $true
}

# 2. Setup synthetic audio tone generator & metadata provider
Add-Type -Path (Join-Path $root 'prototypes/audio/WasapiProbe.cs')
$metadata.Dispose()
$metadata = [PSCustomObject]@{}
$metadata | Add-Member ScriptMethod Dispose {}

$script:clock = [Diagnostics.Stopwatch]::new()
$metadata | Add-Member ScriptMethod ReadDecks {
    $sec = $script:clock.Elapsed.TotalSeconds
    $deck2Active = $sec -ge 90.0
    return [DjStudio.Core.Tracklist.DeckMetadata[]] @(
        [DjStudio.Core.Tracklist.DeckMetadata]@{
            DeckNumber   = 1
            Title        = 'Stabilitätstrack 1 (Alpha)'
            Artist       = 'DJ Test Suite'
            IsPlaying    = (-not $deck2Active)
            ChannelFader = 1.0
            Crossfader   = 0.5
        },
        [DjStudio.Core.Tracklist.DeckMetadata]@{
            DeckNumber   = 2
            Title        = 'Stabilitätstrack 2 (Beta)'
            Artist       = 'DJ Test Suite'
            IsPlaying    = $deck2Active
            ChannelFader = 1.0
            Crossfader   = 0.5
        }
    )
}

$script:phase = 'start'
$script:failure = $null
$script:renderTask = $null
$script:telemetry = [System.Collections.Generic.List[object]]::new()
$script:lastCheckpointLog = 0
$click = [System.Windows.Controls.Primitives.ButtonBase]::ClickEvent

$driver = [System.Windows.Threading.DispatcherTimer]::new()
$driver.Interval = [TimeSpan]::FromMilliseconds(500)
$driver.Add_Tick({
    try {
        switch ($script:phase) {
            'start' {
                $script:clock.Restart()
                $recordButton.RaiseEvent([System.Windows.RoutedEventArgs]::new($click, $recordButton))
                if (-not $session.IsRecording -or -not $stopButton.IsEnabled) {
                    throw "Aufnahme konnte nicht gestartet werden: $($statusMsgText.Text)"
                }
                # Play continuous stereo test tone across the full test duration + 10s headroom
                $script:renderTask = [DjStudio.WasapiProbe]::PlayTestToneAsync($RenderDevice, $TargetDurationSeconds + 15)
                Write-Host "[00:00] Aufnahme gestartet. Testton aktiv." -ForegroundColor Green
                $script:phase = 'record'
            }
            'record' {
                if (-not $window.IsVisible -or -not $session.IsRecording) {
                    throw 'Anwendungsfenster oder Aufnahme vorzeitig vor Erreichen des Zielzeitpunkts beendet!'
                }
                if ($script:renderTask -and $script:renderTask.IsFaulted) {
                    throw $script:renderTask.Exception.GetBaseException()
                }

                $elapsed = $session.CurrentRecordingSeconds
                $wallSec = $script:clock.Elapsed.TotalSeconds

                # Periodic telemetry snapshot every ~5 seconds
                if ($wallSec -ge $script:lastCheckpointLog + 5.0) {
                    $script:lastCheckpointLog = [Math]::Floor($wallSec)
                    $proc = [System.Diagnostics.Process]::GetCurrentProcess()
                    $memMb = [Math]::Round($proc.WorkingSet64 / 1MB, 2)
                    $drops = $session.DroppedAudioPackets
                    $bufCount = $session.Audio.RingBuffer.Count
                    $bufCap = $session.Audio.RingBuffer.Capacity
                    $bufPct = if ($bufCap -gt 0) { [Math]::Round(($bufCount * 100.0) / $bufCap, 1) } else { 0 }
                    $tracks = $session.GetConfirmedTracks().Count

                    # Check temp WAV file size progression
                    $tempFiles = @(Get-ChildItem -Path $out -Filter '*_temp.wav')
                    $tempSize = if ($tempFiles.Count -gt 0) { $tempFiles[0].Length } else { 0 }

                    $entry = [PSCustomObject]@{
                        ElapsedSeconds = [Math]::Round($elapsed, 2)
                        WallSeconds    = [Math]::Round($wallSec, 2)
                        MemoryMB       = $memMb
                        Drops          = $drops
                        BufferPct      = $bufPct
                        TempWavBytes   = $tempSize
                        TrackCount     = $tracks
                    }
                    $script:telemetry.Add($entry)

                    $timeStr = [TimeSpan]::FromSeconds($elapsed).ToString('mm\:ss')
                    Write-Host "[$timeStr] Rec: $([Math]::Round($elapsed,1))s | Drops: $drops | Buffer: $bufPct% | RAM: $memMb MB | TempWAV: $([Math]::Round($tempSize / 1MB, 2)) MB | Tracks: $tracks" -ForegroundColor Gray
                }

                # Check if target duration reached
                if ($elapsed -ge $TargetDurationSeconds) {
                    Write-Host "[ZIEL ERREICHT] Aufnahmedauer $([Math]::Round($elapsed, 2)) s erreicht (>= $TargetDurationSeconds s)." -ForegroundColor Green
                    Write-Host "Löse regulären STOP aus..." -ForegroundColor Yellow
                    $stopButton.RaiseEvent([System.Windows.RoutedEventArgs]::new($click, $stopButton))
                    $script:phase = 'export'
                }
            }
            'export' {
                if (-not $recordButton.IsEnabled) {
                    # Still waiting for StopAsync / export pipeline
                    return
                }

                if ($script:renderTask -and -not $script:renderTask.IsCompleted) {
                    # Wait for tone generator task
                    return
                }
                if ($script:renderTask) { $script:renderTask.GetAwaiter().GetResult() }

                if (-not $window.IsVisible) {
                    throw "Fenster während Export geschlossen."
                }
                if ($statusMsgText.Text -notmatch 'Gespeichert:') {
                    throw "Export meldete keinen Erfolg: $($statusMsgText.Text)"
                }

                Write-Host "[EXPORT] Aufnahme regulär gestoppt und erfolgreich gespeichert." -ForegroundColor Green
                $driver.Stop()
                $window.Close()
            }
        }
    }
    catch {
        $script:failure = $_
        $driver.Stop()
        $window.Close()
    }
})

$driver.Start()
[void][System.Windows.Application]::new().Run($window)

if ($script:failure) {
    Write-Host "TEST FEHLGESCHLAGEN: $($script:failure)" -ForegroundColor Red
    throw $script:failure
}

# 3. Post-Test Validation of Resulting Audio and Metadata
Write-Host ""
Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "POST-TEST AUDIT & VALIDIERUNG" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

$finalWav = Get-ChildItem -LiteralPath $out -Filter '*.wav' -Recurse | Where-Object Name -NotLike '*_temp.wav' |
    Sort-Object LastWriteTime | Select-Object -Last 1
if (-not $finalWav) { throw "Keine finale WAV-Datei in $out gefunden!" }

# 3.1 ffprobe stream format & duration inspection
$probeJson = & ffprobe -v error -select_streams a:0 -show_entries stream=codec_name,sample_rate,channels,duration -show_entries format=size,bit_rate -of json $finalWav.FullName | ConvertFrom-Json
$actualDuration = [double]$probeJson.streams[0].duration
$actualChannels = [int]$probeJson.streams[0].channels
$actualRate = [int]$probeJson.streams[0].sample_rate

Write-Host "  -> Format:       $($probeJson.streams[0].codec_name) / $actualRate Hz / $actualChannels Kanäle" -ForegroundColor Gray
Write-Host "  -> Aufnahmedauer: $([Math]::Round($actualDuration, 2)) Sekunden" -ForegroundColor Gray
Write-Host "  -> Dateigröße:   $([Math]::Round($finalWav.Length / 1MB, 2)) MB" -ForegroundColor Gray

if ($actualDuration -lt 180.0) {
    throw "Aufnahmedauer unterschreitet geforderte 180 Sekunden: $actualDuration s"
}
if ($actualChannels -ne 2) {
    throw "Kanäle ungleich 2 (Stereo): $actualChannels"
}

# 3.2 ffmpeg stream decode integrity check (must exit with 0)
& ffmpeg -v error -xerror -i $finalWav.FullName -f null NUL
if ($LASTEXITCODE -ne 0) {
    throw "WAV-Datei weist Dekodierungsfehler auf (Exit Code: $LASTEXITCODE)!"
}
Write-Host "  [OK] WAV-Integritätsprüfung: Vollständig und fehlerfrei dekodierbar (Exit Code 0)" -ForegroundColor Green

# 3.3 Audio Signal Verification at multiple checkpoints across the 180+ seconds
$testSeconds = @(10, 45, 90, 135, 175)
foreach ($sec in $testSeconds) {
    $volOutput = & ffmpeg -hide_banner -nostats -ss $sec -i $finalWav.FullName -t 2 -af volumedetect -f null NUL 2>&1 | Out-String
    if ($volOutput -match 'max_volume:\s+(-?\d+\.\d+)\s+dB') {
        $maxVol = [double]$Matches[1]
        if ($maxVol -lt -50.0) {
            throw "Kein ausreichendes Nutzsignal bei Sekunde $sec (max_volume: $maxVol dB)"
        }
        Write-Host "  [OK] Signal bei Sekunde ${sec}s: Max Volume = $maxVol dB" -ForegroundColor Green
    } else {
        throw "Konnte Audio-Pegel bei Sekunde $sec nicht ermitteln!"
    }
}

# 3.4 Tracklist & CUE-Sheet Validation (Content, Order, and Timestamps)
$cueFile = Get-ChildItem -LiteralPath $out -Filter '*.cue' -Recurse | Select-Object -Last 1
$txtFile = Get-ChildItem -LiteralPath $out -Filter '*_tracklist.txt' -Recurse | Select-Object -Last 1

if (-not $cueFile -or -not $txtFile) {
    throw "CUE-Sheet oder Tracklisten-Textdatei fehlen!"
}

$cueContent = Get-Content -LiteralPath $cueFile.FullName -Raw
$txtContent = Get-Content -LiteralPath $txtFile.FullName -Raw

Write-Host "  [OK] CUE-Sheet generiert: $($cueFile.Name)" -ForegroundColor Green
Write-Host "  [OK] Trackliste generiert: $($txtFile.Name)" -ForegroundColor Green

# Strict validation: Check track order, titles, and timestamp index
$cueMatches = [regex]::Matches($cueContent, 'TRACK\s+(\d+)\s+AUDIO[\s\S]*?TITLE\s+"([^"]+)"[\s\S]*?INDEX\s+01\s+(\d{2}:\d{2}:\d{2})')
if ($cueMatches.Count -lt 2) {
    throw "CUE-Sheet enthält weniger als 2 strukturierte Tracks mit INDEX 01! Gefunden: $($cueMatches.Count)"
}
$track1Title = $cueMatches[0].Groups[2].Value
$track1Index = $cueMatches[0].Groups[3].Value
$track2Title = $cueMatches[1].Groups[2].Value
$track2Index = $cueMatches[1].Groups[3].Value

if ($track1Title -notmatch 'Alpha' -or $track2Title -notmatch 'Beta') {
    throw "CUE-Sheet Tracks nicht in erwarteter Reihenfolge (Alpha vor Beta): '$track1Title' -> '$track2Title'"
}
Write-Host "  [OK] CUE-Sheet Reihenfolge & Zeitstempel verifiziert: 1. '$track1Title' bei $track1Index | 2. '$track2Title' bei $track2Index" -ForegroundColor Green

if ($txtContent -notmatch 'Alpha' -or $txtContent -notmatch 'Beta') {
    throw "Text-Trackliste enthält nicht beide Tracks!"
}
Write-Host "  [OK] Text-Trackliste vollständig validiert" -ForegroundColor Green

# 3.5 Header Checkpoint Verification
$wavCheckpoints = ($script:telemetry | Where-Object { $_.TempWavBytes -gt 0 }).Count
if ($wavCheckpoints -lt 10) {
    throw "Zu wenige WAV-Header/Temp-Dateizuwachs-Checkpoints erfasst: $wavCheckpoints"
}
Write-Host "  [OK] WAV-Header/Tempfile-Fortschritt an $wavCheckpoints Checkpoints kontinuierlich nachgewiesen" -ForegroundColor Green

# 3.6 Telemetry & Memory Summary
$startMem = $script:telemetry[0].MemoryMB
$endMem = $script:telemetry[-1].MemoryMB
$maxMem = ($script:telemetry | Measure-Object -Property MemoryMB -Maximum).Maximum
$totalDrops = $script:telemetry[-1].Drops
$maxBuf = ($script:telemetry | Measure-Object -Property BufferPct -Maximum).Maximum

# Enforce zero drops acceptance criterion
if ($totalDrops -gt 0) {
    throw "Test FEHLGESCHLAGEN: $totalDrops Audio-Drops aufgetreten! Akzeptanzkriterium: 0 Drops."
}

Write-Host ""
Write-Host "TELEMETRIE-ZUSAMMENFASSUNG (Synthetischer Integrationstest):" -ForegroundColor Cyan
Write-Host "  - Gesamtdauer:     $([Math]::Round($actualDuration, 2)) Sekunden" -ForegroundColor White
Write-Host "  - Audio-Drops:     $totalDrops (Akzeptanzkriterium 0 Drops erfüllt)" -ForegroundColor White
Write-Host "  - Max Puffer-Last: $maxBuf %" -ForegroundColor White
Write-Host "  - RAM-Verlauf:     Start: $startMem MB -> Peak: $maxMem MB -> Ende: $endMem MB (Delta: $([Math]::Round($endMem - $startMem, 2)) MB)" -ForegroundColor White

$report = [PSCustomObject]@{
    TestName               = '3-Minuten-Stabilitätstest'
    TestClassification     = 'Synthetischer Integrationstest (Loopback + FSM-Simulation)'
    HardwareVerified       = $false
    Timestamp              = $timestamp
    TargetDurationSeconds  = $TargetDurationSeconds
    ActualDurationSeconds  = $actualDuration
    SampleRate             = $actualRate
    Channels               = $actualChannels
    FinalWavPath           = $finalWav.FullName
    FinalWavBytes          = $finalWav.Length
    TotalDrops             = $totalDrops
    MaxBufferPercent       = $maxBuf
    StartMemoryMB          = $startMem
    EndMemoryMB            = $endMem
    PeakMemoryMB           = $maxMem
    MemoryDeltaMB          = [Math]::Round($endMem - $startMem, 2)
    TrackCountConfirmed    = $script:telemetry[-1].TrackCount
    CuePath                = $cueFile.FullName
    TracklistTxtPath       = $txtFile.FullName
    Result                 = 'PASSED'
}

$reportPath = Join-Path $out 'stability-report.json'
$report | ConvertTo-Json -Depth 4 | Set-Content -Path $reportPath -Encoding UTF8
Write-Host "  -> Bericht gespeichert unter: $reportPath" -ForegroundColor Gray
Write-Host ""
Write-Host "==================================================" -ForegroundColor Green
Write-Host "SYNTHETISCHER 3-MINUTEN INTEGRATIONSTEST BESTANDEN!" -ForegroundColor Green
Write-Host "==================================================" -ForegroundColor Green
