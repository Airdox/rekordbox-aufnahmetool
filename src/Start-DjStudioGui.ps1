#requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$srcDir = $PSScriptRoot

Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase
Add-Type -AssemblyName System.Windows.Forms

# Compile C# Core Engine
$csFiles = Get-ChildItem -Path $srcDir -Filter *.cs -Recurse |
    Where-Object { $_.DirectoryName -notmatch 'Launcher' } |
    Select-Object -ExpandProperty FullName
Add-Type -Path $csFiles

# Load MainWindow XAML
$xamlPath = Join-Path $srcDir 'UI\MainWindow.xaml'
$windowStream = [System.IO.File]::OpenRead($xamlPath)
$window = [System.Windows.Markup.XamlReader]::Load($windowStream)
$windowStream.Dispose()

# Create RecordingSession
$session = New-Object DjStudio.Core.Session.RecordingSession

# Find XAML Controls
$endpointCombo = $window.FindName("EndpointComboBox")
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

$script:chosenOutputDir = [System.IO.Path]::GetFullPath("./artifacts/recordings")
if (-not (Test-Path $script:chosenOutputDir)) {
    New-Item -ItemType Directory -Path $script:chosenOutputDir -Force | Out-Null
}

# Populate Audio Endpoints
$endpoints = [DjStudio.Core.Audio.WasapiCaptureEngine]::EnumerateEndpoints()
$endpointCombo.Items.Clear()
$selectedIdx = 0
$idx = 0
foreach ($ep in $endpoints) {
    if ($ep.Flow -ne 'Render') { continue }
    $item = New-Object System.Windows.Controls.ComboBoxItem
    $item.Content = "$($ep.Name) $(if ($ep.IsDefault) { '(Standard)' })".Trim()
    $item.Tag = $ep.Id
    [void]$endpointCombo.Items.Add($item)
    if ($ep.Name -match 'Synaptics') {
        $selectedIdx = $idx
    }
    $idx++
}
if ($endpointCombo.Items.Count -gt 0) {
    $endpointCombo.SelectedIndex = $selectedIdx
}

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

# Track Confirmation Event Handler
$session.Tracklist.add_OnTrackConfirmed({
    param($entry)
    $window.Dispatcher.Invoke([Action]{
        $obj = [PSCustomObject]@{
            Id = $entry.Id
            TimeString = [TimeSpan]::FromSeconds($entry.StartSeconds).ToString('mm\:ss')
            DeckString = "Deck $($entry.DeckNumber)"
            Title = $entry.Title
            Artist = $entry.Artist
            StatusString = if ($entry.IsConfident) { "Hörbar (80%)" } else { "Prüfen" }
        }
        $trackItems.Add($obj)
        $trackCountText.Text = "($($trackItems.Count) Tracks erkannt)"
    })
})

# Session Completed Event Handler
$session.add_SessionCompleted({
    param($src, $e)
    $window.Dispatcher.Invoke([Action]{
        $recordButton.IsEnabled = $true
        $pauseButton.IsEnabled = $false
        $stopButton.IsEnabled = $false
        $endpointCombo.IsEnabled = $true
        $formatCombo.IsEnabled = $true

        if ($e.Succeeded) {
            $statusMsgText.Text = "✔ Fertig! Gespeichert: $([System.IO.Path]::GetFileName($e.FinalAudioPath))"
            $audibilityText.Text = "FERTIG"
            $audibilityText.Foreground = [System.Windows.Media.Brushes]::Emerald
            [System.Windows.MessageBox]::Show("Aufnahme erfolgreich abgeschlossen und validiert!`n`nDatei: $($e.FinalAudioPath)`nDauer: $([TimeSpan]::FromSeconds($e.DurationSeconds).ToString('hh\:mm\:ss'))`nErkannte Tracks: $($e.TrackCount)", "Aufnahme beendet", [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Information)
        } else {
            $statusMsgText.Text = "❌ Fehler: $($e.ErrorMessage)"
            [System.Windows.MessageBox]::Show("Fehler beim Export: $($e.ErrorMessage)", "Exportfehler", [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Error)
        }
    })
})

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
        TargetFormat = $fmt
        Mp3Bitrate = $bitrate
        OutputDirectory = $script:chosenOutputDir
        OutputBaseName = "DJ_Set_$(Get-Date -Format 'yyyyMMdd_HHmmss')"
        PreserveSourceWav = $true
    }

    $started = $session.Start($selectedEndpoint, $script:chosenOutputDir, $options.OutputBaseName, $options)
    if (-not $started) {
        [System.Windows.MessageBox]::Show("Aufnahmestart fehlgeschlagen: $($session.LastError)", "Aufnahmefehler", [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Error)
        return
    }

    $recordButton.IsEnabled = $false
    $pauseButton.IsEnabled = $true
    $stopButton.IsEnabled = $true
    $endpointCombo.IsEnabled = $false
    $formatCombo.IsEnabled = $false

    $statusMsgText.Text = "● Aufnahme läuft · Synaptics Loopback & FLX4 aktiv"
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
    } else {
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

    [System.Threading.ThreadPool]::QueueUserWorkItem([System.Threading.WaitCallback]{
        $session.Stop()
    })
})

# Waveform history
$script:waveformHistory = New-Object System.Collections.Generic.List[double]

# 50ms (20Hz) UI Refresh Timer
$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(50)
$timer.Add_Tick({
    if ($session.IsRecording) {
        $timeText.Text = [TimeSpan]::FromSeconds($session.CurrentRecordingSeconds).ToString('hh\:mm\:ss')
    }

    # MIDI Fader updates
    $ch1 = $session.Midi.Channel1Normalized
    $ch2 = $session.Midi.Channel2Normalized
    $xf = $session.Midi.CrossfaderNormalized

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

    # Meters
    $lvl1 = if ($session.IsRecording) { [Math]::Max(-60.0, -25.0 + ($ch1 * 15.0) - (1.0 - $ch1) * 30.0) } else { -60.0 }
    $lvl2 = if ($session.IsRecording) { [Math]::Max(-60.0, -24.0 + ($ch2 * 15.0) - (1.0 - $ch2) * 30.0) } else { -60.0 }
    $meterLeftBar.Value = $lvl1
    $meterRightBar.Value = $lvl2
    $meterLeftText.Text = if ($lvl1 -le -59.0) { "-inf dB" } else { "$($lvl1.ToString('F1')) dB" }
    $meterRightText.Text = if ($lvl2 -le -59.0) { "-inf dB" } else { "$($lvl2.ToString('F1')) dB" }

    # Waveform canvas
    $norm = [Math]::Clamp(($lvl1 + 60.0) / 60.0, 0.05, 1.0)
    $script:waveformHistory.Add($norm)
    if ($script:waveformHistory.Count -gt 120) { $script:waveformHistory.RemoveAt(0) }

    $w = $waveformCanvas.ActualWidth
    $h = $waveformCanvas.ActualHeight
    if ($w -gt 0 -and $h -gt 0) {
        $waveformCanvas.Children.Clear()
        $bw = $w / 120.0
        for ($i = 0; $i -lt $script:waveformHistory.Count; $i++) {
            $barH = $script:waveformHistory[$i] * $h
            $rect = New-Object System.Windows.Shapes.Rectangle
            $rect.Width = [Math]::Max(1.0, $bw - 1.0)
            $rect.Height = $barH
            $rect.Fill = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromRgb(6, 182, 212))
            [System.Windows.Controls.Canvas]::SetLeft($rect, $i * $bw)
            [System.Windows.Controls.Canvas]::SetTop($rect, ($h - $barH) / 2.0)
            [void]$waveformCanvas.Children.Add($rect)
        }
    }

    $dropoutText.Text = "Dropouts: $($session.DroppedAudioPackets) | Puffer: $([int]($session.Audio.RingBuffer.Count * 100 / $session.Audio.RingBuffer.Capacity))%"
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
        [DjStudio.Core.Export.ExportPipeline]::WriteCueSheet($cueFile, "DJ_Set.wav", $session.Tracklist.ConfirmedTracks)
        [System.Windows.MessageBox]::Show("CUE-Sheet exportiert nach:`n$cueFile", "CUE Export", [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Information)
    })

    [void]$editorWin.ShowDialog()
}
$openEditorBtn.Add_Click({ Show-MiniEditor })
$exportTracklistBtn.Add_Click({ Show-MiniEditor })

# 1000ms Rekordbox Deck Metadata Reader
$metaTimer = New-Object System.Windows.Threading.DispatcherTimer
$metaTimer.Interval = [TimeSpan]::FromSeconds(1)
$metaTimer.Add_Tick({
    try {
        $hwnd = [DjStudio.Core.Common.NativeMethods]::FindWindow($null, "rekordbox")
        if ($hwnd -eq [IntPtr]::Zero -or -not [DjStudio.Core.Common.NativeMethods]::IsWindowVisible($hwnd)) { return }

        $root = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
        if (-not $root) { return }

        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
        $texts = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)

        $d1 = $null; $d2 = $null
        foreach ($t in $texts) {
            $r = $t.Current.BoundingRectangle
            if ($r.Height -ge 14 -and $r.Height -le 22 -and $r.Y -ge 280 -and $r.Y -le 330) {
                $name = $t.Current.Name
                if (-not [string]::IsNullOrWhiteSpace($name) -and $name -ne 'Not Loaded.') {
                    if ($r.X -lt 500 -and -not $d1) { $d1 = $name }
                    elseif ($r.X -ge 700 -and -not $d2) { $d2 = $name }
                }
            }
        }

        if ($d1) { $session.Tracklist.SetDeckMetadata(1, $d1, "") }
        if ($d2) { $session.Tracklist.SetDeckMetadata(2, $d2, "") }
    } catch {
        # Silent exception handling during window minimisation/redrawing
    }
})
$metaTimer.Start()

$window.Add_Closed({
    $timer.Stop()
    $metaTimer.Stop()
    $session.Dispose()
})

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "DJ RECORDING STUDIO · GUI GESTARTET" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

$app = [System.Windows.Application]::Current
if (-not $app) {
    $app = New-Object System.Windows.Application
}
$window.Show()
$window.Activate()
[void]$app.Run($window)
