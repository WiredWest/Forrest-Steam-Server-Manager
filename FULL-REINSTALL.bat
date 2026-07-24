@echo off
setlocal
cd /d "%~dp0"
title Forrest Steam Server Manager - Full Reinstall

echo ============================================================
echo   FORREST STEAM SERVER MANAGER - FULL REINSTALL
echo ============================================================
echo.
echo This will rebuild, publish, install, repair the service,
echo recreate shortcuts, and attempt to launch the application.
echo.
call ".\4-REBUILD-AND-REINSTALL-APP-CONTROL-FIX.bat"
exit /b %errorlevel%
