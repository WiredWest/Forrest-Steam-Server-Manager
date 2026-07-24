@echo off
setlocal EnableExtensions
cd /d "%~dp0"
title Forrest Steam Server Manager - GitHub Publisher

where powershell.exe >nul 2>&1
if errorlevel 1 (
    echo ERROR: Windows PowerShell was not found.
    pause
    exit /b 1
)

echo.
echo ================================================================
echo   Forrest Steam Server Manager - GitHub Auto Publisher
echo ================================================================
echo.
echo This will publish this repository to GitHub as PUBLIC,
echo push branch main and tag v0.5.4, and publish the release asset.
echo.

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\publish-to-github.ps1"
set "RC=%ERRORLEVEL%"

echo.
if "%RC%"=="0" (
    echo ================================================================
    echo   PUBLISH COMPLETED SUCCESSFULLY
    echo ================================================================
) else (
    echo ================================================================
    echo   PUBLISH FAILED - see the messages above
    echo ================================================================
)
echo.
pause
exit /b %RC%
