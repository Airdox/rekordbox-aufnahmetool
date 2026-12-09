# Benchmark: UI Dispatcher-Last & Shape Allocations in 50ms Timer (20 Hz)
$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

# Populate WaveformHistoryBuffer with 1 hour (3600 seconds) of simulated data (72,000 slices at 50ms)
Write-Host "Populating WaveformHistoryBuffer with 1 hour of slices (72,000 slices)..." -ForegroundColor Cyan
$history = New-Object DjStudio.Core.Audio.WaveformHistoryBuffer
$sw = [System.Diagnostics.Stopwatch]::StartNew()
for ($s = 0; $s -lt 72000; $s++) {
    $val = [float]([Math]::Sin($s * 0.05) * 0.6)
    $history.AddSlice(-$val, $val, -$val, $val, [Math]::Abs($val), [Math]::Abs($val), ($val -gt 0.95))
}
$sw.Stop()
Write-Host "Buffer populated in $($sw.ElapsedMilliseconds) ms. Total slices: $($history.Count), Total duration: $($history.TotalDurationSeconds)s"

# Test GetBuckets performance for various bucket counts and zoom levels
Write-Host "`n--- WaveformHistoryBuffer.GetBuckets Latency Test ---" -ForegroundColor Yellow
foreach ($buckets in @(200, 400, 800)) {
    foreach ($zoom in @(15.0, 60.0, 180.0, 0.0)) {
        $sw.Restart()
        for ($iter = 0; $iter -lt 100; $iter++) {
            $b = $history.GetBuckets($buckets, $zoom)
        }
        $sw.Stop()
        $avgMs = [math]::Round($sw.Elapsed.TotalMilliseconds / 100.0, 4)
        Write-Host "GetBuckets(Buckets=$buckets, Zoom=$zoom): Avg = $avgMs ms"
    }
}

# Now measure the WPF Canvas Shape creation cost
Write-Host "`n--- WPF Waveform Canvas Render Loop (Simulating 50ms Timer / 20 Hz) ---" -ForegroundColor Yellow
$canvas = New-Object System.Windows.Controls.Canvas
$canvas.Width = 800
$canvas.Height = 120

$w = 800.0
$h = 120.0
$halfH = $h / 2.0
$currentZoomSeconds = 60.0

$gc0_before = [GC]::CollectionCount(0)
$gc1_before = [GC]::CollectionCount(1)
$gc2_before = [GC]::CollectionCount(2)
$mem_before = [GC]::GetTotalMemory($true)

$tickTimes = [System.Collections.Generic.List[double]]::new()
$swTotal = [System.Diagnostics.Stopwatch]::StartNew()

$brushL = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromRgb(6, 182, 212))
$brushR = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromRgb(16, 185, 129))
$brushClip = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromRgb(239, 68, 68))

$numTicks = 200 # Simulating 10 seconds of GUI operation at 20 Hz
for ($tick = 0; $tick -lt $numTicks; $tick++) {
    $swTick = [System.Diagnostics.Stopwatch]::StartNew()

    $canvas.Children.Clear()

    # Guidelines
    $ceilTop = New-Object System.Windows.Shapes.Line
    $ceilTop.X1 = 0; $ceilTop.Y1 = 0.5; $ceilTop.X2 = $w; $ceilTop.Y2 = 0.5
    [void]$canvas.Children.Add($ceilTop)

    $ceilBottom = New-Object System.Windows.Shapes.Line
    $ceilBottom.X1 = 0; $ceilBottom.Y1 = $h - 0.5; $ceilBottom.X2 = $w; $ceilBottom.Y2 = $h - 0.5
    [void]$canvas.Children.Add($ceilBottom)

    $centerLine = New-Object System.Windows.Shapes.Line
    $centerLine.X1 = 0; $centerLine.Y1 = $halfH; $centerLine.X2 = $w; $centerLine.Y2 = $halfH
    [void]$canvas.Children.Add($centerLine)

    $targetBuckets = [int][Math]::Min($w, 800)
    $buckets = $history.GetBuckets($targetBuckets, $currentZoomSeconds)
    $bw = $w / $targetBuckets
    $barW = [Math]::Max(1.0, $bw)

    for ($i = 0; $i -lt $buckets.Length; $i++) {
        $b = $buckets[$i]
        $x = $i * $bw
        $isClip = $b.HasClipped

        $barHL = $b.MaxL * ($halfH - 1.0)
        if ($barHL -gt 0.8) {
            $rectL = New-Object System.Windows.Shapes.Rectangle
            $rectL.Width = $barW
            $rectL.Height = $barHL
            $rectL.Fill = if ($isClip) { $brushClip } else { $brushL }
            [System.Windows.Controls.Canvas]::SetLeft($rectL, $x)
            [System.Windows.Controls.Canvas]::SetTop($rectL, $halfH - $barHL)
            [void]$canvas.Children.Add($rectL)
        }

        $barHR = $b.MaxR * ($halfH - 1.0)
        if ($barHR -gt 0.8) {
            $rectR = New-Object System.Windows.Shapes.Rectangle
            $rectR.Width = $barW
            $rectR.Height = $barHR
            $rectR.Fill = if ($isClip) { $brushClip } else { $brushR }
            [System.Windows.Controls.Canvas]::SetLeft($rectR, $x)
            [System.Windows.Controls.Canvas]::SetTop($rectR, $halfH)
            [void]$canvas.Children.Add($rectR)
        }
    }

    $swTick.Stop()
    $tickTimes.Add($swTick.Elapsed.TotalMilliseconds)
}
$swTotal.Stop()

$gc0_after = [GC]::CollectionCount(0) - $gc0_before
$gc1_after = [GC]::CollectionCount(1) - $gc1_before
$gc2_after = [GC]::CollectionCount(2) - $gc2_before
$mem_allocated_mb = [math]::Round(([GC]::GetTotalAllocatedBytes($true)) / 1MB, 2)

$avgTickMs = ($tickTimes | Measure-Object -Average).Average
$maxTickMs = ($tickTimes | Measure-Object -Maximum).Maximum
$minTickMs = ($tickTimes | Measure-Object -Minimum).Minimum
$dispatcherUtilization = [math]::Round(($avgTickMs / 50.0) * 100, 1)

Write-Host "Total ticks tested:        $numTicks (equivalent to 10s of live UI)"
Write-Host "Avg Tick Duration:         $([math]::Round($avgTickMs, 2)) ms (Range: $([math]::Round($minTickMs, 2)) ms .. $([math]::Round($maxTickMs, 2)) ms)"
Write-Host "UI Dispatcher Utilization: $dispatcherUtilization % (of 50ms budget)"
Write-Host "GC Collections during 10s: Gen0=$gc0_after, Gen1=$gc1_after, Gen2=$gc2_after"
Write-Host "Total Allocated in 10s:    $mem_allocated_mb MB (Rate: $([math]::Round($mem_allocated_mb / ($swTotal.Elapsed.TotalSeconds), 2)) MB/s)"
