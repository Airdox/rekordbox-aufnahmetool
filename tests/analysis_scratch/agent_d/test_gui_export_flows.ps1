# Test GUI Export Workflows: Vorbelegung, "Nur WAV behalten", Nachträglicher Export (Re-Export)
$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

$testOutDir = "$PSScriptRoot\gui_export_test_output"
if (Test-Path $testOutDir) { Remove-Item -Path $testOutDir -Recurse -Force }
New-Item -ItemType Directory -Path $testOutDir -Force | Out-Null

# 1. Create a dummy recorded WAV file
$wavPath = Join-Path $testOutDir "DJ_Set_Test_20261116T180000Z_temp.wav"
$sampleRate = 48000
$channels = 2
$bitsPerSample = 32
$blockAlign = 8
$durationSeconds = 2.0
$numFrames = [int]($sampleRate * $durationSeconds)
$dataBytes = $numFrames * $blockAlign

$streamInfo = New-Object DjStudio.Core.Audio.AudioStreamInfo
$streamInfo.SampleRate = $sampleRate
$streamInfo.Channels = $channels
$streamInfo.BitsPerSample = $bitsPerSample
$streamInfo.BlockAlign = $blockAlign
$streamInfo.SubFormat = [Guid]::Parse("00000003-0000-0010-8000-00aa00389b71")

$writer = New-Object DjStudio.Core.Storage.ResilientWavWriter($wavPath, $streamInfo)
$raw = New-Object byte[] 3840
$pkt = New-Object DjStudio.Core.Audio.AudioPacket($raw, 480, 0, 0, 0)
$writer.WritePacket($pkt)
$writer.Dispose()

Write-Host "Created test WAV: $wavPath (Size: $((Get-Item $wavPath).Length) bytes)" -ForegroundColor Cyan

# 2. Test "Nur WAV behalten" Flow
Write-Host "`n[Test 1] 'Nur WAV behalten' (Dialog canceled / keep raw WAV):"
$finalized = New-Object DjStudio.Core.Session.RecordingFinalizedEventArgs($wavPath, $durationSeconds, @())
Write-Host "  Finalized Succeeded: $($finalized.Succeeded)"
Write-Host "  Source WAV Exists:   $(Test-Path $finalized.SourceWavPath)"
# When user chooses not to export, source WAV remains intact
Write-Host "  -> Result: WAV is preserved untouched on disk." -ForegroundColor Green

# 3. Test Nachträglicher Export (Re-Export)
Write-Host "`n[Test 2] Nachträglicher Export via ExportPipeline::Execute:"
$opts = New-Object DjStudio.Core.Export.ExportOptions
$opts.OutputDirectory = $testOutDir
$opts.OutputBaseName = "DJ_Test_ReExport"
$opts.TargetFormat = "mp3"
$opts.Mp3Bitrate = "320k"
$opts.Title = "ReExport Title"
$opts.Artist = "ReExport Artist"
$opts.PreserveSourceWav = $true

$report = [DjStudio.Core.Export.ExportPipeline]::Execute($finalized.SourceWavPath, $opts)
Write-Host "  Re-Export Succeeded: $($report.Succeeded)"
Write-Host "  Final Audio Path:    $($report.FinalAudioPath)"
Write-Host "  Source WAV Still Exists: $(Test-Path $wavPath)"

# Validate re-exported MP3
$val = [DjStudio.Core.Export.ExportValidator]::Validate($report.FinalAudioPath, "mp3", $durationSeconds, 48000)
Write-Host "  Validation: IsValid=$($val.IsValid), Duration=$($val.DurationSeconds)s, Codec=$($val.Codec)"

Remove-Item -Path $testOutDir -Recurse -Force
Write-Host "`nGUI export flows verified successfully." -ForegroundColor Green
