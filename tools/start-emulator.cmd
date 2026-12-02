@echo off
rem Double-click: opens the test emulator (AVD mobilecal-test) in its own window.
chcp 65001 >nul
set "EMULATOR=%ANDROID_HOME%\emulator\emulator.exe"
if not exist "%EMULATOR%" set "ANDROID_HOME=%USERPROFILE%\Android\Sdk"
set "EMULATOR=%ANDROID_HOME%\emulator\emulator.exe"
if not exist "%EMULATOR%" (
    echo 에뮬레이터가 없습니다. 먼저 tools\setup-test-env.ps1 을 실행하세요.
    pause
    exit /b 1
)
start "M-MobileCal Emulator" /min "%EMULATOR%" -avd mobilecal-test
