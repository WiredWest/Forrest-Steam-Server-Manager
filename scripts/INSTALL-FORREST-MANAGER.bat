@echo off
setlocal
set "ROOT=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%scripts\install-manager.ps1"
if errorlevel 1 (
    echo.
    echo INSTALLATION FAILED OR WAS CANCELLED.
    pause
    exit /b 1
)
echo.
echo Forrest Steam Server Manager was installed.
echo Use the new desktop shortcut to launch it.
pause
