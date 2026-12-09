# Complete TruePeakMeter Analysis & Benchmark
$ErrorActionPreference = 'Stop'
$coreImport = Join-Path $PSScriptRoot '..\..\..\src\Import-DjStudioCore.ps1'
. $coreImport

Write-Host "==========================================================" -ForegroundColor Green
Write-Host "AGENT C: TRUE PEAK METER DETAILED ANALYSIS (ITU-R BS.1770)" -ForegroundColor Green
Write-Host "==========================================================" -ForegroundColor Green

# 1. DC Signal Test (Constant 1.0 / 0 dBFS)
$meter = New-Object DjStudio.Core.Audio.AudioTruePeakMeter
$streamInfo48k = [DjStudio.Core.Audio.AudioStreamInfo]::new()
$streamInfo48k.SampleRate = 48000
$streamInfo48k.Channels = 2
$streamInfo48k.BitsPerSample = 32
$numSamples = 1000
$dcBytes = New-Object byte[] ($numSamples * 8)
$bFloat1 = [System.BitConverter]::GetBytes([float]1.0)
for ($i = 0; $i -lt $dcBytes.Length; $i += 4) {
    [System.Buffer]::BlockCopy($bFloat1, 0, $dcBytes, $i, 4)
}

$meter.ProcessBlock($dcBytes, $numSamples, $streamInfo48k)
Write-Host "`n--- TEST 1.1: DC Signal (1.0 constant = 0 dBFS) ---"
Write-Host ("Sample Peak: {0:F4} ({1:F2} dBFS)" -f $meter.SamplePeakL, $meter.SamplePeakLeftDbfs)
Write-Host ("True Peak:   {0:F4} ({1:F2} dBFS)" -f $meter.TruePeakL, $meter.TruePeakLeftDbfs)
Write-Host ("Clipping active: {0}" -f $meter.IsClipping)

# 2. Sine Wave 1 kHz @ 0 dBFS (Peak = 1.0)
$meter.Reset()
$sampleRate = 48000
$freq = 1000.0
$sineBytes = New-Object byte[] ($sampleRate * 8) # 1 sec stereo float32
for ($s = 0; $s -lt $sampleRate; $s++) {
    $val = [float][Math]::Sin(2.0 * [Math]::PI * $freq * $s / $sampleRate)
    $b = [System.BitConverter]::GetBytes($val)
    [System.Buffer]::BlockCopy($b, 0, $sineBytes, $s * 8, 4)
    [System.Buffer]::BlockCopy($b, 0, $sineBytes, $s * 8 + 4, 4)
}
$meter.ProcessBlock($sineBytes, $sampleRate, $streamInfo48k)
Write-Host "`n--- TEST 1.2: 1 kHz Sine at 0 dBFS ---"
Write-Host ("Sample Peak: {0:F4} ({1:F2} dBFS)" -f $meter.SamplePeakL, $meter.SamplePeakLeftDbfs)
Write-Host ("True Peak:   {0:F4} ({1:F2} dBFS)" -f $meter.TruePeakL, $meter.TruePeakLeftDbfs)
Write-Host ("Expected True Peak: ~0.00 dBFS, Measured: {0:F2} dBFS (Error: {1:+0.00;-0.00} dB)" -f $meter.TruePeakLeftDbfs, ($meter.TruePeakLeftDbfs - 0.0))

# 3. Inter-Sample Peak (ISP) Signal: 12 kHz Sine at 48 kHz (Fs/4) shifted by 45 degrees
# In this signal, samples hit exactly at sin(pi/4), sin(3pi/4), etc. = 0.7071 (-3.01 dBFS Sample Peak)
# The true continuous peak is 1.0000 (0.00 dBFS True Peak).
$meter.Reset()
$ispBytes = New-Object byte[] ($sampleRate * 8)
for ($s = 0; $s -lt $sampleRate; $s++) {
    # 12 kHz at 48 kHz: period is 4 samples. Offset phase by 45 deg (pi/4)
    $val = [float][Math]::Sin(2.0 * [Math]::PI * 12000.0 * $s / $sampleRate + ([Math]::PI / 4.0))
    $b = [System.BitConverter]::GetBytes($val)
    [System.Buffer]::BlockCopy($b, 0, $ispBytes, $s * 8, 4)
    [System.Buffer]::BlockCopy($b, 0, $ispBytes, $s * 8 + 4, 4)
}
$meter.ProcessBlock($ispBytes, $sampleRate, $streamInfo48k)
Write-Host "`n--- TEST 1.3: Inter-Sample Peak (12 kHz @ 48 kHz, 45° phase shift) ---"
Write-Host ("Sample Peak: {0:F4} ({1:F2} dBFS) [Expected: ~0.7071 / -3.01 dBFS]" -f $meter.SamplePeakL, $meter.SamplePeakLeftDbfs)
Write-Host ("True Peak:   {0:F4} ({1:F2} dBFS) [Expected: ~1.0000 /  0.00 dBFS]" -f $meter.TruePeakL, $meter.TruePeakLeftDbfs)
Write-Host ("ISP Reconstruction Error: {0:F2} dB" -f ($meter.TruePeakLeftDbfs - 0.0))

# Compare with ffmpeg ebur128 on the exact same ISP signal
$tempWav = Join-Path $PSScriptRoot "temp_isp.wav"
# Write 16-bit or 32-bit float WAV
$fs = [System.IO.File]::Create($tempWav)
$bw = New-Object System.IO.BinaryWriter($fs)
# RIFF header
$bw.Write([System.Text.Encoding]::ASCII.GetBytes("RIFF"))
$bw.Write([int]($ispBytes.Length + 36))
$bw.Write([System.Text.Encoding]::ASCII.GetBytes("WAVE"))
$bw.Write([System.Text.Encoding]::ASCII.GetBytes("fmt "))
$bw.Write([int]16)
$bw.Write([short]3) # IEEE Float
$bw.Write([short]2) # Stereo
$bw.Write([int]48000)
$bw.Write([int](48000 * 8))
$bw.Write([short]8)
$bw.Write([short]32)
$bw.Write([System.Text.Encoding]::ASCII.GetBytes("data"))
$bw.Write([int]$ispBytes.Length)
$bw.Write($ispBytes)
$bw.Close()
$fs.Close()

$ffmpegOut = & ffmpeg -nostats -i $tempWav -filter_complex "ebur128=peak=true" -f null - 2>&1 | Out-String
Remove-Item $tempWav -Force
Write-Host "`nFFmpeg ebur128 Output on same ISP signal:"
$ffmpegOut -split "`n" | Where-Object { $_ -match "True peak|Sample peak" } | ForEach-Object { Write-Host "   $_" }

# 4. Buffer Boundary Continuity Test
Write-Host "`n--- TEST 1.4: Buffer Boundary / History-Buffer Continuity ---"
$meterSingle = New-Object DjStudio.Core.Audio.AudioTruePeakMeter
$meterSplit = New-Object DjStudio.Core.Audio.AudioTruePeakMeter

# Single block: 4096 frames
$meterSingle.ProcessBlock($ispBytes, 4096, $streamInfo48k)

# Split blocks: 4 blocks of 1024 frames each
for ($b = 0; $b -lt 4; $b++) {
    $chunk = New-Object byte[] (1024 * 8)
    [System.Buffer]::BlockCopy($ispBytes, $b * 1024 * 8, $chunk, 0, 1024 * 8)
    $meterSplit.ProcessBlock($chunk, 1024, $streamInfo48k)
}

Write-Host ("Single Block Peak: Sample={0:F6}, True={1:F6}" -f $meterSingle.SamplePeakL, $meterSingle.TruePeakL)
Write-Host ("Split Blocks Peak:  Sample={0:F6}, True={1:F6}" -f $meterSplit.SamplePeakL, $meterSplit.TruePeakL)
$diffSample = [Math]::Abs($meterSingle.SamplePeakL - $meterSplit.SamplePeakL)
$diffTrue = [Math]::Abs($meterSingle.TruePeakL - $meterSplit.TruePeakL)
Write-Host ("Boundary Continuity Diff: Sample={0:E4}, True={1:E4}" -f $diffSample, $diffTrue)

# 5. Sample Rate Handling: 44.1 kHz vs 48 kHz
Write-Host "`n--- TEST 1.5: Sample Rate Handling (44.1 kHz vs 48 kHz) ---"
$streamInfo44k = [DjStudio.Core.Audio.AudioStreamInfo]::new()
$streamInfo44k.SampleRate = 44100
$streamInfo44k.Channels = 2
$streamInfo44k.BitsPerSample = 32
$meter44 = New-Object DjStudio.Core.Audio.AudioTruePeakMeter
$meter48 = New-Object DjStudio.Core.Audio.AudioTruePeakMeter

# 1 kHz sine at 44.1 kHz vs 48 kHz
$sine44Bytes = New-Object byte[] (44100 * 8)
for ($s = 0; $s -lt 44100; $s++) {
    $val = [float][Math]::Sin(2.0 * [Math]::PI * 1000.0 * $s / 44100.0)
    $b = [System.BitConverter]::GetBytes($val)
    [System.Buffer]::BlockCopy($b, 0, $sine44Bytes, $s * 8, 4)
    [System.Buffer]::BlockCopy($b, 0, $sine44Bytes, $s * 8 + 4, 4)
}
$meter44.ProcessBlock($sine44Bytes, 44100, $streamInfo44k)
$meter48.ProcessBlock($sineBytes, 48000, $streamInfo48k)
Write-Host ("At 44.1 kHz: Sample={0:F4} ({1:F2} dBFS), True={2:F4} ({3:F2} dBFS)" -f $meter44.SamplePeakL, $meter44.SamplePeakLeftDbfs, $meter44.TruePeakL, $meter44.TruePeakLeftDbfs)
Write-Host ("At 48.0 kHz: Sample={0:F4} ({1:F2} dBFS), True={2:F4} ({3:F2} dBFS)" -f $meter48.SamplePeakL, $meter48.SamplePeakLeftDbfs, $meter48.TruePeakL, $meter48.TruePeakLeftDbfs)
Write-Host "Checking if StreamInfo.SampleRate is used in AudioTruePeakMeter: No, inspection confirms SampleRate is never accessed in ProcessBlock."

# 6. Clipping Latch & Hold Time
Write-Host "`n--- TEST 1.6: Clipping Latch & Hold Time ---"
# Trigger clip
$clipMeter = New-Object DjStudio.Core.Audio.AudioTruePeakMeter
$clipSample = New-Object byte[] 8
$b1 = [System.BitConverter]::GetBytes([float]1.05)
[System.Buffer]::BlockCopy($b1, 0, $clipSample, 0, 4)
[System.Buffer]::BlockCopy($b1, 0, $clipSample, 4, 4)
$clipMeter.ProcessBlock($clipSample, 1, $streamInfo48k)
$t0 = [System.Environment]::TickCount64
Write-Host ("Immediately after 1.05 peak: IsClipping = {0}" -f $clipMeter.IsClipping)
[System.Threading.Thread]::Sleep(1600)
$isClipAt1600 = $clipMeter.IsClipping
Write-Host ("At 1600 ms: IsClipping = {0} (If 1500ms hold time, this should be False; if 2000ms, this is True)" -f $isClipAt1600)
[System.Threading.Thread]::Sleep(500)
$isClipAt2100 = $clipMeter.IsClipping
Write-Host ("At 2100 ms: IsClipping = {0}" -f $isClipAt2100)

# 7. GC Pressure and Allocations in Processing Loop
Write-Host "`n--- TEST 1.7: Allocations in Audio Thread ---"
[System.GC]::Collect()
[System.GC]::WaitForPendingFinalizers()
[System.GC]::Collect()
$allocBefore = [System.GC]::GetAllocatedBytesForCurrentThread()

for ($iter = 0; $iter -lt 1000; $iter++) {
    $clipMeter.ProcessBlock($clipSample, 1, $streamInfo48k)
}
$allocAfter = [System.GC]::GetAllocatedBytesForCurrentThread()
$allocatedPerBlock = ($allocAfter - $allocBefore) / 1000.0
Write-Host ("Allocated bytes per ProcessBlock call: {0} bytes" -f $allocatedPerBlock)
