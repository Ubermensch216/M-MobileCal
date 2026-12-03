<#
.SYNOPSIS
  M-MobileCal 시험: PC 단위 테스트, 그리고 원하면 앱을 에뮬레이터(또는 연결된 폰)에 설치해 실행합니다.

.DESCRIPTION
  환경은 tools\setup-test-env.ps1 로 한 번 설치합니다.
    (옵션 없음)   PC 단위 테스트만
    -Device       단위 테스트 후, 연결된 기기가 없으면 AVD를 켜고 디버그 앱을 설치·실행
    -Headless     -Device 에서 에뮬레이터 창을 띄우지 않음

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\test.ps1
  powershell -ExecutionPolicy Bypass -File tools\test.ps1 -Device
#>
param(
    [switch]$Device,
    [switch]$Headless,
    [string]$AvdName = 'mobilecal-test'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

# A terminal opened before the setup does not have the new user variables yet.
foreach ($name in 'DOTNET_ROOT', 'JAVA_HOME', 'ANDROID_HOME') {
    if (-not [Environment]::GetEnvironmentVariable($name)) {
        [Environment]::SetEnvironmentVariable($name, [Environment]::GetEnvironmentVariable($name, 'User'))
    }
}
if ($env:DOTNET_ROOT) { $env:PATH = "$env:DOTNET_ROOT;$env:PATH" }

& dotnet test (Join-Path $root 'tests\MobileCal.Tests')
if ($LASTEXITCODE -ne 0) { throw '단위 테스트 실패' }
if (-not $Device) { return }

# A terminal may still carry an old ANDROID_HOME: the user variable wins if only it points at a real SDK.
if (-not (Test-Path "$env:ANDROID_HOME\platform-tools\adb.exe")) { $env:ANDROID_HOME = [Environment]::GetEnvironmentVariable('ANDROID_HOME', 'User') }
if (-not $env:JAVA_HOME -or -not (Test-Path "$env:ANDROID_HOME\platform-tools\adb.exe")) { throw "Android SDK를 찾지 못했습니다(ANDROID_HOME=$env:ANDROID_HOME). tools\setup-test-env.ps1 을 실행하세요." }
$adb = "$env:ANDROID_HOME\platform-tools\adb.exe"

function Get-Devices { @(& $adb devices | Select-Object -Skip 1 | Where-Object { $_ -match '\tdevice$' } | ForEach-Object { ($_ -split '\t')[0] }) }

& $adb start-server | Out-Null
$devices = @(Get-Devices)
if (-not $devices) {
    Write-Host "에뮬레이터를 켭니다: $AvdName"
    $emulatorArgs = @('-avd', $AvdName, '-no-boot-anim')
    if ($Headless) { $emulatorArgs += '-no-window', '-no-audio' }
    $process = Start-Process "$env:ANDROID_HOME\emulator\emulator.exe" -ArgumentList $emulatorArgs -PassThru -WindowStyle Minimized
    $deadline = (Get-Date).AddMinutes(5)
    while ($true) {
        if ($process.HasExited) { throw "에뮬레이터가 종료되었습니다(코드 $($process.ExitCode)). '$env:ANDROID_HOME\emulator\emulator.exe -accel-check' 로 가속을 확인하세요." }
        $devices = @(Get-Devices)   # @(): a single serial must stay a list, or [0] is its first letter
        if ($devices -and (& $adb -s $devices[0] shell getprop sys.boot_completed) -eq '1') { break }
        if ((Get-Date) -gt $deadline) { throw '에뮬레이터가 5분 안에 부팅되지 않았습니다.' }
        Start-Sleep -Seconds 3
    }
}
$serial = $devices[0]
Write-Host "기기: $serial"

# Some JDK installers set JAVA_HOME with a trailing '\'. Windows PowerShell 5.1 then passes ...\" to dotnet, which escapes
# the closing quote and merges the next argument into this one (MSB1008).
$androidSdk = $env:ANDROID_HOME.TrimEnd('\')
$javaSdk = $env:JAVA_HOME.TrimEnd('\')
& dotnet build (Join-Path $root 'src\MobileCal.App') -f net10.0-android -t:Run "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$javaSdk" "-p:AdbTarget=-s $serial"
if ($LASTEXITCODE -ne 0) { throw '앱 빌드·설치 실패' }
Write-Host "앱을 실행했습니다. 확인 항목: docs\TEST_CHECKLIST.md" -ForegroundColor Green
