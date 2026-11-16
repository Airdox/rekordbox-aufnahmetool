#requires -Version 7.0
<#
.SYNOPSIS
    Isoliertes Testskript für Exportvalidierung, 2%-Toleranzfalle und Dateisicherheit.
    WICHTIG: Ändert keinen bestehenden Anwendungscode und greift keine echten Aufnahmen an.
#>

$ErrorActionPreference = 'Stop'
$scratchDir = $PSScriptRoot
$workDir = Join-Path $scratchDir "run_workspace"

Write-Host "=== Subagent B: Export-Sicherheit & Validierungs-Testsuite ===" -ForegroundColor Cyan
Write-Host "Workspace: $workDir"

if (Test-Path $workDir) {
    Remove-Item $workDir -Recurse -Force
}
New-Item -ItemType Directory -Path $workDir -Force | Out-Null

# Import core assemblies
$repoRoot = Resolve-Path (Join-Path $scratchDir "..\..\..")
& (Join-Path $repoRoot "src\Import-DjStudioCore.ps1")

function Generate-SyntheticWav {
    param(
        [string]$Path,
        [double]$DurationSeconds = 5.0,
        [int]$SampleRate = 48000,
        [int]$Channels = 2,
        [int]$Frequency = 440
    )
    $parent = Split-Path -Parent $Path
    if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    
    # Generate pure sine wave 24-bit PCM WAV using ffmpeg
    & ffmpeg -v error -y -f lavfi -i "sine=f=${Frequency}:r=${SampleRate}:d=${DurationSeconds}" -ac $Channels -c:a pcm_s24le "$Path"
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $Path)) {
        throw "Failed to generate synthetic WAV: $Path"
    }
}

function Get-FfprobeDuration {
    param([string]$FilePath)
    $out = & ffprobe -v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 "$FilePath"
    return [double]::Parse($out.Trim(), [System.Globalization.CultureInfo]::InvariantCulture)
}

function Get-DecodedSampleCount {
    param([string]$FilePath)
    # Count decoded samples via ffmpeg astats
    $out = & ffprobe -v error -select_streams a:0 -count_packets -show_entries stream=nb_read_packets,duration -of json "$FilePath"
    return $out
}

# ==============================================================================
# TEST 1: Erfolgreiche Standard-Konvertierung (WAV -> MP3 und WAV -> FLAC)
# ==============================================================================
Write-Host "`n--- TEST 1: Erfolgreiche Konvertierung ---" -ForegroundColor Yellow
$test1Dir = Join-Path $workDir "test1_success"
New-Item -ItemType Directory -Path $test1Dir -Force | Out-Null

$sourceWav1 = Join-Path $test1Dir "session_temp.wav"
Generate-SyntheticWav -Path $sourceWav1 -DurationSeconds 6.0 -SampleRate 48000

# Test 1A: MP3 Export
$optsMp3 = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    Mp3Bitrate = "192k"
    OutputDirectory = $test1Dir
    OutputBaseName = "TestMix"
    PreserveSourceWav = $true
}

$report1A = [DjStudio.Core.Export.ExportPipeline]::Execute($sourceWav1, $optsMp3)
Write-Host "Test 1A (MP3) Succeeded: $($report1A.Succeeded), FinalAudioPath: $($report1A.FinalAudioPath)"
Write-Host "Duration: $($report1A.DurationSeconds)s, FileSize: $($report1A.FileSizeBytes) Bytes"
Write-Host "Source WAV preserved: $(Test-Path $sourceWav1)"

# Check staging files cleaned up
$stagingLeftovers1A = Get-ChildItem -Path $test1Dir -Filter ".tmp_*"
Write-Host "Staging leftovers: $($stagingLeftovers1A.Count)"

# Test 1B: FLAC Export with PreserveSourceWav = false
$optsFlac = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "flac"
    OutputDirectory = $test1Dir
    OutputBaseName = "TestMix_Flac"
    PreserveSourceWav = $false
}
$sourceWav1B = Join-Path $test1Dir "session2_temp.wav"
Generate-SyntheticWav -Path $sourceWav1B -DurationSeconds 4.0 -SampleRate 48000
$report1B = [DjStudio.Core.Export.ExportPipeline]::Execute($sourceWav1B, $optsFlac)
Write-Host "Test 1B (FLAC) Succeeded: $($report1B.Succeeded), FinalAudioPath: $($report1B.FinalAudioPath)"
Write-Host "Source WAV 1B deleted (cleanup test): $(-not (Test-Path $sourceWav1B))"

# ==============================================================================
# TEST 2: Die 2%-Toleranzfalle in ExportValidator (Zeilen 99-104)
# ==============================================================================
Write-Host "`n--- TEST 2: Analyse der 2%-Toleranzfalle ---" -ForegroundColor Yellow
$test2Dir = Join-Path $workDir "test2_tolerance"
New-Item -ItemType Directory -Path $test2Dir -Force | Out-Null

# Create synthetic MP3 of 7060 seconds (or shorter representation for direct validator check)
# Let's test the mathematical and algorithmic rule directly:
# double maxTolerance = Math.Max(1.0, expectedDuration * 0.02);
# For 7200s (2 hours): maxTolerance = 144.0s (2m 24s!)
# If actual = 7060s, diff = 140s <= 144s -> PASSES!

# We generate real files of specific lengths to run through ExportValidator.Validate():
# Let's create:
# A) 10.0s WAV expected, but 9.1s MP3 (0.9s missing, diff <= 1.0s) -> PASSES!
# B) 10.0s WAV expected, but 8.9s MP3 (1.1s missing, diff > 1.0s) -> FAILS!
$file10s_base = Join-Path $test2Dir "target_9s1.mp3"
$file10s_fail = Join-Path $test2Dir "target_8s9.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=9.1" -c:a libmp3lame -b:a 192k "$file10s_base"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=8.9" -c:a libmp3lame -b:a 192k "$file10s_fail"

$valShortPass = [DjStudio.Core.Export.ExportValidator]::Validate($file10s_base, "mp3", 10.0, 48000)
$valShortFail = [DjStudio.Core.Export.ExportValidator]::Validate($file10s_fail, "mp3", 10.0, 48000)

Write-Host "Short test (Expected 10.0s, Actual 9.1s, diff 0.9s): IsValid = $($valShortPass.IsValid) (ERROR: $($valShortPass.ErrorMessage))"
Write-Host "Short test (Expected 10.0s, Actual 8.9s, diff 1.1s): IsValid = $($valShortFail.IsValid) (ERROR: $($valShortFail.ErrorMessage))"

# Now let's test medium length: Expected 600s (10 min), tolerance = 12s.
# Actual 589s (11s missing):
$file600s_pass = Join-Path $test2Dir "target_589s.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=589.0" -c:a libmp3lame -b:a 192k "$file600s_pass"
$valMedPass = [DjStudio.Core.Export.ExportValidator]::Validate($file600s_pass, "mp3", 600.0, 48000)
Write-Host "Medium test (Expected 600.0s, Actual 589.0s, 11s missing): IsValid = $($valMedPass.IsValid) (Allowed by 2% = 12.0s!)"

# Now let's test the 7200s (2h) DJ Set scenario:
# We generate a fast dummy audio file with lavfi (e.g. 7060s):
Write-Host "Generating 7060s synthetic audio for 2-hour set simulation..."
$file7060s = Join-Path $test2Dir "set_7060s.mp3"
& ffmpeg -v error -y -f lavfi -i "anullsrc=r=48000:cl=stereo" -t 7060 -c:a libmp3lame -b:a 32k "$file7060s"
$actualDuration7060 = Get-FfprobeDuration -FilePath $file7060s
Write-Host "Created file duration: $actualDuration7060 s"

$val7200_140sCutoff = [DjStudio.Core.Export.ExportValidator]::Validate($file7060s, "mp3", 7200.0, 48000)
Write-Host "[CRITICAL FINDING] Expected 7200s (2h), Actual $actualDuration7060 s (~140s missing):" -ForegroundColor Red
Write-Host "  -> IsValid: $($val7200_140sCutoff.IsValid)" -ForegroundColor Red
Write-Host "  -> ErrorMessage: '$($val7200_140sCutoff.ErrorMessage)'" -ForegroundColor Red
Write-Host "  -> 2% of 7200s = 144.0s. Because 140s < 144s, validator reports SUCCESS despite 2 min 20 sec audio loss!" -ForegroundColor Red

# Contrast with 146s cut off (actual 7054s):
$val7200_146sCutoff = [DjStudio.Core.Export.ExportValidator]::Validate($file7060s, "mp3", 7206.0, 48000)
Write-Host "Contrast (Expected 7206s, Actual $actualDuration7060 s, diff 146s > 144.12s):"
Write-Host "  -> IsValid: $($val7200_146sCutoff.IsValid)"
Write-Host "  -> ErrorMessage: '$($val7200_146sCutoff.ErrorMessage)'"

# ==============================================================================
# TEST 3: Beschädigte Datei / Falsches Format
# ==============================================================================
Write-Host "`n--- TEST 3: Beschädigte Datei / Falsches Audioformat ---" -ForegroundColor Yellow
$test3Dir = Join-Path $workDir "test3_corrupt"
New-Item -ItemType Directory -Path $test3Dir -Force | Out-Null

# 3A: Corrupted / truncated MP3 (header only or cut in the middle)
$corruptFile = Join-Path $test3Dir "corrupted.mp3"
[System.IO.File]::WriteAllBytes($corruptFile, [byte[]](0xFF, 0xFB, 0x90, 0x64, 0x00, 0x00, 0x00, 0x00))
$valCorrupt = [DjStudio.Core.Export.ExportValidator]::Validate($corruptFile, "mp3", 10.0, 48000)
Write-Host "Corrupt MP3: IsValid = $($valCorrupt.IsValid), Error: $($valCorrupt.ErrorMessage)"

# 3B: Non-audio text file renamed to .mp3
$textFile = Join-Path $test3Dir "fake.mp3"
[System.IO.File]::WriteAllText($textFile, "This is not an audio file")
$valText = [DjStudio.Core.Export.ExportValidator]::Validate($textFile, "mp3", 10.0, 48000)
Write-Host "Fake text MP3: IsValid = $($valText.IsValid), Error: $($valText.ErrorMessage)"

# 3C: Wrong codec (Opus/OGG renamed to mp3)
$opusFile = Join-Path $test3Dir "opus_in_mp3.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=2.0" -c:a libopus -f ogg "$opusFile"
$valOpus = [DjStudio.Core.Export.ExportValidator]::Validate($opusFile, "mp3", 2.0, 48000)
Write-Host "Opus disguised as MP3: IsValid = $($valOpus.IsValid), Error: $($valOpus.ErrorMessage)"

# 3D: Sample rate mismatch (44.1kHz instead of expected 48kHz)
$srFile = Join-Path $test3Dir "sr44100.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=44100:d=2.0" -ar 44100 -c:a libmp3lame "$srFile"
$valSR = [DjStudio.Core.Export.ExportValidator]::Validate($srFile, "mp3", 2.0, 48000)
Write-Host "Sample rate 44.1kHz vs 48kHz: IsValid = $($valSR.IsValid), Error: $($valSR.ErrorMessage)"

# ==============================================================================
# TEST 4: Kollisionsbehandlung / Vorhandene gleichnamige Datei am Zielort
# ==============================================================================
Write-Host "`n--- TEST 4: Kollisionsbehandlung am Zielort ---" -ForegroundColor Yellow
$test4Dir = Join-Path $workDir "test4_collision"
New-Item -ItemType Directory -Path $test4Dir -Force | Out-Null

$existingMix = Join-Path $test4Dir "MyMix.mp3"
[System.IO.File]::WriteAllText($existingMix, "ORIGINAL EXISTING RECORDING THAT MUST NEVER BE OVERWRITTEN")
$origContent = [System.IO.File]::ReadAllText($existingMix)

$sourceWav4 = Join-Path $test4Dir "temp_record.wav"
Generate-SyntheticWav -Path $sourceWav4 -DurationSeconds 3.0 -SampleRate 48000

$optsCol = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    OutputDirectory = $test4Dir
    OutputBaseName = "MyMix"
    PreserveSourceWav = $true
}

$report4 = [DjStudio.Core.Export.ExportPipeline]::Execute($sourceWav4, $optsCol)
Write-Host "Collision test Succeeded: $($report4.Succeeded)"
Write-Host "Final target published: $($report4.FinalAudioPath)"

$origStillIntact = ([System.IO.File]::ReadAllText($existingMix) -eq $origContent)
Write-Host "Original file untouched: $origStillIntact"
Write-Host "Collision resolved by suffix: $(Test-Path (Join-Path $test4Dir 'MyMix_01.mp3'))"

# ==============================================================================
# TEST 5: WAV als gewähltes Endformat (Wird die Quelldatei geschützt?)
# ==============================================================================
Write-Host "`n--- TEST 5: WAV als Zielformat & Dateisicherheits-Gefahr ---" -ForegroundColor Yellow
$test5Dir = Join-Path $workDir "test5_wav_export"
New-Item -ItemType Directory -Path $test5Dir -Force | Out-Null

# Scenario 5A: Temp-WAV in outDir, TargetFormat = "wav", PreserveSourceWav = false
$sourceWav5A = Join-Path $test5Dir "session_temp_recording.wav"
Generate-SyntheticWav -Path $sourceWav5A -DurationSeconds 4.0 -SampleRate 48000

$opts5A = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "wav"
    OutputDirectory = $test5Dir
    OutputBaseName = "ClubSet_Final"
    PreserveSourceWav = $false
}
$report5A = [DjStudio.Core.Export.ExportPipeline]::Execute($sourceWav5A, $opts5A)
Write-Host "Scenario 5A (WAV export from temp.wav -> ClubSet_Final.wav):"
Write-Host "  Succeeded: $($report5A.Succeeded), FinalAudioPath: $($report5A.FinalAudioPath)"
Write-Host "  Source temp WAV deleted: $(-not (Test-Path $sourceWav5A))"
Write-Host "  Published WAV exists: $(Test-Path $report5A.FinalAudioPath)"

# Scenario 5B: CRITICAL COLLISION TRAP!
# User provides a WAV file named "Set2026.wav" as source inside outDir,
# and chooses TargetFormat = "wav" with OutputBaseName = "Set2026", PreserveSourceWav = false!
$sourceWav5B = Join-Path $test5Dir "Set2026.wav"
Generate-SyntheticWav -Path $sourceWav5B -DurationSeconds 5.0 -SampleRate 48000
$origBytes = [System.IO.File]::ReadAllBytes($sourceWav5B)

$opts5B = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "wav"
    OutputDirectory = $test5Dir
    OutputBaseName = "Set2026"
    PreserveSourceWav = $false
}

Write-Host "`n[CRITICAL TEST 5B] Source is '$sourceWav5B', OutputBaseName is 'Set2026', TargetFormat='wav', PreserveSourceWav=false" -ForegroundColor Red
$report5B = [DjStudio.Core.Export.ExportPipeline]::Execute($sourceWav5B, $opts5B)
Write-Host "  Pipeline Succeeded: $($report5B.Succeeded)"
Write-Host "  FinalAudioPath produced: $($report5B.FinalAudioPath)"
Write-Host "  Original source WAV ($sourceWav5B) exists?: $(Test-Path $sourceWav5B)" -ForegroundColor Red
if (-not (Test-Path $sourceWav5B)) {
    Write-Host "  -> [DATA LOSS CONFIRMED] The original file 'Set2026.wav' was DELETED because collision renamed output to 'Set2026_01.wav', making paths not match!" -ForegroundColor Red
}

# ==============================================================================
# TEST 6: Technische Analyse der 0,75s-Dauertoleranz vs. LAME-Padding
# ==============================================================================
Write-Host "`n--- TEST 6: Messung des realen LAME-Paddings & Toleranzgrenzen ---" -ForegroundColor Yellow
$test6Dir = Join-Path $workDir "test6_lame_padding"
New-Item -ItemType Directory -Path $test6Dir -Force | Out-Null

$testDurations = @(1.0, 5.0, 10.0, 30.0, 60.0)
$sampleRates = @(44100, 48000)

Write-Host "Messung der Differenz zwischen WAV-Quelldauer und LAME-MP3-Dauer:"
foreach ($sr in $sampleRates) {
    foreach ($dur in $testDurations) {
        $wavPath = Join-Path $test6Dir "test_${sr}_${dur}s.wav"
        $mp3Path = Join-Path $test6Dir "test_${sr}_${dur}s.mp3"
        Generate-SyntheticWav -Path $wavPath -DurationSeconds $dur -SampleRate $sr
        
        # Encode with exact LAME flags from ExportPipeline:
        & ffmpeg -v error -y -i "$wavPath" -c:a libmp3lame -b:a 192k -write_xing 1 -id3v2_version 3 -f mp3 "$mp3Path"
        
        $durWav = Get-FfprobeDuration -FilePath $wavPath
        $durMp3 = Get-FfprobeDuration -FilePath $mp3Path
        $diff = $durMp3 - $durWav
        $diffMs = [math]::Round($diff * 1000, 2)
        
        # Calculate sample difference
        # LAME frame = 1152 samples
        $samplesPerFrame = 1152
        $frameDurationMs = ($samplesPerFrame / $sr) * 1000
        
        Write-Host "  SR $sr Hz | Target ${dur}s -> WAV: $([math]::Round($durWav, 4))s | MP3: $([math]::Round($durMp3, 4))s | Diff: +$diffMs ms (1 frame = $([math]::Round($frameDurationMs, 2)) ms)"
    }
}

Write-Host "`n=== Testsuite abgeschlossen ===" -ForegroundColor Cyan
