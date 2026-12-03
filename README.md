# M-MobileCal

M-DeskCal(Windows 바탕화면 달력)과 **같은 GitHub 비공개 저장소**로 달력을 주고받는 Android 앱입니다. 데이터는 폰 안(SQLite)에 저장되고, 별도 서버는 없습니다.

- 설치와 연결: [docs/INSTALL.md](docs/INSTALL.md) · 배포(서명 키, 릴리스, 앱 안 업데이트): [docs/RELEASE.md](docs/RELEASE.md)
- 구축 계획: [docs/BUILD_PLAN.md](docs/BUILD_PLAN.md) · 기기 시험: [docs/TEST_CHECKLIST.md](docs/TEST_CHECKLIST.md)
- 두 저장소의 연동 진행판: `..\M-DeskCal\docs\MOBILECAL_LINK.md` · 동기화 형식: `..\M-DeskCal\docs\SYNC_FORMAT.md`

## 구조

| 위치 | 내용 |
|---|---|
| `src/MobileCal.Services` | net10.0 — 화면과 무관한 앱 로직: 구성(`AppServices`), 월 달력 데이터, 동기화 조정(`SyncCoordinator`), 알림 예약(`ReminderScheduler`), 빠른 입력, 앱 업데이트, 자체 점검 |
| `src/MobileCal.App` | .NET MAUI (`net10.0-android`) — 화면(`Pages/`), 월 달력 그리기(`Controls/MonthDrawable`), Android 연결(`Platforms/Android`: 정확한 알람, 알림, 부팅 재등록, WorkManager 동기화, 위젯, 보안 저장소, 생체 잠금, APK 설치) |
| `tests/MobileCal.Tests` | net10.0 xUnit — 에뮬레이터 없이 PC에서 실행 |
| `tools/package-android.ps1` | 릴리스 APK + `.sha256` (서명·arm64·M-DeskCal 커밋 확인) — [docs/RELEASE.md](docs/RELEASE.md) |

음력·절기·공휴일·반복 규칙·저장·병합은 **M-DeskCal의 `DeskCal.Core`/`Data`/`Sync`/`Ai`를 그대로** 씁니다(개발 중에는 `..\M-DeskCal\src`를 직접 참조, `UseLocalDeskCal=true`). 공유 코드는 M-DeskCal에서만 고칩니다.

## 빌드

필요: .NET 10 SDK, `maui-android` 워크로드, JDK 21, Android SDK (API 36)

처음 한 번, 위 도구와 에뮬레이터를 설치합니다(.NET SDK는 미리 있어야 하고, 약 4GB를 내려받습니다. `-AcceptLicenses`는 [Android SDK 라이선스](https://developer.android.com/studio/terms) 동의입니다).

```powershell
powershell -ExecutionPolicy Bypass -File tools\setup-test-env.ps1 -AcceptLicenses
```

에뮬레이터 가속에는 Windows 하이퍼바이저 플랫폼이 필요합니다. 꺼져 있으면 **관리자** PowerShell에서 켜고 재부팅합니다.

```powershell
Enable-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -All
```

설치한 뒤에는 탐색기에서 `tools` 폴더의 파일을 더블클릭해도 됩니다.

| 파일 | 하는 일 |
|---|---|
| `run-tests.cmd` | PC 단위 테스트 |
| `run-app.cmd` | 단위 테스트 → 에뮬레이터(필요하면 켬) → 앱 설치·실행 |
| `start-emulator.cmd` | 에뮬레이터만 켜기 (부팅이 끝난 뒤에 `run-app.cmd`를 실행) |

PC 단위 테스트:

```powershell
powershell -ExecutionPolicy Bypass -File tools\test.ps1
```

단위 테스트 후 에뮬레이터(또는 연결된 폰)에 디버그 앱을 설치해 실행:

```powershell
powershell -ExecutionPolicy Bypass -File tools\test.ps1 -Device
```

빌드와 릴리스 APK:

```powershell
dotnet build src/MobileCal.App -f net10.0-android -t:Run
```

```powershell
powershell -ExecutionPolicy Bypass -File tools\package-android.ps1 -KeyStore D:\Keys\mobilecal.keystore
```

키 만들기부터 GitHub 릴리스까지의 전체 순서는 [docs/RELEASE.md](docs/RELEASE.md)에 있습니다.
