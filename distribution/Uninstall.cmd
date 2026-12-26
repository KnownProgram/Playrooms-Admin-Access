@echo off
setlocal
cd /d "%~dp0" || exit /b 1
title Playrooms Trainer 2.6.8 - Uninstall
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Setup\Trainer.ps1" -Action Uninstall
set "rc=%errorlevel%"
echo.
pause
exit /b %rc%
