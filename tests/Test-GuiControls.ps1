#requires -Version 7.0
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase

if (-not ([System.Management.Automation.PSTypeName]'DjStudio.Core.Session.RecordingSession').Type) {
    $csFiles = Get-ChildItem -Path src -Filter *.cs -Recurse | Select-Object -ExpandProperty FullName
    Add-Type -Path $csFiles
}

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
    "WaveformCanvas"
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

$editorControls = @("TracksDataGrid", "ExportCueButton", "CloseButton")
foreach ($c in $editorControls) {
    $ctrl = $w2.FindName($c)
    if ($ctrl -eq $null) {
        throw "Missing control in MiniEditorWindow: $c"
    }
}
Write-Host "All $($editorControls.Count) MiniEditor controls verified."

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
