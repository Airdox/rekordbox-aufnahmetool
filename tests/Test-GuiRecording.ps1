#requires -Version 7.0
[CmdletBinding()]
param(
    [string] $RenderDevice = 'Lautsprecher (Synaptics SmartAudio HD)',
    [switch] $Live,
    [switch] $MuteOutput
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$env:DJSTUDIO_AUTO_EXPORT = '1'
$out = Join-Path $root "artifacts/qa-gui/$([DateTime]::Now.ToString('yyyyMMdd-HHmmss-fff'))"
New-Item -ItemType Directory -Path $out -Force | Out-Null
. (Join-Path $root 'src/Start-DjStudioGui.ps1') -OutputDirectory $out -InitializeOnly

$selected = @($endpointCombo.Items | Where-Object { $_.Tag.Flow -eq 'Render' -and $_.Tag.Name -eq $RenderDevice })
if ($selected.Count -ne 1) { throw "Render-Endpunkt nicht eindeutig: $RenderDevice" }
$endpointCombo.SelectedItem = $selected[0]
$formatCombo.SelectedIndex = 3
$script:run = 0
$script:phase = 'start'
$script:clock = [Diagnostics.Stopwatch]::new()
$script:failure = $null
$script:renderTask = $null
$script:reportedTracks = 0
$runs = if ($Live) { 1 } else { 2 }
$minSeconds = if ($Live) { 36 } else { 32 }
$click = [System.Windows.Controls.Primitives.ButtonBase]::ClickEvent

if (!$Live) {
    Add-Type -Path (Join-Path $root 'prototypes/audio/WasapiProbe.cs')
    $metadata.Dispose()
    $metadata = [PSCustomObject]@{}
    $metadata | Add-Member ScriptMethod Dispose {}
    $metadata | Add-Member ScriptMethod ReadDecks {
        $second = $script:clock.Elapsed.TotalSeconds -ge 16
        return [DjStudio.Core.Tracklist.DeckMetadata[]] @(
            [DjStudio.Core.Tracklist.DeckMetadata]@{ DeckNumber = 1; Title = 'Deck A Test'; Artist = 'Interpret A'; IsPlaying = !$second; ChannelFader = 1; Crossfader = 0.5 }
            [DjStudio.Core.Tracklist.DeckMetadata]@{ DeckNumber = 2; Title = 'Deck B Test'; Artist = 'Interpret B'; IsPlaying = $second; ChannelFader = 1; Crossfader = 0.5 }
        )
    }
}

$driver = [System.Windows.Threading.DispatcherTimer]::new()
$driver.Interval = [TimeSpan]::FromMilliseconds(250)
$driver.Add_Tick({
    try {
        switch ($script:phase) {
            'start' {
                $script:run++
                $script:clock.Restart()
                $recordButton.RaiseEvent([System.Windows.RoutedEventArgs]::new($click, $recordButton))
                if (!$session.IsRecording -or !$stopButton.IsEnabled) { throw $statusMsgText.Text }
                if (!$Live) { $script:renderTask = [DjStudio.WasapiProbe]::PlayTestToneAsync($RenderDevice, 35) }
                Write-Host "REC $script:run aktiv. Ausgabeordner: $out"
                $script:phase = 'record'
            }
            'record' {
                if (!$window.IsVisible -or !$session.IsRecording) { throw 'Fenster oder Aufnahme vor STOP beendet.' }
                if ($script:renderTask -and $script:renderTask.IsFaulted) { throw $script:renderTask.Exception.GetBaseException() }
                $rows = @($trackListView.Items | ForEach-Object { $_ })
                if ($Live -and $rows.Count -gt $script:reportedTracks) {
                    Write-Host "Erkannt: $($rows[-1].DeckString) · $($rows[-1].Title)"
                    $script:reportedTracks = $rows.Count
                }
                if (($session.CurrentRecordingSeconds -lt $minSeconds -or ($Live -and $rows.Count -lt 2)) -and
                    $script:clock.Elapsed.TotalSeconds -lt 125) { break }
                if ($session.CurrentRecordingSeconds -lt 30) { throw "Zu wenig Audiodaten: $($session.CurrentRecordingSeconds) s" }
                if ($rows.Count -ne 2 -or $rows[0].DeckString -ne 'Deck 1' -or $rows[1].DeckString -ne 'Deck 2') {
                    throw "Trackliste vor STOP falsch: $($rows | ConvertTo-Json -Compress)"
                }
                if (!$Live -and ($rows[0].Title -ne 'Deck A Test' -or $rows[0].Artist -ne 'Interpret A' -or
                               $rows[1].Title -ne 'Deck B Test' -or $rows[1].Artist -ne 'Interpret B')) {
                    throw 'Titel oder Interpret in der Trackliste stimmen nicht.'
                }
                $rows | ConvertTo-Json -Compress | Write-Host
                Write-Host "STOP bei $($session.CurrentRecordingSeconds) s, Drops: $($session.DroppedAudioPackets)"
                $stopButton.RaiseEvent([System.Windows.RoutedEventArgs]::new($click, $stopButton))
                $script:phase = 'export'
            }
            'export' {
                if (!$recordButton.IsEnabled -or ($script:renderTask -and !$script:renderTask.IsCompleted)) { break }
                if ($script:renderTask) { $script:renderTask.GetAwaiter().GetResult() }
                if (!$window.IsVisible -or $statusMsgText.Text -notmatch 'Gespeichert:') { throw $statusMsgText.Text }
                $wav = Get-ChildItem -LiteralPath $out -Filter '*.wav' -Recurse | Where-Object Name -NotLike '*_temp.wav' |
                    Sort-Object LastWriteTime | Select-Object -Last 1
                $info = & ffprobe -v error -select_streams a:0 -show_entries stream=duration,channels -of json $wav.FullName | ConvertFrom-Json
                if ($LASTEXITCODE -or $info.streams[0].channels -ne 2 -or [double]$info.streams[0].duration -lt 30) {
                    throw 'Exportdauer oder Kanäle stimmen nicht.'
                }
                & ffmpeg -v error -xerror -i $wav.FullName -f null NUL
                if ($LASTEXITCODE) { throw "Dekodierung fehlgeschlagen: $($wav.Name)" }
                $samples = if ($Live) {
                    $cue = Get-ChildItem -LiteralPath $out -Filter '*.cue' -Recurse | Sort-Object LastWriteTime | Select-Object -Last 1
                    foreach ($line in Get-Content -LiteralPath $cue.FullName) {
                        if ($line -match 'INDEX 01 (\d+):(\d+):\d+') { [int]$Matches[1] * 60 + [int]$Matches[2] + 4 }
                    }
                } else { 1, 15, 29 }
                foreach ($second in $samples) {
                    $levels = & ffmpeg -hide_banner -nostats -ss $second -i $wav.FullName -t 1 -af volumedetect -f null NUL 2>&1 | Out-String
                    if ($LASTEXITCODE -or $levels -notmatch 'max_volume:\s+(-?\d+\.\d+) dB' -or [double]$Matches[1] -lt -55) {
                        throw "Kein Nutzsignal bei Sekunde $second in $($wav.Name)."
                    }
                }
                Write-Host "PASS Lauf $script:run · $($info.streams[0].duration) s Stereo · Signal bei $($samples -join ', ') s · $($wav.FullName)"
                if ($script:run -ge $runs) { $driver.Stop(); $window.Close() }
                else { $script:phase = 'start' }
            }
        }
    }
    catch {
        $script:failure = $_
        $driver.Stop()
        $window.Close()
    }
})

if ($MuteOutput) {
    $muteOutputBox.IsChecked = $true
    if ($null -eq $script:mutedOutput) { throw 'Stummschaltung des gewählten Windows-Ausgangs ist fehlgeschlagen.' }
}
$driver.Start()
[void][System.Windows.Application]::new().Run($window)
if ($script:failure) { throw $script:failure }
