@echo off
setlocal
set "ROOT=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%scripts\create-shortcuts.ps1"
if errorlevel 1 (
    echo.
    echo SHORTCUT CREATION FAILED.
    pause
    exit /b 1
)
echo.
echo Desktop and Start menu shortcuts created.
pause
