#requires -Version 7.0
<#
.SYNOPSIS
    Agent A: Isolierte Test-Suite für Exportvalidierung und WAV-Datensicherheit.
    Arbeitet ausschließlich mit synthetischen Testdaten in tests/analysis_scratch/agent_a/workspace.
    Keine Modifikation von Anwendungscode oder realen Daten.
#>

$ErrorActionPreference = 'Stop'
$testDir = $PSScriptRoot
$workDir = Join-Path $testDir "workspace"
$repoRoot = Resolve-Path (Join-Path $testDir "..\..\..")

Write-Host "======================================================================" -ForegroundColor Cyan
Write-Host "AGENT A: EXPORTVALIDIERUNG & WAV-DATENSICHERHEIT TESTSUITE" -ForegroundColor Cyan
Write-Host "Workspace: $workDir" -ForegroundColor Cyan
Write-Host "======================================================================" -ForegroundColor Cyan

if (Test-Path $workDir) {
    Remove-Item $workDir -Recurse -Force
}
New-Item -ItemType Directory -Path $workDir -Force | Out-Null

# Core-Typen importieren
& (Join-Path $repoRoot "src\Import-DjStudioCore.ps1")

function Create-SyntheticWav {
    param(
        [string]$Path,
        [double]$DurationSeconds = 3.0,
        [int]$SampleRate = 48000,
        [int]$Channels = 2,
        [int]$Frequency = 440
    )
    $parent = Split-Path -Parent $Path
    if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    & ffmpeg -v error -y -f lavfi -i "sine=f=${Frequency}:r=${SampleRate}:d=${DurationSeconds}" -ac $Channels -c:a pcm_s24le "$Path"
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $Path)) {
        throw "Synthetic WAV creation failed: $Path"
    }
}

$results = [System.Collections.Generic.List[PSCustomObject]]::new()

function Record-TestResult {
    param(
        [string]$TestId,
        [string]$Description,
        [bool]$Passed,
        [string]$Details
    )
    $obj = [PSCustomObject]@{
        TestId = $TestId
        Description = $Description
        Passed = $Passed
        Details = $Details
    }
    $results.Add($obj)
    $color = if ($Passed) { "Green" } else { "Red" }
    $status = if ($Passed) { "[PASS]" } else { "[FAIL]" }
    Write-Host "$status $TestId : $Description" -ForegroundColor $color
    if (-not [string]::IsNullOrWhiteSpace($Details)) {
        Write-Host "       $Details" -ForegroundColor DarkGray
    }
}

# ==============================================================================
# TEST 1: Gültiger Export jedes Formats (WAV, FLAC, MP3)
# ==============================================================================
Write-Host "`n--- TEST-SERIE 1: Gültige Exporte aller Zielformate ---" -ForegroundColor Yellow

$t1Dir = Join-Path $workDir "t1_valid_formats"
New-Item -ItemType Directory -Path $t1Dir -Force | Out-Null

# 1.1 MP3 (320k)
$srcWav1_mp3 = Join-Path $t1Dir "source_mp3.wav"
Create-SyntheticWav -Path $srcWav1_mp3 -DurationSeconds 4.0 -SampleRate 48000
$optsMp3 = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    Mp3Bitrate = "320k"
    OutputDirectory = $t1Dir
    OutputBaseName = "Mix_MP3"
    PreserveSourceWav = $true
}
$repMp3 = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav1_mp3, $optsMp3)
$t1_1_ok = $repMp3.Succeeded -and (Test-Path $repMp3.FinalAudioPath) -and (Test-Path $srcWav1_mp3) -and (Get-Item $repMp3.FinalAudioPath).Length -gt 0
Record-TestResult "T1.1" "Gültiger MP3-Export (320k) erzeugt intakte Datei" $t1_1_ok "Path: $($repMp3.FinalAudioPath), Dauer: $($repMp3.DurationSeconds)s, Bytes: $($repMp3.FileSizeBytes)"

# 1.2 FLAC (Lossless)
$srcWav1_flac = Join-Path $t1Dir "source_flac.wav"
Create-SyntheticWav -Path $srcWav1_flac -DurationSeconds 4.0 -SampleRate 48000
$optsFlac = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "flac"
    OutputDirectory = $t1Dir
    OutputBaseName = "Mix_FLAC"
    PreserveSourceWav = $true
}
$repFlac = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav1_flac, $optsFlac)
$t1_2_ok = $repFlac.Succeeded -and (Test-Path $repFlac.FinalAudioPath) -and (Test-Path $srcWav1_flac) -and (Get-Item $repFlac.FinalAudioPath).Length -gt 0
Record-TestResult "T1.2" "Gültiger FLAC-Export (Lossless) erzeugt intakte Datei" $t1_2_ok "Path: $($repFlac.FinalAudioPath), Dauer: $($repFlac.DurationSeconds)s"

# 1.3 WAV (PCM 24-bit)
$srcWav1_wav = Join-Path $t1Dir "source_wav.wav"
Create-SyntheticWav -Path $srcWav1_wav -DurationSeconds 4.0 -SampleRate 48000
$optsWav = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "wav"
    OutputDirectory = $t1Dir
    OutputBaseName = "Mix_WAV"
    PreserveSourceWav = $true
}
$repWav = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav1_wav, $optsWav)
$t1_3_ok = $repWav.Succeeded -and (Test-Path $repWav.FinalAudioPath) -and (Test-Path $srcWav1_wav) -and (Get-Item $repWav.FinalAudioPath).Length -gt 0
Record-TestResult "T1.3" "Gültiger WAV-Export (PCM) erzeugt intakte Datei" $t1_3_ok "Path: $($repWav.FinalAudioPath), Dauer: $($repWav.DurationSeconds)s"

# ==============================================================================
# TEST 2: Dauertoleranzen & Asymmetrie (MP3 vs WAV/FLAC)
# ==============================================================================
Write-Host "`n--- TEST-SERIE 2: Dauertoleranzen & Asymmetrie (MP3 vs WAV/FLAC) ---" -ForegroundColor Yellow

$t2Dir = Join-Path $workDir "t2_duration_tolerances"
New-Item -ItemType Directory -Path $t2Dir -Force | Out-Null

# 2.1 WAV/FLAC: Exakt 10ms Toleranzgrenze
# Test 2.1A: WAV mit 8ms Abweichung (innerhalb 10ms) -> PASS
$f_wav_8ms = Join-Path $t2Dir "wav_dev_8ms.wav"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=5.008" -c:a pcm_s24le "$f_wav_8ms"
$v_wav_8ms = [DjStudio.Core.Export.ExportValidator]::Validate($f_wav_8ms, "wav", 5.0, 48000)
Record-TestResult "T2.1A" "WAV mit +8ms Abweichung (<= 10ms Toleranz) wird akzeptiert" ($v_wav_8ms.IsValid) "IsValid: $($v_wav_8ms.IsValid), Duration: $($v_wav_8ms.DurationSeconds)"

# Test 2.1B: WAV mit 25ms Abweichung (> 10ms) -> FAIL
$f_wav_25ms = Join-Path $t2Dir "wav_dev_25ms.wav"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=5.025" -c:a pcm_s24le "$f_wav_25ms"
$v_wav_25ms = [DjStudio.Core.Export.ExportValidator]::Validate($f_wav_25ms, "wav", 5.0, 48000)
Record-TestResult "T2.1B" "WAV mit +25ms Abweichung (> 10ms Toleranz) wird abgewiesen" (-not $v_wav_25ms.IsValid) "Fehler: $($v_wav_25ms.ErrorMessage)"

# Test 2.2A: FLAC mit 50ms Verkürzung (> 10ms) -> FAIL
$f_flac_short = Join-Path $t2Dir "flac_short.flac"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=4.950" -c:a flac "$f_flac_short"
$v_flac_short = [DjStudio.Core.Export.ExportValidator]::Validate($f_flac_short, "flac", 5.0, 48000)
Record-TestResult "T2.2A" "FLAC um 50ms verkürzt (> 10ms) wird abgewiesen" (-not $v_flac_short.IsValid) "Fehler: $($v_flac_short.ErrorMessage)"

# Test 2.3: MP3 Asymmetrie - Verkürzung
# Test 2.3A: MP3 um 30ms verkürzt (<= 50ms Container-/Timestamp-Rounding) -> PASS
$f_mp3_short_30 = Join-Path $t2Dir "mp3_short_30ms.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=4.970" -c:a libmp3lame -b:a 192k "$f_mp3_short_30"
$v_mp3_short_30 = [DjStudio.Core.Export.ExportValidator]::Validate($f_mp3_short_30, "mp3", 5.0, 48000)
Record-TestResult "T2.3A" "MP3 um 30ms verkürzt (<= 50ms Rundung) wird akzeptiert" ($v_mp3_short_30.IsValid) "IsValid: $($v_mp3_short_30.IsValid)"

# Test 2.3B: MP3 um 100ms verkürzt (> 50ms) -> FAIL (Datenverlust erkannt!)
$f_mp3_short_100 = Join-Path $t2Dir "mp3_short_100ms.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=4.900" -c:a libmp3lame -b:a 192k "$f_mp3_short_100"
$v_mp3_short_100 = [DjStudio.Core.Export.ExportValidator]::Validate($f_mp3_short_100, "mp3", 5.0, 48000)
Record-TestResult "T2.3B" "MP3 um 100ms verkürzt (> 50ms) wird strikt abgewiesen" (-not $v_mp3_short_100.IsValid) "Fehler: $($v_mp3_short_100.ErrorMessage)"

# Test 2.4: MP3 Asymmetrie - Verlängerung (LAME Padding)
# Test 2.4A: MP3 um 70ms verlängert (<= 120ms LAME Padding) -> PASS
$f_mp3_pad_70 = Join-Path $t2Dir "mp3_pad_70ms.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=5.070" -c:a libmp3lame -b:a 192k "$f_mp3_pad_70"
$v_mp3_pad_70 = [DjStudio.Core.Export.ExportValidator]::Validate($f_mp3_pad_70, "mp3", 5.0, 48000)
Record-TestResult "T2.4A" "MP3 um 70ms verlängert (<= 120ms LAME-Padding) wird akzeptiert" ($v_mp3_pad_70.IsValid) "IsValid: $($v_mp3_pad_70.IsValid)"

# Test 2.4B: MP3 um 180ms verlängert (> 120ms Padding-Obergrenze) -> FAIL
$f_mp3_pad_180 = Join-Path $t2Dir "mp3_pad_180ms.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=5.180" -c:a libmp3lame -b:a 192k "$f_mp3_pad_180"
$v_mp3_pad_180 = [DjStudio.Core.Export.ExportValidator]::Validate($f_mp3_pad_180, "mp3", 5.0, 48000)
Record-TestResult "T2.4B" "MP3 um 180ms verlängert (> 120ms Padding-Obergrenze) wird abgewiesen" (-not $v_mp3_pad_180.IsValid) "Fehler: $($v_mp3_pad_180.ErrorMessage)"

# ==============================================================================
# TEST 3: Beschädigte / abgeschnittene Audiodaten & Stream-Dekodierprüfung
# ==============================================================================
Write-Host "`n--- TEST-SERIE 3: Beschädigte Audiodaten & Stream-Dekodier-Check ---" -ForegroundColor Yellow

$t3Dir = Join-Path $workDir "t3_corrupt_stream"
New-Item -ItemType Directory -Path $t3Dir -Force | Out-Null

# 3.1 MP3 mitten im Stream abgeschnitten (Header intakt, aber Bitstream endet unvollständig)
$f_good_mp3 = Join-Path $t3Dir "good.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=5.0" -c:a libmp3lame -b:a 192k "$f_good_mp3"
$rawBytes = [System.IO.File]::ReadAllBytes($f_good_mp3)
# Schneide Datei bei 60% der Länge ab (mitten in Audio-Frames)
$truncLength = [int]($rawBytes.Length * 0.6)
$f_trunc_mp3 = Join-Path $t3Dir "truncated_midstream.mp3"
$truncBytes = [byte[]]::new($truncLength)
[Array]::Copy($rawBytes, $truncBytes, $truncLength)
[System.IO.File]::WriteAllBytes($f_trunc_mp3, $truncBytes)

$v_trunc_mp3 = [DjStudio.Core.Export.ExportValidator]::Validate($f_trunc_mp3, "mp3", 5.0, 48000)
# WICHTIGE ANALYSE: ffprobe liest die Dauer aus dem Xing-Header (5.0s), obwohl 40% der Frames fehlen!
# ffmpeg -xerror bricht bei einfachem EOF nicht mit Fehler ab!
$t3_1_detected = (-not $v_trunc_mp3.IsValid)
Record-TestResult "T3.1" "Xing-Header-Falle: Abgeschnittene MP3 mit intaktem Xing-Header täuscht Validator" $t3_1_detected "Tatsächlich erkannt: $t3_1_detected (Validator IsValid=$($v_trunc_mp3.IsValid), Dauer=$($v_trunc_mp3.DurationSeconds)s trotz 40% Datenverlust!)"

# 3.2 Korrupte Bitstream-Frames (Garbage Bytes in Audio-Frames injiziert)
$corruptStreamBytes = [byte[]]::new($rawBytes.Length)
[Array]::Copy($rawBytes, $corruptStreamBytes, $rawBytes.Length)
# Überschreibe 1024 Bytes mitten im File mit Nullen / Garbage
for ($i = 4000; $i -lt 5024; $i++) {
    $corruptStreamBytes[$i] = 0xAA
}
$f_garbage_mp3 = Join-Path $t3Dir "corrupted_frames.mp3"
[System.IO.File]::WriteAllBytes($f_garbage_mp3, $corruptStreamBytes)

$v_garbage = [DjStudio.Core.Export.ExportValidator]::Validate($f_garbage_mp3, "mp3", 5.0, 48000)
# Stream integrity check (ffmpeg -xerror -f null -) must detect decoding error
Record-TestResult "T3.2" "MP3 mit beschädigten Audio-Frames scheitert an Stream-Integritätsprüfung" (-not $v_garbage.IsValid) "Fehler: $($v_garbage.ErrorMessage)"

# 3.3 Beschädigte WAV (RIFF-Header behauptet 100k Bytes, Datei bricht nach 20k Bytes ab)
$f_broken_wav = Join-Path $t3Dir "broken_data_chunk.wav"
Create-SyntheticWav -Path $f_broken_wav -DurationSeconds 3.0
$wavBytes = [System.IO.File]::ReadAllBytes($f_broken_wav)
# Schneide nach Header ab
$cutWav = [byte[]]::new(20000)
[Array]::Copy($wavBytes, $cutWav, 20000)
$f_cut_wav = Join-Path $t3Dir "truncated.wav"
[System.IO.File]::WriteAllBytes($f_cut_wav, $cutWav)
$v_cut_wav = [DjStudio.Core.Export.ExportValidator]::Validate($f_cut_wav, "wav", 3.0, 48000)
Record-TestResult "T3.3" "Vorzeitig abgeschnittene WAV scheitert an Validierung" (-not $v_cut_wav.IsValid) "Fehler: $($v_cut_wav.ErrorMessage)"

# ==============================================================================
# TEST 4: Fehlende & leere Ausgabedatei
# ==============================================================================
Write-Host "`n--- TEST-SERIE 4: Fehlende & leere Ausgabedateien ---" -ForegroundColor Yellow

$t4Dir = Join-Path $workDir "t4_missing_empty"
New-Item -ItemType Directory -Path $t4Dir -Force | Out-Null

# 4.1 Nicht existierende Datei
$v_notfound = [DjStudio.Core.Export.ExportValidator]::Validate((Join-Path $t4Dir "nonexistent.mp3"), "mp3", 5.0, 48000)
Record-TestResult "T4.1" "Nicht vorhandene Datei wird sauber abgewiesen" (-not $v_notfound.IsValid) "Fehler: $($v_notfound.ErrorMessage)"

# 4.2 0-Byte leere Datei
$f_empty = Join-Path $t4Dir "empty.mp3"
[System.IO.File]::WriteAllBytes($f_empty, [byte[]]::new(0))
$v_empty = [DjStudio.Core.Export.ExportValidator]::Validate($f_empty, "mp3", 5.0, 48000)
Record-TestResult "T4.2" "Leere 0-Byte-Datei wird sauber abgewiesen" (-not $v_empty.IsValid) "Fehler: $($v_empty.ErrorMessage)"

# ==============================================================================
# TEST 5: Falsches Format trotz passender Dateiendung
# ==============================================================================
Write-Host "`n--- TEST-SERIE 5: Falsches Audioformat / getarnte Dateien ---" -ForegroundColor Yellow

$t5Dir = Join-Path $workDir "t5_wrong_format"
New-Item -ItemType Directory -Path $t5Dir -Force | Out-Null

# 5.1 Textdatei als .mp3
$f_txt_mp3 = Join-Path $t5Dir "plain_text.mp3"
[System.IO.File]::WriteAllText($f_txt_mp3, "Dies ist reiner Text und kein Audio!")
$v_txt = [DjStudio.Core.Export.ExportValidator]::Validate($f_txt_mp3, "mp3", 5.0, 48000)
Record-TestResult "T5.1" "Textdatei mit Endung .mp3 wird von ffprobe abgewiesen" (-not $v_txt.IsValid) "Fehler: $($v_txt.ErrorMessage)"

# 5.2 Ogg/Opus Datei mit Endung .mp3
$f_opus_mp3 = Join-Path $t5Dir "opus_disguised.mp3"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=3.0" -c:a libopus -f ogg "$f_opus_mp3"
$v_opus = [DjStudio.Core.Export.ExportValidator]::Validate($f_opus_mp3, "mp3", 3.0, 48000)
Record-TestResult "T5.2" "Opus/OGG-Datei getarnt als .mp3 wird wegen Format-Mismatch abgewiesen" (-not $v_opus.IsValid -and $v_opus.ErrorMessage -match "Format mismatch") "Fehler: $($v_opus.ErrorMessage)"

# 5.3 MP3 Datei mit Endung .wav (Nicht-PCM im WAV-Container)
$f_mp3_wav = Join-Path $t5Dir "mp3_disguised.wav"
& ffmpeg -v error -y -f lavfi -i "sine=f=440:r=48000:d=3.0" -c:a libmp3lame "$f_mp3_wav"
$v_mp3wav = [DjStudio.Core.Export.ExportValidator]::Validate($f_mp3_wav, "wav", 3.0, 48000)
# WICHTIGE ANALYSE: ExportValidator prüft 'container.Contains("wav") || codec.Contains("pcm")'
# Wenn container 'wav' ist, wird der Codec nicht auf PCM validiert!
$t5_3_detected_as_format_mismatch = (-not $v_mp3wav.IsValid -and $v_mp3wav.ErrorMessage -match "Format mismatch")
Record-TestResult "T5.3" "WAV-Container vs. PCM-Codec-Falle: MP3 im WAV-Container wird nicht als Format-Fehler erkannt" $t5_3_detected_as_format_mismatch "Fehlermeldung: $($v_mp3wav.ErrorMessage) (Nur über Toleranz abgefangen, nicht über Codec-Prüfung!)"

# ==============================================================================
# TEST 6: Alte gleichnamige Zieldatei (Kollisionsschutz)
# ==============================================================================
Write-Host "`n--- TEST-SERIE 6: Alte gleichnamige Zieldatei & Kollisionsschutz ---" -ForegroundColor Yellow

$t6Dir = Join-Path $workDir "t6_collision"
New-Item -ItemType Directory -Path $t6Dir -Force | Out-Null

$existingMix = Join-Path $t6Dir "SummerMix.mp3"
[System.IO.File]::WriteAllText($existingMix, "UNERSETZLICHE ALTE AUFNAHME - DARF NIEMALS UBERSCHRIEBEN WERDEN!")

$srcWav6 = Join-Path $t6Dir "session_fresh.wav"
Create-SyntheticWav -Path $srcWav6 -DurationSeconds 3.0

$optsCol = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    OutputDirectory = $t6Dir
    OutputBaseName = "SummerMix"
    PreserveSourceWav = $true
}

$repCol = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav6, $optsCol)
$origContentStillThere = [System.IO.File]::ReadAllText($existingMix) -eq "UNERSETZLICHE ALTE AUFNAHME - DARF NIEMALS UBERSCHRIEBEN WERDEN!"
$newFileCreatedSeparately = (Test-Path (Join-Path $t6Dir "SummerMix_01.mp3")) -and ($repCol.FinalAudioPath -like "*SummerMix_01.mp3")

$t6_ok = $repCol.Succeeded -and $origContentStillThere -and $newFileCreatedSeparately
Record-TestResult "T6.1" "Gleichnamige Zieldatei wird geschützt; neuer Export erhält Suffix _01" $t6_ok "FinalAudioPath: $($repCol.FinalAudioPath), Altedatei intakt: $origContentStillThere"

# ==============================================================================
# TEST 7: Encoderfehler und Abbruchverhalten
# ==============================================================================
Write-Host "`n--- TEST-SERIE 7: Encoderfehler & Quell-WAV Schutz ---" -ForegroundColor Yellow

$t7Dir = Join-Path $workDir "t7_encoder_fail"
New-Item -ItemType Directory -Path $t7Dir -Force | Out-Null

# 7.1 Ungültige Quell-WAV (0 Bytes) an ExportPipeline übergeben
$srcEmptyWav = Join-Path $t7Dir "empty_source.wav"
[System.IO.File]::WriteAllBytes($srcEmptyWav, [byte[]]::new(0))
$optsFail = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    OutputDirectory = $t7Dir
    OutputBaseName = "ShouldFail"
    PreserveSourceWav = $false
}
$repFail = [DjStudio.Core.Export.ExportPipeline]::Execute($srcEmptyWav, $optsFail)
$t7_1_ok = (-not $repFail.Succeeded) -and (Test-Path $srcEmptyWav)
Record-TestResult "T7.1" "Fehler bei Quell-Header bricht Export sauber ab; Quelle bleibt erhalten" $t7_1_ok "Succeeded: $($repFail.Succeeded), Error: $($repFail.ErrorMessage)"

# 7.2 Staging-Dateien sauber bereinigt bei Fehler
$stagingFilesLeft = Get-ChildItem -Path $t7Dir -Filter ".tmp_*"
$t7_2_ok = ($stagingFilesLeft.Count -eq 0)
Record-TestResult "T7.2" "Keine verwaisten Staging-Dateien (.tmp_*) nach Fehler im Arbeitsverzeichnis" $t7_2_ok "Leftovers: $($stagingFilesLeft.Count)"

# ==============================================================================
# TEST 8: WAV als endgültiges Ausgabeformat (Absoluter Quellenschutz)
# ==============================================================================
Write-Host "`n--- TEST-SERIE 8: WAV als Zielformat & Löschschutz der Quelle ---" -ForegroundColor Yellow

$t8Dir = Join-Path $workDir "t8_wav_protection"
New-Item -ItemType Directory -Path $t8Dir -Force | Out-Null

# Test 8.1: TargetFormat = 'wav', PreserveSourceWav = false (User hat Standard-Einstellung, aber wählt WAV)
# REGEL: Quell-WAV darf NIEMALS gelöscht werden, wenn Zielformat WAV ist!
$srcWav8 = Join-Path $t8Dir "original_recording.wav"
Create-SyntheticWav -Path $srcWav8 -DurationSeconds 3.5
$srcBytesOrig = (Get-Item $srcWav8).Length

$optsWavExport = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "wav"
    OutputDirectory = $t8Dir
    OutputBaseName = "Exported_Wav"
    PreserveSourceWav = $false  # WICHTIG: Obwohl PreserveSourceWav false ist, greift isTargetWav-Schutz!
}

$repWavExport = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav8, $optsWavExport)

$srcStillExists = Test-Path $srcWav8
$finalExists = Test-Path $repWavExport.FinalAudioPath
$notIdenticalFiles = $srcWav8 -ne $repWavExport.FinalAudioPath

$t8_1_ok = $repWavExport.Succeeded -and $srcStillExists -and $finalExists -and $notIdenticalFiles
Record-TestResult "T8.1" "WAV-Zielformat schützt Quell-WAV vor Löschung trotz PreserveSourceWav=false" $t8_1_ok "Quelle existiert noch: $srcStillExists, Export existiert: $finalExists"

# Test 8.2: Quell-WAV und finalPath identischer Pfad (In-Place Kollisionsvermeidung)
$srcWav8_same = Join-Path $t8Dir "SameMix.wav"
Create-SyntheticWav -Path $srcWav8_same -DurationSeconds 3.0
$optsSame = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "wav"
    OutputDirectory = $t8Dir
    OutputBaseName = "SameMix" # würde ohne Kollisionsprüfung denselben Pfad adressieren!
    PreserveSourceWav = $false
}
$repSame = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav8_same, $optsSame)
$sameOriginalIntact = Test-Path $srcWav8_same
$newSameFile = Test-Path (Join-Path $t8Dir "SameMix_01.wav")
$t8_2_ok = $repSame.Succeeded -and $sameOriginalIntact -and $newSameFile
Record-TestResult "T8.2" "Namensgleichheit von Quelle und Ziel wird aufgelöst (_01); Quelle bleibt unversehrt" $t8_2_ok "FinalAudioPath: $($repSame.FinalAudioPath)"

# ==============================================================================
# TEST 9: Wiederholter Export derselben Aufnahme
# ==============================================================================
Write-Host "`n--- TEST-SERIE 9: Wiederholter Export derselben Aufnahme ---" -ForegroundColor Yellow

$t9Dir = Join-Path $workDir "t9_reexport"
New-Item -ItemType Directory -Path $t9Dir -Force | Out-Null

$srcWav9 = Join-Path $t9Dir "master_session.wav"
Create-SyntheticWav -Path $srcWav9 -DurationSeconds 4.0

# 1. Export: MP3 mit PreserveSourceWav = true
$optsExp1 = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    Mp3Bitrate = "192k"
    OutputDirectory = $t9Dir
    OutputBaseName = "ReExportMix"
    PreserveSourceWav = $true
}
$repExp1 = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav9, $optsExp1)

# 2. Export: FLAC derselben Quellaufnahme
$optsExp2 = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "flac"
    OutputDirectory = $t9Dir
    OutputBaseName = "ReExportMix"
    PreserveSourceWav = $true
}
$repExp2 = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav9, $optsExp2)

# 3. Export: Nochmals MP3 mit 320k derselben Quellaufnahme (Kollision -> _01)
$optsExp3 = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    Mp3Bitrate = "320k"
    OutputDirectory = $t9Dir
    OutputBaseName = "ReExportMix"
    PreserveSourceWav = $true
}
$repExp3 = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav9, $optsExp3)

$t9_ok = $repExp1.Succeeded -and $repExp2.Succeeded -and $repExp3.Succeeded -and
         (Test-Path (Join-Path $t9Dir "ReExportMix.mp3")) -and
         (Test-Path (Join-Path $t9Dir "ReExportMix.flac")) -and
         (Test-Path (Join-Path $t9Dir "ReExportMix_01.mp3")) -and
         (Test-Path $srcWav9)

Record-TestResult "T9.1" "Mehrfacher Re-Export (MP3 -> FLAC -> MP3 320k) kollisionsfrei & Quell-WAV intakt" $t9_ok "1: $($repExp1.FinalAudioPath), 2: $($repExp2.FinalAudioPath), 3: $($repExp3.FinalAudioPath)"

# ==============================================================================
# TEST 10: Verhalten bei Fehlern beim Schreiben von CUE / TXT Begleitdateien
# ==============================================================================
Write-Host "`n--- TEST-SERIE 10: Fehler bei CUE/TXT-Begleitdateien ---" -ForegroundColor Yellow

$t10Dir = Join-Path $workDir "t10_cue_txt_error"
New-Item -ItemType Directory -Path $t10Dir -Force | Out-Null

$srcWav10 = Join-Path $t10Dir "cue_session.wav"
Create-SyntheticWav -Path $srcWav10 -DurationSeconds 3.0

# 10.1 Normaler fehlerfreier CUE- und TXT-Export
$tracks = [System.Collections.Generic.List[DjStudio.Core.Tracklist.TrackEntry]]::new()
$tEntry1 = [DjStudio.Core.Tracklist.TrackEntry]@{
    DeckNumber = 1
    Artist = "Artist 1"
    Title = "Track 1"
    StartSeconds = 0.0
}
$tEntry2 = [DjStudio.Core.Tracklist.TrackEntry]@{
    DeckNumber = 2
    Artist = "Artist 2"
    Title = "Track 2"
    StartSeconds = 1.5
}
$tracks.Add($tEntry1)
$tracks.Add($tEntry2)

$optsCueOk = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    OutputDirectory = $t10Dir
    OutputBaseName = "CueMix"
    PreserveSourceWav = $true
    Tracklist = $tracks
}
$repCueOk = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav10, $optsCueOk)
$cueCreated = Test-Path $repCueOk.CueSheetPath
$txtCreated = Test-Path $repCueOk.TracklistTextPath
$t10_1_ok = $repCueOk.Succeeded -and $cueCreated -and $txtCreated
Record-TestResult "T10.1" "CUE-Sheet und Tracklist-TXT werden bei vorhandenen Tracks korrekt generiert" $t10_1_ok "CUE: $($repCueOk.CueSheetPath), TXT: $($repCueOk.TracklistTextPath)"

# 10.2 Fehler beim Schreiben von CUE/TXT: Verhindert dieser die WAV-Löschung?
# Wir erzeugen eine schreibgeschützte / gesperrte CUE-Datei am Zielort, sodass WriteCueSheet scheitern muss
$blockedDir = Join-Path $workDir "t10_blocked_cue"
New-Item -ItemType Directory -Path $blockedDir -Force | Out-Null
$srcWav10_block = Join-Path $blockedDir "blocked_session.wav"
Create-SyntheticWav -Path $srcWav10_block -DurationSeconds 3.0

# Wir legen vorab ein schreibgeschütztes Verzeichnis mit dem Namen der CUE-Datei an, sodass WriteCueSheet fehlschlägt:
$conflictCueDir = Join-Path $blockedDir "BlockedMix.cue"
New-Item -ItemType Directory -Path $conflictCueDir -Force | Out-Null

$optsBlockedCue = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat = "mp3"
    OutputDirectory = $blockedDir
    OutputBaseName = "BlockedMix"
    PreserveSourceWav = $false # Benutzer wollte WAV löschen lassen!
    Tracklist = $tracks
}

$repBlockedCue = [DjStudio.Core.Export.ExportPipeline]::Execute($srcWav10_block, $optsBlockedCue)
$wavProtectedOnCueFail = Test-Path $srcWav10_block
$t10_2_ok = (-not $repBlockedCue.Succeeded) -and $wavProtectedOnCueFail
Record-TestResult "T10.2" "Fehler beim Schreiben von CUE bricht Pipeline ab; Quell-WAV wird NICHT gelöscht!" $t10_2_ok "Succeeded: $($repBlockedCue.Succeeded), Error: $($repBlockedCue.ErrorMessage), WAV erhalten: $wavProtectedOnCueFail"

# ==============================================================================
# TEST 11: AtomicPublisher Überprüfung (Kein Cross-Device Move, MoveFileExW Flag)
# ==============================================================================
Write-Host "`n--- TEST-SERIE 11: AtomicPublisher & Filesystem Atomarität ---" -ForegroundColor Yellow

$t11Dir = Join-Path $workDir "t11_atomic_pub"
New-Item -ItemType Directory -Path $t11Dir -Force | Out-Null

$stageFile = Join-Path $t11Dir "stage.tmp"
$destFile = Join-Path $t11Dir "final.mp3"
[System.IO.File]::WriteAllText($stageFile, "ATOMIC STAGING CONTENT")

[DjStudio.Core.Export.AtomicPublisher]::Publish($stageFile, $destFile)
$stageGone = -not (Test-Path $stageFile)
$destExists = Test-Path $destFile
$t11_1_ok = $stageGone -and $destExists
Record-TestResult "T11.1" "AtomicPublisher::Publish bewegt Staging-Datei atomar an Zielort" $t11_1_ok "Staging gelöscht: $stageGone, Ziel vorhanden: $destExists"

# Collision check: Ziel existiert bereits
$stageFile2 = Join-Path $t11Dir "stage2.tmp"
[System.IO.File]::WriteAllText($stageFile2, "COLLISION CONTENT")
$collisionThrown = $false
try {
    [DjStudio.Core.Export.AtomicPublisher]::Publish($stageFile2, $destFile)
}
catch [System.IO.IOException] {
    $collisionThrown = $true
}
$t11_2_ok = $collisionThrown -and (Test-Path $stageFile2)
Record-TestResult "T11.2" "AtomicPublisher::Publish verhindert Überschreiben existierender Zieldatei (IOException)" $t11_2_ok "Exception geworfen: $collisionThrown"

# ==============================================================================
# ZUSAMMENFASSUNG
# ==============================================================================
Write-Host "`n======================================================================" -ForegroundColor Cyan
Write-Host "TEST-ZUSAMMENFASSUNG (AGENT A)" -ForegroundColor Cyan
Write-Host "======================================================================" -ForegroundColor Cyan
$passedCount = ($results | Where-Object { $_.Passed }).Count
$totalCount = $results.Count
Write-Host "Ergebnis: $passedCount von $totalCount Tests erfolgreich bestanden." -ForegroundColor $(if ($passedCount -eq $totalCount) { "Green" } else { "Red" })

if ($passedCount -ne $totalCount) {
    Write-Host "FEHLGESCHLAGENE TESTS:" -ForegroundColor Red
    $results | Where-Object { -not $_.Passed } | ForEach-Object {
        Write-Host " - $($_.TestId): $($_.Description) | $($_.Details)" -ForegroundColor Red
    }
}
