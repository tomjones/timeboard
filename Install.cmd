@echo off
rem Installs the Timeboard screensaver for the current user. No administrator rights are needed.
rem Windows marks downloaded files, and PowerShell can refuse to run a marked script, so the mark is removed first.
set "TIMEBOARD_DIR=%~dp0"
powershell -NoProfile -Command "Get-ChildItem -LiteralPath $env:TIMEBOARD_DIR -File | Unblock-File"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
if errorlevel 1 pause
