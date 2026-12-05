# M-MobileCal 배포

Play 스토어를 쓰지 않습니다. **서명한 APK와 그 `.sha256` 파일을 M-MobileCal 저장소의 GitHub Releases에 올리면**, 폰에서는 APK를 직접 설치하거나(처음) 앱 안의 **설정 → 앱 업데이트**로 받습니다(그다음부터).

```
버전 올리기 → 시험 → 서명 빌드(tools\package-android.ps1) → 커밋·태그 → GitHub 릴리스에 .apk + .apk.sha256 → 폰에서 설치/업데이트
```

---

## 1. 처음 한 번만

### 1.1 개발 PC

- .NET 10 SDK, `maui-android` 워크로드, JDK 21, Android SDK — `tools\setup-test-env.ps1`이 설치합니다(README의 "빌드").
- **M-DeskCal을 이 저장소 옆 폴더에** 둡니다(`D:\Dev\M-DeskCal`). 음력·동기화 같은 공유 코드는 거기서 컴파일되어 APK에 들어갑니다. 배포 전에 M-DeskCal도 커밋·푸시된 상태여야 합니다.

### 1.2 서명 키 만들기

Android는 **처음 설치한 APK와 같은 키로 서명된 APK만** 업데이트로 받아 줍니다. 키는 한 번 만들어 영구히 씁니다.

```powershell
powershell -ExecutionPolicy Bypass -File tools\package-android.ps1 -NewKey -KeyStore D:\Keys\mobilecal.keystore
```

- `keytool`이 **키 저장소 비밀번호**와 **키 비밀번호**를 묻습니다(같게 해도 됩니다).
- 키 저장소는 **이 저장소 폴더 밖**에 둡니다(스크립트가 막습니다). `.gitignore`도 `*.keystore`를 제외합니다.
- **키 파일과 비밀번호를 두 곳 이상에 백업**하세요(예: 암호화한 USB + 비밀번호 관리자). 잃으면 업데이트를 낼 수 없고, 모든 폰에서 앱을 지우고 다시 설치해야 합니다.
- 첫 서명 빌드 때 출력되는 **인증서 SHA-256**을 적어 두면, 나중에 엉뚱한 키로 서명했는지 바로 알 수 있습니다.

### 1.3 GitHub 토큰 (폰에서 쓸 것)

M-MobileCal 저장소는 **공개**라서, 폰의 토큰에는 **동기화 저장소만** 넣으면 됩니다([INSTALL.md](INSTALL.md) 2번). 앱은 저장된 토큰이 있으면 업데이트 확인에도 함께 보내며, fine-grained 토큰은 모든 공개 저장소를 읽을 수 있습니다.

공개 저장소의 릴리스는 **누구나 내려받을 수 있습니다.** 릴리스 설명과 APK에 비밀 값이나 개인 정보를 넣지 마세요.

---

## 2. 릴리스마다: 버전 올리기

[Directory.Build.props](../Directory.Build.props)의 `MobileCalVersion`을 올립니다.

```xml
<MobileCalVersion>0.1.1</MobileCalVersion>
```

- 형식은 `주.부.수`만(예: `0.2.0`). Android `versionCode`는 `주×10000 + 부×100 + 수`로 자동 계산되며(0.1.1 → 101), **이전 릴리스보다 커야** 설치됩니다.
- 베타는 버전 이름에 `-beta`를 붙이지 말고, **다음 번호를 GitHub에서 "Pre-release"로** 표시합니다. 앱에서 "베타 버전 받기"를 켠 폰만 그 릴리스를 받습니다.
- 첫 릴리스 `v0.1.0`(`versionCode` 100)은 2026-12-04에 게시했습니다. 다음 릴리스는 이보다 높은 번호를 씁니다.

## 3. 시험

```powershell
powershell -ExecutionPolicy Bypass -File tools\test.ps1 -Device
```

단위 테스트 → 에뮬레이터에 디버그 앱 설치·실행. 이어서 [TEST_CHECKLIST.md](TEST_CHECKLIST.md)의 항목을 확인합니다. 최소한 **단위 테스트가 모두 통과**해야 합니다. 음력·절기·공휴일·반복 규칙·동기화 형식의 자체 점검도 단위 테스트에 들어 있지만 PC에서만 확인됩니다. 기기에서 돌리는 자체 점검 화면은 0.1.3부터 들어가는 메뉴가 없습니다.

배포본은 디버그 빌드와 달리 **트리밍(쓰지 않는 코드 제거)과 AOT**를 거치므로, 바뀐 것이 많으면 **릴리스 빌드 그대로 에뮬레이터에서** 한 번 더 확인합니다(x64용으로 빌드, 디버그 키 서명).

```powershell
dotnet publish src/MobileCal.App -f net10.0-android -c Release -p:ReleaseRid=android-x64 -p:UseLocalDeskCal=true
```

```powershell
adb install -r src\MobileCal.App\bin\Release\net10.0-android\com.mdeskcal.mobilecal-Signed.apk
```

확인할 것: 앱이 열림 · **동기화** 버튼으로 받기 성공 · 날짜를 눌렀을 때의 분할 화면 · 설정 화면 · 홈 화면 위젯.

## 4. 서명 빌드

```powershell
powershell -ExecutionPolicy Bypass -File tools\package-android.ps1 -KeyStore D:\Keys\mobilecal.keystore
```

키 저장소 비밀번호를 묻습니다(화면에 보이지 않고, 빌드가 끝나면 환경 변수에서도 지웁니다). 결과:

```
완료: ...\release\M-MobileCal-0.1.1.apk (15.0 MB)
      ...\release\M-MobileCal-0.1.1.apk.sha256
      SHA-256 <APK 해시>
서명: CN=M-MobileCal, O=M-DeskCal, C=KR        ← "Android Debug"이면 배포하지 마세요
      인증서 SHA-256 <1.2에서 적어 둔 값과 같아야 함>
M-DeskCal: <커밋>                               ← 릴리스 노트에 적습니다
```

- 스크립트는 APK 안에 **arm64 라이브러리만** 있는지 확인합니다(요즘 Android 폰은 모두 arm64).
- **경고가 나오면 멈추세요**: 디버그 키 서명, 또는 M-MobileCal/M-DeskCal에 커밋하지 않은 변경이 있다는 경고.
- 빌드 중 `GitHubApiFolder.cs`의 `IL2026` 트리밍 경고 2개는 알려진 것이고 안전합니다(직접 만든 JSON 객체를 배열에 넣는 코드라 리플렉션을 쓰지 않음). 다른 `IL` 경고가 새로 생기면 3번의 릴리스 빌드 시험을 꼭 하세요.

## 5. 커밋·태그·GitHub 릴리스

버전을 올린 커밋을 푸시하고 태그를 답니다. 태그는 `v` + 버전입니다(앱이 이 이름으로 버전을 비교합니다).

```powershell
git commit -am "M-MobileCal 0.1.1"
```

```powershell
git tag v0.1.1
```

```powershell
git push origin main --tags
```

**웹에서 릴리스 만들기** (GitHub CLI가 없을 때):

1. GitHub의 M-MobileCal 저장소 → **Releases** → **Draft a new release**
2. **Choose a tag**: `v0.1.1`
3. **Release title**: `M-MobileCal 0.1.1`
4. 설명: 바뀐 것, 함께 쓰는 M-DeskCal 커밋(4번 출력). 이 설명은 앱의 업데이트 확인 창에 그대로 보입니다.
5. **Attach binaries**: `release\M-MobileCal-0.1.1.apk`와 `release\M-MobileCal-0.1.1.apk.sha256` **둘 다**. 하나라도 없으면 앱이 그 릴리스를 무시합니다.
6. 베타면 **Set as a pre-release**, 아니면 **Set as the latest release**
7. **Publish release**

**GitHub CLI로** (한 번 `winget install GitHub.cli` 후 `gh auth login`):

```powershell
gh release create v0.1.1 release\M-MobileCal-0.1.1.apk release\M-MobileCal-0.1.1.apk.sha256 --repo Ubermensch216/M-MobileCal --title "M-MobileCal 0.1.1" --notes "바뀐 것 · M-DeskCal <커밋>"
```

`release\` 폴더는 Git에 올리지 않습니다(`.gitignore`). APK는 릴리스에만 둡니다.

## 6. 폰에 설치·업데이트

**처음 설치** — [INSTALL.md](INSTALL.md) 1번처럼 APK를 폰으로 옮겨 설치하고, 3번처럼 저장소·토큰을 넣습니다.

> **이미 디버그 빌드를 설치한 폰**(에뮬레이터·USB 설치 포함)은 서명 키가 달라 그 위에 덮어 설치할 수 없습니다("패키지가 기존 패키지와 충돌합니다"). 먼저 **지금 동기화**로 변경 사항을 GitHub에 올린 뒤 앱을 지우고 설치하세요. 달력은 저장소에서 다시 받고, 토큰만 다시 입력하면 됩니다.

**업데이트** — 폰에서 **☰(왼쪽 패널) → ⚙(설정) → 앱 업데이트** (0.1.2까지의 앱에서는 **더보기 → 설정 → 앱 업데이트**):

1. 앱 저장소: `https://github.com/Ubermensch216/M-MobileCal`
2. **업데이트 확인** → 새 버전과 릴리스 설명이 뜨면 **업데이트**
3. 처음 한 번은 "M-MobileCal에서 앱 설치 허용"을 켜라는 화면이 열립니다. 켜고 돌아와 다시 **업데이트**
4. 앱이 APK를 받아 **SHA-256이 `.sha256`과 같을 때만** Android 설치 화면을 엽니다 → **업데이트**

데이터(달력, 토큰, 설정)는 업데이트해도 그대로입니다.

## 7. 문제 해결

| 증상 | 원인과 해결 |
|---|---|
| "최신 버전입니다"인데 릴리스를 올렸음 | 태그가 `v주.부.수`인지, `.apk`와 `.apk.sha256`이 **둘 다** 첨부됐는지, 베타 릴리스인데 "베타 버전 받기"가 꺼져 있는지 확인. |
| 업데이트 확인이 401 오류로 실패 | 폰에 저장된 토큰이 만료·폐기됨. 공개 저장소라도 잘못된 토큰을 보내면 거부됩니다. **설정 → 동기화**에서 토큰을 다시 입력합니다. |
| "SHA-256이 릴리스에 적힌 값과 다릅니다" | 올린 두 파일이 다른 빌드의 것. 4번을 다시 실행해 나온 두 파일을 함께 올립니다. |
| "패키지가 기존 패키지와 충돌합니다" | 설치된 앱과 다른 키로 서명됨(디버그 ↔ 릴리스). 6번의 안내대로 지우고 설치. |
| "다운그레이드할 수 없습니다" | `versionCode`가 설치된 것보다 작음. 2번에서 버전을 올립니다. |
| 빌드: `M-DeskCal 소스가 필요합니다` | 이 저장소 옆에 M-DeskCal 폴더가 없음(1.1). |
| 빌드: `Android SDK를 찾지 못했습니다` | `-AndroidSdk <경로>`로 지정하거나 `tools\setup-test-env.ps1` 실행. |

## 8. 배포 전 점검표

- [ ] `MobileCalVersion`을 올렸다 (이전 릴리스보다 큼)
- [ ] `tools\test.ps1 -Device` 통과 (단위 테스트, 디버그 앱 설치·실행)
- [ ] (변경이 크면) x64 릴리스 빌드로 에뮬레이터 확인
- [ ] M-MobileCal, M-DeskCal 모두 커밋·푸시됨
- [ ] `package-android.ps1 -KeyStore ...` 출력에 경고 없음, 서명 DN이 `CN=M-MobileCal`, 인증서 SHA-256이 기록과 같음
- [ ] 태그 `v<버전>` 푸시
- [ ] 릴리스에 `.apk` + `.apk.sha256`, 설명에 바뀐 것과 M-DeskCal 커밋
- [ ] 폰에서 **업데이트 확인**으로 새 버전이 보이고 설치됨
