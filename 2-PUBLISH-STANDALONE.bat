@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\publish-win-x64.ps1"
if errorlevel 1 (
  echo.
  echo PUBLISH FAILED. Review the error above.
  pause
  exit /b 1
)
echo.
echo STANDALONE PACKAGE CREATED IN THE RELEASE FOLDER.
pause
