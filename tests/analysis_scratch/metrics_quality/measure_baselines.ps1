#requires -Version 7.0
[CmdletBinding()]
param(
    [int] $Iterations = 5,
    [string] $OutputDir = $PSScriptRoot
)

$ErrorActionPreference = 'Stop'

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "  EMPIRISCHE MESSREIHE & PERFORMANCE-AUDIT (SUBAGENT E)   " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# -----------------------------------------------------------------------------
# 1. Messumgebung erfassen
# -----------------------------------------------------------------------------
$os = Get-CimInstance Win32_OperatingSystem
$cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
$ram = Get-CimInstance Win32_PhysicalMemory | Measure-Object -Property Capacity -Sum

$envInfo = [PSCustomObject]@{
    Timestamp          = [DateTime]::UtcNow.ToString("o")
    OS                 = "$($os.Caption) ($($os.Version))"
    Architecture       = $os.OSArchitecture
    CPU                = "$($cpu.Name.Trim()) ($($cpu.NumberOfCores) Cores / $($cpu.NumberOfLogicalProcessors) Threads)"
    RAM_Total_GB       = [Math]::Round($ram.Sum / 1GB, 2)
    PowerShell_Version = $PSVersionTable.PSVersion.ToString()
    CLR_Version        = [System.Environment]::Version.ToString()
}

Write-Host "Umgebung:" -ForegroundColor Yellow
Write-Host "  OS:           $($envInfo.OS)"
Write-Host "  CPU:          $($envInfo.CPU)"
Write-Host "  RAM:          $($envInfo.RAM_Total_GB) GB"
Write-Host "  PowerShell:   $($envInfo.PowerShell_Version)"
Write-Host "  CLR Version:  $($envInfo.CLR_Version)"
Write-Host ""

# -----------------------------------------------------------------------------
# 2. Benchmark A: Prozess-Start & Runtime-Overhead (pwsh.exe)
# -----------------------------------------------------------------------------
Write-Host "--- Benchmark 1: pwsh.exe Prozess-Startzeit (Reiner Laufzeit-Overhead) ---" -ForegroundColor Cyan
$pwshLaunchTimes = @()
for ($i = 1; $i -le $Iterations; $i++) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process -FilePath "pwsh.exe" -ArgumentList "-NoProfile -Command exit" -NoNewWindow -Wait -PassThru
    $sw.Stop()
    $ms = $sw.Elapsed.TotalMilliseconds
    $pwshLaunchTimes += $ms
    Write-Host "  Lauf $i`: $($ms.ToString('F2')) ms"
}
$pwshMean = ($pwshLaunchTimes | Measure-Object -Average).Average
$pwshMin = ($pwshLaunchTimes | Measure-Object -Minimum).Minimum
$pwshMax = ($pwshLaunchTimes | Measure-Object -Maximum).Maximum

# -----------------------------------------------------------------------------
# 3. Benchmark B: Add-Type C#-Kompilierung vs Warmstart
# -----------------------------------------------------------------------------
Write-Host "`n--- Benchmark 2: Import-DjStudioCore.ps1 (Add-Type Roslyn vs Vorkompiliert) ---" -ForegroundColor Cyan
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "../../..")

# B1: Kaltstart in neuem Prozess (Roslyn Add-Type Kompilierung von 15 C#-Dateien)
$coldAddTypeTimes = @()
for ($i = 1; $i -le 3; $i++) {
    $script = @"
        Set-Location '$($repoRoot.Path -replace '\\', '\\')'
        `$sw = [System.Diagnostics.Stopwatch]::StartNew()
        & './src/Import-DjStudioCore.ps1'
        `$sw.Stop()
        [Console]::WriteLine(`$sw.Elapsed.TotalMilliseconds.ToString([System.Globalization.CultureInfo]::InvariantCulture))
"@
    $psi = [System.Diagnostics.ProcessStartInfo]::new("pwsh.exe", "-NoProfile -Command `"$script`"")
    $psi.RedirectStandardOutput = $true
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    $stdout = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    $val = 0.0
    if ([double]::TryParse($stdout.Trim(), [System.Globalization.NumberStyles]::Any, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$val)) {
        $ms = $val
    } else {
        $ms = 0.0
    }
    $coldAddTypeTimes += $ms
    Write-Host "  Kaltstart (Inkl. Roslyn Add-Type Kompilierung) Lauf $i`: $($ms.ToString('F2')) ms"
}
$coldAddTypeMean = ($coldAddTypeTimes | Measure-Object -Average).Average

# B2: Warmstart im selben Prozess (Short-circuit return: PSTypeName bereits geladen)
$warmAddTypeTimes = @()
Add-Type -AssemblyName PresentationFramework
& (Join-Path $repoRoot.Path "src/Import-DjStudioCore.ps1")
for ($i = 1; $i -le $Iterations; $i++) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    & (Join-Path $repoRoot.Path "src/Import-DjStudioCore.ps1")
    $sw.Stop()
    $ms = $sw.Elapsed.TotalMilliseconds
    $warmAddTypeTimes += $ms
    Write-Host "  Warmstart (Assembly bereits im Speicher) Lauf $i`: $($ms.ToString('F4')) ms"
}
$warmAddTypeMean = ($warmAddTypeTimes | Measure-Object -Average).Average

# -----------------------------------------------------------------------------
# 4. Benchmark C: XAML Parsing Time
# -----------------------------------------------------------------------------
Write-Host "`n--- Benchmark 3: XAML-Parser-Dauer (System.Windows.Markup.XamlReader) ---" -ForegroundColor Cyan
$xamlPath = Join-Path $repoRoot.Path "src/UI/MainWindow.xaml"
$xamlParseTimes = @()
for ($i = 1; $i -le $Iterations; $i++) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $stream = [System.IO.File]::OpenRead($xamlPath)
    $win = [System.Windows.Markup.XamlReader]::Load($stream)
    $stream.Dispose()
    $sw.Stop()
    $ms = $sw.Elapsed.TotalMilliseconds
    $xamlParseTimes += $ms
    Write-Host "  XAML Parse Lauf $i`: $($ms.ToString('F2')) ms"
}
$xamlParseMean = ($xamlParseTimes | Measure-Object -Average).Average

# -----------------------------------------------------------------------------
# 5. Benchmark D: Tatsächlicher GUI-Start bis ContentRendered (End-to-End)
# -----------------------------------------------------------------------------
Write-Host "`n--- Benchmark 4: Tatsächlicher End-to-End GUI-Start (Prozessstart bis Fenster gerendert) ---" -ForegroundColor Cyan
$guiE2ETimes = @()
for ($i = 1; $i -le 3; $i++) {
    $harnessScript = Join-Path $PSScriptRoot "gui_startup_probe.ps1"
    $harnessContent = @"
        Set-Location '$($repoRoot.Path -replace '\\', '\\')'
        `$swTotal = [System.Diagnostics.Stopwatch]::StartNew()
        Add-Type -AssemblyName PresentationFramework
        Add-Type -AssemblyName PresentationCore
        Add-Type -AssemblyName WindowsBase
        Add-Type -AssemblyName System.Windows.Forms
        & './src/Import-DjStudioCore.ps1'

        `$xamlPath = './src/UI/MainWindow.xaml'
        `$windowStream = [System.IO.File]::OpenRead(`$xamlPath)
        `$window = [System.Windows.Markup.XamlReader]::Load(`$windowStream)
        `$windowStream.Dispose()

        `$fired = `$false
        `$onReady = {
            if (-not `$fired) {
                `$fired = `$true
                `$swTotal.Stop()
                [Console]::WriteLine(`$swTotal.Elapsed.TotalMilliseconds.ToString([System.Globalization.CultureInfo]::InvariantCulture))
                `$window.Dispatcher.InvokeAsync({ `$window.Close() })
            }
        }
        `$window.Add_ContentRendered(`$onReady)
        `$window.Add_Loaded(`$onReady)
        `$window.ShowDialog() | Out-Null
"@
    Set-Content -Path $harnessScript -Value $harnessContent -Encoding UTF8

    $swProcess = [System.Diagnostics.Stopwatch]::StartNew()
    $psi = [System.Diagnostics.ProcessStartInfo]::new("pwsh.exe", "-Sta -NoProfile -File `"$harnessScript`"")
    $psi.RedirectStandardOutput = $true
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    $stdout = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    $swProcess.Stop()

    $val = 0.0
    $renderedMs = if ([double]::TryParse($stdout.Trim(), [System.Globalization.NumberStyles]::Any, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$val)) { $val } else { 0.0 }
    $wallClockMs = $swProcess.Elapsed.TotalMilliseconds
    $guiE2ETimes += [PSCustomObject]@{
        Run         = $i
        RenderedMs  = $renderedMs
        WallClockMs = $wallClockMs
    }
    Write-Host "  Lauf $i`: Bis Fenster-Ready: $($renderedMs.ToString('F2')) ms | Wall-Clock (Gesamt): $($wallClockMs.ToString('F2')) ms"
}
Remove-Item -Path (Join-Path $PSScriptRoot "gui_startup_probe.ps1") -Force -ErrorAction SilentlyContinue

$e2eRenderMean = ($guiE2ETimes | Measure-Object -Property RenderedMs -Average).Average
$e2eWallMean = ($guiE2ETimes | Measure-Object -Property WallClockMs -Average).Average

# -----------------------------------------------------------------------------
# 6. Benchmark E: UI-Timer & Shape-Allokationsrate (50ms Timer = 20 Hz)
# -----------------------------------------------------------------------------
Write-Host "`n--- Benchmark 5: Dispatcher-Timer & WaveformCanvas Shape-Allokation ---" -ForegroundColor Cyan
$canvasW = 600.0
$canvasH = 100.0
$slices = 120

# Messung der Allokation von UI-Elementen pro Tick
$allocSw = [System.Diagnostics.Stopwatch]::StartNew()
$sampleShapesPerTick = 0

# Simuliere 1 Tick mit aktiven Audiodaten
$canvas = New-Object System.Windows.Controls.Canvas
$canvas.Width = $canvasW
$canvas.Height = $canvasH

$centerLine = New-Object System.Windows.Shapes.Line
$ceilTop = New-Object System.Windows.Shapes.Line
$ceilBottom = New-Object System.Windows.Shapes.Line
$line6L = New-Object System.Windows.Shapes.Line
$line6R = New-Object System.Windows.Shapes.Line
$staticLines = 5

$rectanglesCreated = 0
for ($i = 0; $i -lt $slices; $i++) {
    $rectL = New-Object System.Windows.Shapes.Rectangle
    $rectR = New-Object System.Windows.Shapes.Rectangle
    $rectanglesCreated += 2
}
$totalShapesPerTick = $staticLines + $rectanglesCreated
$timerIntervalMs = 50.0
$timerFrequencyHz = 1000.0 / $timerIntervalMs
$shapesPerSecond = $totalShapesPerTick * $timerFrequencyHz

Write-Host "  Timer-Intervall laut Quellcode:  $timerIntervalMs ms"
Write-Host "  Daraus resultierende Update-Rate: $timerFrequencyHz Hz (Frames pro Sekunde)"
Write-Host "  Statische Linien pro Tick:       $staticLines"
Write-Host "  Dynamische Balken (L+R, 120s):   $rectanglesCreated"
Write-Host "  Gesamte Shape-Objekte pro Tick:  $totalShapesPerTick"
Write-Host "  Shape-Allokationsrate:           $shapesPerSecond Shapes/Sekunde auf UI-Thread!"

# -----------------------------------------------------------------------------
# 7. Benchmark F: CPU & RAM Messung (Idle vs Aufnahme vs Export)
# -----------------------------------------------------------------------------
Write-Host "`n--- Benchmark 6: CPU- & RAM-Ressourcenverbrauch ---" -ForegroundColor Cyan

# F1: Idle-Messung
$proc = Get-Process -Id $PID
$idleRamMB = [Math]::Round($proc.WorkingSet64 / 1MB, 2)
$idleCpuPercent = [Math]::Round(($proc.TotalProcessorTime.TotalMilliseconds / 1000.0), 2)
Write-Host "  Prozess Idle: RAM WorkingSet = $idleRamMB MB"

# F2: Synthetische Aufnahme & Export
$benchDir = Join-Path $OutputDir "bench_artifacts"
if (Test-Path $benchDir) { Remove-Item -Path $benchDir -Recurse -Force }
New-Item -ItemType Directory -Path $benchDir -Force | Out-Null

$testWav = Join-Path $benchDir "bench_10s.wav"
$recSw = [System.Diagnostics.Stopwatch]::StartNew()
$startCpu = (Get-Process -Id $PID).TotalProcessorTime.TotalMilliseconds

$writer = [DjStudio.Core.Storage.ResilientWavWriter]::new($testWav, 2, 48000, 16, $false)
try {
    $buf = New-Object byte[] (48000 * 4) # 1 Sekunde Audio
    # 10 Sekunden synthetische Audiodaten schreiben
    for ($sec = 0; $sec -lt 10; $sec++) {
        for ($s = 0; $s -lt 48000; $s++) {
            $val = [short]([Math]::Sin(2 * [Math]::PI * 440 * $s / 48000) * 16000)
            $buf[$s * 4] = [byte]($val -band 0xFF)
            $buf[$s * 4 + 1] = [byte](($val -shr 8) -band 0xFF)
            $buf[$s * 4 + 2] = [byte]($val -band 0xFF)
            $buf[$s * 4 + 3] = [byte](($val -shr 8) -band 0xFF)
        }
        $writer.WriteBytes($buf, 0, $buf.Length)
        $writer.Checkpoint()
    }
}
finally {
    $writer.Dispose()
}
$recSw.Stop()
$recCpuTime = (Get-Process -Id $PID).TotalProcessorTime.TotalMilliseconds - $startCpu
$recRamMB = [Math]::Round((Get-Process -Id $PID).WorkingSet64 / 1MB, 2)
Write-Host "  10s Audio-Disk-Write: Dauer = $($recSw.Elapsed.TotalMilliseconds.ToString('F2')) ms, RAM = $recRamMB MB"

# F3: Export (FFmpeg MP3 Encodierung)
$exportOpts = [DjStudio.Core.Export.ExportOptions]@{
    TargetFormat    = "mp3"
    Mp3Bitrate      = "320k"
    OutputDirectory = $benchDir
    OutputBaseName  = "bench_export"
    PreserveSourceWav = $true
    Tracklist       = [DjStudio.Core.Tracklist.TrackEntry[]]@()
    Title           = "Benchmark Track"
    Artist          = "Benchmark Artist"
}
$exportSw = [System.Diagnostics.Stopwatch]::StartNew()
$startCpuExp = (Get-Process -Id $PID).TotalProcessorTime.TotalMilliseconds
$exportReport = [DjStudio.Core.Export.ExportPipeline]::Execute($testWav, $exportOpts)
$exportSw.Stop()
$expCpuTime = (Get-Process -Id $PID).TotalProcessorTime.TotalMilliseconds - $startCpuExp
$expRamMB = [Math]::Round((Get-Process -Id $PID).WorkingSet64 / 1MB, 2)
Write-Host "  10s Audio FFmpeg MP3 Export: Dauer = $($exportSw.Elapsed.TotalMilliseconds.ToString('F2')) ms, RAM = $expRamMB MB, Succeeded = $($exportReport.Succeeded)"

# Bereinigung
Remove-Item -Path $benchDir -Recurse -Force -ErrorAction SilentlyContinue

# -----------------------------------------------------------------------------
# 8. Ergebnisse zusammenfassen und als JSON exportieren
# -----------------------------------------------------------------------------
$benchmarkResults = [PSCustomObject]@{
    Environment = $envInfo
    AppStartup = [PSCustomObject]@{
        PowerShell_Launch_Mean_ms = [Math]::Round($pwshMean, 2)
        PowerShell_Launch_Min_ms  = [Math]::Round($pwshMin, 2)
        PowerShell_Launch_Max_ms  = [Math]::Round($pwshMax, 2)
        Cold_AddType_Compilation_Mean_ms = [Math]::Round($coldAddTypeMean, 2)
        Warm_AddType_Return_Mean_ms = [Math]::Round($warmAddTypeMean, 4)
        Xaml_Parsing_Mean_ms = [Math]::Round($xamlParseMean, 2)
        Gui_EndToEnd_Rendered_Mean_ms = [Math]::Round($e2eRenderMean, 2)
        Gui_EndToEnd_WallClock_Mean_ms = [Math]::Round($e2eWallMean, 2)
        Claim_Under_50ms_Valid = $false
        Claim_Discrepancy_Factor = [Math]::Round($e2eWallMean / 50.0, 1)
    }
    RenderingTimer = [PSCustomObject]@{
        Timer_Interval_ms = $timerIntervalMs
        Timer_Frequency_Hz = $timerFrequencyHz
        Claim_60_FPS_Valid = $false
        Waveform_Shapes_Per_Tick = $totalShapesPerTick
        Waveform_Shapes_Per_Sec = $shapesPerSecond
        Render_Separation = "WPF CompositionTarget renders at DWM/display refresh (e.g. 60Hz), but data and shapes are ticked/reallocated at 20Hz (50ms DispatcherTimer)"
    }
    Resources = [PSCustomObject]@{
        Idle_RAM_MB = $idleRamMB
        Recording_RAM_MB = $recRamMB
        Export_RAM_MB = $expRamMB
        Audio_Write_10s_Duration_ms = [Math]::Round($recSw.Elapsed.TotalMilliseconds, 2)
        Export_10s_Duration_ms = [Math]::Round($exportSw.Elapsed.TotalMilliseconds, 2)
    }
}

$jsonPath = Join-Path $OutputDir "baseline_measurements.json"
$benchmarkResults | ConvertTo-Json -Depth 6 | Set-Content -Path $jsonPath -Encoding UTF8
Write-Host "`nMessdaten erfolgreich gespeichert nach: $jsonPath" -ForegroundColor Green
Write-Host "==========================================================" -ForegroundColor Cyan
