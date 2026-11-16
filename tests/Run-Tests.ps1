#requires -Version 7.0
$ErrorActionPreference = 'Stop'

$scriptDir = $PSScriptRoot
& (Join-Path $scriptDir '..\src\Import-DjStudioCore.ps1') -TestSource (Join-Path $scriptDir 'TestRunner.cs')

$exitCode = [DjStudio.Tests.TestRunner]::Main()
if ($exitCode -ne 0) {
    throw "One or more tests failed (Exit Code: $exitCode)."
}

Write-Host "Running GUI & XAML integration tests..." -ForegroundColor Cyan
& (Join-Path $scriptDir 'Test-GuiControls.ps1')

Write-Host "Running V3 Metadata, Publishing & Settings integration tests..." -ForegroundColor Cyan
& (Join-Path $scriptDir 'Test-V3ExportAndSettings.ps1')
