#requires -Version 7.0
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase

& (Join-Path $PSScriptRoot '..\src\Import-DjStudioCore.ps1')

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "V3 SPECIFIC INTEGRATION TEST: METADATA & PUBLISHING" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

# 1. Verify MetadataDialog XAML Controls
$metaXamlPath = Join-Path $PSScriptRoot '..\src\UI\MetadataDialog.xaml'
$stream = [System.IO.File]::OpenRead($metaXamlPath)
$metaWin = [System.Windows.Markup.XamlReader]::Load($stream)
$stream.Dispose()

$expectedMetaControls = @(
    "TitleTextBox", "ArtistTextBox", "AlbumTextBox", "GenreTextBox",
    "YearTextBox", "DateTextBox", "CommentTextBox", "FilenameTextBox",
    "DialogFormatComboBox", "OutputDirTextBox", "BrowseFolderButton",
    "DialogLoudnessOptCheckBox", "DialogTargetLufsComboBox", "DialogMaxBoostComboBox",
    "SummaryTextBlock", "SaveButton", "CancelButton"
)

foreach ($ctrlName in $expectedMetaControls) {
    $c = $metaWin.FindName($ctrlName)
    if ($null -eq $c) {
        throw "Missing control in MetadataDialog.xaml: $ctrlName"
    }
}
Write-Host "[PASS] MetadataDialog XAML: All $($expectedMetaControls.Count) controls verified." -ForegroundColor Green

# Verify MetadataDialog dark ComboBox & Button styles
$metaComboStyle = $metaWin.Resources[[System.Windows.Controls.ComboBox]]
$metaComboItemStyle = $metaWin.Resources[[System.Windows.Controls.ComboBoxItem]]
$metaBtnStyle = $metaWin.Resources[[System.Windows.Controls.Button]]
$metaPrimaryBtnStyle = $metaWin.Resources["PrimaryCyanButton"]
if ($null -eq $metaComboStyle -or $null -eq $metaComboItemStyle -or $null -eq $metaBtnStyle -or $null -eq $metaPrimaryBtnStyle) {
    throw "MetadataDialog.xaml is missing required dark ComboBox or Button styles!"
}
$metaComboBg = $metaComboStyle.Setters | Where-Object { $_ -is [System.Windows.Setter] -and $_.Property.Name -eq 'Background' } | Select-Object -First 1
if ($null -eq $metaComboBg -or $metaComboBg.Value.ToString() -ne "#FF27272A") {
    throw "MetadataDialog.xaml ComboBox dark Background (#27272A) not configured!"
}
Write-Host "[PASS] MetadataDialog XAML: Dark ComboBox & Button styles verified." -ForegroundColor Green

# 1b. Verify MiniEditorWindow XAML Loads Cleanly & Contains Dark Button/DataGrid Styles
$miniXamlPath = Join-Path $PSScriptRoot '..\src\UI\MiniEditorWindow.xaml'
$streamMini = [System.IO.File]::OpenRead($miniXamlPath)
$miniWin = [System.Windows.Markup.XamlReader]::Load($streamMini)
$streamMini.Dispose()

foreach ($ctrlName in @("TracksDataGrid", "ExportCueButton", "ExportCsvButton", "CloseButton")) {
    if ($null -eq $miniWin.FindName($ctrlName)) {
        throw "Missing control in MiniEditorWindow.xaml: $ctrlName"
    }
}
$miniBtnStyle = $miniWin.Resources[[System.Windows.Controls.Button]]
$miniHdrStyle = $miniWin.Resources[[System.Windows.Controls.Primitives.DataGridColumnHeader]]
$miniRowStyle = $miniWin.Resources[[System.Windows.Controls.DataGridRow]]
$miniCellStyle = $miniWin.Resources[[System.Windows.Controls.DataGridCell]]
$miniEditStyle = $miniWin.Resources["DataGridEditBoxStyle"]
if ($null -eq $miniBtnStyle -or $null -eq $miniHdrStyle -or $null -eq $miniRowStyle -or $null -eq $miniCellStyle -or $null -eq $miniEditStyle) {
    throw "MiniEditorWindow.xaml is missing required dark Button or DataGrid styles!"
}
Write-Host "[PASS] MiniEditorWindow XAML: Loaded cleanly with dark Button & DataGrid styles." -ForegroundColor Green

# 2. Verify MainWindow Prio 5 & Limiter Controls
$mainXamlPath = Join-Path $PSScriptRoot '..\src\UI\MainWindow.xaml'
$stream2 = [System.IO.File]::OpenRead($mainXamlPath)
$mainWin = [System.Windows.Markup.XamlReader]::Load($stream2)
$stream2.Dispose()

$prio5Controls = @(
    "PeakDbfsText", "ClippingIndicator", "WaveformCanvas", "TimeRulerCanvas", "Zoom60sButton", "ReExportButton",
    "LimiterCheckBox", "LimiterStatusBadge", "LimiterStatusText"
)
foreach ($ctrlName in $prio5Controls) {
    $c = $mainWin.FindName($ctrlName)
    if ($null -eq $c) {
        throw "Missing Prio 5 / Limiter control in MainWindow.xaml: $ctrlName"
    }
}
Write-Host "[PASS] MainWindow XAML: Prio 5 True Peak, Clipping, Waveform & Limiter controls verified." -ForegroundColor Green

# 3. Test One Final Audio File Rule & Companion Files
$testDir = Join-Path ([System.IO.Path]::GetTempPath()) "dj_test_v3_$([Guid]::NewGuid().ToString('N'))"
[System.IO.Directory]::CreateDirectory($testDir) | Out-Null

try {
    # Create 1.5s synthetic source WAV simulating recorded session
    $tempWav = Join-Path $testDir "session_temp.wav"
    $w = [DjStudio.Core.Storage.ResilientWavWriter]::new($tempWav, 2, 48000, 16, $false)
    try {
        $buf = New-Object byte[] (48000 * 4) # 1 sec
        $w.WriteBytes($buf, 0, $buf.Length)
        $w.Checkpoint()
    }
    finally {
        $w.Dispose()
    }

    if (-not (Test-Path $tempWav)) { throw "Temp WAV could not be created!" }

    $track1 = New-Object DjStudio.Core.Tracklist.TrackEntry
    $track1.Id = 1
    $track1.DeckNumber = 1
    $track1.Title = "Solarstone - Seven Cities"
    $track1.Artist = "Solarstone"
    $track1.StartSeconds = 0.0
    $track1.EndSeconds = 1.0
    $track1.IsConfident = $true
    $tracks = [DjStudio.Core.Tracklist.TrackEntry[]]@($track1)

    $options = New-Object DjStudio.Core.Export.ExportOptions
    $options.TargetFormat = "mp3"
    $options.Mp3Bitrate = "320k"
    $options.OutputDirectory = $testDir
    $options.OutputBaseName = "My_Epic_Set_2026"
    $options.PreserveSourceWav = $false # ONE FINAL AUDIO FILE RULE
    $options.Tracklist = $tracks
    $options.Title = "My Epic Set"
    $options.Artist = "DJ Master"
    $options.Album = "Winter Sessions"
    $options.Genre = "Trance"
    $options.Year = "2026"
    $options.Date = "2026-11-16"
    $options.Comment = "Recorded live with DJ Recording Studio"

    $report = [DjStudio.Core.Export.ExportPipeline]::Execute($tempWav, $options)

    if (-not $report.Succeeded) {
        throw "ExportPipeline failed: $($report.ErrorMessage)"
    }

    # Verify final audio file exists
    $finalAudio = Join-Path $testDir "My_Epic_Set_2026.mp3"
    if (-not (Test-Path $finalAudio)) {
        throw "Expected final audio file not found: $finalAudio"
    }

    # Verify ONE FINAL AUDIO FILE RULE: Source temp WAV MUST be deleted
    if (Test-Path $tempWav) {
        throw "VIOLATION: Source temp WAV was NOT deleted after successful export: $tempWav"
    }

    # Verify NO .partial or .tmp_* files left behind
    $leftoverPartials = Get-ChildItem -Path $testDir -Filter "*.partial"
    if ($leftoverPartials.Count -gt 0) {
        throw "VIOLATION: Leftover .partial files found in output directory!"
    }
    $leftoverTmps = Get-ChildItem -Path $testDir -Filter ".tmp_*"
    if ($leftoverTmps.Count -gt 0) {
        throw "VIOLATION: Leftover .tmp_* files found in output directory!"
    }

    # Verify CUE sheet references MP3 and has metadata headers
    $cueFile = Join-Path $testDir "My_Epic_Set_2026.cue"
    if (-not (Test-Path $cueFile)) { throw "CUE sheet was not generated!" }
    $cueContent = Get-Content $cueFile -Raw
    if ($cueContent -notmatch 'PERFORMER "DJ Master"') { throw "CUE missing PERFORMER header" }
    if ($cueContent -notmatch 'TITLE "My Epic Set"') { throw "CUE missing TITLE header" }
    if ($cueContent -notmatch 'REM GENRE "Trance"') { throw "CUE missing REM GENRE" }
    if ($cueContent -notmatch 'FILE "My_Epic_Set_2026\.mp3" MP3') { throw "CUE does not reference final MP3 file" }

    # Verify TXT tracklist has metadata headers
    $txtFile = Join-Path $testDir "My_Epic_Set_2026_tracklist.txt"
    if (-not (Test-Path $txtFile)) { throw "TXT tracklist was not generated!" }
    $txtContent = Get-Content $txtFile -Raw
    if ($txtContent -notmatch 'Mix:\s+My Epic Set') { throw "TXT missing Mix header" }
    if ($txtContent -notmatch 'DJ:\s+DJ Master') { throw "TXT missing DJ header" }

    # Verify CSV tracklist exists and contains track title/artist
    if (-not $report.CsvTracklistPath -or -not (Test-Path $report.CsvTracklistPath)) {
        throw "CSV tracklist was not generated! Path: $($report.CsvTracklistPath)"
    }
    $csvContent = Get-Content $report.CsvTracklistPath -Raw
    if ($csvContent -notmatch 'Solarstone - Seven Cities' -or $csvContent -notmatch 'Solarstone') {
        throw "CSV tracklist missing expected track title or artist!"
    }

    Write-Host "[PASS] One Final Audio File Rule: Only .mp3 exists, temp WAV & partials deleted." -ForegroundColor Green
    Write-Host "[PASS] Companion Files: CUE, TXT & CSV contain complete mix metadata & tracklist." -ForegroundColor Green
}
finally {
    if (Test-Path $testDir) {
        Remove-Item -Path $testDir -Recurse -Force
    }
}

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "ALL V3 INTEGRATION TESTS PASSED SUCCESSFULLY!" -ForegroundColor Green
Write-Host "==================================================" -ForegroundColor Cyan
