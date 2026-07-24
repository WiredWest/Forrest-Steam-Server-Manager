@echo off
setlocal
cd /d "%~dp0"
title Forrest Steam Server Manager - App Control Fix

echo Closing any running Forrest desktop application...
taskkill /IM ForrestSteamManager.Desktop.exe /F >nul 2>&1

echo.
echo Removing download-zone metadata from this source tree...
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%CD%' -Recurse -File -Force -ErrorAction SilentlyContinue ^| ForEach-Object { Unblock-File -LiteralPath $_.FullName -ErrorAction SilentlyContinue }"

echo.
echo Building corrected source...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\build.ps1"
if errorlevel 1 (
  echo.
  echo BUILD FAILED. Review the error above.
  pause
  exit /b 1
)

echo.
echo Publishing folder-based standalone package...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\publish-win-x64.ps1"
if errorlevel 1 (
  echo.
  echo PUBLISH FAILED. Review the error above.
  pause
  exit /b 1
)

echo.
echo Installing the application and service...
call ".\release\Forrest-Steam-Server-Manager-win-x64\INSTALL-FORREST-MANAGER.bat"
if errorlevel 1 (
  echo.
  echo INSTALLATION OR LAUNCH TEST FAILED.
  echo Run UNBLOCK-AND-LAUNCH-FORREST-MANAGER.bat from the release package.
  pause
  exit /b 1
)

echo.
echo APP CONTROL INSTALLATION FIX COMPLETED.
pause
