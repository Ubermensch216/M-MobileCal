<#
.SYNOPSIS
  M-MobileCal 테스트 환경을 설치합니다. 여러 번 실행해도 되며, 이미 있는 것은 건너뜁니다.

.DESCRIPTION
  전제: .NET 10 SDK, 이 저장소 옆의 ..\M-DeskCal 체크아웃.
  설치하는 것 (관리자 권한 불필요):
    - .NET 워크로드 maui-android
    - Microsoft OpenJDK 21        -> %LOCALAPPDATA%\Programs\jdk-21
    - Android SDK (API 36)        -> %USERPROFILE%\Android\Sdk
      (AppData 밖에 둡니다. 스토어형(MSIX) 앱 안에서 AppData에 설치하면 그 앱의 전용 저장소로
       돌려져, 탐색기나 다른 터미널에서는 파일이 보이지 않습니다.)
    - 에뮬레이터와 AVD "mobilecal-test"  (-NoEmulator 로 제외)
  사용자 환경 변수 DOTNET_ROOT, JAVA_HOME, ANDROID_HOME, PATH 를 설정합니다.
  -AcceptLicenses 를 주어야 Android SDK 라이선스에 동의하고 설치합니다.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\setup-test-env.ps1 -AcceptLicenses
#>
param(
    [switch]$AcceptLicenses,
    [switch]$NoEmulator,
    [string]$AndroidSdk = "$env:USERPROFILE\Android\Sdk",
    [string]$JdkHome = "$env:LOCALAPPDATA\Programs\jdk-21",
    [string]$AvdName = 'mobilecal-test'
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

if (-not $AcceptLicenses) {
    throw 'Android SDK 라이선스(https://developer.android.com/studio/terms)를 읽고 동의하면 -AcceptLicenses 를 붙여 다시 실행하세요.'
}

function Step($text) { Write-Host "== $text" -ForegroundColor Cyan }

function Find-DotnetRoot {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    $candidates = @($env:DOTNET_ROOT, "$env:USERPROFILE\.dotnet", "$env:ProgramFiles\dotnet")
    if ($cmd) { $candidates += Split-Path -Parent $cmd.Source }
    foreach ($c in $candidates) {
        if ($c -and (Test-Path "$c\dotnet.exe") -and (Test-Path "$c\sdk\10.*")) { return $c }
    }
    throw '.NET 10 SDK 를 찾지 못했습니다. https://dotnet.microsoft.com/download 에서 설치하세요.'
}

function Get-Verified($url, $file, $hash, $algorithm) {
    Write-Host "   내려받기: $url"
    Invoke-WebRequest -Uri $url -OutFile $file -UseBasicParsing
    $actual = (Get-FileHash $file -Algorithm $algorithm).Hash
    if ($actual -ne $hash) { throw "$algorithm 해시가 다릅니다: $url" }
}

# New, empty folder for every run: downloads never share a directory with anything else.
$work = Join-Path $env:TEMP ('mobilecal-setup-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null

try {
    $dotnetRoot = Find-DotnetRoot
    $env:DOTNET_ROOT = $dotnetRoot
    $env:PATH = "$dotnetRoot;$env:PATH"
    $dotnet = "$dotnetRoot\dotnet.exe"

    Step "maui-android 워크로드 ($dotnetRoot)"
    if ((& $dotnet workload list) -match '^\s*maui-android\s') { Write-Host '   이미 설치됨' }
    else {
        & $dotnet workload install maui-android
        if ($LASTEXITCODE -ne 0) { throw '워크로드 설치 실패' }
    }

    Step "JDK 21 ($JdkHome)"
    if (Test-Path "$JdkHome\bin\javac.exe") { Write-Host '   이미 설치됨' }
    else {
        $url = 'https://aka.ms/download-jdk/microsoft-jdk-21-windows-x64.zip'
        $sumFile = "$work\jdk.sha256sum.txt"
        Invoke-WebRequest -Uri "$url.sha256sum.txt" -OutFile $sumFile -UseBasicParsing
        $sum = ((Get-Content $sumFile -Raw).Trim() -split '\s+')[0]
        Get-Verified $url "$work\jdk.zip" $sum 'SHA256'
        Expand-Archive "$work\jdk.zip" "$work\jdk"
        $inner = Get-ChildItem "$work\jdk" -Directory | Select-Object -First 1
        New-Item -ItemType Directory -Force (Split-Path -Parent $JdkHome) | Out-Null
        Move-Item $inner.FullName $JdkHome
    }
    $env:JAVA_HOME = $JdkHome
    $env:PATH = "$JdkHome\bin;$env:PATH"

    Step "Android 명령줄 도구 ($AndroidSdk)"
    if (Test-Path "$AndroidSdk\cmdline-tools\latest\bin\avdmanager.bat") { Write-Host '   이미 설치됨' }
    else {
        $repo = 'https://dl.google.com/android/repository'
        Invoke-WebRequest -Uri "$repo/repository2-3.xml" -OutFile "$work\repository.xml" -UseBasicParsing
        [xml]$index = Get-Content "$work\repository.xml" -Raw
        $package = $index.SelectSingleNode("//remotePackage[@path='cmdline-tools;latest']")
        $archive = $package.SelectSingleNode("archives/archive[host-os='windows']")
        $name = $archive.SelectSingleNode('complete/url').InnerText
        $sha1 = $archive.SelectSingleNode('complete/checksum').InnerText
        Get-Verified "$repo/$name" "$work\cmdline.zip" $sha1 'SHA1'
        Expand-Archive "$work\cmdline.zip" "$work\cmdline"
        New-Item -ItemType Directory -Force "$AndroidSdk\cmdline-tools" | Out-Null
        Move-Item "$work\cmdline\cmdline-tools" "$AndroidSdk\cmdline-tools\latest"
    }
    $env:ANDROID_HOME = $AndroidSdk

    Step 'Android SDK 패키지 (라이선스 동의 포함)'
    # The Android CLI instead of sdkmanager (deprecated): only it can switch Google's usage metrics off.
    $androidCli = "$AndroidSdk\cmdline-tools\latest\bin\android.exe"
    if (-not (Test-Path $androidCli)) { throw "명령줄 도구가 오래되었습니다. $AndroidSdk\cmdline-tools\latest 를 지우고 다시 실행하세요." }
    $yes = "$work\yes.txt"
    [IO.File]::WriteAllText($yes, ("y`r`n" * 50), [Text.Encoding]::ASCII)
    $packages = @('platform-tools', 'platforms/android-36', 'build-tools/36.0.0')
    if (-not $NoEmulator) { $packages += 'emulator', 'system-images/android-36/google_apis/x86_64' }
    $installed = (& $androidCli --no-metrics "--sdk=$AndroidSdk" sdk list) -join "`n"
    foreach ($package in $packages) {
        if ($installed -match "(?m)^\s*$([regex]::Escape($package))\s") { Write-Host "   $package 이미 설치됨"; continue }
        cmd /c "`"$androidCli`" --no-metrics --sdk=`"$AndroidSdk`" sdk install $package < `"$yes`""
        if ($LASTEXITCODE -ne 0) { throw "SDK 패키지 설치 실패: $package" }
    }

    if (-not $NoEmulator) {
        Step "AVD $AvdName"
        $avdmanager = "$AndroidSdk\cmdline-tools\latest\bin\avdmanager.bat"
        if ((& "$AndroidSdk\emulator\emulator.exe" -list-avds) -contains $AvdName) { Write-Host '   이미 있음' }
        else {
            cmd /c "echo no| `"$avdmanager`" create avd -n $AvdName -k `"system-images;android-36;google_apis;x86_64`" -d pixel_7"
            if ($LASTEXITCODE -ne 0) { throw 'AVD 만들기 실패' }
        }
        # avdmanager leaves the PC keyboard switched off; takes effect the next time the emulator starts.
        $config = "$env:USERPROFILE\.android\avd\$AvdName.avd\config.ini"
        $lines = @(Get-Content $config -Encoding UTF8)
        if ($lines -notcontains 'hw.keyboard=yes') {
            $lines = @($lines | Where-Object { $_ -notmatch '^hw\.keyboard\s*=' }) + 'hw.keyboard=yes'
            [IO.File]::WriteAllLines($config, [string[]]$lines, [Text.UTF8Encoding]::new($false))
            Write-Host '   PC 키보드 입력을 켰습니다 (에뮬레이터를 다시 시작하면 적용).'
        }
    }

    Step '사용자 환경 변수'
    [Environment]::SetEnvironmentVariable('DOTNET_ROOT', $dotnetRoot, 'User')
    [Environment]::SetEnvironmentVariable('JAVA_HOME', $JdkHome, 'User')
    [Environment]::SetEnvironmentVariable('ANDROID_HOME', $AndroidSdk, 'User')
    $key = Get-Item 'HKCU:\Environment'
    $userPath = [string]$key.GetValue('Path', '', 'DoNotExpandEnvironmentNames')
    $entries = @($userPath -split ';' | Where-Object { $_ })
    $wanted = @($dotnetRoot, "$JdkHome\bin", "$AndroidSdk\platform-tools", "$AndroidSdk\emulator")
    $missing = @($wanted | Where-Object { $entries -notcontains $_ })
    if ($missing) {
        Set-ItemProperty 'HKCU:\Environment' -Name Path -Value (($entries + $missing) -join ';') -Type ExpandString
        # Setting any variable through .NET tells running programs that the environment changed.
        [Environment]::SetEnvironmentVariable('ANDROID_HOME', $AndroidSdk, 'User')
    }

    if (-not $NoEmulator) {
        Step '에뮬레이터 가속 확인'
        & "$AndroidSdk\emulator\emulator.exe" -accel-check
        if ($LASTEXITCODE -ne 0) {
            Write-Warning '하드웨어 가속을 쓸 수 없습니다. 관리자 PowerShell에서 아래를 실행하고 재부팅하세요.'
            Write-Warning 'Enable-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -All'
        }
    }
    Write-Host '완료. 새 터미널을 열면 환경 변수가 적용됩니다.' -ForegroundColor Green
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
