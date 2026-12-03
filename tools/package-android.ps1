<#
.SYNOPSIS
  Builds the release APK of M-MobileCal and its SHA-256 file: release\M-MobileCal-<version>.apk(.sha256).

.DESCRIPTION
  The whole release procedure (key, version, GitHub Release, installing): docs\RELEASE.md

  Signing: the keystore is never in the repository. Give it with -KeyStore or the environment variable MOBILECAL_KEYSTORE.
    MOBILECAL_KEY_ALIAS  key alias (default: mobilecal)
    MOBILECAL_STORE_PASS keystore password (asked for, without echo, when not set)
    MOBILECAL_KEY_PASS   key password (default: same as the store password)
  Run with -NewKey once to create the keystore (keytool asks for the passwords).
  Updates install only when they are signed with the SAME key: back the keystore and its passwords up in two places.

  Without a keystore the APK is signed with the debug key (for testing only; it cannot update a release install).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\package-android.ps1 -NewKey -KeyStore D:\Keys\mobilecal.keystore
  powershell -ExecutionPolicy Bypass -File tools\package-android.ps1 -KeyStore D:\Keys\mobilecal.keystore
#>
param(
    [switch]$NewKey,
    [string]$KeyStore = $env:MOBILECAL_KEYSTORE,
    [string]$Alias = $(if ($env:MOBILECAL_KEY_ALIAS) { $env:MOBILECAL_KEY_ALIAS } else { 'mobilecal' }),
    [string]$AndroidSdk = $(if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "$env:USERPROFILE\Android\Sdk" })
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\MobileCal.App\MobileCal.App.csproj'

if ($NewKey) {
    if (-not $KeyStore) { throw '-KeyStore <path> 를 지정하세요 (저장소 밖, 예: D:\Keys\mobilecal.keystore).' }
    if (Test-Path $KeyStore) { throw "이미 있는 키 저장소입니다: $KeyStore (덮어쓰지 않습니다)" }
    if ($KeyStore.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { throw '키 저장소를 저장소 폴더 안에 두지 마세요.' }
    New-Item -ItemType Directory -Force (Split-Path -Parent $KeyStore) | Out-Null
    & keytool -genkeypair -v -keystore $KeyStore -alias $Alias -keyalg RSA -keysize 4096 -validity 36500 -dname 'CN=M-MobileCal, O=M-DeskCal, C=KR'
    if ($LASTEXITCODE -ne 0) { throw 'keytool 실패' }
    Write-Host "키 저장소를 만들었습니다: $KeyStore — 이 파일과 비밀번호를 두 곳 이상에 백업하세요." -ForegroundColor Yellow
    return
}

function Read-Secret([string]$prompt) {
    $secure = Read-Host $prompt -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

# The shared libraries are compiled from the sibling M-DeskCal checkout (UseLocalDeskCal=true).
$deskCal = Join-Path (Split-Path -Parent $root) 'M-DeskCal'
if (-not (Test-Path (Join-Path $deskCal 'src\DeskCal.Core\DeskCal.Core.csproj'))) { throw "M-DeskCal 소스가 필요합니다: $deskCal (이 저장소 옆 폴더)" }
$AndroidSdk = $AndroidSdk.TrimEnd('\')
if (-not (Test-Path "$AndroidSdk\platform-tools")) { throw "Android SDK를 찾지 못했습니다: $AndroidSdk (-AndroidSdk 로 지정하거나 tools\setup-test-env.ps1 실행)" }

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.MobileCalVersion } | Select-Object -First 1).MobileCalVersion
if (-not $version) { throw 'Directory.Build.props 에서 MobileCalVersion 을 찾지 못했습니다.' }

$signed = [bool]$KeyStore
if ($signed) {
    if (-not (Test-Path $KeyStore)) { throw "키 저장소가 없습니다: $KeyStore" }
    $env:MOBILECAL_KEYSTORE = $KeyStore
    $env:MOBILECAL_KEY_ALIAS = $Alias
    if (-not $env:MOBILECAL_STORE_PASS) { $env:MOBILECAL_STORE_PASS = Read-Secret '키 저장소 비밀번호' }
    if (-not $env:MOBILECAL_KEY_PASS) { $env:MOBILECAL_KEY_PASS = $env:MOBILECAL_STORE_PASS }
} else {
    Write-Warning '키 저장소가 지정되지 않아 디버그 키로 서명합니다 (시험용 — 배포하지 마세요).'
}

# An APK left over from an earlier build (for example an x64 emulator build) must not be picked up.
$bin = Join-Path $root 'src\MobileCal.App\bin\Release\net10.0-android'
if (Test-Path $bin) { Remove-Item $bin -Recurse -Force }

try {
    & dotnet publish $project -f net10.0-android -c Release "-p:AndroidSdkDirectory=$AndroidSdk" -p:UseLocalDeskCal=true
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish 실패' }
} finally {
    # the passwords only live in this process, and only for the build
    if ($signed) { Remove-Item Env:MOBILECAL_STORE_PASS, Env:MOBILECAL_KEY_PASS -ErrorAction SilentlyContinue }
}

$apk = Get-ChildItem $bin -Recurse -Filter '*-Signed.apk' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $apk) { throw '서명된 APK를 찾지 못했습니다.' }

# Phones are arm64: any other native library means the wrong build was packaged.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($apk.FullName)
try { $abis = @($zip.Entries | Where-Object { $_.FullName -like 'lib/*/*' } | ForEach-Object { $_.FullName.Split('/')[1] } | Sort-Object -Unique) }
finally { $zip.Dispose() }
if (($abis -join ',') -ne 'arm64-v8a') { throw "APK에는 arm64-v8a 라이브러리만 있어야 합니다: $($abis -join ', ')" }

$out = Join-Path $root 'release'
New-Item -ItemType Directory -Force $out | Out-Null
$target = Join-Path $out "M-MobileCal-$version.apk"
Copy-Item $apk.FullName $target -Force
$hash = (Get-FileHash $target -Algorithm SHA256).Hash.ToLowerInvariant()
# sha256sum format, LF, no BOM — the app's update checker reads the first 64 hex characters
[IO.File]::WriteAllText("$target.sha256", "$hash  M-MobileCal-$version.apk`n", [Text.UTF8Encoding]::new($false))

Write-Host ''
Write-Host ("완료: {0} ({1:N1} MB)" -f $target, ((Get-Item $target).Length / 1MB)) -ForegroundColor Green
Write-Host "      $target.sha256"
Write-Host "      SHA-256 $hash"

# Which key signed it: a release must show the release key, never "Android Debug".
$apksigner = Get-ChildItem "$AndroidSdk\build-tools" -Recurse -Filter apksigner.bat -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
if ($apksigner) {
    $certs = & $apksigner.FullName verify --print-certs $target 2>&1
    $dn = $certs | Select-String 'certificate DN: (.*)' | Select-Object -First 1
    $sha = $certs | Select-String 'certificate SHA-256 digest: (.*)' | Select-Object -First 1
    if ($dn) {
        Write-Host "서명: $($dn.Matches[0].Groups[1].Value)"
        Write-Host "      인증서 SHA-256 $($sha.Matches[0].Groups[1].Value)"
        if ($dn.Line -match 'Android Debug') { Write-Warning '디버그 키로 서명된 APK입니다. 배포하지 마세요.' }
    } else { Write-Warning "서명을 확인하지 못했습니다: $certs" }
}

# The shared code inside this APK (release notes should name it).
$deskCalCommit = (& git -C $deskCal rev-parse --short HEAD 2>$null)
$deskCalDirty = (& git -C $deskCal status --porcelain 2>$null)
Write-Host "M-DeskCal: $deskCalCommit"
if ($deskCalDirty) { Write-Warning 'M-DeskCal에 커밋하지 않은 변경이 있습니다. 배포본은 커밋된 코드로 만드세요.' }
if (& git -C $root status --porcelain 2>$null) { Write-Warning 'M-MobileCal에 커밋하지 않은 변경이 있습니다. 배포본은 커밋된 코드로 만드세요.' }

Write-Host ''
Write-Host "다음: GitHub 릴리스 v$version 에 위 두 파일을 올립니다 (docs\RELEASE.md 4단계)."
