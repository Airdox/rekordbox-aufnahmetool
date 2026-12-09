#requires -Version 7.0
$ErrorActionPreference = 'Stop'

$scriptDir = $PSScriptRoot
$coreImport = Join-Path $scriptDir '..\..\..\src\Import-DjStudioCore.ps1'
$testSource = Join-Path $scriptDir 'AgentCTestRunner.cs'

& $coreImport -TestSource $testSource

$exitCode = [DjStudio.Tests.AgentC.AgentCTestHarness]::RunAll()
if ($exitCode -ne 0) {
    Write-Error "Agent C tests failed with code $exitCode"
} else {
    Write-Host "All Agent C tests completed successfully!" -ForegroundColor Green
}
