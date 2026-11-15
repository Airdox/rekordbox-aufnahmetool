@echo off
setlocal
cd /d "%~dp0"
where pwsh.exe >nul 2>&1
if %ERRORLEVEL% equ 0 (
    pwsh.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\Check-Prerequisites.ps1"
) else (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\Check-Prerequisites.ps1"
)
echo.
echo Druecken Sie eine beliebige Taste zum Beenden...
pause >nul
