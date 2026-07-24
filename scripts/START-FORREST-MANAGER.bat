@echo off
setlocal
set "INSTALLED_ROOT=%ProgramFiles%\Forrest Steam Server Manager"
set "ROOT=%~dp0"
if exist "%INSTALLED_ROOT%\scripts\unblock-and-launch.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%INSTALLED_ROOT%\scripts\unblock-and-launch.ps1"
) else if exist "%ROOT%scripts\unblock-and-launch.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%scripts\unblock-and-launch.ps1" -InstallRoot "%ROOT%"
) else if exist "%INSTALLED_ROOT%\Desktop\ForrestSteamManager.Desktop.exe" (
    start "Forrest Steam Server Manager" "%INSTALLED_ROOT%\Desktop\ForrestSteamManager.Desktop.exe"
) else (
    start "Forrest Steam Server Manager" "%ROOT%Desktop\ForrestSteamManager.Desktop.exe"
)
