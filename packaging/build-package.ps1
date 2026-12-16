#requires -Version 7.0
[CmdletBinding()]
param(
    [string] $Version = "1.0.0",
    [switch] $SkipZip
)

$ErrorActionPreference = "Stop"

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "DJ RECORDING STUDIO · PACKAGING & RELEASE BUILD" -ForegroundColor Cyan
Write-Host "Version: $Version" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan
Write-Host ""

$WorkspaceRoot = (Resolve-Path "$PSScriptRoot\..").Path
$DistDir = Join-Path $WorkspaceRoot "dist"
$PkgName = "DJ-Recording-Studio"
$TargetDir = Join-Path $DistDir $PkgName
$ZipPath = Join-Path $DistDir "$PkgName-v$Version-portable.zip"
$ChecksumPath = Join-Path $DistDir "$PkgName-v$Version-portable.zip.sha256"

# 1. Clean previous build
Write-Host "[1/6] Bereinige Zielverzeichnisse..." -ForegroundColor Yellow
if (Test-Path $TargetDir) {
    try {
        Remove-Item -Path $TargetDir -Recurse -Force -ErrorAction Stop
    }
    catch {
        # Fallback if a running launcher/Explorer holds a directory handle on $TargetDir
        foreach ($sub in @("app", "docs")) {
            $subPath = Join-Path $TargetDir $sub
            if (Test-Path $subPath) {
                Remove-Item -Path $subPath -Recurse -Force
            }
        }
    }
}
if (Test-Path $ZipPath) {
    Remove-Item -Path $ZipPath -Force
}
if (Test-Path $ChecksumPath) {
    Remove-Item -Path $ChecksumPath -Force
}
New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $TargetDir "app") -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $TargetDir "docs") -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $TargetDir "recordings") -Force | Out-Null

# 2. Copy Application Files
Write-Host "[2/6] Kopiere Anwendungskomponenten (app/)..." -ForegroundColor Yellow
$srcDir = Join-Path $WorkspaceRoot "src"
Copy-Item -Path "$srcDir\*" -Destination (Join-Path $TargetDir "app") -Recurse -Force

# 3. Copy Documentation
Write-Host "[3/6] Kopiere Dokumentation (docs/)..." -ForegroundColor Yellow
$docsDir = Join-Path $WorkspaceRoot "docs"
Copy-Item -Path "$docsDir\*.md" -Destination (Join-Path $TargetDir "docs") -Force

# 4. Compile Native Windows Executables (.EXE) & Create Launchers
Write-Host "[4/6] Kompiliere native Windows Executables (.exe)..." -ForegroundColor Yellow

# Compile executables into the package
& "$PSScriptRoot\compile-executables.ps1" -OutputDir $TargetDir
# Also ensure workspace root has the compiled executables
Copy-Item -Path (Join-Path $TargetDir "DJ-Recording-Studio.exe") -Destination (Join-Path $WorkspaceRoot "DJ-Recording-Studio.exe") -Force
Copy-Item -Path (Join-Path $TargetDir "Check-Prerequisites.exe") -Destination (Join-Path $WorkspaceRoot "Check-Prerequisites.exe") -Force

# Start-DJ-Studio.cmd
$cmdContent = @"
@echo off
setlocal
cd /d "%~dp0"
where pwsh.exe >nul 2>&1
if %ERRORLEVEL% equ 0 (
    start "" pwsh.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0app\Start-DjStudioGui.ps1"
) else (
    where powershell.exe >nul 2>&1
    if %ERRORLEVEL% equ 0 (
        start "" powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0app\Start-DjStudioGui.ps1"
    ) else (
        echo [FEHLER] PowerShell 7 (pwsh.exe) wurde nicht gefunden!
        echo Bitte installieren Sie PowerShell 7: winget install Microsoft.PowerShell
        pause
    )
)
"@
Set-Content -Path (Join-Path $TargetDir "Start-DJ-Studio.cmd") -Value $cmdContent -Encoding ASCII

# Start-DJ-Studio.vbs (silent)
$vbsContent = @"
Set WshShell = CreateObject("WScript.Shell")
strCurDir = WshShell.CurrentDirectory
strScript = strCurDir & "\app\Start-DjStudioGui.ps1"
strCommand = "pwsh.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & strScript & """"
WshShell.Run strCommand, 0, False
Set WshShell = Nothing
"@
Set-Content -Path (Join-Path $TargetDir "Start-DJ-Studio.vbs") -Value $vbsContent -Encoding ASCII

# Check-Prerequisites.cmd
$checkCmdContent = @"
@echo off
setlocal
cd /d "%~dp0"
where pwsh.exe >nul 2>&1
if %ERRORLEVEL% equ 0 (
    pwsh.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0app\Check-Prerequisites.ps1"
) else (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0app\Check-Prerequisites.ps1"
)
echo.
echo Druecken Sie eine beliebige Taste zum Schliessen...
pause >nul
"@
Set-Content -Path (Join-Path $TargetDir "Check-Prerequisites.cmd") -Value $checkCmdContent -Encoding ASCII

# README.txt
$readmeContent = @"
================================================================================
DJ RECORDING STUDIO · PIONEER DDJ-FLX4 & REKORDBOX EDITION
Version: $Version (Portable Standalone Release)
================================================================================

SCHNELLSTART:
1. Pioneer DDJ-FLX4 per USB-C anschliessen.
2. rekordbox starten (Performance-Modus).
   - WICHTIG: In der oberen Leiste das Lautsprechersymbol (PC MASTER OUT) aktivieren!
3. Doppelklick auf 'DJ-Recording-Studio.exe' (oder 'Start-DJ-Studio.cmd').
4. Audio-Quelle waehlen (z.B. 'Lautsprecher (Synaptics SmartAudio HD)').
5. Auf 'Aufnahme starten' klicken.

VOR DER ERSTEN NUTZUNG:
- Starten Sie 'Check-Prerequisites.exe' (oder 'Check-Prerequisites.cmd'), um Ihr
  System auf FFmpeg, Audio-Endpunkte und Controller-Erkennung zu pruefen.

DOKUMENTATION:
- Ausfuehrliche Anleitung: docs\anleitung.md
- Technische Architektur: docs\architektur.md

AUFNAHMEN:
- Ihre fertigen Sets (MP3/FLAC/WAV), CUE-Sheets und Tracklisten werden standardmaessig
  im Ordner 'recordings' oder 'artifacts\recordings' abgelegt.

Viel Spass beim Aufnehmen!
================================================================================
"@
Set-Content -Path (Join-Path $TargetDir "README.txt") -Value $readmeContent -Encoding UTF8
Set-Content -Path (Join-Path $TargetDir "recordings\.gitkeep") -Value "" -Encoding UTF8

# 5. Verification of the Built Package
Write-Host "[5/6] Validiere Paketintegrität..." -ForegroundColor Yellow
$packagedCsFiles = Get-ChildItem -Path (Join-Path $TargetDir "app") -Filter "*.cs" -Recurse | Where-Object { $_.DirectoryName -notmatch "Launcher" } | Select-Object -ExpandProperty FullName
Write-Host "  -> Kompiliere $($packagedCsFiles.Count) C#-Quelldateien im Paket..." -ForegroundColor Gray

# Compile check
& (Join-Path $TargetDir "app\Import-DjStudioCore.ps1")
Write-Host "  [OK] C#-Kompilierung erfolgreich." -ForegroundColor Green

# XAML check
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$mainXaml = Join-Path $TargetDir "app\UI\MainWindow.xaml"
$miniXaml = Join-Path $TargetDir "app\UI\MiniEditorWindow.xaml"
$metaXaml = Join-Path $TargetDir "app\UI\MetadataDialog.xaml"
$settingsXaml = Join-Path $TargetDir "app\UI\SettingsDialog.xaml"
$xml1 = [xml](Get-Content $mainXaml -Raw)
$xml2 = [xml](Get-Content $miniXaml -Raw)
$xml3 = [xml](Get-Content $metaXaml -Raw)
$xml4 = [xml](Get-Content $settingsXaml -Raw)
if ($xml1.DocumentElement -and $xml2.DocumentElement -and $xml3.DocumentElement -and $xml4.DocumentElement) {
    Write-Host "  [OK] XAML-Validierung (MainWindow, MiniEditor, MetadataDialog, SettingsDialog) erfolgreich." -ForegroundColor Green
} else {
    throw "XAML-Validierung fehlgeschlagen!"
}

# 6. Create Zip Archive & SHA256 Checksum
if (-not $SkipZip) {
    Write-Host "[6/6] Erstelle ZIP-Archiv und SHA256 Prüfsumme..." -ForegroundColor Yellow
    Compress-Archive -Path "$TargetDir\*" -DestinationPath $ZipPath -CompressionLevel Optimal -Force
    $hash = (Get-FileHash -Path $ZipPath -Algorithm SHA256).Hash
    "$hash  $PkgName-v$Version-portable.zip" | Out-File -FilePath $ChecksumPath -Encoding ASCII
    
    $zipItem = Get-Item $ZipPath
    $zipKb = [math]::Round($zipItem.Length / 1KB, 2)
    Write-Host "  [OK] Archiv erstellt: $ZipPath ($zipKb KB)" -ForegroundColor Green
    Write-Host "  [OK] SHA256: $hash" -ForegroundColor Green
} else {
    Write-Host "[6/6] ZIP-Erstellung übersprungen (-SkipZip)." -ForegroundColor Gray
}

Write-Host ""
Write-Host "==================================================" -ForegroundColor Green
Write-Host "PAKETIERUNG ERFOLGREICH ABGESCHLOSSEN!" -ForegroundColor Green
Write-Host "Zielordner: $TargetDir" -ForegroundColor White
if (-not $SkipZip) {
    Write-Host "Archiv:     $ZipPath" -ForegroundColor White
}
Write-Host "==================================================" -ForegroundColor Green
Write-Host ""
