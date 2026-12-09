# Test portable release unzipped in path with spaces and umlauts
$zipPath = (Resolve-Path "dist\DJ-Recording-Studio-v1.0.0-portable.zip").Path
$extractBase = "$PSScriptRoot\Test Pfad mit Leerzeichen und Umlauten äöüß"

if (Test-Path $extractBase) { Remove-Item -Path $extractBase -Recurse -Force }
New-Item -ItemType Directory -Path $extractBase -Force | Out-Null

Write-Host "Extracting portable zip to: $extractBase" -ForegroundColor Cyan
Expand-Archive -Path $zipPath -DestinationPath $extractBase -Force

Write-Host "Verifying files in extracted directory..."
$items = Get-ChildItem -Path $extractBase -Recurse
Write-Host "Extracted item count: $($items.Count)"

# Test GUI initialization from this unzipped path
$extractedGui = Join-Path $extractBase "app\Start-DjStudioGui.ps1"
Write-Host "Testing GUI InitializeOnly from: $extractedGui" -ForegroundColor Yellow

$proc = Start-Process -FilePath "pwsh.exe" -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$extractedGui`" -InitializeOnly" -Wait -PassThru -NoNewWindow
Write-Host "GUI InitializeOnly Exit Code: $($proc.ExitCode)"

# Test Check-Prerequisites script from this path
$extractedCheck = Join-Path $extractBase "app\Check-Prerequisites.ps1"
Write-Host "Testing Check-Prerequisites from: $extractedCheck" -ForegroundColor Yellow
$proc2 = Start-Process -FilePath "pwsh.exe" -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$extractedCheck`"" -Wait -PassThru -NoNewWindow
Write-Host "Check-Prerequisites Exit Code: $($proc2.ExitCode)"

if ($proc.ExitCode -eq 0 -and $proc2.ExitCode -eq 0) {
    Write-Host "`nSUCCESS: Portable package works completely independently in paths with spaces and umlauts!" -ForegroundColor Green
} else {
    Write-Host "`nFAILURE: Non-zero exit code encountered!" -ForegroundColor Red
}
