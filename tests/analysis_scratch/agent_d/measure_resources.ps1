# End-to-End Resource & Export Measurement with active audio
$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

$outDir = "$PSScriptRoot\perf_test_output"
if (Test-Path $outDir) { Remove-Item -Path $outDir -Recurse -Force }
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$eps = [DjStudio.Core.Audio.WasapiCaptureEngine]::EnumerateEndpoints()
$renderEp = $eps | Where-Object { $_.Flow -eq 'Render' -and $_.IsDefault } | Select-Object -First 1

$currentProc = [System.Diagnostics.Process]::GetCurrentProcess()

function Get-ProcessMetrics {
    $currentProc.Refresh()
    return @{
        WorkingSetMB = [math]::Round($currentProc.WorkingSet64 / 1MB, 2)
        PrivateMemMB = [math]::Round($currentProc.PrivateMemorySize64 / 1MB, 2)
        CpuTimeSec   = $currentProc.TotalProcessorTime.TotalSeconds
    }
}

# Start audio signal
$ffplayArgs = "-f lavfi -i sine=frequency=440:sample_rate=48000 -nodisp -loglevel quiet"
$playProc = Start-Process -FilePath "ffplay.exe" -ArgumentList $ffplayArgs -PassThru
Start-Sleep -Milliseconds 1200

$session = New-Object DjStudio.Core.Session.RecordingSession

try {
    # 1. Idle (Baseline) Measurement
    Write-Host "`n[1] LEERLAUF (IDLE / MONITORING)" -ForegroundColor Yellow
    $session.StartMonitoring($renderEp.Id, $false)
    $m1 = Get-ProcessMetrics
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Start-Sleep -Seconds 3
    $m2 = Get-ProcessMetrics
    $sw.Stop()

    $idleCpuPct = [math]::Round((($m2.CpuTimeSec - $m1.CpuTimeSec) / ($sw.Elapsed.TotalSeconds * [Environment]::ProcessorCount)) * 100, 2)
    Write-Host "  RAM Working Set: $($m2.WorkingSetMB) MB"
    Write-Host "  RAM Private Mem: $($m2.PrivateMemMB) MB"
    Write-Host "  CPU Utilization: $idleCpuPct % (across $([Environment]::ProcessorCount) cores)"
    $session.StopMonitoring()

    # 2. Recording & Disk-Write Measurement
    Write-Host "`n[2] AUFNAHME & DISK-WRITE (RECORDING ACTIVE)" -ForegroundColor Yellow
    $exportOpts = New-Object DjStudio.Core.Export.ExportOptions
    $exportOpts.OutputDirectory = $outDir
    $exportOpts.OutputBaseName = "PerfTestLive"
    $exportOpts.TargetFormat = "mp3"
    $exportOpts.Mp3Bitrate = "320k"

    $startSuccess = $session.Start($renderEp.Id, $outDir, "PerfTestLive", $exportOpts, $false)
    Write-Host "  Recording started: $startSuccess"

    $m1 = Get-ProcessMetrics
    $sw.Restart()
    Start-Sleep -Seconds 5
    $m2 = Get-ProcessMetrics
    $sw.Stop()

    $recCpuPct = [math]::Round((($m2.CpuTimeSec - $m1.CpuTimeSec) / ($sw.Elapsed.TotalSeconds * [Environment]::ProcessorCount)) * 100, 2)
    $recSeconds = $session.CurrentRecordingSeconds
    $dropped = $session.DroppedAudioPackets
    $totalFrames = $session.Audio.TotalFrames
    $totalDiscont = $session.Audio.TotalDiscontinuities

    $finalized = $session.FinalizeRecording()
    Write-Host "  Recording finalized: $($finalized.Succeeded) Duration: $($finalized.DurationSeconds.ToString('F2'))s"
    Write-Host "  RAM Working Set: $($m2.WorkingSetMB) MB"
    Write-Host "  RAM Private Mem: $($m2.PrivateMemMB) MB"
    Write-Host "  CPU Utilization: $recCpuPct %"
    Write-Host "  Total Frames:    $totalFrames ($([math]::Round($totalFrames / 48000.0, 2))s)"
    Write-Host "  Dropped Packets: $dropped"
    Write-Host "  Discontinuities: $totalDiscont"

    if (Test-Path $finalized.SourceWavPath) {
        $tempItem = Get-Item $finalized.SourceWavPath
        $kb = [math]::Round($tempItem.Length / 1KB, 1)
        $writeRateKbS = [math]::Round($kb / [Math]::Max(0.5, $finalized.DurationSeconds), 1)
        Write-Host "  Temp WAV Size:   $kb KB"
        Write-Host "  Disk Write Rate: $writeRateKbS KB/s (Nominal 48kHz 32-bit float stereo = 384 KB/s)"
    }

    # 3. Export Pipeline & Validation Measurement
    Write-Host "`n[3] EXPORT PIPELINE & VALIDATION" -ForegroundColor Yellow
    if ($finalized.Succeeded -and (Test-Path $finalized.SourceWavPath)) {
        $t1 = New-Object DjStudio.Core.Tracklist.TrackEntry
        $t1.Id = 1
        $t1.DeckNumber = 1
        $t1.StartSeconds = 0.0
        $t1.EndSeconds = 2.5
        $t1.Artist = "Artist Alpha"
        $t1.Title = "Track Alpha"

        $t2 = New-Object DjStudio.Core.Tracklist.TrackEntry
        $t2.Id = 2
        $t2.DeckNumber = 2
        $t2.StartSeconds = 2.5
        $t2.EndSeconds = $finalized.DurationSeconds
        $t2.Artist = "Artist Beta"
        $t2.Title = "Track Beta"

        $exportOpts.Tracklist = [DjStudio.Core.Tracklist.TrackEntry[]]@($t1, $t2)
        $exportOpts.Title = "Live Studio Mix"
        $exportOpts.Artist = "DJ Alpha"

        $sw.Restart()
        $exportTask = $session.ExportRecordingAsync($exportOpts)
        $exportResult = $exportTask.GetAwaiter().GetResult()
        $sw.Stop()

        Write-Host "  Export Succeeded: $($exportResult.Succeeded)"
        Write-Host "  Export Duration:  $($sw.ElapsedMilliseconds) ms"
        Write-Host "  Final Audio Path: $($exportResult.FinalAudioPath)"
        Write-Host "  Cue Sheet Path:   $($exportResult.CueSheetPath)"
        Write-Host "  Tracklist Path:   $($exportResult.TracklistTextPath)"

        # Validate output
        $val = [DjStudio.Core.Export.ExportValidator]::Validate($exportResult.FinalAudioPath, "mp3", $finalized.DurationSeconds, 48000)
        Write-Host "  Validation Result: IsValid=$($val.IsValid)"
        Write-Host "    Duration:        $($val.DurationSeconds)s"
        Write-Host "    Codec:           $($val.Codec)"
        Write-Host "    SampleRate:      $($val.SampleRate) Hz"
        Write-Host "    Channels:        $($val.Channels)"
        if (-not $val.IsValid) {
            Write-Host "    Validation Error: $($val.ErrorMessage)" -ForegroundColor Red
        }
    }
}
finally {
    $session.Dispose()
    try { Stop-Process -Id $playProc.Id -Force -ErrorAction SilentlyContinue } catch {}
}

# Clean up perf test output
Remove-Item -Path $outDir -Recurse -Force
Write-Host "`nPerformance measurements finished successfully." -ForegroundColor Green
