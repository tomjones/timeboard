@echo off
rem Removes the Timeboard screensaver. Add -Purge to delete your settings as well.
set "TIMEBOARD_DIR=%~dp0"
powershell -NoProfile -Command "Get-ChildItem -LiteralPath $env:TIMEBOARD_DIR -File | Unblock-File"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -Uninstall %*
pause
