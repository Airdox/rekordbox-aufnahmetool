$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

Add-Type -Path (Join-Path $PSScriptRoot "test_loopback_mute.cs")

[DjStudio.Tests.LoopbackMuteVerification]::RunTest()
