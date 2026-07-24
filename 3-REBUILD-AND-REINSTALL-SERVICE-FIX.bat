@echo off
setlocal
cd /d "%~dp0"
title Forrest Steam Server Manager - Service Fix

echo Closing any running Forrest desktop application...
taskkill /IM ForrestSteamManager.Desktop.exe /F >nul 2>&1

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
echo Publishing corrected standalone package...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\publish-win-x64.ps1"
if errorlevel 1 (
  echo.
  echo PUBLISH FAILED. Review the error above.
  pause
  exit /b 1
)

echo.
echo Installing the corrected application and Windows service...
call ".\release\Forrest-Steam-Server-Manager-win-x64\INSTALL-FORREST-MANAGER.bat"
if errorlevel 1 (
  echo.
  echo INSTALLATION FAILED OR WAS CANCELLED.
  pause
  exit /b 1
)

echo.
echo SERVICE FIX INSTALLED SUCCESSFULLY.
pause
