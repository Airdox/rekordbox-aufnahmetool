#requires -Version 7.0
[CmdletBinding()]
param(
    [string] $OutputDirectory = './artifacts/recordings',
    [switch] $InitializeOnly
)

$ErrorActionPreference = 'Stop'
$srcDir = $PSScriptRoot

Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase
Add-Type -AssemblyName System.Windows.Forms

& (Join-Path $srcDir 'Import-DjStudioCore.ps1')

# Load MainWindow XAML
$xamlPath = Join-Path $srcDir 'UI\MainWindow.xaml'
$windowStream = [System.IO.File]::OpenRead($xamlPath)
$window = [System.Windows.Markup.XamlReader]::Load($windowStream)
$windowStream.Dispose()

# Create RecordingSession
$session = New-Object DjStudio.Core.Session.RecordingSession
$metadata = [DjStudio.Core.Tracklist.RekordboxMetadataPoller]::new()
$session.UpdateRekordboxDecks($null)

# Find XAML Controls
$endpointCombo = $window.FindName("EndpointComboBox")
$muteOutputBox = $window.FindName("MuteOutputCheckBox")
$formatCombo = $window.FindName("FormatComboBox")
$recordButton = $window.FindName("RecordButton")
$pauseButton = $window.FindName("PauseButton")
$stopButton = $window.FindName("StopButton")
$openFolderBtn = $window.FindName("OpenFolderButton")
$openEditorBtn = $window.FindName("OpenEditorButton")
$exportTracklistBtn = $window.FindName("ExportTracklistButton")
$timeText = $window.FindName("TimeTextBlock")
$diskText = $window.FindName("DiskSpaceTextBlock")
$meterLeftBar = $window.FindName("MeterLeftBar")
$meterRightBar = $window.FindName("MeterRightBar")
$meterLeftText = $window.FindName("MeterLeftText")
$meterRightText = $window.FindName("MeterRightText")
$ch1FaderBar = $window.FindName("Ch1FaderBar")
$ch2FaderBar = $window.FindName("Ch2FaderBar")
$crossfaderBar = $window.FindName("CrossfaderBar")
$ch1FaderText = $window.FindName("Ch1FaderText")
$ch2FaderText = $window.FindName("Ch2FaderText")
$crossfaderText = $window.FindName("CrossfaderText")
$audibilityText = $window.FindName("AudibilityStatusText")
$trackListView = $window.FindName("TrackListView")
$trackCountText = $window.FindName("TrackCountText")
$statusMsgText = $window.FindName("StatusMessageText")
$dropoutText = $window.FindName("DropoutText")
$waveformCanvas = $window.FindName("WaveformCanvas")

$script:chosenOutputDir = [System.IO.Path]::GetFullPath($OutputDirectory, $PWD.ProviderPath)
if (-not (Test-Path $script:chosenOutputDir)) {
    New-Item -ItemType Directory -Path $script:chosenOutputDir -Force | Out-Null
}

# Populate Audio Endpoints
$endpoints = [DjStudio.Core.Audio.WasapiCaptureEngine]::EnumerateEndpoints()
$endpointCombo.Items.Clear()
$selectedIdx = 0
$idx = 0
foreach ($ep in $endpoints) {
    $item = New-Object System.Windows.Controls.ComboBoxItem
    $flowLabel = if ($ep.Flow -eq 'Render') { 'Loopback' } else { 'Eingang' }
    $item.Content = "$($ep.Name) ($flowLabel)"
    $item.Tag = $ep
    $item.Background = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#27272A")
    $item.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#F4F4F5")
    [void]$endpointCombo.Items.Add($item)
    if ($ep.Flow -eq 'Render' -and $ep.Name -match 'Synaptics') {
        $selectedIdx = $idx
    }
    $idx++
}
if ($endpointCombo.Items.Count -gt 0) {
    $endpointCombo.SelectedIndex = $selectedIdx
}

# Live Audio Monitoring (Real Stereo Metering before & during recording)
function Start-LiveMonitoring {
    if (-not $session.IsRecording) {
        $selectedItem = $endpointCombo.SelectedItem
        if ($selectedItem) {
            $ep = $selectedItem.Tag
            [void]$session.StartMonitoring($ep.Id, ($ep.Flow -eq 'Capture'))
        }
    }
}

function Update-MuteOutput {
    if ($null -ne $script:mutedOutput) {
        try { $script:mutedOutput.Dispose() }
        catch { $statusMsgText.Text = "Windows-Stummschaltung prüfen: $($_.Exception.GetBaseException().Message)" }
        finally { $script:mutedOutput = $null }
    }
    $ep = $endpointCombo.SelectedItem.Tag
    $muteOutputBox.IsEnabled = $ep.Flow -eq 'Render' -and $ep.Name -notmatch 'FLX4'
    if ($muteOutputBox.IsEnabled -and $muteOutputBox.IsChecked) {
        try { $script:mutedOutput = [DjStudio.Core.Audio.WasapiCaptureEngine]::MuteLoopbackOutput($ep) }
        catch {
            $muteOutputBox.IsChecked = $false
            $statusMsgText.Text = "Stummschalten fehlgeschlagen: $($_.Exception.GetBaseException().Message)"
        }
    }
}

$script:mutedOutput = $null
$muteOutputBox.Add_Checked({ Update-MuteOutput })
$muteOutputBox.Add_Unchecked({ Update-MuteOutput })
$endpointCombo.Add_SelectionChanged({
        if (-not $session.IsRecording) {
            $muteOutputBox.IsChecked = $false
            Update-MuteOutput
            $session.StopMonitoring()
            Start-LiveMonitoring
        }
    })
Update-MuteOutput
Start-LiveMonitoring

# Tracklist Observable Collection
$trackItems = New-Object System.Collections.ObjectModel.ObservableCollection[object]
$trackListView.ItemsSource = $trackItems

# Update Disk Space
function Update-DiskDisplay {
    $disk = [DjStudio.Core.Storage.DiskSpaceMonitor]::Check($script:chosenOutputDir)
    $diskText.Text = "Frei: $($disk.FreeGigabytes.ToString('F1')) GiB ($($disk.FreePercentage.ToString('F0')) %) auf $([System.IO.Path]::GetPathRoot($script:chosenOutputDir))"
}
Update-DiskDisplay

# Open Folder Dialog
$openFolderBtn.Add_Click({
        $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
        $dialog.SelectedPath = $script:chosenOutputDir
        if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
            $script:chosenOutputDir = $dialog.SelectedPath
            Update-DiskDisplay
        }
    })

function Update-TracklistDisplay {
    $entries = $session.GetConfirmedTracks()
    for ($i = 0; $i -lt $entries.Count; $i++) {
        $entry = $entries[$i]
        $status = if ($entry.IsConfident) { 'Hörbar (80%)' } else { 'Prüfen' }
        if ($i -lt $trackItems.Count) {
            $row = $trackItems[$i]
            if ($row.Title -ceq $entry.Title -and $row.Artist -ceq $entry.Artist -and $row.StatusString -eq $status) {
                continue
            }
        }
        $row = [PSCustomObject]@{
            Id           = $entry.Id
            TimeString   = [TimeSpan]::FromSeconds($entry.StartSeconds).ToString('hh\:mm\:ss')
            DeckString   = "Deck $($entry.DeckNumber)"
            Title        = $entry.Title
            Artist       = $entry.Artist
            StatusString = $status
        }
        if ($i -lt $trackItems.Count) { $trackItems[$i] = $row } else { $trackItems.Add($row) }
    }
    $trackCountText.Text = "($($entries.Count) Tracks erkannt)"
}

$script:stopTask = $null
function Show-RecordingResult {
    param($result)

    Update-TracklistDisplay
    $recordButton.IsEnabled = $true
    $endpointCombo.IsEnabled = $true
    $formatCombo.IsEnabled = $true
    $selected = $endpointCombo.SelectedItem.Tag
    $muteOutputBox.IsEnabled = $selected.Flow -eq 'Render' -and $selected.Name -notmatch 'FLX4'
    $pauseButton.Content = '❚❚ PAUSE'
    Start-LiveMonitoring

    if ($result.Succeeded) {
        $statusMsgText.Text = "✔ Fertig! Gespeichert: $([System.IO.Path]::GetFileName($result.FinalAudioPath))"
        $audibilityText.Text = 'FERTIG'
        $audibilityText.Foreground = [System.Windows.Media.Brushes]::MediumSeaGreen
        $timeText.Text = [TimeSpan]::FromSeconds($result.DurationSeconds).ToString('hh\:mm\:ss')
    }
    else {
        $statusMsgText.Text = "❌ Fehler: $($result.ErrorMessage)"
        $audibilityText.Text = 'FEHLER'
        [void][System.Windows.MessageBox]::Show($window, $result.ErrorMessage, 'Aufnahmefehler', 'OK', 'Error')
    }
}

# Record Button Click
$recordButton.Add_Click({
        if ($session.IsRecording) { return }

        $selectedEndpoint = $null
        if ($endpointCombo.SelectedItem) {
            $selectedEndpoint = $endpointCombo.SelectedItem.Tag
        }

        $fmt = 'mp3'
        $bitrate = '192k'
        if ($formatCombo.SelectedItem) {
            $tag = $formatCombo.SelectedItem.Tag
            if ($tag -eq 'mp3_320') { $fmt = 'mp3'; $bitrate = '320k' }
            elseif ($tag -eq 'flac') { $fmt = 'flac' }
            elseif ($tag -eq 'wav') { $fmt = 'wav' }
        }

        $options = [DjStudio.Core.Export.ExportOptions]@{
            TargetFormat      = $fmt
            Mp3Bitrate        = $bitrate
            OutputDirectory   = $script:chosenOutputDir
            OutputBaseName    = "DJ_Set_$(Get-Date -Format 'yyyyMMdd_HHmmss')"
            PreserveSourceWav = $true
        }

        $started = $session.Start($selectedEndpoint.Id, $script:chosenOutputDir, $options.OutputBaseName,
            $options, ($selectedEndpoint.Flow -eq 'Capture'))
        if (-not $started) {
            $statusMsgText.Text = "Aufnahmestart fehlgeschlagen: $($session.LastError)"
            return
        }

        $trackItems.Clear()
        Update-TracklistDisplay
        $recordButton.IsEnabled = $false
        $pauseButton.IsEnabled = $true
        $stopButton.IsEnabled = $true
        $endpointCombo.IsEnabled = $false
        $formatCombo.IsEnabled = $false
        $muteOutputBox.IsEnabled = $false

        $statusMsgText.Text = "● Aufnahme läuft · $($endpointCombo.SelectedItem.Content)"
        $audibilityText.Text = "AUFNAHME"
        $audibilityText.Foreground = [System.Windows.Media.Brushes]::Red
    })

# Pause Button Click
$pauseButton.Add_Click({
        if (-not $session.IsRecording) { return }
        if ($session.IsPaused) {
            $session.Resume()
            $pauseButton.Content = "❚❚ PAUSE"
            $statusMsgText.Text = "● Aufnahme fortgesetzt"
        }
        else {
            $session.Pause()
            $pauseButton.Content = "▶ WEITER"
            $statusMsgText.Text = "❚❚ Aufnahme pausiert"
        }
    })

# Stop Button Click
$stopButton.Add_Click({
        if (-not $session.IsRecording) { return }
        $statusMsgText.Text = "■ Stoppe Aufnahme & kodiere Zielformat..."
        $recordButton.IsEnabled = $false
        $pauseButton.IsEnabled = $false
        $stopButton.IsEnabled = $false

        $script:stopTask = $session.StopAsync()
    })

# Waveform history (Dual-channel split stereo)
$script:waveformHistoryL = New-Object System.Collections.Generic.List[double]
$script:waveformHistoryR = New-Object System.Collections.Generic.List[double]

# 50ms (20Hz) UI Refresh Timer
$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(50)
$timer.Add_Tick({
        if ($null -ne $script:stopTask -and $script:stopTask.IsCompleted) {
            $completedTask = $script:stopTask
            $script:stopTask = $null
            try { $result = $completedTask.GetAwaiter().GetResult() }
            catch { $result = [DjStudio.Core.Session.SessionCompletedEventArgs]::new($_.Exception.GetBaseException().Message) }
            Show-RecordingResult $result
        }
        if ($session.IsRecording) {
            $timeText.Text = [TimeSpan]::FromSeconds($session.CurrentRecordingSeconds).ToString('hh\:mm\:ss')
        }

        # MIDI Fader updates
        $ch1 = $session.Channel1Fader
        $ch2 = $session.Channel2Fader
        $xf = $session.Crossfader

        $ch1FaderBar.Value = $ch1 * 100.0
        $ch1FaderText.Text = "$([Math]::Round($ch1 * 100)) %"

        $ch2FaderBar.Value = $ch2 * 100.0
        $ch2FaderText.Text = "$([Math]::Round($ch2 * 100)) %"

        $crossfaderBar.Value = $xf * 100.0
        $crossfaderText.Text = if ($xf -lt 0.40) { "Links (Deck 1)" } elseif ($xf -gt 0.60) { "Rechts (Deck 2)" } else { "Mitte" }

        # Audibility badge
        if ($session.IsRecording) {
            $d1 = $session.Tracklist.Deck1.State -eq [DjStudio.Core.Tracklist.DeckPlayState]::ActivePlaying
            $d2 = $session.Tracklist.Deck2.State -eq [DjStudio.Core.Tracklist.DeckPlayState]::ActivePlaying
            if ($d1 -and $d2) { $audibilityText.Text = "DECK 1 & 2 HÖRBAR" }
            elseif ($d1) { $audibilityText.Text = "DECK 1 HÖRBAR" }
            elseif ($d2) { $audibilityText.Text = "DECK 2 HÖRBAR" }
            else { $audibilityText.Text = "ÜBERGANG / DROPOUT" }
        }

        # Real Audio Stereo Meters (Left & Right Channels directly from WASAPI incoming audio stream)
        $peakL = $session.PeakLeftDbfs
        $peakR = $session.PeakRightDbfs

        $lvl1 = if ($peakL -gt -60.0) { $peakL } else { -60.0 }
        $lvl2 = if ($peakR -gt -60.0) { $peakR } else { -60.0 }

        $meterLeftBar.Value = $lvl1
        $meterRightBar.Value = $lvl2
        $meterLeftText.Text = if ($lvl1 -le -59.0) { "-inf dB" } else { "$($lvl1.ToString('F1')) dB" }
        $meterRightText.Text = if ($lvl2 -le -59.0) { "-inf dB" } else { "$($lvl2.ToString('F1')) dB" }

        # Dual-Channel Stereo Waveform Strip (Upper = Left Channel Cyan, Lower = Right Channel Emerald)
        $normL = [Math]::Clamp(($lvl1 + 60.0) / 60.0, 0.02, 1.0)
        $normR = [Math]::Clamp(($lvl2 + 60.0) / 60.0, 0.02, 1.0)

        $script:waveformHistoryL.Add($normL)
        $script:waveformHistoryR.Add($normR)
        if ($script:waveformHistoryL.Count -gt 120) {
            $script:waveformHistoryL.RemoveAt(0)
            $script:waveformHistoryR.RemoveAt(0)
        }

        $w = $waveformCanvas.ActualWidth
        $h = $waveformCanvas.ActualHeight
        if ($w -gt 0 -and $h -gt 0) {
            $waveformCanvas.Children.Clear()
            $bw = $w / 120.0
            $halfH = $h / 2.0

            # Center dividing baseline
            $centerLine = New-Object System.Windows.Shapes.Line
            $centerLine.X1 = 0; $centerLine.Y1 = $halfH
            $centerLine.X2 = $w; $centerLine.Y2 = $halfH
            $centerLine.Stroke = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromArgb(60, 255, 255, 255))
            $centerLine.StrokeThickness = 1
            [void]$waveformCanvas.Children.Add($centerLine)

            $brushL = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromRgb(6, 182, 212))   # Cyan (Left)
            $brushR = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromRgb(16, 185, 129))  # Emerald (Right)

            for ($i = 0; $i -lt $script:waveformHistoryL.Count; $i++) {
                $x = $i * $bw
                $barW = [Math]::Max(1.0, $bw - 1.0)

                # Left Channel: extends upwards from center baseline
                $barHL = $script:waveformHistoryL[$i] * ($halfH - 1.0)
                if ($barHL -gt 1.0) {
                    $rectL = New-Object System.Windows.Shapes.Rectangle
                    $rectL.Width = $barW
                    $rectL.Height = $barHL
                    $rectL.Fill = $brushL
                    [System.Windows.Controls.Canvas]::SetLeft($rectL, $x)
                    [System.Windows.Controls.Canvas]::SetTop($rectL, $halfH - $barHL)
                    [void]$waveformCanvas.Children.Add($rectL)
                }

                # Right Channel: extends downwards from center baseline
                $barHR = $script:waveformHistoryR[$i] * ($halfH - 1.0)
                if ($barHR -gt 1.0) {
                    $rectR = New-Object System.Windows.Shapes.Rectangle
                    $rectR.Width = $barW
                    $rectR.Height = $barHR
                    $rectR.Fill = $brushR
                    [System.Windows.Controls.Canvas]::SetLeft($rectR, $x)
                    [System.Windows.Controls.Canvas]::SetTop($rectR, $halfH)
                    [void]$waveformCanvas.Children.Add($rectR)
                }
            }
        }

        $bufPct = if ($session.Audio.RingBuffer.Capacity -gt 0) { [int]($session.Audio.RingBuffer.Count * 100 / $session.Audio.RingBuffer.Capacity) } else { 0 }
        $dropoutText.Text = "Dropouts: $($session.DroppedAudioPackets) | Puffer: $bufPct%"
    })
$timer.Start()

# Mini-Editor Launcher
function Show-MiniEditor {
    $editorXamlPath = Join-Path $srcDir 'UI\MiniEditorWindow.xaml'
    $editorStream = [System.IO.File]::OpenRead($editorXamlPath)
    $editorWin = [System.Windows.Markup.XamlReader]::Load($editorStream)
    $editorStream.Dispose()
    $editorWin.Owner = $window

    $grid = $editorWin.FindName("TracksDataGrid")
    $grid.ItemsSource = $session.Tracklist.ConfirmedTracks

    $editorWin.FindName("CloseButton").Add_Click({ $editorWin.Close() })
    $editorWin.FindName("ExportCueButton").Add_Click({
            $cueFile = [System.IO.Path]::Combine($script:chosenOutputDir, "Exported_Set.cue")
            [DjStudio.Core.Export.ExportPipeline]::WriteCueSheet($cueFile, "DJ_Set.wav", $session.GetConfirmedTracks())
            [System.Windows.MessageBox]::Show("CUE-Sheet exportiert nach:`n$cueFile", "CUE Export", [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Information)
        })

    [void]$editorWin.ShowDialog()
}
$openEditorBtn.Add_Click({ Show-MiniEditor })
$exportTracklistBtn.Add_Click({ Show-MiniEditor })

# Apply the latest Rekordbox snapshot on the UI thread.
$metaTimer = New-Object System.Windows.Threading.DispatcherTimer
$metaTimer.Interval = [TimeSpan]::FromMilliseconds(400)
$metaTimer.Add_Tick({
        $session.UpdateRekordboxDecks($metadata.ReadDecks())
        if ($session.IsRecording) { Update-TracklistDisplay }
    })
$metaTimer.Start()

$window.Add_Closing({
        param($sender, $args)
        if ($null -ne $script:stopTask) { $args.Cancel = $true }
    })
$window.Add_Closed({
        $timer.Stop()
        $metaTimer.Stop()
        $metadata.Dispose()
        try { $session.Dispose() }
        finally {
            if ($null -ne $script:mutedOutput) {
                $script:mutedOutput.Dispose()
                $script:mutedOutput = $null
            }
        }
    })

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "DJ RECORDING STUDIO · GUI GESTARTET" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

if ($InitializeOnly) { return }

$app = [System.Windows.Application]::Current
if (-not $app) {
    $app = New-Object System.Windows.Application
}
[void]$app.Run($window)
