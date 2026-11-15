#requires -Version 7.0
[CmdletBinding()]
param(
    [switch] $Silent,
    [string] $TargetDrive = (Get-Location).Drive.Name
)

$Results = [ordered]@{}
$AllPassed = $true

function Report-Check {
    param(
        [string]$Name,
        [bool]$Success,
        [string]$Message,
        [string]$Hint = ""
    )
    $script:Results[$Name] = [PSCustomObject]@{
        Status  = if ($Success) { "PASS" } else { "WARN" }
        Message = $Message
        Hint    = $Hint
    }
    if (-not $Success) {
        $script:AllPassed = $false
    }

    if (-not $Silent) {
        if ($Success) {
            Write-Host "  [OK] " -ForegroundColor Green -NoNewline
            Write-Host "$($Name): " -ForegroundColor White -NoNewline
            Write-Host $Message -ForegroundColor Gray
        } else {
            Write-Host "  [!!] " -ForegroundColor Yellow -NoNewline
            Write-Host "$($Name): " -ForegroundColor White -NoNewline
            Write-Host $Message -ForegroundColor Yellow
            if ($Hint) {
                Write-Host "       Tipp: $Hint" -ForegroundColor DarkGray
            }
        }
    }
}

if (-not $Silent) {
    Write-Host ""
    Write-Host "==================================================" -ForegroundColor Cyan
    Write-Host "DJ RECORDING STUDIO · PREREQUISITES & HEALTH CHECK" -ForegroundColor Cyan
    Write-Host "==================================================" -ForegroundColor Cyan
    Write-Host ""
}

# 1. Operating System
$os = [System.Environment]::OSVersion
$isWin10Plus = ($os.Platform -eq [System.PlatformID]::Win32NT) -and ($os.Version.Major -ge 10)
$osDesc = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
Report-Check -Name "Betriebssystem" -Success $isWin10Plus -Message "$osDesc ($($os.Version))" -Hint "Windows 10/11 x64 erforderlich."

# 2. PowerShell Version
$psVer = $PSVersionTable.PSVersion
$isPs7 = $psVer.Major -ge 7
Report-Check -Name "PowerShell" -Success $isPs7 -Message "PowerShell $($psVer.ToString())" -Hint "PowerShell 7.x (pwsh.exe) wird empfohlen."

# 3. FFmpeg & FFprobe
$ffmpegCmd = Get-Command ffmpeg -ErrorAction SilentlyContinue
$ffprobeCmd = Get-Command ffprobe -ErrorAction SilentlyContinue
$hasFFmpeg = ($null -ne $ffmpegCmd) -and ($null -ne $ffprobeCmd)
if ($hasFFmpeg) {
    try {
        $verLine = (& ffmpeg -version 2>&1 | Select-Object -First 1)
        Report-Check -Name "FFmpeg Pipeline" -Success $true -Message "$verLine ($($ffmpegCmd.Source))"
    } catch {
        Report-Check -Name "FFmpeg Pipeline" -Success $false -Message "FFmpeg gefunden, konnte aber nicht ausgeführt werden." -Hint "PATH-Variable überprüfen."
    }
} else {
    Report-Check -Name "FFmpeg Pipeline" -Success $false -Message "FFmpeg oder FFprobe nicht im PATH gefunden." -Hint "FFmpeg installieren und zu PATH hinzufügen für MP3/FLAC-Export."
}

# 4. Rekordbox Installation
$rbFound = $false
$rbPath = ""
$uninstallKeys = @(
    "HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*",
    "HKLM:\Software\Wow6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*",
    "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*"
)
foreach ($key in $uninstallKeys) {
    $item = Get-ItemProperty -Path $key -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match "rekordbox" } | Select-Object -First 1
    if ($item) {
        $rbFound = $true
        $rbPath = "$($item.DisplayName) v$($item.DisplayVersion)"
        break
    }
}
if (-not $rbFound) {
    $rbProc = Get-Process -Name rekordbox -ErrorAction SilentlyContinue
    if ($rbProc) {
        $rbFound = $true
        $rbPath = "rekordbox läuft aktuell (PID: $($rbProc.Id))"
    }
}
$rbMessage = if ($rbFound) { $rbPath } else { "rekordbox Registrierung nicht gefunden (manuelle Installation möglich)" }
Report-Check -Name "rekordbox" -Success $rbFound -Message $rbMessage -Hint "rekordbox 6 oder 7 im Performance-Modus starten."

# 5. Pioneer DDJ-FLX4 Hardware (PnP & Audio)
$flxPnp = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -match "DDJ-FLX4" }
$flxFound = ($flxPnp.Count -gt 0)
if ($flxFound) {
    $names = ($flxPnp | ForEach-Object { $_.FriendlyName } | Select-Object -Unique) -join ", "
    Report-Check -Name "Pioneer DDJ-FLX4" -Success $true -Message "Erkannt ($names)"
} else {
    Report-Check -Name "Pioneer DDJ-FLX4" -Success $false -Message "Kein DDJ-FLX4 über USB erkannt." -Hint "Schließen Sie den DDJ-FLX4 per USB-C an den PC an."
}

# 6. Audio-Endpunkte (PC MASTER OUT / Loopback)
$audioDevices = Get-PnpDevice -Class AudioEndpoint -PresentOnly -ErrorAction SilentlyContinue
$synaptics = $audioDevices | Where-Object { $_.FriendlyName -match "Synaptics|Lautsprecher|Realtek|SmartAudio" }
if ($synaptics) {
    $names = ($synaptics | ForEach-Object { $_.FriendlyName } | Select-Object -Unique) -join ", "
    Report-Check -Name "Audio-Endpunkt (Loopback)" -Success $true -Message "Verfügbar: $names"
} else {
    Report-Check -Name "Audio-Endpunkt (Loopback)" -Success $false -Message "Kein Standard-Lautsprecherendpunkt gefunden." -Hint "Prüfen Sie Ihre Windows-Audiogeräte."
}

# 7. Freier Festplattenspeicher
try {
    $drive = Get-PSDrive -Name $TargetDrive -ErrorAction Stop
    $freeGb = [math]::Round($drive.Free / 1GB, 2)
    $hasSpace = ($freeGb -ge 5.0)
    $spaceHint = if (-not $hasSpace) { "Mindestens 5 GB für verlustfreie WAV-Aufnahmen empfohlen." } else { "" }
    Report-Check -Name "Festplattenspeicher ($TargetDrive`:)" -Success $hasSpace -Message "$freeGb GB frei" -Hint $spaceHint
} catch {
    Report-Check -Name "Festplattenspeicher" -Success $true -Message "Laufwerk $TargetDrive konnte nicht direkt abgefragt werden."
}

if (-not $Silent) {
    Write-Host ""
    Write-Host "--------------------------------------------------" -ForegroundColor Gray
    if ($AllPassed) {
        Write-Host "ERGEBNIS: Alle Kernvoraussetzungen sind ERFÜLLT!" -ForegroundColor Green
        Write-Host "Das DJ Recording Studio ist sofort einsatzbereit." -ForegroundColor Green
    } else {
        Write-Host "ERGEBNIS: Einige optionale Komponenten oder Geräte sind nicht aktiv." -ForegroundColor Yellow
        Write-Host "Die Kernanwendung kann weiterhin gestartet werden." -ForegroundColor White
    }
    Write-Host "==================================================" -ForegroundColor Cyan
    Write-Host ""
}

return [PSCustomObject]@{
    AllPassed = $AllPassed
    Checks    = $Results
}
