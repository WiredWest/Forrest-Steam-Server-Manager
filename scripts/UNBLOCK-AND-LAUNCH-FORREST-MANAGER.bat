@echo off
setlocal
set "ROOT=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%scripts\unblock-and-launch.ps1"
if errorlevel 1 (
    echo.
    echo Windows did not allow the desktop application to launch.
    echo Review: C:\ProgramData\Forrest Steam Server Manager\Logs\app-control.log
    pause
    exit /b 1
)
