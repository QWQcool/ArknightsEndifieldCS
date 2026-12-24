@echo off
setlocal
title ArknightsEndifieldCS - Local Server ^& PC Launcher
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start-pc.ps1" %*
set "EXIT_CODE=%ERRORLEVEL%"
if not "%EXIT_CODE%"=="0" (
    echo.
    echo [ERROR] start-pc.ps1 exited with code %EXIT_CODE%.
    pause
)
exit /b %EXIT_CODE%
