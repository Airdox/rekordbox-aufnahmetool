$root = Resolve-Path "$PSScriptRoot\..\..\.."
$testSource = (Resolve-Path "$PSScriptRoot\WasapiMuteTester.cs").Path

# Force fresh pwsh process or invocation
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1") -TestSource $testSource

$res = [DjStudio.Tests.WasapiMuteRendererTest]::Run()
Write-Host $res
