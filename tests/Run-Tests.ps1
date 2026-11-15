#requires -Version 7.0
$ErrorActionPreference = 'Stop'

$scriptDir = $PSScriptRoot
$srcDir = Join-Path $scriptDir '..\src'

$files = @(
    Get-ChildItem -Path $srcDir -Filter *.cs -Recurse | Where-Object { $_.DirectoryName -notmatch "Launcher" } | Select-Object -ExpandProperty FullName
    Join-Path $scriptDir 'TestRunner.cs'
)

Write-Host "Compiling $($files.Count) C# source files with Roslyn..." -ForegroundColor Cyan

Add-Type -Path $files

$exitCode = [DjStudio.Tests.TestRunner]::Main()
if ($exitCode -ne 0) {
    throw "One or more tests failed (Exit Code: $exitCode)."
}

Write-Host "Running GUI & XAML integration tests..." -ForegroundColor Cyan
& (Join-Path $scriptDir 'Test-GuiControls.ps1')
