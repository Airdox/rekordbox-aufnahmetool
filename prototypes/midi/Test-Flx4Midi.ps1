#requires -Version 7.0
[CmdletBinding()]
param(
    [switch] $Listen,
    [ValidateRange(0, 65535)]
    [int] $DeviceIndex = 0,
    [ValidateRange(1, 120)]
    [int] $Seconds = 20
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) {
    throw 'Diese Diagnose benötigt Windows.'
}
if ($Listen -and -not $PSBoundParameters.ContainsKey('DeviceIndex')) {
    throw 'Zum Mithören zuerst die MIDI-Eingänge auflisten und -DeviceIndex explizit angeben.'
}

if (-not ('Flx4MidiProbe.WinMmInput' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'WinMmInput.cs')
}

function Write-ProbeRecord([object] $Record) {
    ConvertTo-Json -InputObject $Record -Depth 6 -Compress
}

$windows = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
$driverKey = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Drivers32'
$midiDrivers = [ordered]@{}
foreach ($driver in (Get-ItemProperty -LiteralPath $driverKey).PSObject.Properties) {
    if ($driver.Name -match '^midi\d*$') {
        $midiDrivers[$driver.Name] = $driver.Value
    }
}
$midiService = Get-Service -Name 'MidiSrv' -ErrorAction SilentlyContinue
$midiFiles = @(
    foreach ($fileName in @('MidiSrv.exe', 'wdmaud.drv', 'wdmaud2.drv')) {
        $file = Get-Item -LiteralPath (Join-Path $env:SystemRoot "System32\$fileName") -ErrorAction SilentlyContinue
        if ($file) {
            [ordered]@{ name = $file.Name; version = $file.VersionInfo.FileVersion }
        }
    }
)

$inputs = [Flx4MidiProbe.WinMmInput]::Enumerate()
Write-ProbeRecord ([ordered]@{
    event = 'inventory'
    utc = [DateTimeOffset]::UtcNow.ToString('o')
    displayVersion = $windows.DisplayVersion
    windowsBuild = "$($windows.CurrentBuild).$($windows.UBR)"
    winMmMidiDrivers = $midiDrivers
    midiSrvStatus = if ($midiService) { [string] $midiService.Status } else { $null }
    midiFileVersions = $midiFiles
    qpcFrequency = [Diagnostics.Stopwatch]::Frequency
    midiInputs = $inputs
})

if (-not $Listen) {
    return
}

$target = $inputs | Where-Object { $_.Index -eq $DeviceIndex }
if (-not $target -or $target.Name -notmatch 'FLX4') {
    throw 'Der gewählte WinMM-Index gehört zu keinem erkannten DDJ-FLX4-Eingang.'
}

$inputPort = [Flx4MidiProbe.WinMmInput]::Open([uint32] $DeviceIndex, $target.Name)
$started = $false
try {
    $qpcBeforeStart = [Diagnostics.Stopwatch]::GetTimestamp()
    $inputPort.Start()
    $started = $true
    $qpcAfterStart = [Diagnostics.Stopwatch]::GetTimestamp()
    Write-ProbeRecord ([ordered]@{
        event = 'listening'
        deviceIndex = $DeviceIndex
        deviceName = $target.Name
        qpcBeforeStart = $qpcBeforeStart
        qpcAfterStart = $qpcAfterStart
        seconds = $Seconds
    })
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($message in $inputPort.Drain()) {
            Write-ProbeRecord $message
        }
        Start-Sleep -Milliseconds 20
    } while ($timer.Elapsed.TotalSeconds -lt $Seconds)
} finally {
    $stopResult = if ($started) { $inputPort.Stop() } else { $null }
    $closeResult = $inputPort.Close()
}

foreach ($message in $inputPort.Drain()) {
    Write-ProbeRecord $message
}
Write-ProbeRecord ([ordered]@{
    event = 'closed'
    stopResult = $stopResult
    closeResult = $closeResult
    droppedMessages = $inputPort.DroppedMessages
    malformedMessages = $inputPort.MalformedMessages
})
if ($stopResult -ne 0 -or $closeResult -ne 0) {
    throw 'WinMM meldet einen Fehler beim Beenden. Siehe stopResult und closeResult.'
}
