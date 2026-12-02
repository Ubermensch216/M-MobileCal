<#
.SYNOPSIS
  Builds the release APK of M-MobileCal and its SHA-256 file: release\M-MobileCal-<version>.apk(.sha256).

.DESCRIPTION
  Signing: the keystore is never in the repository. Pass it through environment variables
    MOBILECAL_KEYSTORE   full path of the .keystore file
    MOBILECAL_KEY_ALIAS  key alias (default: mobilecal)
    MOBILECAL_STORE_PASS keystore password
    MOBILECAL_KEY_PASS   key password (default: same as the store password)
  or run with -NewKey once to create the keystore (keytool asks for the passwords).
  Updates install only when they are signed with the SAME key: back the keystore and its passwords up in two places.

  Without a keystore the APK is signed with the debug key (for testing only; it cannot update a release install).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\package-android.ps1 -NewKey -KeyStore D:\Keys\mobilecal.keystore
  powershell -ExecutionPolicy Bypass -File tools\package-android.ps1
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

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.MobileCalVersion } | Select-Object -First 1).MobileCalVersion
if (-not $version) { throw 'Directory.Build.props 에서 MobileCalVersion 을 찾지 못했습니다.' }

$publishArgs = @('publish', $project, '-f', 'net10.0-android', '-c', 'Release', "-p:AndroidSdkDirectory=$AndroidSdk", '-p:UseLocalDeskCal=true')
if ($KeyStore) {
    if (-not (Test-Path $KeyStore)) { throw "키 저장소가 없습니다: $KeyStore" }
    if (-not $env:MOBILECAL_STORE_PASS) { throw 'MOBILECAL_STORE_PASS 환경 변수를 설정하세요.' }
    if (-not $env:MOBILECAL_KEY_PASS) { $env:MOBILECAL_KEY_PASS = $env:MOBILECAL_STORE_PASS }
    $env:MOBILECAL_KEYSTORE = $KeyStore
    $env:MOBILECAL_KEY_ALIAS = $Alias
} else {
    Write-Warning '키 저장소가 지정되지 않아 디버그 키로 서명합니다 (시험용 — 배포하지 마세요).'
}

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish 실패' }

$apk = Get-ChildItem (Join-Path $root 'src\MobileCal.App\bin\Release\net10.0-android') -Recurse -Filter '*-Signed.apk' |
       Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $apk) { throw '서명된 APK를 찾지 못했습니다.' }

$out = Join-Path $root 'release'
New-Item -ItemType Directory -Force $out | Out-Null
$target = Join-Path $out "M-MobileCal-$version.apk"
Copy-Item $apk.FullName $target -Force
$hash = (Get-FileHash $target -Algorithm SHA256).Hash.ToLowerInvariant()
# sha256sum format, LF, no BOM — the app's update checker reads the first 64 hex characters
[IO.File]::WriteAllText("$target.sha256", "$hash  M-MobileCal-$version.apk`n", [Text.UTF8Encoding]::new($false))

Write-Host "완료: $target"
Write-Host "      $target.sha256"
Write-Host "릴리스: gh release create v$version `"$target`" `"$target.sha256`" --repo <owner>/M-MobileCal --notes '<변경 내용>'"
