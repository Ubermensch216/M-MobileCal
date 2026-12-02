@echo off
rem Double-click: unit tests, then build, install and start the app (opens the emulator if no device is connected).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0test.ps1" -Device
set "RESULT=%ERRORLEVEL%"
pause
exit /b %RESULT%
