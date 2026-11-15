#requires -Version 7.0
[CmdletBinding()]
param(
    [string] $OutputDir = (Resolve-Path "$PSScriptRoot\..").Path
)

$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "C#-Compiler csc.exe nicht gefunden unter: $csc"
}

$workspaceRoot = (Resolve-Path "$PSScriptRoot\..").Path
$launcherDir = Join-Path $workspaceRoot "packaging\launcher"
$assetsDir = Join-Path $workspaceRoot "assets"
$icoPath = Join-Path $assetsDir "app.ico"

if (-not (Test-Path $icoPath)) {
    Write-Host "Generiere App-Icon..." -ForegroundColor Yellow
    & "$PSScriptRoot\generate-icon.ps1"
}

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "KOMPILIERE NATIVE WINDOWS-EXECUTABLES (.EXE)" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

# 1. Compile DJ-Recording-Studio.exe (Windows GUI subsystem)
$guiExe = Join-Path $OutputDir "DJ-Recording-Studio.exe"
$guiCs = Join-Path $launcherDir "Program.cs"

Write-Host "[1/2] Kompiliere DJ-Recording-Studio.exe (WindowsApplication)..." -ForegroundColor Yellow
& $csc /nologo /optimize+ /target:winexe /win32icon:"$icoPath" /out:"$guiExe" "$guiCs"
if ($LASTEXITCODE -ne 0) {
    throw "Kompilierung von DJ-Recording-Studio.exe fehlgeschlagen!"
}
$guiItem = Get-Item $guiExe
Write-Host "  [OK] Erstellt: $guiExe ($([math]::Round($guiItem.Length / 1KB, 1)) KB)" -ForegroundColor Green

# 2. Compile Check-Prerequisites.exe (Console subsystem)
$checkExe = Join-Path $OutputDir "Check-Prerequisites.exe"
$checkCs = Join-Path $launcherDir "CheckProgram.cs"

Write-Host "[2/2] Kompiliere Check-Prerequisites.exe (ConsoleApplication)..." -ForegroundColor Yellow
& $csc /nologo /optimize+ /target:exe /win32icon:"$icoPath" /out:"$checkExe" "$checkCs"
if ($LASTEXITCODE -ne 0) {
    throw "Kompilierung von Check-Prerequisites.exe fehlgeschlagen!"
}
$checkItem = Get-Item $checkExe
Write-Host "  [OK] Erstellt: $checkExe ($([math]::Round($checkItem.Length / 1KB, 1)) KB)" -ForegroundColor Green

Write-Host ""
Write-Host "==================================================" -ForegroundColor Green
Write-Host "EXECUTABLES ERFOLGREICH KOMPILIERT!" -ForegroundColor Green
Write-Host "==================================================" -ForegroundColor Green
