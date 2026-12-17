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
$waveformImage = $window.FindName("WaveformImage")
$spectrumImage = $window.FindName("SpectrumImage")
$vectorscopeImage = $window.FindName("VectorscopeImage")
$metersImage = $window.FindName("MetersImage")
$phaseTrackCanvas = $window.FindName("PhaseTrackCanvas")
$phaseFillRect = $window.FindName("PhaseFillRect")
$phaseThumbBorder = $window.FindName("PhaseThumbBorder")
$phaseCorrelationText = $window.FindName("PhaseCorrelationText")
$momentaryLufsText = $window.FindName("MomentaryLufsText")
$shortTermLufsText = $window.FindName("ShortTermLufsText")
$integratedLufsText = $window.FindName("IntegratedLufsText")
$meterGrText = $window.FindName("MeterGrText")
$deck1TitleText = $window.FindName("Deck1TitleText")
$deck2TitleText = $window.FindName("Deck2TitleText")
$deck1PlayDot = $window.FindName("Deck1PlayDot")
$deck2PlayDot = $window.FindName("Deck2PlayDot")
$statusDot = $window.FindName("StatusDot")
$zoom15sBtn = $window.FindName("Zoom15sButton")
$zoom30sBtn = $window.FindName("Zoom30sButton")
$zoom60sBtn = $window.FindName("Zoom60sButton")
$zoom3mBtn  = $window.FindName("Zoom3mButton")
$zoomAllBtn = $window.FindName("ZoomAllButton")
$waveModeRgbBtn   = $window.FindName("WaveModeRgbButton")
$waveModeSplitBtn = $window.FindName("WaveModeSplitButton")
$waveModeDynBtn   = $window.FindName("WaveModeDynButton")
$waveTitleText    = $window.FindName("WaveTitleText")
$specModeFftBtn   = $window.FindName("SpecModeFftButton")
$specModeWfBtn    = $window.FindName("SpecModeWaterfallButton")
$vecModeLissBtn   = $window.FindName("VecModeLissButton")
$vecModeRadarBtn  = $window.FindName("VecModeRadarButton")
$scopeModeOscBtn  = $window.FindName("ScopeModeOscButton")
$scopeModeSpecBtn = $window.FindName("ScopeModeSpecButton")
$scopeLegendText  = $window.FindName("ScopeLegendText")
$crestFactorText  = $window.FindName("CrestFactorText")
$scopeImage       = $window.FindName("ScopeImage")
$loudHistImage    = $window.FindName("LoudnessHistoryImage")
$settingsBtn      = $window.FindName("SettingsButton")
$rootShellGrid    = $window.FindName("RootShellGrid")
$leftRailColumn   = $window.FindName("LeftRailColumn")
$leftRailGapCol   = $window.FindName("LeftRailGapColumn")
$leftRailBorder   = $window.FindName("LeftHardwareRailBorder")
$leftRailTransHost = $window.FindName("LeftRailTransportHost")
$leftRailMixerHost = $window.FindName("LeftRailMixerHost")
$topTransHost     = $window.FindName("TopTransportHost")
$transPanel       = $window.FindName("TransportButtonsPanel")
$bottomDeckCol    = $window.FindName("BottomDeckColumn")
$bottomGapCol     = $window.FindName("BottomGapColumn")
$bottomDeckHost   = $window.FindName("BottomDeckHost")
$bottomDeckBorder = $window.FindName("BottomDeckBorder")
$topCmdBorder     = $window.FindName("TopCommandBorder")
$heroWaveBorder   = $window.FindName("HeroWaveformBorder")
$overviewBorder   = $window.FindName("OverviewRibbonBorder")
$overviewImage    = $window.FindName("OverviewImage")
$overviewRangeTxt = $window.FindName("OverviewRangeText")
$timeRulerBorder  = $window.FindName("TimeRulerBorder")
$waveViewBorder   = $window.FindName("WaveformViewportBorder")
$telSpecBorder    = $window.FindName("TelemetrySpecBorder")
$telVecBorder     = $window.FindName("TelemetryVecBorder")
$telScopeBorder   = $window.FindName("TelemetryScopeBorder")
$telLoudBorder    = $window.FindName("TelemetryLoudnessBorder")
$bottomTrkBorder  = $window.FindName("BottomTracklistBorder")
$railCeilingTxt   = $window.FindName("RailCeilingReadout")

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
$script:brushComboBg        = New-FrozenBrush 255 30  41  59   # #1E293B
$script:brushComboFg        = New-FrozenBrush 255 241 245 249  # #F1F5F9
$script:brushZoomActiveBg   = New-FrozenBrush 255 14  116 144  # #0E7490
$script:brushZoomActiveFg   = New-FrozenBrush 255 255 255 255  # #FFFFFF
$script:brushZoomNormalBg   = New-FrozenBrush 255 30  41  59   # #1E293B
$script:brushZoomNormalFg   = New-FrozenBrush 255 203 213 225  # #CBD5E1
$script:brushRulerTick      = New-FrozenBrush 130 100 116 139  # #64748B
$script:brushRulerText      = New-FrozenBrush 255 148 163 184  # #94A3B8
$script:rulerFontFamily     = [System.Windows.Media.FontFamily]::new("Consolas, Segoe UI")
$script:brushLimOffBg       = New-FrozenBrush 255 19  25  38   # #131926
$script:brushLimOffBorder   = New-FrozenBrush 255 30  41  59   # #1E293B
$script:brushLimOffText     = New-FrozenBrush 255 156 163 175  # #9CA3AF
$script:brushLimGrBg        = New-FrozenBrush 255 120 53  15   # #78350F
$script:brushLimGrBorder    = New-FrozenBrush 255 245 158 11   # #F59E0B
$script:brushLimGrText      = New-FrozenBrush 255 253 230 138  # #FDE68A
$script:brushLimActBg       = New-FrozenBrush 255 22  34  53   # #162235
$script:brushLimActBorder   = New-FrozenBrush 255 14  116 144  # #0E7490
$script:brushLimActText     = New-FrozenBrush 255 56  189 248  # #38BDF8
$script:brushPhaseGood      = New-FrozenBrush 255 34  211 238  # #22D3EE
$script:brushPhaseWarn      = New-FrozenBrush 255 245 158 11   # #F59E0B
$script:brushPhaseBad       = New-FrozenBrush 255 239 68  68   # #EF4444
$script:brushDeckPlaying    = New-FrozenBrush 255 16  185 129  # #10B981
$script:brushDeckPaused     = New-FrozenBrush 255 100 116 139  # #64748B
$script:brushDeckIdle       = New-FrozenBrush 255 51  65  85   # #334155
$script:brushTextPrimary    = New-FrozenBrush 255 241 245 249  # #F1F5F9
$script:brushTextMuted      = New-FrozenBrush 255 100 116 139  # #64748B
$script:brushStatusReady    = New-FrozenBrush 255 16  185 129  # #10B981
$script:brushStatusRec      = New-FrozenBrush 255 239 68  68   # #EF4444
$script:brushStatusPaused   = New-FrozenBrush 255 245 158 11   # #F59E0B
$script:brushPinBg          = New-FrozenBrush 235 30  41  59   # #1E293B
$script:brushPinBorder      = New-FrozenBrush 255 56  189 248  # #38BDF8
$script:brushPinText        = New-FrozenBrush 255 241 245 249  # #F1F5F9
$script:brushNowBg          = New-FrozenBrush 255 34  211 238  # #22D3EE
$script:brushNowText        = New-FrozenBrush 255 9   11  16   # #090B10

# ----------------------------------------------------
# Settings Persistence (%APPDATA%\DJRecordingStudio\settings.json) - Prio 6
# ----------------------------------------------------
$settingsDir = Join-Path $env:APPDATA "DJRecordingStudio"
$settingsPath = Join-Path $settingsDir "settings.json"
$script:historyFilePath = if ($env:DJSTUDIO_HISTORY_PATH) { $env:DJSTUDIO_HISTORY_PATH } else { [DjStudio.Core.Storage.RecordingHistoryStore]::DefaultHistoryPath }
$script:lastExportedSetDir = $null
$script:lastExportedAudioName = $null

function Add-RecordingHistoryEntry {
    param(
        [string] $Title,
        [string] $Artist,
        [string] $Format,
        [double] $DurationSeconds,
        [int]    $TrackCount,
        [string] $SetDirectory,
        [string] $ExportFilePath,
        [string] $CueSheetPath = '',
        [string] $TracklistTextPath = '',
        [string] $CsvTracklistPath = ''
    )

    if ($env:DJSTUDIO_AUTO_EXPORT -eq '1' -and -not $env:DJSTUDIO_HISTORY_PATH) {
        return
    }

    try {
        $entry = [DjStudio.Core.Storage.RecordingHistoryEntry]::new()
        $entry.Title             = if ($Title) { $Title } else { '' }
        $entry.Artist            = if ($Artist) { $Artist } else { '' }
        $entry.Format            = if ($Format) { $Format } else { '' }
        $entry.DurationSeconds   = $DurationSeconds
        $entry.TrackCount        = $TrackCount
        $entry.SetDirectory      = if ($SetDirectory) { $SetDirectory } else { '' }
        $entry.ExportFilePath    = if ($ExportFilePath) { $ExportFilePath } else { '' }
        $entry.CueSheetPath      = if ($CueSheetPath) { $CueSheetPath } else { '' }
        $entry.TracklistTextPath = if ($TracklistTextPath) { $TracklistTextPath } else { '' }
        $entry.CsvTracklistPath  = if ($CsvTracklistPath) { $CsvTracklistPath } else { '' }
        [DjStudio.Core.Storage.RecordingHistoryStore]::Add($entry, $script:historyFilePath)
    }
    catch {
        # Best effort persistence
    }
}

function Load-AppSettings {
    $fallbackDir = [System.IO.Path]::GetFullPath($OutputDirectory, $PWD.ProviderPath)
    $settings = [PSCustomObject]@{
        OutputDirectory            = $fallbackDir
        DefaultFormat              = "mp3_320"
        DefaultArtist              = "DJ"
        DefaultGenre               = "Electronic"
        DefaultAlbum               = "Live Mixes"
        MuteOutput                 = $false
        LimiterEnabled             = $true
        LimiterCeilingDbfs         = -1.0
        DefaultZoomSeconds         = 60.0
        UiPreset                   = "ClubConsole"
        EnableLoudnessOptimization = $true
        TargetLufs                 = -14.0
        MaxBoostDb                 = 12.0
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
            if ($null -ne $json.LimiterCeilingDbfs) { $settings.LimiterCeilingDbfs = [double]$json.LimiterCeilingDbfs }
            if ($null -ne $json.DefaultZoomSeconds) { $settings.DefaultZoomSeconds = [double]$json.DefaultZoomSeconds }
            if ($json.UiPreset) { $settings.UiPreset = [string]$json.UiPreset }
            if ($null -ne $json.EnableLoudnessOptimization) { $settings.EnableLoudnessOptimization = [bool]$json.EnableLoudnessOptimization }
            if ($null -ne $json.TargetLufs) { $settings.TargetLufs = [double]$json.TargetLufs }
            if ($null -ne $json.MaxBoostDb) { $settings.MaxBoostDb = [double]$json.MaxBoostDb }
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
        $ceilStr = $session.LimiterCeilingDbfs.ToString('F1')
        $key = "active:$ceilStr"
        if ($script:lastLimiterStateKey -ne $key) {
            $script:lastLimiterStateKey = $key
            $limiterStatusText.Text = "LIMITER: AKTIV ($ceilStr dBTP)"
            $limiterStatusBadge.Background = $script:brushLimActBg
            $limiterStatusBadge.BorderBrush = $script:brushLimActBorder
            $limiterStatusText.Foreground = $script:brushLimActText
        }
    }
}

if ($limiterCheckBox) {
    $session.LimiterCeilingDbfs = [double]$script:appSettings.LimiterCeilingDbfs
    $limiterCheckBox.Content = "Limiter $($session.LimiterCeilingDbfs.ToString('F1')) dBTP"
    if ($railCeilingTxt) { $railCeilingTxt.Text = "$($session.LimiterCeilingDbfs.ToString('F1')) dBTP" }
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

if ($muteOutputBox -and $muteOutputBox.IsEnabled -and $script:appSettings.MuteOutput) {
    $muteOutputBox.IsChecked = $true
}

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

# ----------------------------------------------------
# Telemetry & Waveform View Mode Switchers
# ----------------------------------------------------
$script:waveVizMode  = 'rgb'   # 'rgb' | 'split' | 'dyn'
$script:specVizMode  = 'fft'   # 'fft' | 'waterfall'
$script:vecVizMode   = 'liss'  # 'liss' | 'radar'
$script:scopeVizMode = 'osc'   # 'osc' | 'spec'

function Update-ModePillGroup {
    param([array] $Entries, [string] $ActiveTag)
    foreach ($entry in $Entries) {
        if ($entry.Btn) {
            if ($entry.Tag -eq $ActiveTag) {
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

function Set-WaveVizMode {
    param([string] $Mode)
    $script:waveVizMode = $Mode
    $script:lastWaveVer = -1L
    Update-ModePillGroup @(@{ Btn = $waveModeRgbBtn; Tag = 'rgb' }, @{ Btn = $waveModeSplitBtn; Tag = 'split' }, @{ Btn = $waveModeDynBtn; Tag = 'dyn' }) $Mode
    if ($waveTitleText) {
        $waveTitleText.Text = if ($Mode -eq 'split') { 'STEREO L/R WELLENFORM' } elseif ($Mode -eq 'dyn') { 'DYNAMIK & CREST WELLENFORM' } else { '3-BAND RGB WELLENFORM' }
    }
}
if ($waveModeRgbBtn)   { $waveModeRgbBtn.Add_Click({   Set-WaveVizMode 'rgb' }) }
if ($waveModeSplitBtn) { $waveModeSplitBtn.Add_Click({ Set-WaveVizMode 'split' }) }
if ($waveModeDynBtn)   { $waveModeDynBtn.Add_Click({   Set-WaveVizMode 'dyn' }) }

function Set-SpecVizMode {
    param([string] $Mode)
    $script:specVizMode = $Mode
    $script:specSettled = $false
    $script:lastSpecVer = -1L
    Update-ModePillGroup @(@{ Btn = $specModeFftBtn; Tag = 'fft' }, @{ Btn = $specModeWfBtn; Tag = 'waterfall' }) $Mode
}
if ($specModeFftBtn) { $specModeFftBtn.Add_Click({ Set-SpecVizMode 'fft' }) }
if ($specModeWfBtn)  { $specModeWfBtn.Add_Click({  Set-SpecVizMode 'waterfall' }) }

function Set-VecVizMode {
    param([string] $Mode)
    $script:vecVizMode = $Mode
    $script:vecFadeFrames = 2
    Update-ModePillGroup @(@{ Btn = $vecModeLissBtn; Tag = 'liss' }, @{ Btn = $vecModeRadarBtn; Tag = 'radar' }) $Mode
}
if ($vecModeLissBtn)  { $vecModeLissBtn.Add_Click({  Set-VecVizMode 'liss' }) }
if ($vecModeRadarBtn) { $vecModeRadarBtn.Add_Click({ Set-VecVizMode 'radar' }) }

function Set-ScopeVizMode {
    param([string] $Mode)
    $script:scopeVizMode = $Mode
    $script:scopeSettled = $false
    $script:lastScopeSpecVer = -1L
    Update-ModePillGroup @(@{ Btn = $scopeModeOscBtn; Tag = 'osc' }, @{ Btn = $scopeModeSpecBtn; Tag = 'spec' }) $Mode
    if ($scopeLegendText) {
        $scopeLegendText.Text = if ($Mode -eq 'spec') { '20Hz-20kHz WATERFALL' } else { 'L/R ZERO-SYNC' }
    }
}
if ($scopeModeOscBtn)  { $scopeModeOscBtn.Add_Click({  Set-ScopeVizMode 'osc' }) }
if ($scopeModeSpecBtn) { $scopeModeSpecBtn.Add_Click({ Set-ScopeVizMode 'spec' }) }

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

$script:trackMarkerSeconds = [double[]]::new(0)
$script:trackMarkersDirty = $true
$script:lastTracklistVersion = -1L

function Update-TracklistDisplay {
    param([switch] $Force)
    $ver = $session.TracklistVersion
    if (-not $Force -and $ver -eq $script:lastTracklistVersion) { return }
    $script:lastTracklistVersion = $ver

    $entries = $session.GetConfirmedTracks()
    $markersChanged = ($script:trackMarkerSeconds.Length -ne $entries.Count)
    if ($markersChanged) {
        $script:trackMarkerSeconds = [double[]]::new($entries.Count)
    }

    for ($i = 0; $i -lt $entries.Count; $i++) {
        $entry = $entries[$i]
        if ([Math]::Abs($script:trackMarkerSeconds[$i] - $entry.StartSeconds) -gt 0.001) {
            $script:trackMarkerSeconds[$i] = $entry.StartSeconds
            $markersChanged = $true
        }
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
    if ($markersChanged) { $script:trackMarkersDirty = $true }
    $trackCountText.Text = "($($entries.Count) Tracks erkannt)"
}

$script:lastDeck1Key = ''
$script:lastDeck2Key = ''
function Update-LiveDeckStage {
    param($decks)
    $d1 = if ($decks -and $decks.Length -ge 1) { $decks[0] } else { $null }
    $d2 = if ($decks -and $decks.Length -ge 2) { $decks[1] } else { $null }

    if ($deck1TitleText -and $deck1PlayDot) {
        if ($d1 -and $d1.IsLoaded) {
            $label1 = if (-not [string]::IsNullOrWhiteSpace($d1.Artist)) { "$($d1.Artist) – $($d1.Title)" } else { $d1.Title }
            $play1 = ($d1.IsPlaying -eq $true)
            $key1 = "1|$play1|$label1"
            if ($script:lastDeck1Key -ne $key1) {
                $script:lastDeck1Key = $key1
                $deck1TitleText.Text = $label1
                $deck1TitleText.ToolTip = $label1
                $deck1TitleText.Foreground = $script:brushTextPrimary
                $deck1PlayDot.Fill = if ($play1) { $script:brushDeckPlaying } else { $script:brushDeckPaused }
            }
        }
        else {
            if ($script:lastDeck1Key -ne 'idle') {
                $script:lastDeck1Key = 'idle'
                $deck1TitleText.Text = "Kein Track geladen"
                $deck1TitleText.ToolTip = "rekordbox Deck 1 nicht aktiv"
                $deck1TitleText.Foreground = $script:brushTextMuted
                $deck1PlayDot.Fill = $script:brushDeckIdle
            }
        }
    }

    if ($deck2TitleText -and $deck2PlayDot) {
        if ($d2 -and $d2.IsLoaded) {
            $label2 = if (-not [string]::IsNullOrWhiteSpace($d2.Artist)) { "$($d2.Artist) – $($d2.Title)" } else { $d2.Title }
            $play2 = ($d2.IsPlaying -eq $true)
            $key2 = "1|$play2|$label2"
            if ($script:lastDeck2Key -ne $key2) {
                $script:lastDeck2Key = $key2
                $deck2TitleText.Text = $label2
                $deck2TitleText.ToolTip = $label2
                $deck2TitleText.Foreground = $script:brushTextPrimary
                $deck2PlayDot.Fill = if ($play2) { $script:brushDeckPlaying } else { $script:brushDeckPaused }
            }
        }
        else {
            if ($script:lastDeck2Key -ne 'idle') {
                $script:lastDeck2Key = 'idle'
                $deck2TitleText.Text = "Kein Track geladen"
                $deck2TitleText.ToolTip = "rekordbox Deck 2 nicht aktiv"
                $deck2TitleText.Foreground = $script:brushTextMuted
                $deck2PlayDot.Fill = $script:brushDeckIdle
            }
        }
    }
}

$script:stopTask = $null
function Show-RecordingResult {
    param($result)

    Update-TracklistDisplay -Force
    $recordButton.IsEnabled = $true
    $endpointCombo.IsEnabled = $true
    $formatCombo.IsEnabled = $true
    $selected = if ($endpointCombo.SelectedItem) { $endpointCombo.SelectedItem.Tag } else { $null }
    $muteOutputBox.IsEnabled = $null -ne $selected -and $selected.Flow -eq 'Render' -and $selected.Name -notmatch 'FLX4'
    $pauseButton.Content = '❚❚ PAUSE'
    Start-LiveMonitoring

    if ($result.Succeeded) {
        $finalAudioName = [System.IO.Path]::GetFileName($result.FinalAudioPath)
        $gainSummary = ''
        if ($result.LoudnessOptimized -and [Math]::Abs($result.AppliedGainDb) -ge 0.15) {
            $sign = if ($result.AppliedGainDb -ge 0) { '+' } else { '' }
            $gainStr = $result.AppliedGainDb.ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture)
            $gainSummary = " (Pegel: $sign$gainStr dB · $($result.LoudnessOptimizationMode))"
        }
        $statusMsgText.Text = "✔ Fertig! Gespeichert: $finalAudioName$gainSummary"
        if ($statusDot) { $statusDot.Fill = $script:brushStatusReady }
        $audibilityText.Text = 'FERTIG'
        $audibilityText.Foreground = $script:brushStatusReady
        $timeText.Text = [TimeSpan]::FromSeconds($result.DurationSeconds).ToString('hh\:mm\:ss')
        if ($reExportBtn) { $reExportBtn.IsEnabled = $false }

        $script:lastExportedSetDir = $result.SetDirectory
        $script:lastExportedAudioName = $finalAudioName

        $opts = $result.ExportOptions
        $rawFmt = if ($opts -and $opts.TargetFormat) {
            $opts.TargetFormat.ToLowerInvariant()
        } else {
            [System.IO.Path]::GetExtension($result.FinalAudioPath).TrimStart('.').ToLowerInvariant()
        }
        $formatLabel = switch ($rawFmt) {
            'mp3' {
                $br = if ($opts -and $opts.Mp3Bitrate) { $opts.Mp3Bitrate } else { '320k' }
                "MP3 $br"
            }
            'flac' { 'FLAC' }
            'wav'  { 'WAV' }
            default { $rawFmt.ToUpperInvariant() }
        }
        $entryTitle = if ($opts -and $opts.Title) { $opts.Title } else { [System.IO.Path]::GetFileNameWithoutExtension($result.FinalAudioPath) }
        $entryArtist = if ($opts -and $opts.Artist) { $opts.Artist } else { '' }
        $entrySetDir = if ($result.SetDirectory) { $result.SetDirectory } else { [System.IO.Path]::GetDirectoryName($result.FinalAudioPath) }

        Add-RecordingHistoryEntry `
            -Title $entryTitle `
            -Artist $entryArtist `
            -Format $formatLabel `
            -DurationSeconds $result.DurationSeconds `
            -TrackCount $result.TrackCount `
            -SetDirectory $entrySetDir `
            -ExportFilePath $result.FinalAudioPath `
            -CueSheetPath $result.CueSheetPath `
            -TracklistTextPath $result.TracklistTextPath `
            -CsvTracklistPath $result.CsvTracklistPath
    }
    else {
        $statusMsgText.Text = "❌ Fehler: $($result.ErrorMessage)"
        if ($statusDot) { $statusDot.Fill = $script:brushStatusRec }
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
    $loudOptBox = $dialog.FindName("DialogLoudnessOptCheckBox")
    $targetLufsCombo = $dialog.FindName("DialogTargetLufsComboBox")
    $maxBoostCombo = $dialog.FindName("DialogMaxBoostComboBox")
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

    # Populate Two-Pass Loudness Optimization controls from settings
    if ($loudOptBox) { $loudOptBox.IsChecked = [bool]$script:appSettings.EnableLoudnessOptimization }
    $dlgLufsStr = ([double]$script:appSettings.TargetLufs).ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture)
    if ($targetLufsCombo) {
        foreach ($item in $targetLufsCombo.Items) {
            if ($item.Tag -eq $dlgLufsStr) { $targetLufsCombo.SelectedItem = $item; break }
        }
    }
    $dlgBoostStr = ([double]$script:appSettings.MaxBoostDb).ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture)
    if ($maxBoostCombo) {
        foreach ($item in $maxBoostCombo.Items) {
            if ($item.Tag -eq $dlgBoostStr) { $maxBoostCombo.SelectedItem = $item; break }
        }
    }
    if ($loudOptBox) {
        $isDlgLoudOn = [bool]$loudOptBox.IsChecked
        if ($targetLufsCombo) { $targetLufsCombo.IsEnabled = $isDlgLoudOn }
        if ($maxBoostCombo)   { $maxBoostCombo.IsEnabled = $isDlgLoudOn }
        $loudOptBox.Add_Checked({
            if ($targetLufsCombo) { $targetLufsCombo.IsEnabled = $true }
            if ($maxBoostCombo)   { $maxBoostCombo.IsEnabled = $true }
        })
        $loudOptBox.Add_Unchecked({
            if ($targetLufsCombo) { $targetLufsCombo.IsEnabled = $false }
            if ($maxBoostCombo)   { $maxBoostCombo.IsEnabled = $false }
        })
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

        $chosenLoudOpt = if ($loudOptBox) { [bool]$loudOptBox.IsChecked } else { [bool]$script:appSettings.EnableLoudnessOptimization }
        $chosenTargetLufs = if ($targetLufsCombo -and $targetLufsCombo.SelectedItem) { [double]::Parse([string]$targetLufsCombo.SelectedItem.Tag, [System.Globalization.CultureInfo]::InvariantCulture) } else { [double]$script:appSettings.TargetLufs }
        $chosenMaxBoost = if ($maxBoostCombo -and $maxBoostCombo.SelectedItem) { [double]::Parse([string]$maxBoostCombo.SelectedItem.Tag, [System.Globalization.CultureInfo]::InvariantCulture) } else { [double]$script:appSettings.MaxBoostDb }

        # Update and persist user settings
        $script:chosenOutputDir = $targetDir
        $script:appSettings.OutputDirectory = $targetDir
        $script:appSettings.DefaultArtist = $artistBox.Text
        $script:appSettings.DefaultGenre = $genreBox.Text
        $script:appSettings.DefaultAlbum = $albumBox.Text
        $script:appSettings.DefaultFormat = $dialogFormatCombo.SelectedItem.Tag
        $script:appSettings.EnableLoudnessOptimization = $chosenLoudOpt
        $script:appSettings.TargetLufs = $chosenTargetLufs
        $script:appSettings.MaxBoostDb = $chosenMaxBoost
        Save-AppSettings $script:appSettings
        Update-DiskDisplay

        $options = New-Object DjStudio.Core.Export.ExportOptions
        $options.TargetFormat               = $fmt
        $options.Mp3Bitrate                 = $bitrate
        $options.OutputDirectory            = $targetDir
        $options.OutputBaseName             = $cleanBaseName
        $options.PreserveSourceWav          = $false # ONE FINAL AUDIO FILE RULE!
        $options.CreateSetSubfolder         = $true
        $options.Title                      = $titleBox.Text
        $options.Artist                     = $artistBox.Text
        $options.Album                      = $albumBox.Text
        $options.Genre                      = $genreBox.Text
        $options.Year                       = $yearBox.Text
        $options.Date                       = $dateBox.Text
        $options.Comment                    = $commentBox.Text
        $options.Tracklist                  = $finalized.ConfirmedTracks
        $options.EnableLoudnessOptimization = $chosenLoudOpt
        $options.TargetLufs                 = $chosenTargetLufs
        $options.MaxBoostDb                 = $chosenMaxBoost
        $options.TruePeakCeilingDbtp        = [Math]::Clamp([double]$session.LimiterCeilingDbfs, -3.0, -0.3)
        $options.EnableSubBassHighPass      = $true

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
        Update-TracklistDisplay -Force
        $script:lastSecInt = -1
        $script:lastAudStateKey = ''
        $script:lastFinalizedSession = $null
        $script:lastExportedSetDir = $null
        $script:lastExportedAudioName = $null
        if ($reExportBtn) { $reExportBtn.IsEnabled = $false }
        $recordButton.IsEnabled = $false
        $pauseButton.IsEnabled = $true
        $stopButton.IsEnabled = $true
        $endpointCombo.IsEnabled = $false
        $formatCombo.IsEnabled = $false
        $muteOutputBox.IsEnabled = $false

        $statusMsgText.Text = "● Aufnahme läuft · $($endpointCombo.SelectedItem.Content)"
        if ($statusDot) { $statusDot.Fill = $script:brushStatusRec }
        $audibilityText.Text = "AUFNAHME"
        $audibilityText.Foreground = $script:brushStatusRec
    })

# Pause Button Click
$pauseButton.Add_Click({
        if (-not $session.IsRecording) { return }
        if ($session.IsPaused) {
            $session.Resume()
            $pauseButton.Content = "❚❚ PAUSE"
            $statusMsgText.Text = "● Aufnahme fortgesetzt"
            if ($statusDot) { $statusDot.Fill = $script:brushStatusRec }
        }
        else {
            $session.Pause()
            $pauseButton.Content = "▶ WEITER"
            $statusMsgText.Text = "❚❚ Aufnahme pausiert"
            if ($statusDot) { $statusDot.Fill = $script:brushStatusPaused }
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
        Update-TracklistDisplay -Force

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
            if ($statusDot) { $statusDot.Fill = $script:brushStatusReady }
            $audibilityText.Text = "WAV GESICHERT"
            $audibilityText.Foreground = $script:brushStatusReady
            $recordButton.IsEnabled = $true
            $endpointCombo.IsEnabled = $true
            $formatCombo.IsEnabled = $true
            $selected = if ($endpointCombo.SelectedItem) { $endpointCombo.SelectedItem.Tag } else { $null }
            $muteOutputBox.IsEnabled = $null -ne $selected -and $selected.Flow -eq 'Render' -and $selected.Name -notmatch 'FLX4'
            $pauseButton.Content = '❚❚ PAUSE'

            $rawStamp = Get-Date -Format 'yyyy-MM-dd HH:mm'
            $rawArtist = if ($script:appSettings.DefaultArtist) { $script:appSettings.DefaultArtist } else { '' }
            Add-RecordingHistoryEntry `
                -Title "Rohaufnahme $rawStamp" `
                -Artist $rawArtist `
                -Format 'WAV (Roh)' `
                -DurationSeconds $finalized.DurationSeconds `
                -TrackCount $finalized.ConfirmedTracks.Count `
                -SetDirectory ([System.IO.Path]::GetDirectoryName($finalized.SourceWavPath)) `
                -ExportFilePath $finalized.SourceWavPath
        }
    })

$script:clippingUntil = 0
$script:lastRulerW = -1.0
$script:lastRulerH = -1.0
$script:lastRulerZoom = -1.0
$script:lastRulerTotalSec = -1
$script:lastWaveSlices = -1
$script:lastWaveVer = -1L
$script:lastWaveW = -1
$script:lastWaveH = -1
$script:lastWaveZoom = -1.0
$script:lastOverlayW = -1.0
$script:waveformBuckets = $null
$script:telemetrySnapshot = [DjStudio.Core.Audio.TelemetrySnapshot]::new()

# Pre-allocated WriteableBitmap + int[] pixel surfaces (lazy resize only on ActualWidth/ActualHeight change)
$script:waveSurface = @{ Bitmap = $null; Pixels = $null; Width = 0; Height = 0; Stride = 0; DirtyRect = [System.Windows.Int32Rect]::Empty; JustResized = $false }
$script:specSurface     = @{ Bitmap = $null; Pixels = $null; Width = 0; Height = 0; Stride = 0; DirtyRect = [System.Windows.Int32Rect]::Empty; JustResized = $false }
$script:vecSurface      = @{ Bitmap = $null; Pixels = $null; Width = 0; Height = 0; Stride = 0; DirtyRect = [System.Windows.Int32Rect]::Empty; JustResized = $false }
$script:scopeSurface    = @{ Bitmap = $null; Pixels = $null; Width = 0; Height = 0; Stride = 0; DirtyRect = [System.Windows.Int32Rect]::Empty; JustResized = $false }
$script:loudHistSurface = @{ Bitmap = $null; Pixels = $null; Width = 0; Height = 0; Stride = 0; DirtyRect = [System.Windows.Int32Rect]::Empty; JustResized = $false }
$script:overviewSurface = @{ Bitmap = $null; Pixels = $null; Width = 0; Height = 0; Stride = 0; DirtyRect = [System.Windows.Int32Rect]::Empty; JustResized = $false }
$script:mtrSurface      = @{ Bitmap = $null; Pixels = $null; Width = 0; Height = 0; Stride = 0; DirtyRect = [System.Windows.Int32Rect]::Empty; JustResized = $false }
$script:overviewBuckets = [DjStudio.Core.Audio.WaveformBucket[]]::new(320)
$script:lastOverviewTicks = 0L
$script:lastOverviewVer = -1L
$script:lastOverviewZoom = -1.0

$script:lastSecInt = -1
$script:lastCh1Q = -1
$script:lastCh2Q = -1
$script:lastXfQ = -1
$script:lastAudStateKey = ''
$script:lastLvl1Q = -9999
$script:lastLvl2Q = -9999
$script:lastTpLQ = -9999
$script:lastTpRQ = -9999
$script:lastGrQ = -9999
$script:lastClipVis = $false
$script:lastMomStr = ''
$script:lastStStr = ''
$script:lastIntStr = ''
$script:lastCorrQ = -9999
$script:lastPhaseW = -1.0
$script:lastGrText = ''
$script:lastCrestStr = ''
$script:lastDropoutKey = ''
$script:specSettled = $false
$script:scopeSettled = $false
$script:lastSpecVer = -1L
$script:lastScopeSpecVer = -1L
$script:lastLoudHistVer = -1L
$script:vecFadeFrames = 1

function Ensure-PixelSurface {
    param(
        [hashtable] $surface,
        [System.Windows.Controls.Image] $imageCtrl
    )
    if ($null -eq $imageCtrl) { return $false }
    $hostEl = if ($imageCtrl.Parent -is [System.Windows.FrameworkElement]) { [System.Windows.FrameworkElement]$imageCtrl.Parent } else { $imageCtrl }
    $w = [int][Math]::Floor($hostEl.ActualWidth)
    $h = [int][Math]::Floor($hostEl.ActualHeight)
    if ($w -lt 8 -or $h -lt 8) { return $false }

    if ($null -eq $surface.Bitmap -or $surface.Width -ne $w -or $surface.Height -ne $h) {
        $bmp = [System.Windows.Media.Imaging.WriteableBitmap]::new(
            $w, $h, 96.0, 96.0, [System.Windows.Media.PixelFormats]::Bgra32, $null)
        $surface.Bitmap = $bmp
        $surface.Pixels = [int[]]::new($w * $h)
        $surface.Width = $w
        $surface.Height = $h
        $surface.Stride = $w * 4
        $surface.DirtyRect = [System.Windows.Int32Rect]::new(0, 0, $w, $h)
        $surface.JustResized = $true
        $imageCtrl.Source = $bmp
    }
    else {
        $surface.JustResized = $false
    }
    return $true
}

function Format-LufsText {
    param([double] $val)
    if ($val -le -69.5) { return "--.- LUFS" }
    return "$($val.ToString('F1')) LUFS"
}

# Reusable WaveformCanvas overlay badges (JETZT playhead pill + track transition pins 01, 02, ...)
$script:pinBadgePool = [System.Collections.Generic.List[System.Windows.Controls.Border]]::new()
$script:nowBadge = $null
if ($waveformCanvas) {
    $nowTb = New-Object System.Windows.Controls.TextBlock
    $nowTb.Text = "JETZT"
    $nowTb.FontSize = 7.5
    $nowTb.FontWeight = [System.Windows.FontWeights]::Bold
    $nowTb.FontFamily = $script:rulerFontFamily
    $nowTb.Foreground = $script:brushNowText

    $script:nowBadge = New-Object System.Windows.Controls.Border
    $script:nowBadge.Background = $script:brushNowBg
    $script:nowBadge.CornerRadius = [System.Windows.CornerRadius]::new(3)
    $script:nowBadge.Padding = [System.Windows.Thickness]::new(4, 1, 4, 1)
    $script:nowBadge.Child = $nowTb
    [System.Windows.Controls.Canvas]::SetTop($script:nowBadge, 2)
    [void]$waveformCanvas.Children.Add($script:nowBadge)
}

function Update-WaveformOverlay {
    param(
        [double] $canvasW,
        [int] $totalSlices,
        [double] $totalDurationSec
    )
    if (-not $waveformCanvas -or $canvasW -lt 20.0) { return }

    if ($script:nowBadge -and $canvasW -ne $script:lastOverlayW) {
        $script:lastOverlayW = $canvasW
        [System.Windows.Controls.Canvas]::SetLeft($script:nowBadge, [Math]::Max(2.0, $canvasW - 36.0))
    }

    $markers = $script:trackMarkerSeconds
    $markerCount = if ($null -ne $markers) { $markers.Length } else { 0 }
    if ($markerCount -eq 0 -and $script:pinBadgePool.Count -eq 0) { return }

    $effectiveDuration = if ($totalDurationSec -gt 0.0) { $totalDurationSec } else { $totalSlices * 0.020 }
    $tSpan = if ($script:currentZoomSeconds -gt 0.0) { $script:currentZoomSeconds } else { [Math]::Max(1.0, $effectiveDuration) }
    $tStart = if ($script:currentZoomSeconds -gt 0.0) { $effectiveDuration - $script:currentZoomSeconds } else { 0.0 }

    $usedPins = 0
    if ($markerCount -gt 0 -and $tSpan -gt 0.0) {
        for ($m = 0; $m -lt $markerCount; $m++) {
            $tm = $markers[$m]
            if ($tm -lt $tStart -or $tm -gt ($tStart + $tSpan)) { continue }

            $mx = (($tm - $tStart) / $tSpan) * ($canvasW - 1.0)
            if ($usedPins -ge $script:pinBadgePool.Count) {
                $tb = New-Object System.Windows.Controls.TextBlock
                $tb.FontSize = 8
                $tb.FontWeight = [System.Windows.FontWeights]::Bold
                $tb.FontFamily = $script:rulerFontFamily
                $tb.Foreground = $script:brushPinText

                $bd = New-Object System.Windows.Controls.Border
                $bd.Background = $script:brushPinBg
                $bd.BorderBrush = $script:brushPinBorder
                $bd.BorderThickness = [System.Windows.Thickness]::new(1)
                $bd.CornerRadius = [System.Windows.CornerRadius]::new(3)
                $bd.Padding = [System.Windows.Thickness]::new(4, 1, 4, 1)
                $bd.Child = $tb
                [System.Windows.Controls.Canvas]::SetTop($bd, 2)
                [void]$waveformCanvas.Children.Add($bd)
                [void]$script:pinBadgePool.Add($bd)
            }

            $pin = $script:pinBadgePool[$usedPins]
            $pinTb = [System.Windows.Controls.TextBlock]$pin.Child
            $pinTb.Text = ($m + 1).ToString('D2')
            [System.Windows.Controls.Canvas]::SetLeft($pin, [Math]::Clamp($mx - 9.0, 2.0, [Math]::Max(2.0, $canvasW - 58.0)))
            $pin.Visibility = [System.Windows.Visibility]::Visible
            $usedPins++
        }
    }

    for ($p = $usedPins; $p -lt $script:pinBadgePool.Count; $p++) {
        $script:pinBadgePool[$p].Visibility = [System.Windows.Visibility]::Collapsed
    }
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
            $recSec = $session.CurrentRecordingSeconds
            $secInt = [int][Math]::Floor($recSec)
            if ($secInt -ne $script:lastSecInt) {
                $script:lastSecInt = $secInt
                $timeText.Text = [TimeSpan]::FromSeconds($secInt).ToString('hh\:mm\:ss')
            }
        }

        # MIDI Fader updates (dirty-checked)
        $ch1 = $session.Channel1Fader
        $ch2 = $session.Channel2Fader
        $xf = $session.Crossfader

        $ch1Q = [int][Math]::Round($ch1 * 100.0)
        if ($ch1Q -ne $script:lastCh1Q) {
            $script:lastCh1Q = $ch1Q
            $ch1FaderBar.Value = $ch1Q
            $ch1FaderText.Text = "$ch1Q %"
        }

        $ch2Q = [int][Math]::Round($ch2 * 100.0)
        if ($ch2Q -ne $script:lastCh2Q) {
            $script:lastCh2Q = $ch2Q
            $ch2FaderBar.Value = $ch2Q
            $ch2FaderText.Text = "$ch2Q %"
        }

        $xfQ = [int][Math]::Round($xf * 100.0)
        if ($xfQ -ne $script:lastXfQ) {
            $script:lastXfQ = $xfQ
            $crossfaderBar.Value = $xfQ
            $crossfaderText.Text = if ($xf -lt 0.40) { "Links (Deck 1)" } elseif ($xf -gt 0.60) { "Rechts (Deck 2)" } else { "Mitte" }
        }

        # Audibility badge (dirty-checked)
        if ($session.IsRecording) {
            $d1 = $session.Tracklist.Deck1.State -eq [DjStudio.Core.Tracklist.DeckPlayState]::ActivePlaying
            $d2 = $session.Tracklist.Deck2.State -eq [DjStudio.Core.Tracklist.DeckPlayState]::ActivePlaying
            $audKey = if ($d1 -and $d2) { "DECK 1 & 2 HÖRBAR" } elseif ($d1) { "DECK 1 HÖRBAR" } elseif ($d2) { "DECK 2 HÖRBAR" } else { "ÜBERGANG / DROPOUT" }
            if ($audKey -ne $script:lastAudStateKey) {
                $script:lastAudStateKey = $audKey
                $audibilityText.Text = $audKey
            }
        }

        # Real Audio Stereo Meters & True Peak / Clipping Detection (ITU-R BS.1770)
        $peakL = $session.PeakLeftDbfs
        $peakR = $session.PeakRightDbfs
        $tpL   = $session.TruePeakLeftDbfs
        $tpR   = $session.TruePeakRightDbfs
        $grDb  = if ($session.LimiterEnabled) { $session.LimiterGainReductionDb } else { 0.0 }

        $lvl1 = if ($peakL -gt -60.0) { $peakL } else { -60.0 }
        $lvl2 = if ($peakR -gt -60.0) { $peakR } else { -60.0 }
        $clampedTpL = if ($tpL -gt -60.0) { $tpL } else { -60.0 }
        $clampedTpR = if ($tpR -gt -60.0) { $tpR } else { -60.0 }
        $lvl1Q = [int][Math]::Round($lvl1 * 10.0)
        $lvl2Q = [int][Math]::Round($lvl2 * 10.0)
        $tpLQ  = [int][Math]::Round($clampedTpL * 10.0)
        $tpRQ  = [int][Math]::Round($clampedTpR * 10.0)
        $grQ   = [int][Math]::Round($grDb * 10.0)

        $metersChanged = ($lvl1Q -ne $script:lastLvl1Q) -or ($lvl2Q -ne $script:lastLvl2Q) -or
                         ($tpLQ -ne $script:lastTpLQ) -or ($tpRQ -ne $script:lastTpRQ) -or ($grQ -ne $script:lastGrQ)

        if ($lvl1Q -ne $script:lastLvl1Q) {
            $meterLeftBar.Value = $lvl1
            $meterLeftText.Text = if ($lvl1 -le -59.0) { "-inf dB" } else { "$($lvl1.ToString('F1')) dB" }
        }
        if ($lvl2Q -ne $script:lastLvl2Q) {
            $meterRightBar.Value = $lvl2
            $meterRightText.Text = if ($lvl2 -le -59.0) { "-inf dB" } else { "$($lvl2.ToString('F1')) dB" }
        }
        if ($peakDbfsText -and ($tpLQ -ne $script:lastTpLQ -or $tpRQ -ne $script:lastTpRQ)) {
            $t1 = if ($tpL -le -59.0) { "-inf" } else { $tpL.ToString("F1") }
            $t2 = if ($tpR -le -59.0) { "-inf" } else { $tpR.ToString("F1") }
            $peakDbfsText.Text = "L: $t1 | R: $t2 dBFS"
        }
        if ($meterGrText -and $grQ -ne $script:lastGrQ) {
            $grLabel = if ($grDb -ge 0.05) { "-$($grDb.ToString('F1')) dB" } else { "0.0 dB" }
            if ($script:lastGrText -ne $grLabel) {
                $script:lastGrText = $grLabel
                $meterGrText.Text = $grLabel
            }
        }

        $script:lastLvl1Q = $lvl1Q
        $script:lastLvl2Q = $lvl2Q
        $script:lastTpLQ  = $tpLQ
        $script:lastTpRQ  = $tpRQ
        $script:lastGrQ   = $grQ

        # Live True-Peak Limiter Status Badge
        Update-LimiterStatusBadge

        # Clipping Detection with 2-second latch (dirty-checked)
        $nowTicks = [System.Environment]::TickCount64
        $isClippingNow = $session.IsClipping -or ($session.PeakLeft -ge 0.999) -or ($session.PeakRight -ge 0.999) -or ($session.TruePeakLeft -ge 1.0) -or ($session.TruePeakRight -ge 1.0)
        if ($isClippingNow) {
            $script:clippingUntil = $nowTicks + 2000
        }
        if ($clippingIndicator) {
            $clipVis = $nowTicks -lt $script:clippingUntil
            if ($clipVis -ne $script:lastClipVis) {
                $script:lastClipVis = $clipVis
                $clippingIndicator.Visibility = if ($clipVis) { [System.Windows.Visibility]::Visible } else { [System.Windows.Visibility]::Collapsed }
            }
        }

        # 0. Compute zero-alloc telemetry snapshot (FFT, Vectorscope, Phase Correlation, BS.1770-4 LUFS)
        if ($null -ne $session.Telemetry) {
            $snap = $script:telemetrySnapshot
            $session.Telemetry.ComputeSnapshot($snap)

            # Update LUFS Readouts
            if ($momentaryLufsText) {
                $mStr = Format-LufsText $snap.MomentaryLufs
                if ($script:lastMomStr -ne $mStr) { $script:lastMomStr = $mStr; $momentaryLufsText.Text = $mStr }
            }
            if ($shortTermLufsText) {
                $sStr = Format-LufsText $snap.ShortTermLufs
                if ($script:lastStStr -ne $sStr) { $script:lastStStr = $sStr; $shortTermLufsText.Text = $sStr }
            }
            if ($integratedLufsText) {
                $iStr = Format-LufsText $snap.IntegratedLufs
                if ($script:lastIntStr -ne $iStr) { $script:lastIntStr = $iStr; $integratedLufsText.Text = $iStr }
            }

            # Update Phase Correlation Indicator (dirty-checked)
            $corr = [Math]::Clamp([double]$snap.PhaseCorrelation, -1.0, 1.0)
            $corrQ = [int][Math]::Round($corr * 100.0)
            $cw = if ($phaseTrackCanvas) { $phaseTrackCanvas.ActualWidth } else { 0.0 }
            if ($corrQ -ne $script:lastCorrQ -or $cw -ne $script:lastPhaseW) {
                $script:lastCorrQ = $corrQ
                $script:lastPhaseW = $cw
                $corrBrush = if ($corr -lt -0.2) { $script:brushPhaseBad } elseif ($corr -lt 0.2) { $script:brushPhaseWarn } else { $script:brushPhaseGood }
                if ($phaseCorrelationText) {
                    $cStr = if ($corr -ge 0.005) { "+$($corr.ToString('F2'))" } elseif ($corr -le -0.005) { $corr.ToString('F2') } else { "0.00" }
                    if ($script:lastCorrStr -ne $cStr) { $script:lastCorrStr = $cStr; $phaseCorrelationText.Text = $cStr }
                    $phaseCorrelationText.Foreground = $corrBrush
                }
                if ($cw -gt 4.0 -and $phaseThumbBorder -and $phaseFillRect) {
                    $centerX = $cw * 0.5
                    $thumbX = (($corr + 1.0) * 0.5) * $cw
                    $thumbW = $phaseThumbBorder.Width
                    [System.Windows.Controls.Canvas]::SetLeft($phaseThumbBorder, [Math]::Clamp($thumbX - ($thumbW * 0.5), 0.0, [Math]::Max(0.0, $cw - $thumbW)))
                    $phaseThumbBorder.Background = $corrBrush
                    $phaseFillRect.Fill = $corrBrush
                    if ($thumbX -ge $centerX) {
                        [System.Windows.Controls.Canvas]::SetLeft($phaseFillRect, $centerX)
                        $phaseFillRect.Width = [Math]::Max(0.0, $thumbX - $centerX)
                    }
                    else {
                        [System.Windows.Controls.Canvas]::SetLeft($phaseFillRect, $thumbX)
                        $phaseFillRect.Width = [Math]::Max(0.0, $centerX - $thumbX)
                    }
                }
            }

            # Render FFT Spectrum or Rolling Waterfall Spectrogram (skip when settled/unchanged & not resized)
            if (Ensure-PixelSurface $script:specSurface $spectrumImage) {
                if ($script:specVizMode -eq 'waterfall') {
                    if ($script:specSurface.JustResized -or $snap.SpectrogramVersion -ne $script:lastSpecVer) {
                        $script:lastSpecVer = $snap.SpectrogramVersion
                        [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderSpectrogram(
                            $snap.SpectrogramHistoryDb,
                            [DjStudio.Core.Audio.TelemetrySnapshot]::SpectrogramColumns,
                            $snap.SpectrogramHeadColumn,
                            $snap.SpectrogramFilledColumns,
                            [DjStudio.Core.Audio.TelemetrySnapshot]::SpectrumBandCount,
                            $script:specSurface.Pixels,
                            $script:specSurface.Width,
                            $script:specSurface.Height)
                        $script:specSurface.Bitmap.WritePixels($script:specSurface.DirtyRect, $script:specSurface.Pixels, $script:specSurface.Stride, 0)
                    }
                }
                elseif ($script:specSurface.JustResized -or $snap.SpectrumActive -or -not $script:specSettled) {
                    [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderFftSpectrum(
                        $snap.SpectrumBandsDb,
                        $snap.SpectrumPeakHoldDb,
                        $script:specSurface.Pixels,
                        $script:specSurface.Width,
                        $script:specSurface.Height)
                    $script:specSurface.Bitmap.WritePixels($script:specSurface.DirtyRect, $script:specSurface.Pixels, $script:specSurface.Stride, 0)
                    $script:specSettled = -not $snap.SpectrumActive
                }
            }

            # Render Stereo Vectorscope or Polar Goniometer Radar (skip once phosphor decay finishes)
            if (Ensure-PixelSurface $script:vecSurface $vectorscopeImage) {
                if ($snap.VectorSignalActive -and $snap.VectorCount -gt 0) {
                    $script:vecFadeFrames = 45
                }
                elseif ($script:vecSurface.JustResized -and $script:vecFadeFrames -eq 0) {
                    $script:vecFadeFrames = 1
                }

                if ($script:vecFadeFrames -gt 0) {
                    if ($script:vecVizMode -eq 'radar') {
                        [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderStereoGoniometer(
                            $snap.PanHistogram,
                            [DjStudio.Core.Audio.TelemetrySnapshot]::PanBinCount,
                            $script:vecSurface.Pixels,
                            $script:vecSurface.Width,
                            $script:vecSurface.Height)
                    }
                    else {
                        [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderVectorscope(
                            $snap.VectorX,
                            $snap.VectorY,
                            $snap.VectorCount,
                            $script:vecSurface.Pixels,
                            $script:vecSurface.Width,
                            $script:vecSurface.Height)
                    }
                    $script:vecSurface.Bitmap.WritePixels($script:vecSurface.DirtyRect, $script:vecSurface.Pixels, $script:vecSurface.Stride, 0)
                    $script:vecFadeFrames--
                }
            }

            # Render Zero-Crossing Triggered Oscilloscope or Secondary Waterfall + Crest Readout
            if ($crestFactorText) {
                $cFactorStr = "CREST $($snap.CrestFactorDb.ToString('F1'))dB"
                if ($script:lastCrestStr -ne $cFactorStr) {
                    $script:lastCrestStr = $cFactorStr
                    $crestFactorText.Text = $cFactorStr
                }
            }
            if (Ensure-PixelSurface $script:scopeSurface $scopeImage) {
                if ($script:scopeVizMode -eq 'spec') {
                    if ($script:scopeSurface.JustResized -or $snap.SpectrogramVersion -ne $script:lastScopeSpecVer) {
                        $script:lastScopeSpecVer = $snap.SpectrogramVersion
                        [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderSpectrogram(
                            $snap.SpectrogramHistoryDb,
                            [DjStudio.Core.Audio.TelemetrySnapshot]::SpectrogramColumns,
                            $snap.SpectrogramHeadColumn,
                            $snap.SpectrogramFilledColumns,
                            [DjStudio.Core.Audio.TelemetrySnapshot]::SpectrumBandCount,
                            $script:scopeSurface.Pixels,
                            $script:scopeSurface.Width,
                            $script:scopeSurface.Height)
                        $script:scopeSurface.Bitmap.WritePixels($script:scopeSurface.DirtyRect, $script:scopeSurface.Pixels, $script:scopeSurface.Stride, 0)
                    }
                }
                elseif ($script:scopeSurface.JustResized -or ($snap.VectorSignalActive -and $snap.ScopeCount -gt 1) -or -not $script:scopeSettled) {
                    [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderOscilloscope(
                        $snap.ScopeL,
                        $snap.ScopeR,
                        $snap.ScopeCount,
                        $script:scopeSurface.Pixels,
                        $script:scopeSurface.Width,
                        $script:scopeSurface.Height)
                    $script:scopeSurface.Bitmap.WritePixels($script:scopeSurface.DirtyRect, $script:scopeSurface.Pixels, $script:scopeSurface.Stride, 0)
                    $script:scopeSettled = -not $snap.VectorSignalActive
                }
            }

            # Render 60s Short-Term LUFS & Crest Sparkline (only redraws on new 500ms sample or resize)
            if (Ensure-PixelSurface $script:loudHistSurface $loudHistImage) {
                if ($script:loudHistSurface.JustResized -or $snap.LoudnessHistoryVersion -ne $script:lastLoudHistVer) {
                    $script:lastLoudHistVer = $snap.LoudnessHistoryVersion
                    [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderLoudnessHistory(
                        $snap.ShortTermHistoryLufs,
                        $snap.CrestHistoryDb,
                        $snap.LoudnessHistoryHead,
                        $snap.LoudnessHistoryFilled,
                        $script:loudHistSurface.Pixels,
                        $script:loudHistSurface.Width,
                        $script:loudHistSurface.Height)
                    $script:loudHistSurface.Bitmap.WritePixels($script:loudHistSurface.DirtyRect, $script:loudHistSurface.Pixels, $script:loudHistSurface.Stride, 0)
                }
            }
        }

        # Render Segmented LED Studio Meters WriteableBitmap (skip when quantized levels unchanged & not resized)
        if (Ensure-PixelSurface $script:mtrSurface $metersImage) {
            if ($metersChanged -or $script:mtrSurface.JustResized) {
                [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderStudioMeters(
                    $peakL, $peakR, $tpL, $tpR, $grDb,
                    $script:mtrSurface.Pixels,
                    $script:mtrSurface.Width,
                    $script:mtrSurface.Height)
                $script:mtrSurface.Bitmap.WritePixels($script:mtrSurface.DirtyRect, $script:mtrSurface.Pixels, $script:mtrSurface.Stride, 0)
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
                        $line.X1 = $lx; $line.Y1 = $rh - 5; $line.X2 = $lx; $line.Y2 = $rh
                        $line.Stroke = $script:brushRulerTick
                        $line.StrokeThickness = 1
                        [void]$timeRulerCanvas.Children.Add($line)

                        $tb = New-Object System.Windows.Controls.TextBlock
                        $tb.FontSize = 8.5
                        $tb.Foreground = $script:brushRulerText
                        $tb.FontFamily = $script:rulerFontFamily
                        if ($script:currentZoomSeconds -gt 0) {
                            $offset = $winSec - $t
                            $tb.Text = if ($offset -le 0.5) { "" } else { "-$([int]$offset)s" }
                        }
                        else {
                            $ts = [TimeSpan]::FromSeconds($t)
                            $tb.Text = if ($ts.TotalHours -ge 1) { $ts.ToString('hh\:mm\:ss') } else { $ts.ToString('mm\:ss') }
                        }
                        $labelX = [Math]::Min($rw - 34.0, [Math]::Max(2.0, $x - 14.0))
                        [System.Windows.Controls.Canvas]::SetLeft($tb, $labelX)
                        [System.Windows.Controls.Canvas]::SetTop($tb, 1)
                        [void]$timeRulerCanvas.Children.Add($tb)

                        $t += $tickStep
                    }
                }
            }
        }

        # 2. Render 3-Band RGB Spectral Waveform + Limiter GR Ribbon (only aggregate buckets when version/size/zoom/markers changed!)
        if (Ensure-PixelSurface $script:waveSurface $waveformImage) {
            $ww = $script:waveSurface.Width
            $wh = $script:waveSurface.Height
            $waveVerNow = $session.WaveformHistory.Version
            if ($script:waveSurface.JustResized -or $waveVerNow -ne $script:lastWaveVer -or $ww -ne $script:lastWaveW -or $wh -ne $script:lastWaveH -or $script:currentZoomSeconds -ne $script:lastWaveZoom -or $script:trackMarkersDirty) {
                $targetBuckets = [int][Math]::Min($ww, 1200)
                if ($targetBuckets -gt 0) {
                    if ($null -eq $script:waveformBuckets -or $script:waveformBuckets.Length -ne $targetBuckets) {
                        $script:waveformBuckets = [DjStudio.Core.Audio.WaveformBucket[]]::new($targetBuckets)
                    }

                    $totalSlices = $session.WaveformHistory.GetBuckets($script:waveformBuckets, $script:currentZoomSeconds)
                    $totalDur = $totalSlices * 0.020

                    $script:lastWaveVer = $waveVerNow
                    $script:lastWaveSlices = $totalSlices
                    $script:lastWaveW = $ww
                    $script:lastWaveH = $wh
                    $script:lastWaveZoom = $script:currentZoomSeconds

                    if ($script:waveVizMode -eq 'split') {
                        [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderWaveformSplitLR(
                            $script:waveformBuckets,
                            $totalSlices,
                            $script:currentZoomSeconds,
                            $totalDur,
                            $script:trackMarkerSeconds,
                            $script:waveSurface.Pixels,
                            $ww,
                            $wh)
                    }
                    elseif ($script:waveVizMode -eq 'dyn') {
                        [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderWaveformDynamics(
                            $script:waveformBuckets,
                            $totalSlices,
                            $script:currentZoomSeconds,
                            $totalDur,
                            $script:trackMarkerSeconds,
                            $script:waveSurface.Pixels,
                            $ww,
                            $wh)
                    }
                    else {
                        [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderWaveform3Band(
                            $script:waveformBuckets,
                            $totalSlices,
                            $script:currentZoomSeconds,
                            $totalDur,
                            $script:trackMarkerSeconds,
                            $script:waveSurface.Pixels,
                            $ww,
                            $wh)
                    }
                    $script:waveSurface.Bitmap.WritePixels($script:waveSurface.DirtyRect, $script:waveSurface.Pixels, $script:waveSurface.Stride, 0)

                    if ($waveformCanvas) {
                        Update-WaveformOverlay $waveformCanvas.ActualWidth $totalSlices $totalDur
                    }
                    $script:trackMarkersDirty = $false
                }
            }
        }

        # 2b. Preset 4 Dual-Timeline Full-Set Overview Ribbon (throttled ~200ms)
        if ($overviewBorder -and $overviewBorder.Visibility -eq [System.Windows.Visibility]::Visible) {
            if (Ensure-PixelSurface $script:overviewSurface $overviewImage) {
                $ovVerNow = $session.WaveformHistory.Version
                $ovElapsed = $nowTicks - $script:lastOverviewTicks
                if ($script:overviewSurface.JustResized -or $script:currentZoomSeconds -ne $script:lastOverviewZoom -or ($ovVerNow -ne $script:lastOverviewVer -and $ovElapsed -ge 200)) {
                    $script:lastOverviewTicks = $nowTicks
                    $script:lastOverviewVer = $ovVerNow
                    $script:lastOverviewZoom = $script:currentZoomSeconds

                    $ovTotalSlices = $session.WaveformHistory.GetBuckets($script:overviewBuckets, 0.0)
                    $ovDur = $ovTotalSlices * 0.020
                    [DjStudio.Core.Audio.TelemetryPixelRenderer]::RenderSetOverviewRibbon(
                        $script:overviewBuckets,
                        $ovTotalSlices,
                        $ovDur,
                        $script:currentZoomSeconds,
                        $script:trackMarkerSeconds,
                        $script:overviewSurface.Pixels,
                        $script:overviewSurface.Width,
                        $script:overviewSurface.Height)
                    $script:overviewSurface.Bitmap.WritePixels($script:overviewSurface.DirtyRect, $script:overviewSurface.Pixels, $script:overviewSurface.Stride, 0)

                    if ($overviewRangeTxt) {
                        $ovSpanStr = [TimeSpan]::FromSeconds($ovDur).ToString('hh\:mm\:ss')
                        $overviewRangeTxt.Text = "GESAMT-SET (00:00:00 – $ovSpanStr)"
                    }
                }
            }
        }

        $dropped = $session.DroppedAudioPackets
        $bufPct = if ($session.Audio.RingBuffer.Capacity -gt 0) { [int]($session.Audio.RingBuffer.Count * 100 / $session.Audio.RingBuffer.Capacity) } else { 0 }
        $dropKey = "$dropped|$bufPct"
        if ($dropKey -ne $script:lastDropoutKey) {
            $script:lastDropoutKey = $dropKey
            $dropoutText.Text = "Dropouts: $dropped | Puffer: $bufPct%"
        }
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
    $exportCsvBtn = $editorWin.FindName("ExportCsvButton")
    $exportTxtBtn = $editorWin.FindName("ExportTxtButton")
    $closeBtn     = $editorWin.FindName("CloseButton")

    $editorState = @{ SessionFolder = $null }
    $resolveEditorExportTarget = {
        $targetDir = $null
        if ($script:lastExportedSetDir -and [System.IO.Directory]::Exists($script:lastExportedSetDir)) {
            $targetDir = $script:lastExportedSetDir
        }
        else {
            if (-not $editorState.SessionFolder -or -not [System.IO.Directory]::Exists($editorState.SessionFolder)) {
                $folderName = "Tracklist_Export_$(Get-Date -Format 'yyyyMMdd_HHmmss')"
                $editorState.SessionFolder = [DjStudio.Core.Export.ExportPipeline]::ResolveUniqueSubdirectory($script:chosenOutputDir, $folderName)
            }
            $targetDir = $editorState.SessionFolder
        }
        if (-not [System.IO.Directory]::Exists($targetDir)) {
            [void][System.IO.Directory]::CreateDirectory($targetDir)
        }
        $baseName = if ($script:lastExportedAudioName) {
            [System.IO.Path]::GetFileNameWithoutExtension($script:lastExportedAudioName)
        } else {
            "Exported_Set"
        }
        return [PSCustomObject]@{
            Directory = $targetDir
            BaseName  = $baseName
        }
    }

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
            $target = & $resolveEditorExportTarget
            $cueFile = [DjStudio.Core.Export.ExportPipeline]::GetUniqueFilePath($target.Directory, $target.BaseName, ".cue")
            $audioRef = if ($script:lastExportedAudioName) { $script:lastExportedAudioName } else { "DJ_Set.wav" }
            [DjStudio.Core.Export.ExportPipeline]::WriteCueSheet($cueFile, $audioRef, [DjStudio.Core.Tracklist.TrackEntry[]]$editorTracks)
            [System.Windows.MessageBox]::Show($editorWin, "CUE-Sheet exportiert nach:`n$cueFile", "CUE Export", [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Information)
        })
    }

    if ($exportCsvBtn) {
        $exportCsvBtn.Add_Click({
            [void]$grid.CommitEdit([System.Windows.Controls.DataGridEditingUnit]::Row, $true)
            $target = & $resolveEditorExportTarget
            $csvFile = [DjStudio.Core.Export.ExportPipeline]::GetUniqueFilePath($target.Directory, "$($target.BaseName)_tracklist", ".csv")
            [DjStudio.Core.Export.ExportPipeline]::WriteTracklistCsv($csvFile, [DjStudio.Core.Tracklist.TrackEntry[]]$editorTracks)
            [System.Windows.MessageBox]::Show($editorWin, "CSV-Tracklist exportiert nach:`n$csvFile", "CSV Export", [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Information)
        })
    }

    if ($exportTxtBtn) {
        $exportTxtBtn.Add_Click({
            [void]$grid.CommitEdit([System.Windows.Controls.DataGridEditingUnit]::Row, $true)
            $target = & $resolveEditorExportTarget
            $txtFile = [DjStudio.Core.Export.ExportPipeline]::GetUniqueFilePath($target.Directory, "$($target.BaseName)_tracklist", ".txt")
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

# ----------------------------------------------------
# UI Theme & Structural Layout Presets (4 Nano Banana Concepts)
# ----------------------------------------------------
function Move-ElementToHost {
    param(
        [System.Windows.FrameworkElement] $Element,
        [System.Windows.Controls.Panel] $TargetHost
    )
    if ($null -eq $Element -or $null -eq $TargetHost) { return }
    $currentParent = $Element.Parent
    if ($currentParent -eq $TargetHost) { return }
    if ($currentParent -is [System.Windows.Controls.Panel]) {
        [void]$currentParent.Children.Remove($Element)
    }
    [void]$TargetHost.Children.Add($Element)
}

function Apply-UiPreset {
    param(
        [string] $PresetName,
        [switch] $PreserveSubViews
    )

    if (-not $PresetName) { $PresetName = 'ClubConsole' }
    $validPresets = @('ClubConsole', 'MasteringOled', 'TactileHardware', 'DualTimeline')
    if ($validPresets -notcontains $PresetName) { $PresetName = 'ClubConsole' }
    $script:activeUiPreset = $PresetName

    # Palettes per preset
    switch ($PresetName) {
        'MasteringOled' {
            $winBg  = New-FrozenBrush 255 5   7   10   # #05070A Pitch OLED
            $cardBg = New-FrozenBrush 255 10  14  22   # #0A0E16
            $subBg  = New-FrozenBrush 255 5   7   10   # #05070A
            $brd    = New-FrozenBrush 255 24  34  50   # #182232
            [DjStudio.Core.Audio.TelemetryPixelRenderer]::SetThemePalette(5, 7, 10, 18, 26, 40)
        }
        'TactileHardware' {
            $winBg  = New-FrozenBrush 255 18  20  24   # #121418 Anodized Charcoal
            $cardBg = New-FrozenBrush 255 26  29  36   # #1A1D24
            $subBg  = New-FrozenBrush 255 20  23  29   # #14171D
            $brd    = New-FrozenBrush 255 45  51  64   # #2D3340
            [DjStudio.Core.Audio.TelemetryPixelRenderer]::SetThemePalette(20, 23, 29, 34, 41, 52)
        }
        'DualTimeline' {
            $winBg  = New-FrozenBrush 255 10  13  20   # #0A0D14 Midnight Navy
            $cardBg = New-FrozenBrush 255 16  22  36   # #101624
            $subBg  = New-FrozenBrush 255 10  14  24   # #0A0E18
            $brd    = New-FrozenBrush 255 30  42  68   # #1E2A44
            [DjStudio.Core.Audio.TelemetryPixelRenderer]::SetThemePalette(10, 14, 24, 22, 34, 56)
        }
        default {
            $winBg  = New-FrozenBrush 255 9   11  16   # #090B10 Obsidian Dark Glass
            $cardBg = New-FrozenBrush 255 17  22  34   # #111622
            $subBg  = New-FrozenBrush 255 11  15  23   # #0B0F17
            $brd    = New-FrozenBrush 255 30  41  59   # #1E293B
            [DjStudio.Core.Audio.TelemetryPixelRenderer]::SetThemePalette(11, 15, 23, 23, 32, 48)
        }
    }

    $window.Background = $winBg
    if ($rootShellGrid) { $rootShellGrid.Background = $winBg }
    foreach ($card in @($topCmdBorder, $heroWaveBorder, $telSpecBorder, $telVecBorder, $telScopeBorder, $telLoudBorder, $bottomDeckBorder, $bottomTrkBorder, $leftRailBorder)) {
        if ($card) { $card.Background = $cardBg; $card.BorderBrush = $brd }
    }
    foreach ($sub in @($overviewBorder, $timeRulerBorder, $waveViewBorder)) {
        if ($sub) { $sub.Background = $subBg; $sub.BorderBrush = $brd }
    }

    # Structural Layout Switch
    if ($PresetName -eq 'TactileHardware') {
        if ($leftRailColumn) { $leftRailColumn.Width = [System.Windows.GridLength]::new(266) }
        if ($leftRailGapCol) { $leftRailGapCol.Width = [System.Windows.GridLength]::new(8) }
        if ($leftRailBorder) { $leftRailBorder.Visibility = [System.Windows.Visibility]::Visible }
        if ($bottomDeckCol)  { $bottomDeckCol.Width = [System.Windows.GridLength]::new(0) }
        if ($bottomGapCol)   { $bottomGapCol.Width = [System.Windows.GridLength]::new(0) }
        Move-ElementToHost $transPanel $leftRailTransHost
        Move-ElementToHost $bottomDeckBorder $leftRailMixerHost
        $recordButton.Width = 96; $pauseButton.Width = 68; $stopButton.Width = 66
    }
    else {
        Move-ElementToHost $transPanel $topTransHost
        Move-ElementToHost $bottomDeckBorder $bottomDeckHost
        if ($leftRailColumn) { $leftRailColumn.Width = [System.Windows.GridLength]::new(0) }
        if ($leftRailGapCol) { $leftRailGapCol.Width = [System.Windows.GridLength]::new(0) }
        if ($leftRailBorder) { $leftRailBorder.Visibility = [System.Windows.Visibility]::Collapsed }
        $deckWidth = if ($PresetName -eq 'MasteringOled') { 295 } else { 344 }
        if ($bottomDeckCol)  { $bottomDeckCol.Width = [System.Windows.GridLength]::new($deckWidth) }
        if ($bottomGapCol)   { $bottomGapCol.Width = [System.Windows.GridLength]::new(8) }
        $recordButton.Width = 122; $pauseButton.Width = 88; $stopButton.Width = 84
    }

    if ($overviewBorder) {
        $overviewBorder.Visibility = if ($PresetName -eq 'DualTimeline') {
            [System.Windows.Visibility]::Visible
        }
        else {
            [System.Windows.Visibility]::Collapsed
        }
    }

    # Set default recommended sub-visualizations for each UI preset (unless preserving user toggles)
    if (-not $PreserveSubViews) {
        switch ($PresetName) {
            'MasteringOled' {
                Set-WaveVizMode 'dyn'; Set-SpecVizMode 'fft'; Set-VecVizMode 'radar'; Set-ScopeVizMode 'spec'
            }
            'TactileHardware' {
                Set-WaveVizMode 'split'; Set-SpecVizMode 'fft'; Set-VecVizMode 'radar'; Set-ScopeVizMode 'osc'
            }
            'DualTimeline' {
                Set-WaveVizMode 'rgb'; Set-SpecVizMode 'waterfall'; Set-VecVizMode 'liss'; Set-ScopeVizMode 'osc'
            }
            default {
                Set-WaveVizMode 'rgb'; Set-SpecVizMode 'fft'; Set-VecVizMode 'liss'; Set-ScopeVizMode 'osc'
            }
        }
    }

    # Force immediate redraw of all visual surfaces
    $script:lastWaveVer = -1L
    $script:lastOverviewVer = -1L
    $script:specSettled = $false
    $script:scopeSettled = $false
    $script:vecFadeFrames = 2
    $script:lastLvl1Q = -9999
    $script:lastLoudHistVer = -1L
}

function Show-SettingsDialog {
    $dlgPath = Join-Path $srcDir 'UI\SettingsDialog.xaml'
    $dlgStream = [System.IO.File]::OpenRead($dlgPath)
    $dlg = [System.Windows.Markup.XamlReader]::Load($dlgStream)
    $dlgStream.Dispose()
    $dlg.Owner = $window

    $rClub   = $dlg.FindName('PresetClubConsoleRadio')
    $rOled   = $dlg.FindName('PresetMasteringOledRadio')
    $rTact   = $dlg.FindName('PresetTactileHardwareRadio')
    $rDual   = $dlg.FindName('PresetDualTimelineRadio')
    $cCeil   = $dlg.FindName('SettingsCeilingComboBox')
    $cZoom   = $dlg.FindName('SettingsDefaultZoomComboBox')
    $cFmt    = $dlg.FindName('SettingsDefaultFormatComboBox')
    $cMute   = $dlg.FindName('SettingsAutoMuteCheckBox')
    $cLoudOpt    = $dlg.FindName('SettingsLoudnessOptCheckBox')
    $cTargetLufs = $dlg.FindName('SettingsTargetLufsComboBox')
    $cMaxBoost   = $dlg.FindName('SettingsMaxBoostComboBox')
    $hGrid   = $dlg.FindName('SettingsHistoryGrid')
    $hCount  = $dlg.FindName('SettingsHistoryCountText')
    $hEmpty  = $dlg.FindName('SettingsHistoryEmptyText')
    $bHistOpenDir  = $dlg.FindName('HistoryOpenFolderButton')
    $bHistOpenFile = $dlg.FindName('HistoryOpenFileButton')
    $bHistClear    = $dlg.FindName('HistoryClearButton')
    $bCancel = $dlg.FindName('CancelSettingsButton')
    $bApply  = $dlg.FindName('ApplySettingsButton')

    $curPreset = if ($script:appSettings.UiPreset) { $script:appSettings.UiPreset } else { 'ClubConsole' }
    if ($rClub) { $rClub.IsChecked = ($curPreset -eq 'ClubConsole') }
    if ($rOled) { $rOled.IsChecked = ($curPreset -eq 'MasteringOled') }
    if ($rTact) { $rTact.IsChecked = ($curPreset -eq 'TactileHardware') }
    if ($rDual) { $rDual.IsChecked = ($curPreset -eq 'DualTimeline') }

    $ceilStr = $session.LimiterCeilingDbfs.ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture)
    if ($cCeil) {
        foreach ($it in $cCeil.Items) { if ($it.Tag -eq $ceilStr) { $cCeil.SelectedItem = $it; break } }
    }
    $zoomStr = [string][int]$script:currentZoomSeconds
    if ($cZoom) {
        foreach ($it in $cZoom.Items) { if ($it.Tag -eq $zoomStr) { $cZoom.SelectedItem = $it; break } }
    }
    $fmtStr = if ($formatCombo.SelectedItem) { [string]$formatCombo.SelectedItem.Tag } else { [string]$script:appSettings.DefaultFormat }
    if ($cFmt) {
        foreach ($it in $cFmt.Items) { if ($it.Tag -eq $fmtStr) { $cFmt.SelectedItem = $it; break } }
    }
    if ($cMute) { $cMute.IsChecked = [bool]$script:appSettings.MuteOutput }
    if ($cLoudOpt) { $cLoudOpt.IsChecked = [bool]$script:appSettings.EnableLoudnessOptimization }
    $lufsStr = ([double]$script:appSettings.TargetLufs).ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture)
    if ($cTargetLufs) {
        foreach ($it in $cTargetLufs.Items) { if ($it.Tag -eq $lufsStr) { $cTargetLufs.SelectedItem = $it; break } }
    }
    $boostStr = ([double]$script:appSettings.MaxBoostDb).ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture)
    if ($cMaxBoost) {
        foreach ($it in $cMaxBoost.Items) { if ($it.Tag -eq $boostStr) { $cMaxBoost.SelectedItem = $it; break } }
    }
    if ($cLoudOpt) {
        $isLoudOn = [bool]$cLoudOpt.IsChecked
        if ($cTargetLufs) { $cTargetLufs.IsEnabled = $isLoudOn }
        if ($cMaxBoost)   { $cMaxBoost.IsEnabled = $isLoudOn }
        $cLoudOpt.Add_Checked({
            if ($cTargetLufs) { $cTargetLufs.IsEnabled = $true }
            if ($cMaxBoost)   { $cMaxBoost.IsEnabled = $true }
        })
        $cLoudOpt.Add_Unchecked({
            if ($cTargetLufs) { $cTargetLufs.IsEnabled = $false }
            if ($cMaxBoost)   { $cMaxBoost.IsEnabled = $false }
        })
    }

    $updateHistoryButtons = {
        $sel = if ($hGrid) { $hGrid.SelectedItem } else { $null }
        $hasFolder = $false
        $hasFile = $false
        if ($sel) {
            if ($sel.SetDirectory -and [System.IO.Directory]::Exists($sel.SetDirectory)) {
                $hasFolder = $true
            }
            elseif ($sel.ExportFilePath) {
                $parentDir = [System.IO.Path]::GetDirectoryName($sel.ExportFilePath)
                if ($parentDir -and [System.IO.Directory]::Exists($parentDir)) { $hasFolder = $true }
            }
            if ($sel.ExportFilePath -and [System.IO.File]::Exists($sel.ExportFilePath)) {
                $hasFile = $true
            }
        }
        if ($bHistOpenDir)  { $bHistOpenDir.IsEnabled  = $hasFolder }
        if ($bHistOpenFile) { $bHistOpenFile.IsEnabled = $hasFile }
    }

    $refreshHistory = {
        $entries = [DjStudio.Core.Storage.RecordingHistoryStore]::Load($script:historyFilePath)
        $count = if ($entries) { $entries.Count } else { 0 }
        if ($hGrid) {
            $hGrid.ItemsSource = $entries
            if ($count -gt 0) { $hGrid.SelectedIndex = 0 } else { $hGrid.SelectedItem = $null }
        }
        if ($hCount) {
            $hCount.Text = if ($count -eq 1) { "1 Aufnahme" } else { "$count Aufnahmen" }
        }
        if ($hEmpty) {
            $hEmpty.Visibility = if ($count -eq 0) { [System.Windows.Visibility]::Visible } else { [System.Windows.Visibility]::Collapsed }
        }
        if ($bHistClear) {
            $bHistClear.IsEnabled = ($count -gt 0)
        }
        & $updateHistoryButtons
    }

    if ($hGrid) {
        $hGrid.Add_SelectionChanged({ & $updateHistoryButtons })
    }

    if ($bHistOpenDir) {
        $bHistOpenDir.Add_Click({
            $sel = if ($hGrid) { $hGrid.SelectedItem } else { $null }
            if (-not $sel) { return }
            $targetFolder = $null
            if ($sel.SetDirectory -and [System.IO.Directory]::Exists($sel.SetDirectory)) {
                $targetFolder = $sel.SetDirectory
            }
            elseif ($sel.ExportFilePath) {
                $parentDir = [System.IO.Path]::GetDirectoryName($sel.ExportFilePath)
                if ($parentDir -and [System.IO.Directory]::Exists($parentDir)) { $targetFolder = $parentDir }
            }
            if ($targetFolder) {
                Start-Process explorer.exe -ArgumentList @($targetFolder)
            }
        })
    }

    if ($bHistOpenFile) {
        $bHistOpenFile.Add_Click({
            $sel = if ($hGrid) { $hGrid.SelectedItem } else { $null }
            if ($sel -and $sel.ExportFilePath -and [System.IO.File]::Exists($sel.ExportFilePath)) {
                Start-Process explorer.exe -ArgumentList @("/select,`"$($sel.ExportFilePath)`"")
            }
        })
    }

    if ($bHistClear) {
        $bHistClear.Add_Click({
            $res = [System.Windows.MessageBox]::Show(
                $dlg,
                "Möchten Sie die gesamte Aufnahme-Historie wirklich leeren?`n(Exportierte Audio- und Tracklist-Dateien auf der Festplatte bleiben erhalten.)",
                "Historie leeren",
                [System.Windows.MessageBoxButton]::YesNo,
                [System.Windows.MessageBoxImage]::Question
            )
            if ($res -eq [System.Windows.MessageBoxResult]::Yes) {
                [DjStudio.Core.Storage.RecordingHistoryStore]::Clear($script:historyFilePath)
                & $refreshHistory
            }
        })
    }

    & $refreshHistory

    if ($bCancel) { $bCancel.Add_Click({ $dlg.Close() }) }
    if ($bApply) {
        $bApply.Add_Click({
            $chosenPreset = 'ClubConsole'
            if ($rOled -and $rOled.IsChecked) { $chosenPreset = 'MasteringOled' }
            elseif ($rTact -and $rTact.IsChecked) { $chosenPreset = 'TactileHardware' }
            elseif ($rDual -and $rDual.IsChecked) { $chosenPreset = 'DualTimeline' }

            $chosenCeil = if ($cCeil.SelectedItem) { [double]::Parse([string]$cCeil.SelectedItem.Tag, [System.Globalization.CultureInfo]::InvariantCulture) } else { -1.0 }
            $chosenZoom = if ($cZoom.SelectedItem) { [double]::Parse([string]$cZoom.SelectedItem.Tag, [System.Globalization.CultureInfo]::InvariantCulture) } else { 60.0 }
            $chosenFmt  = if ($cFmt.SelectedItem)  { [string]$cFmt.SelectedItem.Tag } else { 'mp3_320' }
            $chosenMute = if ($cMute) { [bool]$cMute.IsChecked } else { $false }
            $chosenLoudOpt    = if ($cLoudOpt) { [bool]$cLoudOpt.IsChecked } else { $true }
            $chosenTargetLufs = if ($cTargetLufs -and $cTargetLufs.SelectedItem) { [double]::Parse([string]$cTargetLufs.SelectedItem.Tag, [System.Globalization.CultureInfo]::InvariantCulture) } else { -14.0 }
            $chosenMaxBoost   = if ($cMaxBoost -and $cMaxBoost.SelectedItem) { [double]::Parse([string]$cMaxBoost.SelectedItem.Tag, [System.Globalization.CultureInfo]::InvariantCulture) } else { 12.0 }

            $script:appSettings.UiPreset = $chosenPreset
            $script:appSettings.LimiterCeilingDbfs = $chosenCeil
            $script:appSettings.DefaultZoomSeconds = $chosenZoom
            $script:appSettings.DefaultFormat = $chosenFmt
            $script:appSettings.MuteOutput = $chosenMute
            $script:appSettings.EnableLoudnessOptimization = $chosenLoudOpt
            $script:appSettings.TargetLufs = $chosenTargetLufs
            $script:appSettings.MaxBoostDb = $chosenMaxBoost
            Save-AppSettings $script:appSettings

            $session.LimiterCeilingDbfs = $chosenCeil
            if ($limiterCheckBox) { $limiterCheckBox.Content = "Limiter $($chosenCeil.ToString('F1')) dBTP" }
            if ($railCeilingTxt) { $railCeilingTxt.Text = "$($chosenCeil.ToString('F1')) dBTP" }
            Update-LimiterStatusBadge

            $script:currentZoomSeconds = $chosenZoom
            Update-ZoomStyles

            foreach ($it in $formatCombo.Items) {
                if ($it.Tag -eq $chosenFmt) { $formatCombo.SelectedItem = $it; break }
            }
            if ($muteOutputBox -and $muteOutputBox.IsEnabled) { $muteOutputBox.IsChecked = $chosenMute }

            Apply-UiPreset $chosenPreset
            $statusMsgText.Text = "✔ Design '$chosenPreset' & Einstellungen angewendet."
            $dlg.Close()
        })
    }

    Fit-WindowToWorkArea $dlg
    [void]$dlg.ShowDialog()
}

if ($settingsBtn) { $settingsBtn.Add_Click({ Show-SettingsDialog }) }

# Apply saved zoom & UI preset at startup
$script:currentZoomSeconds = [double]$script:appSettings.DefaultZoomSeconds
Update-ZoomStyles
Apply-UiPreset $script:appSettings.UiPreset

# Apply the latest Rekordbox snapshot on the UI thread.
$metaTimer = New-Object System.Windows.Threading.DispatcherTimer
$metaTimer.Interval = [TimeSpan]::FromMilliseconds(400)
$metaTimer.Add_Tick({
        $decks = $metadata.ReadDecks()
        $session.UpdateRekordboxDecks($decks)
        Update-LiveDeckStage $decks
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
