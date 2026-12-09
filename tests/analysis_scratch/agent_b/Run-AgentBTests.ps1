#requires -Version 7.0
param()

$ErrorActionPreference = 'Stop'
$testDir = $PSScriptRoot
$repoRoot = (Resolve-Path "$testDir\..\..\..").Path

Write-Host "Compiling and running AgentBTestHarness..." -ForegroundColor Cyan
& (Join-Path $repoRoot 'src\Import-DjStudioCore.ps1') -TestSource (Join-Path $testDir 'AgentBTestHarness.cs')

$scratchDir = Join-Path $testDir "harness_workspace"
$exitCode = [DjStudio.Tests.AgentB.AgentBTestHarness]::Main($scratchDir)
if ($exitCode -ne 0) {
    throw "Agent B Harness failed with exit code: $exitCode"
}

# Export log entries to JSON
$log = [DjStudio.Tests.AgentB.AgentBTestHarness]::Log
$jsonPath = Join-Path $testDir "agent_b_empirical_results.json"
$log | ConvertTo-Json -Depth 5 | Set-Content -Path $jsonPath -Encoding UTF8
Write-Host "Empirical results saved to: $jsonPath" -ForegroundColor Green
