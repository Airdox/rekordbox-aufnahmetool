# Test TruePeakMeter coefficients, frequency response, and BS.1770-4 comparison
$ErrorActionPreference = 'Stop'
$coreImport = Join-Path $PSScriptRoot '..\..\..\src\Import-DjStudioCore.ps1'
. $coreImport

Write-Host "=================================================" -ForegroundColor Cyan
Write-Host "TEST 1: ITU-R BS.1770-4 Annex 2 Filter Coefficients" -ForegroundColor Cyan
Write-Host "=================================================" -ForegroundColor Cyan

# Official ITU-R BS.1770-4 Table 2 Coefficients (4 phases, 12 taps each)
$bs1770_P0 = @(
     0.0017089843750,
     0.0109863281250,
    -0.0196533203125,
     0.0332031250000,
    -0.0594482421875,
     0.1373291015625,
     0.9721679687500,
    -0.1022949218750,
     0.0476074218750,
    -0.0266113281250,
     0.0148925781250,
    -0.0083007812500
)

$bs1770_P1 = @(
    -0.0291748046875,
     0.0292968750000,
    -0.0517578125000,
     0.0891113281250,
    -0.1665039062500,
     0.4650878906250,
     0.7797851562500,
    -0.2003173828125,
     0.1015625000000,
    -0.0582275390625,
     0.0292968750000,
    -0.0189208984375
)

$bs1770_P2 = @(
    -0.0189208984375,
     0.0330810546875,
    -0.0582275390625,
     0.1015625000000,
    -0.2003173828125,
     0.7797851562500,
     0.4650878906250,
    -0.1665039062500,
     0.0891113281250,
    -0.0517578125000,
     0.0330810546875,
    -0.0291748046875
)

$bs1770_P3 = @(
    -0.0083007812500,
     0.0148925781250,
    -0.0266113281250,
     0.0476074218750,
    -0.1022949218750,
     0.9721679687500,
     0.1373291015625,
    -0.0594482421875,
     0.0332031250000,
    -0.0196533203125,
     0.0109863281250,
     0.0017089843750
)

# Coefficients implemented in AudioTruePeakMeter.cs
$code_P0 = @( 0.001708984, -0.004028320,  0.027099609, -0.155761719,  0.589843750,  1.173828125,  0.111816406, -0.147216797,  0.000000000,  0.033935547, -0.009094238,  0.001708984 )
$code_P1 = @(-0.002990723,  0.008422852,  0.000000000, -0.177490234,  0.838378906,  1.096923828, -0.051025391, -0.104248047,  0.027099609,  0.024291992, -0.007690430, -0.002990723 )
$code_P2 = @(-0.007690430,  0.024291992, -0.046508789, -0.147216797,  1.037841797,  0.838378906, -0.147216797, -0.046508789,  0.024291992, -0.007690430, -0.004028320, -0.007690430 )
$code_P3 = @(-0.009094238,  0.033935547, -0.104248047, -0.051025391,  1.155517578,  0.589843750, -0.177490234,  0.000000000,  0.008422852, -0.004028320,  0.001708984, -0.009094238 )

Write-Host "`n1. Coefficient Comparison (Tap by Tap):"
$mismatches = 0
for ($k = 0; $k -lt 12; $k++) {
    $diff0 = [Math]::Abs($code_P0[$k] - $bs1770_P0[$k])
    $diff1 = [Math]::Abs($code_P1[$k] - $bs1770_P1[$k])
    $diff2 = [Math]::Abs($code_P2[$k] - $bs1770_P2[$k])
    $diff3 = [Math]::Abs($code_P3[$k] - $bs1770_P3[$k])
    if ($diff0 -gt 1e-4 -or $diff1 -gt 1e-4 -or $diff2 -gt 1e-4 -or $diff3 -gt 1e-4) {
        $mismatches++
        Write-Host ("Tap {0:D2}: P0 code={1,12:F6} vs BS={2,12:F6} | P1 code={3,12:F6} vs BS={4,12:F6}" -f $k, $code_P0[$k], $bs1770_P0[$k], $code_P1[$k], $bs1770_P1[$k])
    }
}
Write-Host "Total tap mismatches out of 12 taps across 4 phases: $mismatches taps mismatched!"

Write-Host "`n2. DC Gain (Sum of filter taps per phase):"
$sum_code_P0 = ($code_P0 | Measure-Object -Sum).Sum
$sum_code_P1 = ($code_P1 | Measure-Object -Sum).Sum
$sum_code_P2 = ($code_P2 | Measure-Object -Sum).Sum
$sum_code_P3 = ($code_P3 | Measure-Object -Sum).Sum

$sum_bs_P0 = ($bs1770_P0 | Measure-Object -Sum).Sum
$sum_bs_P1 = ($bs1770_P1 | Measure-Object -Sum).Sum
$sum_bs_P2 = ($bs1770_P2 | Measure-Object -Sum).Sum
$sum_bs_P3 = ($bs1770_P3 | Measure-Object -Sum).Sum

Write-Host ("Code DC Gain:   P0 = {0:F4} ({1:+0.00;-0.00} dB), P1 = {2:F4} ({3:+0.00;-0.00} dB), P2 = {4:F4} ({5:+0.00;-0.00} dB), P3 = {6:F4} ({7:+0.00;-0.00} dB)" -f `
    $sum_code_P0, (20*[Math]::Log10($sum_code_P0)), `
    $sum_code_P1, (20*[Math]::Log10($sum_code_P1)), `
    $sum_code_P2, (20*[Math]::Log10($sum_code_P2)), `
    $sum_code_P3, (20*[Math]::Log10($sum_code_P3)))

Write-Host ("BS.1770 DC Gain: P0 = {0:F4} ({1:+0.00;-0.00} dB), P1 = {2:F4} ({3:+0.00;-0.00} dB), P2 = {4:F4} ({5:+0.00;-0.00} dB), P3 = {6:F4} ({7:+0.00;-0.00} dB)" -f `
    $sum_bs_P0, (20*[Math]::Log10($sum_bs_P0)), `
    $sum_bs_P1, (20*[Math]::Log10($sum_bs_P1)), `
    $sum_bs_P2, (20*[Math]::Log10($sum_bs_P2)), `
    $sum_bs_P3, (20*[Math]::Log10($sum_bs_P3)))
