#requires -Version 7.0
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase

& (Join-Path $PSScriptRoot '..\src\Import-DjStudioCore.ps1')

# 1. Parse MainWindow XAML
$xamlMain = Join-Path 'src' 'UI/MainWindow.xaml'
$s1 = [System.IO.File]::OpenRead($xamlMain)
$w1 = [System.Windows.Markup.XamlReader]::Load($s1)
$s1.Dispose()
Write-Host "MainWindow XAML loaded: $($w1.Title)"

# Check controls exist
$requiredControls = @(
    "EndpointComboBox", "FormatComboBox", "RecordButton", "PauseButton", "StopButton",
    "OpenFolderButton", "OpenEditorButton", "ExportTracklistButton", "TimeTextBlock",
    "DiskSpaceTextBlock", "MeterLeftBar", "MeterRightBar", "MeterLeftText", "MeterRightText",
    "Ch1FaderBar", "Ch2FaderBar", "CrossfaderBar", "Ch1FaderText", "Ch2FaderText", "CrossfaderText",
    "AudibilityStatusText", "TrackListView", "TrackCountText", "StatusMessageText", "DropoutText",
    "WaveformCanvas", "MuteOutputCheckBox", "ReExportButton", "TimeRulerCanvas",
    "Zoom15sButton", "Zoom30sButton", "Zoom60sButton", "Zoom3mButton", "ZoomAllButton",
    "LimiterCheckBox", "LimiterStatusBadge", "LimiterStatusText",
    "WaveformImage", "SpectrumImage", "VectorscopeImage", "MetersImage",
    "PhaseTrackCanvas", "PhaseFillRect", "PhaseThumbBorder", "PhaseCorrelationText",
    "MomentaryLufsText", "ShortTermLufsText", "IntegratedLufsText", "MeterGrText",
    "Deck1TitleText", "Deck2TitleText", "Deck1PlayDot", "Deck2PlayDot", "StatusDot",
    "WaveModeRgbButton", "WaveModeSplitButton", "WaveModeDynButton",
    "SpecModeFftButton", "SpecModeWaterfallButton", "VecModeLissButton", "VecModeRadarButton",
    "ScopeModeOscButton", "ScopeModeSpecButton", "ScopeImage", "LoudnessHistoryImage", "CrestFactorText",
    "SettingsButton", "LeftHardwareRailBorder", "OverviewRibbonBorder", "OverviewImage"
)

foreach ($c in $requiredControls) {
    $ctrl = $w1.FindName($c)
    if ($ctrl -eq $null) {
        throw "Missing control in MainWindow: $c"
    }
}
Write-Host "All $($requiredControls.Count) MainWindow controls verified."

# 2. Parse MiniEditorWindow XAML
$xamlEditor = Join-Path 'src' 'UI/MiniEditorWindow.xaml'
$s2 = [System.IO.File]::OpenRead($xamlEditor)
$w2 = [System.Windows.Markup.XamlReader]::Load($s2)
$s2.Dispose()
Write-Host "MiniEditorWindow XAML loaded: $($w2.Title)"

$editorControls = @("TracksDataGrid", "ExportCueButton", "ExportCsvButton", "CloseButton")
foreach ($c in $editorControls) {
    $ctrl = $w2.FindName($c)
    if ($ctrl -eq $null) {
        throw "Missing control in MiniEditorWindow: $c"
    }
}
Write-Host "All $($editorControls.Count) MiniEditor controls verified."

# Verify dark Button & DataGrid styles in MiniEditorWindow
$editorBtnStyle = $w2.Resources[[System.Windows.Controls.Button]]
$editorHdrStyle = $w2.Resources[[System.Windows.Controls.Primitives.DataGridColumnHeader]]
$editorRowStyle = $w2.Resources[[System.Windows.Controls.DataGridRow]]
$editorCellStyle = $w2.Resources[[System.Windows.Controls.DataGridCell]]
$editorEditStyle = $w2.Resources["DataGridEditBoxStyle"]
if ($null -eq $editorBtnStyle -or $null -eq $editorHdrStyle -or $null -eq $editorRowStyle -or $null -eq $editorCellStyle -or $null -eq $editorEditStyle) {
    throw "Missing dark Button or DataGrid styles in MiniEditorWindow.xaml!"
}
$tracksGrid = $w2.FindName("TracksDataGrid")
if ($tracksGrid.Background.ToString() -ne "#FF121214" -or $tracksGrid.RowBackground.ToString() -ne "#FF18181B") {
    throw "TracksDataGrid is missing expected dark background colors!"
}
Write-Host "MiniEditorWindow dark Button & DataGrid styles verified."

# 2b. Parse MetadataDialog XAML and verify dark ComboBox & Button styles
$xamlMeta = Join-Path 'src' 'UI/MetadataDialog.xaml'
$s3 = [System.IO.File]::OpenRead($xamlMeta)
$w3 = [System.Windows.Markup.XamlReader]::Load($s3)
$s3.Dispose()
Write-Host "MetadataDialog XAML loaded: $($w3.Title)"

$metaBtnStyle = $w3.Resources[[System.Windows.Controls.Button]]
$metaComboStyle = $w3.Resources[[System.Windows.Controls.ComboBox]]
$metaComboItemStyle = $w3.Resources[[System.Windows.Controls.ComboBoxItem]]
if ($null -eq $metaBtnStyle -or $null -eq $metaComboStyle -or $null -eq $metaComboItemStyle) {
    throw "Missing dark Button or ComboBox styles in MetadataDialog.xaml!"
}
$comboBgSetter = $metaComboStyle.Setters | Where-Object { $_ -is [System.Windows.Setter] -and $_.Property.Name -eq 'Background' } | Select-Object -First 1
$btnBgSetter = $metaBtnStyle.Setters | Where-Object { $_ -is [System.Windows.Setter] -and $_.Property.Name -eq 'Background' } | Select-Object -First 1
if ($null -eq $comboBgSetter -or $comboBgSetter.Value.ToString() -ne "#FF27272A") {
    throw "MetadataDialog ComboBox style missing dark Background (#27272A)!"
}
if ($null -eq $btnBgSetter -or $btnBgSetter.Value.ToString() -ne "#FF27272A") {
    throw "MetadataDialog Button style missing dark Background (#27272A)!"
}
Write-Host "MetadataDialog dark ComboBox & Button styles verified."

# 2c. Parse SettingsDialog XAML and verify all 4 UI Preset cards & controls
$xamlSettings = Join-Path 'src' 'UI/SettingsDialog.xaml'
$s4 = [System.IO.File]::OpenRead($xamlSettings)
$w4 = [System.Windows.Markup.XamlReader]::Load($s4)
$s4.Dispose()
Write-Host "SettingsDialog XAML loaded: $($w4.Title)"

$settingsControls = @(
    "PresetClubConsoleRadio", "PresetMasteringOledRadio",
    "PresetTactileHardwareRadio", "PresetDualTimelineRadio",
    "SettingsCeilingComboBox", "SettingsDefaultZoomComboBox", "SettingsDefaultFormatComboBox",
    "SettingsAutoMuteCheckBox",
    "SettingsLoudnessOptCheckBox", "SettingsTargetLufsComboBox", "SettingsMaxBoostComboBox",
    "SettingsHistoryGrid", "SettingsHistoryCountText", "SettingsHistoryEmptyText",
    "HistoryOpenFolderButton", "HistoryOpenFileButton", "HistoryClearButton",
    "CancelSettingsButton", "ApplySettingsButton"
)
foreach ($c in $settingsControls) {
    if ($null -eq $w4.FindName($c)) {
        throw "Missing control in SettingsDialog: $c"
    }
}
Write-Host "All $($settingsControls.Count) SettingsDialog controls verified."

# 3. Test Session & CUE Export pipeline integration
$session = New-Object DjStudio.Core.Session.RecordingSession
$tracks = $session.Tracklist.ConfirmedTracks

$tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) "test_gui_export_$([Guid]::NewGuid().ToString('N'))"
[System.IO.Directory]::CreateDirectory($tmpDir) | Out-Null
$cuePath = Join-Path $tmpDir "test_set.cue"

[DjStudio.Core.Export.ExportPipeline]::WriteCueSheet($cuePath, "Set.wav", $tracks)
if (-not (Test-Path $cuePath)) {
    throw "CUE sheet was not written!"
}
$cueContent = Get-Content $cuePath -Raw
Write-Host "Generated CUE Sheet successfully:"
Write-Host $cueContent
Remove-Item -Path $tmpDir -Recurse -Force

Write-Host "GUI & Mini-Editor Verification Test PASSED!" -ForegroundColor Green
