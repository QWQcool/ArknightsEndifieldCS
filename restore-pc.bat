@echo off
setlocal
title ArknightsEndifieldCS - Restore Official Client DLL
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\restore-pc.ps1" %*
set "EXIT_CODE=%ERRORLEVEL%"
echo.
pause
exit /b %EXIT_CODE%
