@echo off
rem Double-click: PC unit tests only.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0test.ps1"
set "RESULT=%ERRORLEVEL%"
pause
exit /b %RESULT%
