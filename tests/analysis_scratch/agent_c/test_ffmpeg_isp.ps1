# Compare ISP reconstruction: AudioTruePeakMeter vs ffmpeg ebur128
$tempWav = Join-Path $PSScriptRoot "isp_reference.wav"
$sampleRate = 48000
$duration = 2.0
$numSamples = [int]($sampleRate * $duration)

# 12 kHz sine at 48 kHz (Fs/4), shifted by 45 degrees
# Discrete samples: 0.70710678, 0.70710678, -0.70710678, -0.70710678 ...
# Sample Peak: 0.70710678 (-3.0103 dBFS)
# Continuous reconstructed True Peak: 1.00000000 (0.0000 dBFS / dBTP)
$fs = [System.IO.File]::Create($tempWav)
$bw = New-Object System.IO.BinaryWriter($fs)
$dataSize = $numSamples * 2 * 4 # stereo float32
$bw.Write([System.Text.Encoding]::ASCII.GetBytes("RIFF"))
$bw.Write([int]($dataSize + 36))
$bw.Write([System.Text.Encoding]::ASCII.GetBytes("WAVE"))
$bw.Write([System.Text.Encoding]::ASCII.GetBytes("fmt "))
$bw.Write([int]16)
$bw.Write([short]3) # IEEE float
$bw.Write([short]2) # channels
$bw.Write([int]$sampleRate)
$bw.Write([int]($sampleRate * 8))
$bw.Write([short]8)
$bw.Write([short]32)
$bw.Write([System.Text.Encoding]::ASCII.GetBytes("data"))
$bw.Write([int]$dataSize)

for ($i = 0; $i -lt $numSamples; $i++) {
    $val = [float][Math]::Sin(2.0 * [Math]::PI * 12000.0 * $i / 48000.0 + ([Math]::PI / 4.0))
    $bw.Write($val) # L
    $bw.Write($val) # R
}
$bw.Close()
$fs.Close()

Write-Host "Running ffmpeg ebur128 on ISP reference file..."
$ffmpegOutput = & ffmpeg -hide_banner -nostats -i $tempWav -filter_complex "ebur128=peak=true" -f null - 2>&1 | Out-String
Remove-Item $tempWav -Force

Write-Host "FFmpeg Analysis Result:"
$ffmpegOutput -split "`n" | Where-Object { $_ -match "True peak|Sample peak|Peak" } | ForEach-Object { Write-Host "   $_" }
