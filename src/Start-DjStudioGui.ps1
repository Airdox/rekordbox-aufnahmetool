#requires -Version 7.0
[CmdletBinding()]
param(
    [string] $OutputDirectory = './artifacts/recordings',
    [switch] $InitializeOnly
)

$ErrorActionPreference = 'Stop'
$srcDir = $PSScriptRoot
$isOutputDirExplicit = $PSBoundParameters.ContainsKey('OutputDirectory')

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
$limiterCheckBox = $window.FindName("LimiterCheckBox")
$limiterStatusBadge = $window.FindName("LimiterStatusBadge")
$limiterStatusText = $window.FindName("LimiterStatusText")
$recordButton = $window.FindName("RecordButton")
$pauseButton = $window.FindName("PauseButton")
$stopButton = $window.FindName("StopButton")
$reExportBtn = $window.FindName("ReExportButton")
$openFolderBtn = $window.FindName("OpenFolderButton")
$openEditorBtn = $window.FindName("OpenEditorButton")
$exportTracklistBtn = $window.FindName("ExportTracklistButton")
$timeText = $window.FindName("TimeTextBlock")
$diskText = $window.FindName("DiskSpaceTextBlock")
$meterLeftBar = $window.FindName("MeterLeftBar")
$meterRightBar = $window.FindName("MeterRightBar")
$meterLeftText = $window.FindName("MeterLeftText")
$meterRightText = $window.FindName("MeterRightText")
$peakDbfsText = $window.FindName("PeakDbfsText")
$clippingIndicator = $window.FindName("ClippingIndicator")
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
$timeRulerCanvas = $window.FindName("TimeRulerCanvas")
$waveformCanvas = $window.FindName("WaveformCanvas")
$zoom15sBtn = $window.FindName("Zoom15sButton")
$zoom30sBtn = $window.FindName("Zoom30sButton")
$zoom60sBtn = $window.FindName("Zoom60sButton")
$zoom3mBtn  = $window.FindName("Zoom3mButton")
$zoomAllBtn = $window.FindName("ZoomAllButton")

function Fit-WindowToWorkArea {
    param([System.Windows.Window] $win)
    if ($null -eq $win) { return }

    $workArea = [System.Windows.SystemParameters]::WorkArea
    $maxMinW = [Math]::Max(0.0, $workArea.Width - 16.0)
    $maxMinH = [Math]::Max(0.0, $workArea.Height - 16.0)
    if ($win.MinWidth -gt $maxMinW) { $win.MinWidth = $maxMinW }
    if ($win.MinHeight -gt $maxMinH) { $win.MinHeight = $maxMinH }

    $maxW = [Math]::Max(0.0, $workArea.Width - 24.0)
    $maxH = [Math]::Max(0.0, $workArea.Height - 24.0)
    if (-not [double]::IsNaN($win.Width) -and $win.Width -gt $maxW) {
        if ($win.MinWidth -gt $maxW) { $win.MinWidth = $maxW }
        $win.Width = $maxW
    }
    if (-not [double]::IsNaN($win.Height) -and $win.Height -gt $maxH) {
        if ($win.MinHeight -gt $maxH) { $win.MinHeight = $maxH }
        $win.Height = $maxH
    }

    $win.WindowStartupLocation = [System.Windows.WindowStartupLocation]::Manual
    $w = if (-not [double]::IsNaN($win.Width) -and $win.Width -gt 0) { $win.Width } elseif ($win.ActualWidth -gt 0) { $win.ActualWidth } else { 800.0 }
    $h = if (-not [double]::IsNaN($win.Height) -and $win.Height -gt 0) { $win.Height } elseif ($win.ActualHeight -gt 0) { $win.ActualHeight } else { 600.0 }

    $left = $workArea.Left + (($workArea.Width - $w) / 2.0)
    $top  = $workArea.Top + (($workArea.Height - $h) / 2.0)
    $maxLeft = $workArea.Right - $w
    $maxTop  = $workArea.Bottom - $h

    if ($left -gt $maxLeft) { $left = $maxLeft }
    if ($top  -gt $maxTop)  { $top  = $maxTop }
    if ($left -lt $workArea.Left) { $left = $workArea.Left }
    if ($top  -lt $workArea.Top)  { $top  = $workArea.Top }

    $win.Left = $left
    $win.Top  = $top
}

function New-FrozenBrush {
    param([byte]$a, [byte]$r, [byte]$g, [byte]$b)
    $brush = [System.Windows.Media.SolidColorBrush]::new([System.Windows.Media.Color]::FromArgb($a, $r, $g, $b))
    $brush.Freeze()
    return $brush
}

# Cached frozen brushes and font family (zero per-tick allocations)
$script:brushComboBg        = New-FrozenBrush 255 39  39  42   # #27272A
$script:brushComboFg        = New-FrozenBrush 255 244 244 245  # #F4F4F5
$script:brushZoomActiveBg   = New-FrozenBrush 255 14  116 144  # #0E7490
$script:brushZoomActiveFg   = New-FrozenBrush 255 255 255 255  # #FFFFFF
$script:brushZoomNormalBg   = New-FrozenBrush 255 39  39  42   # #27272A
$script:brushZoomNormalFg   = New-FrozenBrush 255 228 228 231  # #E4E4E7
$script:brushRulerTick      = New-FrozenBrush 120 161 161 170
$script:brushRulerText      = New-FrozenBrush 255 161 161 170
$script:rulerFontFamily     = [System.Windows.Media.FontFamily]::new("Consolas, Segoe UI")
$script:brushGridCeil       = New-FrozenBrush 140 239 68  68
$script:brushGrid3dB        = New-FrozenBrush 60  245 158 11
$script:brushGrid6dB        = New-FrozenBrush 60  59  130 246
$script:brushGridCenter     = New-FrozenBrush 100 255 255 255
$script:brushWavePeakL      = New-FrozenBrush 180 8   145 178  # #0891B2 alpha 180
$script:brushWaveRmsL       = New-FrozenBrush 255 34  211 238  # #22D3EE
$script:brushWavePeakR      = New-FrozenBrush 180 5   150 105  # #059669 alpha 180
$script:brushWaveRmsR       = New-FrozenBrush 255 52  211 153  # #34D399
$script:brushWaveClip       = New-FrozenBrush 255 239 68  68   # #EF4444
$script:brushLimOffBg       = New-FrozenBrush 255 27  27  31   # #1B1B1F
$script:brushLimOffBorder   = New-FrozenBrush 255 39  39  42   # #27272A
$script:brushLimOffText     = New-FrozenBrush 255 156 163 175  # #9CA3AF
$script:brushLimGrBg        = New-FrozenBrush 255 120 53  15   # #78350F
$script:brushLimGrBorder    = New-FrozenBrush 255 245 158 11   # #F59E0B
$script:brushLimGrText      = New-FrozenBrush 255 253 230 138  # #FDE68A
$script:brushLimActBg       = New-FrozenBrush 255 30  41  59   # #1E293B
$script:brushLimActBorder   = New-FrozenBrush 255 14  116 144  # #0E7490
$script:brushLimActText     = New-FrozenBrush 255 56  189 248  # #38BDF8

# ----------------------------------------------------
# Settings Persistence (%APPDATA%\DJRecordingStudio\settings.json) - Prio 6
# ----------------------------------------------------
$settingsDir = Join-Path $env:APPDATA "DJRecordingStudio"
$settingsPath = Join-Path $settingsDir "settings.json"

function Load-AppSettings {
    $fallbackDir = [System.IO.Path]::GetFullPath($OutputDirectory, $PWD.ProviderPath)
    $settings = [PSCustomObject]@{
        OutputDirectory = $fallbackDir
        DefaultFormat   = "mp3_320"
        DefaultArtist   = "DJ"
        DefaultGenre    = "Electronic"
        DefaultAlbum    = "Live Mixes"
        MuteOutput      = $false
        LimiterEnabled  = $true
    }

    if (Test-Path $settingsPath) {
        try {
            $json = Get-Content $settingsPath -Raw | ConvertFrom-Json
            if ($json.OutputDirectory -and -not $isOutputDirExplicit) {
                $savedPath = $json.OutputDirectory
                $driveRoot = [System.IO.Path]::GetPathRoot($savedPath)
                if ([System.IO.Directory]::Exists($driveRoot)) {
                    $settings.OutputDirectory = $savedPath
                }
                else {
                    # Saved drive is disconnected: friendly notice, offer re-selection
                    if (-not $InitializeOnly -and $env:DJSTUDIO_AUTO_EXPORT -ne '1') {
                        $res = [System.Windows.MessageBox]::Show(
                            $window,
                            "Das zuvor gespeicherte Zielverzeichnis '$savedPath' ist derzeit nicht verfügbar (z. B. externes Laufwerk getrennt).`n`nMöchten Sie jetzt ein anderes Zielverzeichnis auswählen?",
                            "Zielverzeichnis nicht verfügbar",
                            [System.Windows.MessageBoxButton]::YesNo,
                            [System.Windows.MessageBoxImage]::Warning
                        )
                        if ($res -eq [System.Windows.MessageBoxResult]::Yes) {
                            $fbd = New-Object System.Windows.Forms.FolderBrowserDialog
                            $fbd.Description = "Wählen Sie ein alternatives Aufnahmeverzeichnis"
                            if ($fbd.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
                                $settings.OutputDirectory = $fbd.SelectedPath
                            }
                        }
                    }
                }
            }
            if ($json.DefaultFormat) { $settings.DefaultFormat = $json.DefaultFormat }
            if ($json.DefaultArtist) { $settings.DefaultArtist = $json.DefaultArtist }
            if ($json.DefaultGenre) { $settings.DefaultGenre = $json.DefaultGenre }
            if ($json.DefaultAlbum) { $settings.DefaultAlbum = $json.DefaultAlbum }
            if ($null -ne $json.MuteOutput) { $settings.MuteOutput = [bool]$json.MuteOutput }
            if ($null -ne $json.LimiterEnabled) { $settings.LimiterEnabled = [bool]$json.LimiterEnabled }
        }
        catch {
            # Ignore load exceptions and proceed with defaults
        }
    }
    return $settings
}

function Save-AppSettings {
    param($settingsObj)
    try {
        if (-not (Test-Path $settingsDir)) {
            New-Item -ItemType Directory -Path $settingsDir -Force | Out-Null
        }
        $settingsObj | ConvertTo-Json -Depth 4 | Set-Content -Path $settingsPath -Encoding UTF8
    }
    catch {
        # Best effort persistence
    }
}

$script:appSettings = Load-AppSettings
$script:chosenOutputDir = $script:appSettings.OutputDirectory
if (-not (Test-Path $script:chosenOutputDir)) {
    try { New-Item -ItemType Directory -Path $script:chosenOutputDir -Force | Out-Null } catch { }
}

# Apply saved format selection
if ($script:appSettings.DefaultFormat) {
    foreach ($item in $formatCombo.Items) {
        if ($item.Tag -eq $script:appSettings.DefaultFormat) {
            $formatCombo.SelectedItem = $item
            break
        }
    }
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
    $item.Background = $script:brushComboBg
    $item.Foreground = $script:brushComboFg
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
    $ep = if ($endpointCombo.SelectedItem) { $endpointCombo.SelectedItem.Tag } else { $null }
    $muteOutputBox.IsEnabled = $null -ne $ep -and $ep.Flow -eq 'Render' -and $ep.Name -notmatch 'FLX4'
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

$script:lastLimiterStateKey = ''
function Update-LimiterStatusBadge {
    if (-not $limiterStatusBadge -or -not $limiterStatusText) { return }

    if (-not $session.LimiterEnabled) {
        if ($script:lastLimiterStateKey -ne 'off') {
            $script:lastLimiterStateKey = 'off'
            $limiterStatusText.Text = "LIMITER: AUS"
            $limiterStatusBadge.Background = $script:brushLimOffBg
            $limiterStatusBadge.BorderBrush = $script:brushLimOffBorder
            $limiterStatusText.Foreground = $script:brushLimOffText
        }
    }
    elseif ($session.IsLimiting -and $session.LimiterGainReductionDb -ge 0.1) {
        $grStr = $session.LimiterGainReductionDb.ToString('F1')
        $key = "gr:$grStr"
        if ($script:lastLimiterStateKey -ne $key) {
            $script:lastLimiterStateKey = $key
            $limiterStatusText.Text = "LIMITER: -$grStr dB GR"
            $limiterStatusBadge.Background = $script:brushLimGrBg
            $limiterStatusBadge.BorderBrush = $script:brushLimGrBorder
            $limiterStatusText.Foreground = $script:brushLimGrText
        }
    }
    else {
        if ($script:lastLimiterStateKey -ne 'active') {
            $script:lastLimiterStateKey = 'active'
            $limiterStatusText.Text = "LIMITER: AKTIV (-1.0 dBTP)"
            $limiterStatusBadge.Background = $script:brushLimActBg
            $limiterStatusBadge.BorderBrush = $script:brushLimActBorder
            $limiterStatusText.Foreground = $script:brushLimActText
        }
    }
}

if ($limiterCheckBox) {
    $limiterCheckBox.IsChecked = [bool]$script:appSettings.LimiterEnabled
    $session.LimiterEnabled = [bool]$limiterCheckBox.IsChecked
    $onLimiterToggled = {
        $enabled = [bool]$limiterCheckBox.IsChecked
        $session.LimiterEnabled = $enabled
        $script:appSettings.LimiterEnabled = $enabled
        Save-AppSettings $script:appSettings
        Update-LimiterStatusBadge
    }
    $limiterCheckBox.Add_Checked($onLimiterToggled)
    $limiterCheckBox.Add_Unchecked($onLimiterToggled)
}
Update-LimiterStatusBadge

# ----------------------------------------------------
# Zoom Controls & Waveform State (Phase 7)
# ----------------------------------------------------
$script:currentZoomSeconds = 60.0
$script:lastFinalizedSession = $null

function Update-ZoomStyles {
    $zoomMap = @(
        @{ Btn = $zoom15sBtn; Sec = 15.0 },
        @{ Btn = $zoom30sBtn; Sec = 30.0 },
        @{ Btn = $zoom60sBtn; Sec = 60.0 },
        @{ Btn = $zoom3mBtn;  Sec = 180.0 },
        @{ Btn = $zoomAllBtn; Sec = 0.0 }
    )
    foreach ($entry in $zoomMap) {
        if ($entry.Btn) {
            if ($script:currentZoomSeconds -eq $entry.Sec) {
                $entry.Btn.Background = $script:brushZoomActiveBg
                $entry.Btn.Foreground = $script:brushZoomActiveFg
            }
            else {
                $entry.Btn.Background = $script:brushZoomNormalBg
                $entry.Btn.Foreground = $script:brushZoomNormalFg
            }
        }
    }
}

if ($zoom15sBtn) { $zoom15sBtn.Add_Click({ $script:currentZoomSeconds = 15.0; Update-ZoomStyles }) }
if ($zoom30sBtn) { $zoom30sBtn.Add_Click({ $script:currentZoomSeconds = 30.0; Update-ZoomStyles }) }
if ($zoom60sBtn) { $zoom60sBtn.Add_Click({ $script:currentZoomSeconds = 60.0; Update-ZoomStyles }) }
if ($zoom3mBtn)  { $zoom3mBtn.Add_Click({  $script:currentZoomSeconds = 180.0; Update-ZoomStyles }) }
if ($zoomAllBtn) { $zoomAllBtn.Add_Click({ $script:currentZoomSeconds = 0.0;   Update-ZoomStyles }) }

if ($reExportBtn) {
    $reExportBtn.Add_Click({
        if ($script:lastFinalizedSession -and (Test-Path $script:lastFinalizedSession.SourceWavPath)) {
            $exportOpts = Show-MetadataExportDialog $script:lastFinalizedSession
            if ($null -ne $exportOpts) {
                $statusMsgText.Text = "⏳ Exportiere Mix nach $($exportOpts.TargetFormat.ToUpper()) & erstelle Begleitdateien..."
                $script:stopTask = $session.ExportRecordingAsync($exportOpts)
            }
        }
    })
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
            $script:appSettings.OutputDirectory = $script:chosenOutputDir
            Save-AppSettings $script:appSettings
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
    $selected = if ($endpointCombo.SelectedItem) { $endpointCombo.SelectedItem.Tag } else { $null }
    $muteOutputBox.IsEnabled = $null -ne $selected -and $selected.Flow -eq 'Render' -and $selected.Name -notmatch 'FLX4'
    $pauseButton.Content = '❚❚ PAUSE'
    Start-LiveMonitoring

    if ($result.Succeeded) {
        $statusMsgText.Text = "✔ Fertig! Gespeichert: $([System.IO.Path]::GetFileName($result.FinalAudioPath))"
        $audibilityText.Text = 'FERTIG'
        $audibilityText.Foreground = [System.Windows.Media.Brushes]::MediumSeaGreen
        $timeText.Text = [TimeSpan]::FromSeconds($result.DurationSeconds).ToString('hh\:mm\:ss')
        if ($reExportBtn) { $reExportBtn.IsEnabled = $false }
    }
    else {
        $statusMsgText.Text = "❌ Fehler: $($result.ErrorMessage)"
        $audibilityText.Text = 'FEHLER'
        if ($reExportBtn -and $script:lastFinalizedSession) { $reExportBtn.IsEnabled = $true }
        [void][System.Windows.MessageBox]::Show($window, $result.ErrorMessage, 'Aufnahmefehler', 'OK', 'Error')
    }
}

# ----------------------------------------------------
# Metadata Dialog (Modeled after Rekordbox) - Prio 2
# ----------------------------------------------------
function Show-MetadataExportDialog {
    param(
        [DjStudio.Core.Session.RecordingFinalizedEventArgs] $finalized
    )

    $metaXamlPath = Join-Path $srcDir 'UI\MetadataDialog.xaml'
    $metaStream = [System.IO.File]::OpenRead($metaXamlPath)
    $dialog = [System.Windows.Markup.XamlReader]::Load($metaStream)
    $metaStream.Dispose()
    $dialog.Owner = $window

    # Controls
    $titleBox = $dialog.FindName("TitleTextBox")
    $artistBox = $dialog.FindName("ArtistTextBox")
    $albumBox = $dialog.FindName("AlbumTextBox")
    $genreBox = $dialog.FindName("GenreTextBox")
    $yearBox = $dialog.FindName("YearTextBox")
    $dateBox = $dialog.FindName("DateTextBox")
    $commentBox = $dialog.FindName("CommentTextBox")
    $filenameBox = $dialog.FindName("FilenameTextBox")
    $dialogFormatCombo = $dialog.FindName("DialogFormatComboBox")
    $outputDirBox = $dialog.FindName("OutputDirTextBox")
    $browseFolderBtn = $dialog.FindName("BrowseFolderButton")
    $summaryText = $dialog.FindName("SummaryTextBlock")
    $saveBtn = $dialog.FindName("SaveButton")
    $cancelBtn = $dialog.FindName("CancelButton")

    $now = Get-Date
    $titleBox.Text = "DJ Set $($now.ToString('yyyy-MM-dd HH:mm'))"
    $artistBox.Text = if ($script:appSettings.DefaultArtist) { $script:appSettings.DefaultArtist } else { "DJ" }
    $albumBox.Text = if ($script:appSettings.DefaultAlbum) { $script:appSettings.DefaultAlbum } else { "Live Mixes" }
    $genreBox.Text = if ($script:appSettings.DefaultGenre) { $script:appSettings.DefaultGenre } else { "Electronic" }
    $yearBox.Text = $now.ToString("yyyy")
    $dateBox.Text = $now.ToString("yyyy-MM-dd")
    $commentBox.Text = "Recorded with DJ Recording Studio"
    $outputDirBox.Text = $script:chosenOutputDir

    # Dynamic filename update
    $script:userManuallyEditedFilename = $false
    function Update-SuggestedFilename {
        if ($script:userManuallyEditedFilename) { return }
        $cleanArtist = ($artistBox.Text -replace '[\\/:*?"<>|]', '').Trim()
        $cleanTitle = ($titleBox.Text -replace '[\\/:*?"<>|]', '').Trim()
        $stamp = $now.ToString("yyyyMMdd_HHmmss")
        if ($cleanArtist -and $cleanTitle) {
            $filenameBox.Text = "${cleanArtist} - ${cleanTitle}_${stamp}"
        } elseif ($cleanTitle) {
            $filenameBox.Text = "${cleanTitle}_${stamp}"
        } else {
            $filenameBox.Text = "DJ_Set_${stamp}"
        }
    }
    Update-SuggestedFilename

    $titleBox.Add_TextChanged({ Update-SuggestedFilename })
    $artistBox.Add_TextChanged({ Update-SuggestedFilename })
    $filenameBox.Add_KeyDown({ $script:userManuallyEditedFilename = $true })

    # Match main window format selection
    if ($formatCombo.SelectedItem) {
        $currentTag = $formatCombo.SelectedItem.Tag
        foreach ($item in $dialogFormatCombo.Items) {
            if ($item.Tag -eq $currentTag) {
                $dialogFormatCombo.SelectedItem = $item
                break
            }
        }
    }

    $summaryText.Text = "Dauer: $([TimeSpan]::FromSeconds($finalized.DurationSeconds).ToString('hh\:mm\:ss')) · $($finalized.ConfirmedTracks.Count) Tracks erkannt · Temporäre WAV gesichert"

    $browseFolderBtn.Add_Click({
        $fbd = New-Object System.Windows.Forms.FolderBrowserDialog
        $fbd.SelectedPath = $outputDirBox.Text
        if ($fbd.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
            $outputDirBox.Text = $fbd.SelectedPath
        }
    })

    $script:dialogExportOptions = $null

    $saveBtn.Add_Click({
        $fmt = 'mp3'
        $bitrate = '320k'
        if ($dialogFormatCombo.SelectedItem) {
            $tag = $dialogFormatCombo.SelectedItem.Tag
            if ($tag -eq 'mp3_192') { $fmt = 'mp3'; $bitrate = '192k' }
            elseif ($tag -eq 'mp3_320') { $fmt = 'mp3'; $bitrate = '320k' }
            elseif ($tag -eq 'flac') { $fmt = 'flac' }
            elseif ($tag -eq 'wav') { $fmt = 'wav' }
        }

        $cleanBaseName = ($filenameBox.Text -replace '[\\/:*?"<>|]', '').Trim()
        if ([string]::IsNullOrWhiteSpace($cleanBaseName)) {
            $cleanBaseName = "DJ_Set_$($now.ToString('yyyyMMdd_HHmmss'))"
        }

        $targetDir = $outputDirBox.Text
        if (-not (Test-Path $targetDir)) {
            try { New-Item -ItemType Directory -Path $targetDir -Force | Out-Null } catch { }
        }

        # Update and persist user settings
        $script:chosenOutputDir = $targetDir
        $script:appSettings.OutputDirectory = $targetDir
        $script:appSettings.DefaultArtist = $artistBox.Text
        $script:appSettings.DefaultGenre = $genreBox.Text
        $script:appSettings.DefaultAlbum = $albumBox.Text
        $script:appSettings.DefaultFormat = $dialogFormatCombo.SelectedItem.Tag
        Save-AppSettings $script:appSettings
        Update-DiskDisplay

        $options = New-Object DjStudio.Core.Export.ExportOptions
        $options.TargetFormat      = $fmt
        $options.Mp3Bitrate        = $bitrate
        $options.OutputDirectory   = $targetDir
        $options.OutputBaseName    = $cleanBaseName
        $options.PreserveSourceWav = $false # ONE FINAL AUDIO FILE RULE!
        $options.Title             = $titleBox.Text
        $options.Artist            = $artistBox.Text
        $options.Album             = $albumBox.Text
        $options.Genre             = $genreBox.Text
        $options.Year              = $yearBox.Text
        $options.Date              = $dateBox.Text
        $options.Comment           = $commentBox.Text
        $options.Tracklist         = $finalized.ConfirmedTracks

        $script:dialogExportOptions = $options
        $dialog.Close()
    })

    $cancelBtn.Add_Click({
        $script:dialogExportOptions = $null
        $dialog.Close()
    })

    # Headless test runner mode: auto-save without blocking on modal dialog
    if ($script:AutoSaveOnStop -or $env:DJSTUDIO_AUTO_EXPORT -eq '1') {
        $saveBtn.RaiseEvent([System.Windows.RoutedEventArgs]::new([System.Windows.Controls.Button]::ClickEvent, $saveBtn))
        return $script:dialogExportOptions
    }

    Fit-WindowToWorkArea $dialog
    [void]$dialog.ShowDialog()
    return $script:dialogExportOptions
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

        $options = New-Object DjStudio.Core.Export.ExportOptions
        $options.TargetFormat      = $fmt
        $options.Mp3Bitrate        = $bitrate
        $options.OutputDirectory   = $script:chosenOutputDir
        $options.OutputBaseName    = "DJ_Set_$(Get-Date -Format 'yyyyMMdd_HHmmss')"
        $options.PreserveSourceWav = $false

        $started = $session.Start($selectedEndpoint.Id, $script:chosenOutputDir, $options.OutputBaseName,
            $options, ($selectedEndpoint.Flow -eq 'Capture'))
        if (-not $started) {
            $statusMsgText.Text = "Aufnahmestart fehlgeschlagen: $($session.LastError)"
            return
        }

        $trackItems.Clear()
        Update-TracklistDisplay
        $script:lastFinalizedSession = $null
        if ($reExportBtn) { $reExportBtn.IsEnabled = $false }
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

# Stop Button Click: Decouple Stop from Encoding & Show Metadata Dialog
$stopButton.Add_Click({
        if (-not $session.IsRecording) { return }
        $statusMsgText.Text = "■ Stoppe Aufnahme & sichere temporäre WAV-Audiodatei..."
        $recordButton.IsEnabled = $false
        $pauseButton.IsEnabled = $false
        $stopButton.IsEnabled = $false

        # Step 1: Finalize WAV capture safely on disk
        $finalized = $session.FinalizeRecording()
        $script:lastFinalizedSession = $finalized
        if ($reExportBtn) { $reExportBtn.IsEnabled = $true }
        Start-LiveMonitoring
        Update-TracklistDisplay

        if (-not $finalized.Succeeded) {
            $statusMsgText.Text = "❌ Aufnahme-Fehler: $($finalized.ErrorMessage)"
            $recordButton.IsEnabled = $true
            $endpointCombo.IsEnabled = $true
            $formatCombo.IsEnabled = $true
            return
        }

        # Step 2: Open metadata dialog modally
        $exportOpts = Show-MetadataExportDialog $finalized
        if ($null -ne $exportOpts) {
            # User clicked "Speichern & Exportieren"
            $statusMsgText.Text = "⏳ Exportiere Mix nach $($exportOpts.TargetFormat.ToUpper()) & erstelle Begleitdateien..."
            $script:stopTask = $session.ExportRecordingAsync($exportOpts)
        }
        else {
            # User clicked "Nur WAV behalten"
            $statusMsgText.Text = "✔ Unkomprimierte WAV gesichert: $([System.IO.Path]::GetFileName($finalized.SourceWavPath))"
            $audibilityText.Text = "WAV GESICHERT"
            $audibilityText.Foreground = [System.Windows.Media.Brushes]::MediumSeaGreen
            $recordButton.IsEnabled = $true
            $endpointCombo.IsEnabled = $true
            $formatCombo.IsEnabled = $true
            $selected = if ($endpointCombo.SelectedItem) { $endpointCombo.SelectedItem.Tag } else { $null }
            $muteOutputBox.IsEnabled = $null -ne $selected -and $selected.Flow -eq 'Render' -and $selected.Name -notmatch 'FLX4'
            $pauseButton.Content = '❚❚ PAUSE'
        }
    })

$script:clippingUntil = 0
$script:lastRulerW = -1.0
$script:lastRulerH = -1.0
$script:lastRulerZoom = -1.0
$script:lastRulerTotalSec = -1
$script:lastGridW = -1.0
$script:lastGridH = -1.0
$script:lastWaveSlices = -1
$script:lastWaveW = -1.0
$script:lastWaveH = -1.0
$script:lastWaveZoom = -1.0
$script:waveformBuckets = $null
$script:ptsPeakL = [System.Collections.Generic.List[System.Windows.Point]]::new(800)
$script:ptsPeakR = [System.Collections.Generic.List[System.Windows.Point]]::new(800)
$script:ptsRmsL  = [System.Collections.Generic.List[System.Windows.Point]]::new(800)
$script:ptsRmsR  = [System.Collections.Generic.List[System.Windows.Point]]::new(800)

if ($waveformCanvas) {
    $script:waveCeilTop    = New-Object System.Windows.Shapes.Line
    $script:waveCeilBottom = New-Object System.Windows.Shapes.Line
    $script:waveLine3L     = New-Object System.Windows.Shapes.Line
    $script:waveLine3R     = New-Object System.Windows.Shapes.Line
    $script:waveLine6L     = New-Object System.Windows.Shapes.Line
    $script:waveLine6R     = New-Object System.Windows.Shapes.Line
    $script:waveCenterLine = New-Object System.Windows.Shapes.Line

    $script:waveCeilTop.Stroke    = $script:brushGridCeil
    $script:waveCeilBottom.Stroke = $script:brushGridCeil
    $script:waveLine3L.Stroke     = $script:brushGrid3dB
    $script:waveLine3R.Stroke     = $script:brushGrid3dB
    $script:waveLine6L.Stroke     = $script:brushGrid6dB
    $script:waveLine6R.Stroke     = $script:brushGrid6dB
    $script:waveCenterLine.Stroke = $script:brushGridCenter

    foreach ($ln in @($script:waveCeilTop, $script:waveCeilBottom, $script:waveLine3L, $script:waveLine3R, $script:waveLine6L, $script:waveLine6R, $script:waveCenterLine)) {
        $ln.StrokeThickness = 1
        [void]$waveformCanvas.Children.Add($ln)
    }

    $script:wavePathPeakL = New-Object System.Windows.Shapes.Path
    $script:wavePathPeakL.Fill = $script:brushWavePeakL
    $script:wavePathPeakR = New-Object System.Windows.Shapes.Path
    $script:wavePathPeakR.Fill = $script:brushWavePeakR
    $script:wavePathRmsL  = New-Object System.Windows.Shapes.Path
    $script:wavePathRmsL.Fill = $script:brushWaveRmsL
    $script:wavePathRmsR  = New-Object System.Windows.Shapes.Path
    $script:wavePathRmsR.Fill = $script:brushWaveRmsR
    $script:wavePathClip  = New-Object System.Windows.Shapes.Path
    $script:wavePathClip.Fill = $script:brushWaveClip

    [void]$waveformCanvas.Children.Add($script:wavePathPeakL)
    [void]$waveformCanvas.Children.Add($script:wavePathPeakR)
    [void]$waveformCanvas.Children.Add($script:wavePathRmsL)
    [void]$waveformCanvas.Children.Add($script:wavePathRmsR)
    [void]$waveformCanvas.Children.Add($script:wavePathClip)
}

function New-WaveformLayerGeometry {
    param(
        [System.Collections.Generic.List[System.Windows.Point]] $points,
        [double] $halfH,
        [double] $endX
    )
    $geo = [System.Windows.Media.StreamGeometry]::new()
    $geo.FillRule = [System.Windows.Media.FillRule]::Nonzero
    $ctx = $geo.Open()
    try {
        $ctx.BeginFigure([System.Windows.Point]::new(0.0, $halfH), $true, $true)
        $ctx.PolyLineTo($points, $false, $false)
        $ctx.LineTo([System.Windows.Point]::new($endX, $halfH), $false, $false)
    }
    finally {
        $ctx.Close()
    }
    $geo.Freeze()
    return $geo
}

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

        if ($window.WindowState -eq [System.Windows.WindowState]::Minimized) {
            return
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

        # Real Audio Stereo Meters & True Peak / Clipping Detection (ITU-R BS.1770)
        $peakL = $session.PeakLeftDbfs
        $peakR = $session.PeakRightDbfs
        $tpL   = $session.TruePeakLeftDbfs
        $tpR   = $session.TruePeakRightDbfs

        $lvl1 = if ($peakL -gt -60.0) { $peakL } else { -60.0 }
        $lvl2 = if ($peakR -gt -60.0) { $peakR } else { -60.0 }

        $meterLeftBar.Value = $lvl1
        $meterRightBar.Value = $lvl2
        $meterLeftText.Text = if ($lvl1 -le -59.0) { "-inf dB" } else { "$($lvl1.ToString('F1')) dB" }
        $meterRightText.Text = if ($lvl2 -le -59.0) { "-inf dB" } else { "$($lvl2.ToString('F1')) dB" }

        # True Peak (4x Oversampled Inter-Sample Peak) dBFS Readout
        if ($peakDbfsText) {
            $t1 = if ($tpL -le -59.0) { "-inf" } else { $tpL.ToString("F1") }
            $t2 = if ($tpR -le -59.0) { "-inf" } else { $tpR.ToString("F1") }
            $peakDbfsText.Text = "L: $t1 dBFS  |  R: $t2 dBFS"
        }

        # Live True-Peak Limiter Status Badge
        Update-LimiterStatusBadge

        # Clipping Detection with 2-second latch
        $isClippingNow = $session.IsClipping -or ($session.PeakLeft -ge 0.999) -or ($session.PeakRight -ge 0.999) -or ($session.TruePeakLeft -ge 1.0) -or ($session.TruePeakRight -ge 1.0)
        if ($isClippingNow) {
            $script:clippingUntil = [System.Environment]::TickCount64 + 2000
        }
        if ($clippingIndicator) {
            if ([System.Environment]::TickCount64 -lt $script:clippingUntil) {
                $clippingIndicator.Visibility = [System.Windows.Visibility]::Visible
            }
            else {
                $clippingIndicator.Visibility = [System.Windows.Visibility]::Hidden
            }
        }

        # 1. Render Time-Ruler (TimeRulerCanvas) - cached unless width, height, zoom or (in 'Alles' mode) rounded totalSec changed
        if ($timeRulerCanvas) {
            $rw = $timeRulerCanvas.ActualWidth
            $rh = $timeRulerCanvas.ActualHeight
            if ($rw -gt 20 -and $rh -gt 10) {
                $totalSec = $session.WaveformHistory.TotalDurationSeconds
                $roundedTotal = if ($script:currentZoomSeconds -eq 0) { [int][Math]::Round($totalSec) } else { 0 }

                if ($rw -ne $script:lastRulerW -or $rh -ne $script:lastRulerH -or $script:currentZoomSeconds -ne $script:lastRulerZoom -or $roundedTotal -ne $script:lastRulerTotalSec) {
                    $script:lastRulerW = $rw
                    $script:lastRulerH = $rh
                    $script:lastRulerZoom = $script:currentZoomSeconds
                    $script:lastRulerTotalSec = $roundedTotal

                    $timeRulerCanvas.Children.Clear()
                    $winSec = if ($script:currentZoomSeconds -gt 0) { $script:currentZoomSeconds } else { [Math]::Max(10.0, $totalSec) }
                    $tickStep = if ($winSec -le 20) { 5.0 } elseif ($winSec -le 45) { 10.0 } elseif ($winSec -le 90) { 15.0 } elseif ($winSec -le 240) { 30.0 } else { 60.0 }

                    $t = 0.0
                    while ($t -le ($winSec + 0.001)) {
                        $x = ($t / $winSec) * $rw
                        $lx = [Math]::Min($rw - 0.5, [Math]::Max(0.5, $x))

                        $line = New-Object System.Windows.Shapes.Line
                        $line.X1 = $lx; $line.Y1 = $rh - 6; $line.X2 = $lx; $line.Y2 = $rh
                        $line.Stroke = $script:brushRulerTick
                        $line.StrokeThickness = 1
                        [void]$timeRulerCanvas.Children.Add($line)

                        $tb = New-Object System.Windows.Controls.TextBlock
                        $tb.FontSize = 9
                        $tb.Foreground = $script:brushRulerText
                        $tb.FontFamily = $script:rulerFontFamily
                        if ($script:currentZoomSeconds -gt 0) {
                            $offset = $winSec - $t
                            $tb.Text = if ($offset -le 0.5) { "JETZT" } else { "-$([int]$offset)s" }
                        }
                        else {
                            $ts = [TimeSpan]::FromSeconds($t)
                            $tb.Text = if ($ts.TotalHours -ge 1) { $ts.ToString('hh\:mm\:ss') } else { $ts.ToString('mm\:ss') }
                        }
                        $labelX = [Math]::Min($rw - 36.0, [Math]::Max(2.0, $x - 14.0))
                        [System.Windows.Controls.Canvas]::SetLeft($tb, $labelX)
                        [System.Windows.Controls.Canvas]::SetTop($tb, 1)
                        [void]$timeRulerCanvas.Children.Add($tb)

                        $t += $tickStep
                    }
                }
            }
        }

        # 2. Render High-Resolution Waveform (WaveformCanvas) - 5 persistent Paths + frozen StreamGeometry
        if ($waveformCanvas) {
            $w = $waveformCanvas.ActualWidth
            $h = $waveformCanvas.ActualHeight
            if ($w -gt 20 -and $h -gt 20) {
                $halfH = $h / 2.0
                $maxAmpH = $halfH - 1.0

                # Update static background grid lines ONLY when w or h changes
                if ($w -ne $script:lastGridW -or $h -ne $script:lastGridH) {
                    $script:lastGridW = $w
                    $script:lastGridH = $h

                    $script:waveCeilTop.X1 = 0; $script:waveCeilTop.Y1 = 0.5; $script:waveCeilTop.X2 = $w; $script:waveCeilTop.Y2 = 0.5
                    $script:waveCeilBottom.X1 = 0; $script:waveCeilBottom.Y1 = $h - 0.5; $script:waveCeilBottom.X2 = $w; $script:waveCeilBottom.Y2 = $h - 0.5

                    $g3 = $maxAmpH * (57.0 / 60.0)
                    $script:waveLine3L.X1 = 0; $script:waveLine3L.Y1 = $halfH - $g3; $script:waveLine3L.X2 = $w; $script:waveLine3L.Y2 = $halfH - $g3
                    $script:waveLine3R.X1 = 0; $script:waveLine3R.Y1 = $halfH + $g3; $script:waveLine3R.X2 = $w; $script:waveLine3R.Y2 = $halfH + $g3

                    $g6 = $maxAmpH * (54.0 / 60.0)
                    $script:waveLine6L.X1 = 0; $script:waveLine6L.Y1 = $halfH - $g6; $script:waveLine6L.X2 = $w; $script:waveLine6L.Y2 = $halfH - $g6
                    $script:waveLine6R.X1 = 0; $script:waveLine6R.Y1 = $halfH + $g6; $script:waveLine6R.X2 = $w; $script:waveLine6R.Y2 = $halfH + $g6

                    $script:waveCenterLine.X1 = 0; $script:waveCenterLine.Y1 = $halfH; $script:waveCenterLine.X2 = $w; $script:waveCenterLine.Y2 = $halfH
                }

                $targetBuckets = [int][Math]::Min([Math]::Floor($w), 800)
                if ($targetBuckets -gt 0) {
                    if ($null -eq $script:waveformBuckets -or $script:waveformBuckets.Length -ne $targetBuckets) {
                        $script:waveformBuckets = [DjStudio.Core.Audio.WaveformBucket[]]::new($targetBuckets)
                    }

                    $totalSlices = $session.WaveformHistory.GetBuckets($script:waveformBuckets, $script:currentZoomSeconds)

                    if ($totalSlices -ne $script:lastWaveSlices -or $w -ne $script:lastWaveW -or $h -ne $script:lastWaveH -or $script:currentZoomSeconds -ne $script:lastWaveZoom) {
                        $script:lastWaveSlices = $totalSlices
                        $script:lastWaveW = $w
                        $script:lastWaveH = $h
                        $script:lastWaveZoom = $script:currentZoomSeconds

                        if ($totalSlices -le 0) {
                            $script:wavePathPeakL.Data = $null
                            $script:wavePathPeakR.Data = $null
                            $script:wavePathRmsL.Data  = $null
                            $script:wavePathRmsR.Data  = $null
                            $script:wavePathClip.Data  = $null
                        }
                        else {
                            $script:ptsPeakL.Clear()
                            $script:ptsPeakR.Clear()
                            $script:ptsRmsL.Clear()
                            $script:ptsRmsR.Clear()

                            $bw = $w / $targetBuckets
                            $hasAnyClip = $false

                            for ($i = 0; $i -lt $targetBuckets; $i++) {
                                $b = $script:waveformBuckets[$i]
                                $x = $i * $bw
                                if ($b.HasClipped) { $hasAnyClip = $true }

                                $rawPeakL = [Math]::Max([Math]::Abs($b.MinL), [Math]::Abs($b.MaxL))
                                $rawPeakR = [Math]::Max([Math]::Abs($b.MinR), [Math]::Abs($b.MaxR))

                                $ampPeakL = if ($rawPeakL -gt 0.0) { [Math]::Pow([Math]::Clamp($rawPeakL, 0.0, 1.0), 0.72) } else { 0.0 }
                                $ampPeakR = if ($rawPeakR -gt 0.0) { [Math]::Pow([Math]::Clamp($rawPeakR, 0.0, 1.0), 0.72) } else { 0.0 }
                                $ampRmsL  = if ($b.RmsL -gt 0.0)   { [Math]::Pow([Math]::Clamp($b.RmsL,   0.0, 1.0), 0.72) } else { 0.0 }
                                $ampRmsR  = if ($b.RmsR -gt 0.0)   { [Math]::Pow([Math]::Clamp($b.RmsR,   0.0, 1.0), 0.72) } else { 0.0 }

                                $script:ptsPeakL.Add([System.Windows.Point]::new($x, $halfH - ($ampPeakL * $maxAmpH)))
                                $script:ptsPeakR.Add([System.Windows.Point]::new($x, $halfH + ($ampPeakR * $maxAmpH)))
                                $script:ptsRmsL.Add([System.Windows.Point]::new($x,  $halfH - ($ampRmsL  * $maxAmpH)))
                                $script:ptsRmsR.Add([System.Windows.Point]::new($x,  $halfH + ($ampRmsR  * $maxAmpH)))
                            }

                            $script:wavePathPeakL.Data = New-WaveformLayerGeometry $script:ptsPeakL $halfH $w
                            $script:wavePathPeakR.Data = New-WaveformLayerGeometry $script:ptsPeakR $halfH $w
                            $script:wavePathRmsL.Data  = New-WaveformLayerGeometry $script:ptsRmsL  $halfH $w
                            $script:wavePathRmsR.Data  = New-WaveformLayerGeometry $script:ptsRmsR  $halfH $w

                            if ($hasAnyClip) {
                                $clipGeo = [System.Windows.Media.StreamGeometry]::new()
                                $clipGeo.FillRule = [System.Windows.Media.FillRule]::Nonzero
                                $clipCtx = $clipGeo.Open()
                                try {
                                    $barW = [Math]::Max(2.0, $bw)
                                    for ($i = 0; $i -lt $targetBuckets; $i++) {
                                        $b = $script:waveformBuckets[$i]
                                        if ($b.HasClipped) {
                                            $x0 = $i * $bw
                                            $x1 = [Math]::Min($w, $x0 + $barW)
                                            $rawPeakL = [Math]::Max([Math]::Abs($b.MinL), [Math]::Abs($b.MaxL))
                                            $rawPeakR = [Math]::Max([Math]::Abs($b.MinR), [Math]::Abs($b.MaxR))
                                            $ampL = if ($rawPeakL -gt 0.0) { [Math]::Pow([Math]::Clamp($rawPeakL, 0.0, 1.0), 0.72) } else { 0.0 }
                                            $ampR = if ($rawPeakR -gt 0.0) { [Math]::Pow([Math]::Clamp($rawPeakR, 0.0, 1.0), 0.72) } else { 0.0 }
                                            $topY = $halfH - [Math]::Max($ampL * $maxAmpH, 3.0)
                                            $botY = $halfH + [Math]::Max($ampR * $maxAmpH, 3.0)
                                            $clipCtx.BeginFigure([System.Windows.Point]::new($x0, $topY), $true, $true)
                                            $clipCtx.LineTo([System.Windows.Point]::new($x1, $topY), $false, $false)
                                            $clipCtx.LineTo([System.Windows.Point]::new($x1, $botY), $false, $false)
                                            $clipCtx.LineTo([System.Windows.Point]::new($x0, $botY), $false, $false)
                                        }
                                    }
                                }
                                finally {
                                    $clipCtx.Close()
                                }
                                $clipGeo.Freeze()
                                $script:wavePathClip.Data = $clipGeo
                            }
                            else {
                                $script:wavePathClip.Data = $null
                            }
                        }
                    }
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
    $editorTracks = [System.Collections.ObjectModel.ObservableCollection[DjStudio.Core.Tracklist.TrackEntry]]::new()
    foreach ($t in $session.GetConfirmedTracks()) {
        [void]$editorTracks.Add($t)
    }
    $grid.ItemsSource = $editorTracks

    $deleteBtn    = $editorWin.FindName("DeleteSelectedButton")
    $sortBtn      = $editorWin.FindName("SortByTimeButton")
    $exportCueBtn = $editorWin.FindName("ExportCueButton")
    $exportTxtBtn = $editorWin.FindName("ExportTxtButton")
    $closeBtn     = $editorWin.FindName("CloseButton")

    $renumberTracks = {
        $idx = 1
        foreach ($item in $editorTracks) {
            $item.Id = $idx++
        }
        $grid.Items.Refresh()
    }

    if ($deleteBtn) {
        $deleteBtn.Add_Click({
            [void]$grid.CommitEdit([System.Windows.Controls.DataGridEditingUnit]::Row, $true)
            $selected = @($grid.SelectedItems | Where-Object { $_ -is [DjStudio.Core.Tracklist.TrackEntry] })
            foreach ($item in $selected) {
                [void]$editorTracks.Remove($item)
            }
            & $renumberTracks
        })
    }

    if ($sortBtn) {
        $sortBtn.Add_Click({
            [void]$grid.CommitEdit([System.Windows.Controls.DataGridEditingUnit]::Row, $true)
            $sorted = @($editorTracks | Sort-Object StartSeconds)
            $editorTracks.Clear()
            foreach ($item in $sorted) {
                [void]$editorTracks.Add($item)
            }
            & $renumberTracks
        })
    }

    if ($exportCueBtn) {
        $exportCueBtn.Add_Click({
            [void]$grid.CommitEdit([System.Windows.Controls.DataGridEditingUnit]::Row, $true)
            $cueFile = [System.IO.Path]::Combine($script:chosenOutputDir, "Exported_Set.cue")
            [DjStudio.Core.Export.ExportPipeline]::WriteCueSheet($cueFile, "DJ_Set.wav", [DjStudio.Core.Tracklist.TrackEntry[]]$editorTracks)
            [System.Windows.MessageBox]::Show($editorWin, "CUE-Sheet exportiert nach:`n$cueFile", "CUE Export", [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Information)
        })
    }

    if ($exportTxtBtn) {
        $exportTxtBtn.Add_Click({
            [void]$grid.CommitEdit([System.Windows.Controls.DataGridEditingUnit]::Row, $true)
            $txtFile = [System.IO.Path]::Combine($script:chosenOutputDir, "Exported_Tracklist.txt")
            [DjStudio.Core.Export.ExportPipeline]::WriteTracklistText($txtFile, [DjStudio.Core.Tracklist.TrackEntry[]]$editorTracks)
            [System.Windows.MessageBox]::Show($editorWin, "Text-Tracklist exportiert nach:`n$txtFile", "Textliste Export", [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Information)
        })
    }

    if ($closeBtn) {
        $closeBtn.Add_Click({ $editorWin.Close() })
    }

    Fit-WindowToWorkArea $editorWin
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

$window.Add_SourceInitialized({
    Fit-WindowToWorkArea $window
})

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "DJ RECORDING STUDIO · GUI GESTARTET" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

Fit-WindowToWorkArea $window
if ($InitializeOnly) { return }

$app = [System.Windows.Application]::Current
if (-not $app) {
    $app = New-Object System.Windows.Application
}
[void]$app.Run($window)
