@echo off
setlocal
cd /d "%~dp0"
echo ===================================================
echo Starting DJ Recording Studio...
echo DDJ-FLX4 ^& rekordbox Edition
echo ===================================================

where pwsh.exe >nul 2>&1
if %ERRORLEVEL% equ 0 (
    start "" pwsh.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\Start-DjStudioGui.ps1"
) else (
    where powershell.exe >nul 2>&1
    if %ERRORLEVEL% equ 0 (
        start "" powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\Start-DjStudioGui.ps1"
    ) else (
        echo [ERROR] PowerShell (pwsh.exe) wurde nicht gefunden!
        pause
    )
)
