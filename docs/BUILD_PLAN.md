# M-MobileCal 구축 계획

> 작성일: 2026-12-02 · 기준 문서: `M-DeskCal/docs/MOBILE_ANDROID_PLAN.md`(설계 결정), `M-DeskCal/docs/AI_FEATURE_REVIEW.md`(AI 원칙)
> 이 문서는 설계 결정을 다시 논의하지 않는다. **무엇을, 어떤 순서로, 무엇을 기준으로 끝냈다고 볼지**를 정한다.
> 두 저장소 사이의 진행 상태·요청·변경 기록은 **`M-DeskCal/docs/MOBILECAL_LINK.md`(연동 진행판)** 가 기준이다. D 트랙 상태는 그 문서 3장을 본다.

### 협업 규칙 (요약 — 전문은 진행판 2장)

- D 트랙(공유 라이브러리·동기화 형식·GitHub API 전송·패키지)은 **M-DeskCal 세션**이 맡고, 이 저장소는 P 트랙만 맡는다.
- M-MobileCal 쪽은 M-DeskCal의 파일을 고치지 않는다. 공유 코드에 필요한 변경은 진행판 **4장 "요청" 표에 한 줄 추가**하거나 M-DeskCal 세션에 메시지로 알린다.
- `UseLocalDeskCal=true`이면 M-DeskCal의 **커밋되지 않은 변경도 바로 빌드에 들어간다.** 진행판 3장이 "작업 중"인 단계의 코드는 바뀔 수 있다고 보고, 그 위에 무거운 의존을 만들지 않는다.
- 커밋은 각 저장소에서 사용자 승인 후에만 한다.

---

## 0. 한눈에 보기

| 항목 | 내용 |
|---|---|
| 목표 | M-DeskCal과 **같은 GitHub 비공개 저장소 폴더(`my_calendar_sync/`)** 로 동기화되는 Android 달력 앱 |
| 기술 | .NET MAUI (`net10.0-android`), M-DeskCal의 `DeskCal.Core`·`DeskCal.Data`·`DeskCal.Sync`(·`DeskCal.Ai`) 재사용 |
| 서버 | 없음. GitHub 저장소가 허브 (REST Git Database API, fine-grained PAT) |
| 배포 | APK 직접 설치 + M-MobileCal GitHub Releases로 앱 내 업데이트 |
| 기간 | 준비 0.5주 + D 트랙(M-DeskCal) 약 3주 + P 트랙(M-MobileCal) 약 7주, 일부 병행 → **약 10주, 2027-02 중순 MVP+2차 완료 목표** |
| 첫 실사용 시점 | P2 완료(약 6주 차) — 폰에서 보고 고치고 PC와 주고받기 가능 |
| 제외 | 바탕화면 고정, MCP 서버, Ollama, 인쇄·Excel, CalDAV, 의미 검색(임베딩) |
| 선택(P6) | 온디바이스 LLM 폴백 — MVP 이후, 규칙 해석기로 부족할 때만 (6장) |

---

## 1. 현재 상태 점검 (2026-12-02 확인)

### 1.1 M-DeskCal

| 항목 | 상태 | 조치 |
|---|---|---|
| D0 동기화 분리(`CalendarFolderSync`, `ICalendarFolderRemote`, `DeskCal.Sync.Git`) | 구현됨, **커밋 안 됨** (수정 4개, 이동 3개, 새 파일 4개 — `MOBILE_ANDROID_PLAN.md` 포함) | 준비 단계 첫 작업으로 테스트 통과 확인 후 커밋 |
| 공유 라이브러리 대상 | Core·Data·Sync·Ai 모두 `net10.0` | 그대로 사용 가능 |
| Windows 전용 코드 | `DeskCal.Data/StartupRegistration.cs`만 (`[SupportedOSPlatform("windows")]`) | 호출만 안 하면 됨 |
| 외부 패키지 | `Microsoft.Data.Sqlite 10.0.14`만 | Android에서 SQLitePCLRaw 번들로 동작 (P0에서 확인) |
| 버전 | `0.1.0-beta.1` (Directory.Build.props, 전 프로젝트 공통) | 패키지 버전도 이 값을 따름 |
| 전송 계약 | `ICalendarFolderRemote.FetchAsync` / `PushAsync` → `Pushed`·`NothingToPush`·`Overtaken` | D3 `GitHubApiFolder`가 이것만 구현 |
| 수정 시각 없는 레코드 | countdowns·series·timetable (`updatedAt` 없음) | D2 |
| 자연어 해석 | `KoreanEventParser`(규칙) → `LlmEventParser`(폴백, 상대 표현 스키마) → `DateResolver` | 모바일은 규칙 해석기부터 (P4) |

### 1.2 이 PC의 개발 환경

| 도구 | 상태 | 필요 조치 |
|---|---|---|
| .NET SDK | 10.0.400 설치됨 | — |
| .NET 워크로드 | **없음** | `dotnet workload install maui-android` |
| JDK | Temurin 21 설치됨 | P0에서 .NET for Android 10과 호환되는지 빌드로 확인 |
| Android SDK·adb | **없음** | `-t:InstallAndroidDependencies`로 설치 (2.1절) |
| GitHub CLI(`gh`) | **없음** (GitHub Desktop만 있음) | P5 릴리스 자동화 전에 `winget install GitHub.cli` |
| 실제 Android 폰 | 미확인 | USB 디버깅을 켠 폰 1대 (에뮬레이터보다 알림·Doze 시험에 유리) |

---

## 2. 준비 단계 (2026-12-02 ~ 12-04, 0.5주)

| # | 작업 | 완료 기준 |
|---|---|---|
| R1 | M-DeskCal에서 `dotnet test` 실행 → D0 변경 커밋 (**M-DeskCal 세션 담당**, 사용자 승인 대기) | 테스트 1003개 통과(확인됨), 커밋 완료 |
| R2 | Android 빌드 환경 설치 (2.1) | 빈 MAUI 앱이 폰에서 실행됨 |
| R3 | GitHub: **시험용 비공개 저장소** `deskcal-sync-test` 생성 (실사용 저장소와 분리) | PC 데스크톱 앱이 이 저장소로 1회 동기화 |
| R4 | fine-grained PAT 발급: 시험 저장소 1개, Contents 읽기/쓰기, 만료 90일 | 토큰을 비밀번호 관리자에 보관 (저장소·문서에 기록 금지) |
| R5 | M-MobileCal 비공개 GitHub 저장소 생성, `git init`, `.gitattributes` 작성 | 빈 저장소 + 이 문서 커밋. 이 PC의 git은 `core.autocrlf=true`이므로 **바이트 비교용 파일(복사해 온 정답 파일 등)은 `-text`로 지정**해 줄바꿈 변환을 막는다 |
| R6 | 확정 결정 기록 (2.2) | 이 문서 2.2절에 값이 채워짐 |

### 2.1 Android 빌드 환경 설치 명령

```powershell
dotnet workload install maui-android
```

```powershell
dotnet new maui -n Probe -o $env:TEMP\Probe
```

```powershell
dotnet build $env:TEMP\Probe -t:InstallAndroidDependencies -f net10.0-android "-p:AndroidSdkDirectory=$env:LOCALAPPDATA\Android\Sdk" "-p:AcceptAndroidSDKLicenses=True"
```

```powershell
dotnet build $env:TEMP\Probe -t:Run -f net10.0-android
```

### 2.2 처음에 확정할 값 (바꾸면 비용이 큰 것)

| 결정 | 권장값 | 이유 |
|---|---|---|
| 앱 패키지 이름(applicationId) | `com.mdeskcal.mobilecal` | 서명 키와 함께 **영구 고정**. 개발자 인증(2027) 등록 단위 |
| 서명 키 | P5에서 1회 생성, 두 곳 이상 백업 | 잃으면 덮어 설치 불가 |
| minSdk / targetSdk | 26 / 36 | 8.0 이상, Play 요건과 동일 |
| 동기화 폴더 | `my_calendar_sync` | 데스크톱 기본값과 동일 |
| UI 방식 | MAUI XAML + `CommunityToolkit.Mvvm` | Blazor Hybrid는 WebView 비용이 크고 위젯·알림과 거리가 멂 |
| 월 달력 그리기 | `GraphicsView`(Microsoft.Maui.Graphics)로 직접 그림 | 42칸 × 여러 줄 텍스트를 `CollectionView`로 만들면 스크롤·전환이 느림. 데스크톱 `BoardLayout` 계산을 그대로 씀 |

---

## 3. 저장소 구조 (M-MobileCal)

```
M-MobileCal/
├─ M-MobileCal.slnx
├─ Directory.Build.props        앱 버전, DeskCalVersion, UseLocalDeskCal 스위치
├─ nuget.config                 로컬 피드 D:\Dev\packages (D4 이후)
├─ src/
│  ├─ MobileCal.Services/       net10.0 — 화면과 무관한 앱 로직 (테스트 가능)
│  │  ├─ AppDb.cs               DeskCalDb 1개 생성·Migrate·백업 경로
│  │  ├─ SyncCoordinator.cs     한 번에 한 라운드만(SemaphoreSlim), 백오프, 마지막 결과 기록
│  │  ├─ SyncSettings.cs        저장소 주소·폴더·기기 이름 (토큰은 ITokenStore 경유)
│  │  ├─ ReminderPlan.cs        ReminderPlanner → "다음 N개 알림" 목록 (IAlarmSink로 출력)
│  │  ├─ UpdateCheck.cs         GitHub Releases 버전 비교·sha256 대조
│  │  └─ ViewModels/            월 달력·날짜 상세·일정 편집·디데이·설정
│  └─ MobileCal.App/            net10.0-android — MAUI
│     ├─ Pages/                 XAML 화면
│     ├─ Controls/MonthView.cs  GraphicsView 기반 월 달력
│     └─ Platforms/Android/
│        ├─ SyncWorker.cs       WorkManager 작업 → SyncCoordinator
│        ├─ AlarmSink.cs        AlarmManager.setExactAndAllowWhileIdle
│        ├─ AlarmReceiver.cs    알림 표시, BootReceiver·시간 변경 시 재등록
│        ├─ SecureTokenStore.cs SecureStorage (Keystore)
│        ├─ TodayWidget.cs      AppWidgetProvider + RemoteViews
│        └─ ApkInstaller.cs     PackageInstaller 세션
├─ tests/MobileCal.Tests/       net10.0 xUnit — Services만 참조 (에뮬레이터 없이 실행)
├─ tools/package-android.ps1    APK + .sha256
└─ docs/BUILD_PLAN.md · TEST_CHECKLIST.md · INSTALL.md
```

- **Services를 별도 net10.0 프로젝트로 두는 이유**: Android 의존 없는 로직(동기화 조정, 알림 계획, 화면 상태)을 PC에서 바로 테스트하기 위해. Android API는 `IAlarmSink`·`ITokenStore`·`IScheduler` 같은 좁은 인터페이스 뒤에 둔다.
- **`UseLocalDeskCal=true`**(개발 중 기본값): `..\M-DeskCal\src\DeskCal.*` 프로젝트를 직접 참조. D4 이후 릴리스 빌드는 `false`로 패키지를 참조.
- 공통 코드에 고칠 곳이 생기면 **M-DeskCal에서 고치고 테스트**한다. M-MobileCal에 복사해 고치지 않는다.

---

## 4. 단계별 계획

### 4.1 일정표

| 주차 | 기간 | D 트랙 (M-DeskCal) | P 트랙 (M-MobileCal) |
|---|---|---|---|
| 0 | 12/02–12/04 | R1 D0 커밋 | R2–R6 준비 |
| 1 | 12/07–12/11 | **D1** 형식 명세·골든 픽스처·계약 테스트 | **P0** 골격·자체 점검 화면 |
| 2 | 12/14–12/18 | **D2** 스키마 v12 `updated_at` | P0 마무리 (MonthView 초안) |
| 3 | 12/21–12/24 | **D3** GitHubApiFolder (1) | — |
| 4 | 12/28–01/01 | D3 (2) + SyncProbe 교차 시험 | — |
| 5 | 01/04–01/08 | **D4** 패키지화 · **D5** 데스크톱 빠른 동기화 | **P1** 동기화 연결 |
| 6–7 | 01/11–01/22 | (공통 코드 수정 대응) | **P2** 핵심 화면 → **첫 실사용** |
| 8 | 01/25–01/29 | | **P3** 알림·위젯 |
| 9–10 | 02/01–02/12 | | **P4** 2차 기능 |
| 11 | 02/15–02/19 | | **P5** 배포·앱 내 업데이트 |
| (선택) | 이후 | | **P6** 온디바이스 LLM 폴백 |

연말 연휴로 3~4주 차가 밀리면 D3 이후 전체가 같이 밀린다. D3가 가장 큰 일정 위험이다.

### 4.2 D 트랙 — M-DeskCal 준비

**D1. 동기화 형식 명세·계약 테스트 (0.5주)**
- `docs/SYNC_FORMAT.md`: 폴더 구조, `format.json`, 종류별(items·events·countdowns·notes·series·tags·timetable·holidays) 필드와 형식, 정규화 규칙(이스케이프·줄바꿈·들여쓰기·필드 순서), 파일 이름 규칙(`PathFor`, 안전하지 않은 id → 해시), 병합·삭제 규칙, 호환 정책(필드 추가 허용 / 의미 변경 시 버전 올림)
- `tests/DeskCal.Tests/fixtures/sync-format-v1/`: 종류별 정답 파일 (모르는 필드 포함 사례 1개 이상, `.gitattributes`에서 `-text`)
- 계약 테스트: 픽스처 읽기 → 다시 쓰기 = 원본 바이트 / DB 왕복 후 동일
- **완료 기준**: 직렬화 코드를 한 글자 바꾸면 계약 테스트가 실패한다

**D2. 수정 시각 보완 — 스키마 v12 (0.5주)**
- countdowns·item_series·timetable에 `updated_at` 컬럼, 동기화 레코드에 `updatedAt`
- 마이그레이션은 기존 행에 현재 시각을 넣지 말고 0으로 둔다(모든 기기에서 첫 동기화가 같은 값을 쓰도록)
- **완료 기준**: 두 기기 시뮬레이션에서 같은 디데이를 고치면 나중 수정이 남는 테스트 통과, D1 픽스처를 v12 기준으로 갱신

**D3. GitHub API 전송 `GitHubApiFolder` (1~1.5주)**
- `ICalendarFolderRemote` 구현: ref 조회(ETag/304), commit → tree → 폴더 tree(recursive), 바뀐 blob만 수신(로컬 blob 캐시), 첫 수신은 zipball
- Push: `POST /git/trees`(base_tree, 삭제는 `sha:null`) → `POST /git/commits` → `PATCH /git/refs`(force:false), 422 → `Overtaken`
- 오류: 401(토큰 만료·폐기) / 404(저장소·권한) / 403·429(한도, `Retry-After`) / 네트워크 → `GitException(isTransientNetwork)`
- 저장소가 공개면 거부
- 시험: 가짜 GitHub HTTP 핸들러 단위 테스트, `MemoryFolderRemote`와 같은 계약 테스트
- `tools/SyncProbe`(콘솔): 임시 DB + `GitHubApiFolder`로 폰을 흉내
- **완료 기준(교차 시험)**: 시험 저장소에서 PC(git CLI) ↔ SyncProbe(API)를 번갈아 20라운드 돌려 **빈 커밋·핑퐁 0회, 양쪽 레코드 해시 일치**

**D4. 공유 라이브러리 패키지화 (0.5주)**
- Core·Data·Sync·Ai에 PackageId·설명, App·Mcp·Sync.Git·Tests는 `IsPackable=false`
- `tools/pack-libs.ps1` → `D:\Dev\packages`
- **완료 기준**: 빈 net10.0 콘솔이 패키지만으로 DB 생성 + SyncProbe 1라운드 성공

**D5. 데스크톱 빠른 동기화 (2~3일)**
- 편집 후 1~2분 지연 동기화(연속 편집 묶음), 시작 직후 1회
- **완료 기준**: PC 편집이 대부분 3분 안에 저장소에 올라감

### 4.3 P 트랙 — M-MobileCal

**P0. 골격 (1주, D1과 병행)**
- 3장 구조 생성, `UseLocalDeskCal=true`, 앱 시작 시 `AppDb` 생성·`Migrate()`
- **자체 점검 화면**(디버그 메뉴): 음력(윤달 포함)·24절기 시각·대체공휴일·반복 규칙 표본을 데스크톱 테스트 기대값과 비교, `CalendarSnapshot.Collect` 결과 해시를 표시
- D1 정답 파일(`sync-format-v1/`)을 앱 자산으로 넣어 **폰에서 읽기 → 다시 쓰기 = 원본 바이트**인지 확인 (D1 완료 후 추가)
- 확인할 것: `KoreanLunisolarCalendar`와 한국어 문자열 비교가 Android에서 같은 결과를 내는지(세계화 불변 모드 `InvariantGlobalization`은 켜지 않음), SQLite WAL 동작
- **완료 기준**: 실제 폰에서 점검 항목이 전부 일치

**P1. 동기화 연결 (0.5~1주, D3·D4 이후)**
- 설정 화면: 저장소 주소, 토큰(SecureStorage), 폴더, 기기 이름, 지금 동기화, 마지막 결과(`GitSyncReport.Summary()`)
- `SyncCoordinator`: 한 번에 한 라운드, 실패 시 지수 백오프, 401이면 자동 동기화 중지 후 재입력 요청
- 트리거: WorkManager 15분(네트워크 조건), 앱 실행·전경 복귀, 편집 후 5~10초, 당겨서 새로고침
- 백업: 반영 전 DB 복사, 최근 10개 유지 / 토큰은 `dataExtractionRules`로 백업 제외
- **완료 기준**: 시험 저장소의 PC 데이터가 폰 DB에 들어오고, 폰에서 SyncProbe로 만든 변경이 PC에 반영됨

**P2. 핵심 화면 (2주)**
- 월 달력(`MonthView`): 음력·공휴일·절기·기념일, 일정 막대, 할 일 줄, 스와이프 월 이동, 오늘 이동
- 날짜 상세: 할 일 추가·수정·완료·색·반복·알림·삭제/되돌리기 (`ItemRepository`, `ItemSeries`, `LineReconciler`)
- 일정 편집기: 시간·종일·여러 날·반복(+이 날만/이후/전체)·알림, 겹침 경고 (`EventSeriesService`, `EventConflicts`)
- 디데이 목록 (`CountdownCalc`)
- **완료 기준**: 4.4의 양방향 시나리오 S1~S6 통과 → **실사용 시작**(실제 동기화 저장소로 전환, 별도 토큰 발급)

**P3. 알림·위젯 (1주)**
- `ReminderPlan`으로 다음 N개(예: 30개 또는 7일치)를 AlarmManager에 등록, `USE_EXACT_ALARM`, `POST_NOTIFICATIONS` 요청
- 재등록 시점: 부팅, 시간·시간대 변경, 앱 업데이트, 동기화 후, 편집 후
- "이 기기에서 알림 받기"(기본 켬) — `fired_at`이 기기별이라 PC와 폰이 둘 다 울릴 수 있음
- 홈 위젯: 오늘 / 이번 주 (동기화 후 갱신)
- **완료 기준**: 재부팅 후에도 알림이 울림, Doze 상태에서 정시 ±1분, 위젯이 동기화 직후 바뀜

**P4. 2차 기능 (1~2주)**
- 메모, 시간표, 태그, 검색(`SearchService`의 부분 문자열 검색)
- 빠른 입력: `DeskCal.Ai` 참조, `KoreanEventParser` → `DateResolver` → **확인 카드** → 저장. 해석 실패는 일정 편집기로 연결
- 음성 입력(선택): `SpeechRecognizer` 결과를 같은 빠른 입력에 넣음
- 생체 인증 잠금, 다크 모드
- **완료 기준**: 데스크톱 `KoreanEventParser` 테스트 문장이 폰에서 같은 결과

**P5. 배포·앱 내 업데이트 (3~4일)**
- 서명 키 생성·백업, `tools/package-android.ps1`(APK + `.sha256`), `versionCode = 주*10000 + 부*100 + 수`
- M-MobileCal Releases 업로드, 앱 내 업데이트(ETag → 버전 비교 → 다운로드 → sha256 → PackageInstaller)
- `docs/INSTALL.md`: 자동 차단기·Play 프로텍트 안내, 토큰 발급·폐기 방법
- **완료 기준**: 실제 폰에서 0.1.0 → 0.1.1 업데이트가 앱 안에서 끝나고 데이터 유지

### 4.4 양방향 동기화 시나리오 (P1~P3에서 반복)

| # | 시나리오 | 기대 결과 |
|---|---|---|
| S1 | PC에서 할 일 추가 → 폰 동기화 | 폰에 나타남, 커밋 1개 |
| S2 | 폰에서 일정 수정 → PC 동기화 | PC에 반영, 이후 양쪽 다시 동기화해도 새 커밋 없음 |
| S3 | 둘 다 오프라인으로 서로 다른 항목 수정 → 차례로 동기화 | 둘 다 남음 |
| S4 | 같은 항목을 양쪽에서 수정 | 나중 수정이 남음 (D2 이후 디데이·시간표 포함) |
| S5 | PC 삭제 vs 폰 수정 | 삭제가 더 늦을 때만 삭제 |
| S6 | 반복 할 일(매주)을 양쪽에서 각자 펼침 | 같은 id → 중복 없음 |
| S7 | 폰과 PC가 동시에 push | 한쪽 `Overtaken` → 재시도 후 수렴 |
| S8 | 토큰 폐기 | 폰이 동기화를 멈추고 재입력 안내, 로컬 편집은 유지 |
| S9 | 비행기 모드에서 편집 → 복귀 | 복귀 직후 동기화 |

---

## 5. 품질 기준

| 층 | 방법 | 위치 |
|---|---|---|
| 공통 로직 | 기존 테스트 1003개 + D1 계약 테스트 + D3 가짜 서버 테스트 | M-DeskCal |
| 교차 호환 | SyncProbe ↔ 데스크톱 20라운드, 핑퐁 0 | M-DeskCal `tools/SyncProbe` |
| 앱 로직 | `MobileCal.Tests` (net10.0, 에뮬레이터 불필요) | M-MobileCal |
| 기기 동작 | 자체 점검 화면 + `TEST_CHECKLIST.md`(4.4 시나리오, 알림, 위젯, 업데이트) | 실제 폰 |
| 성능 목표 | 콜드 스타트 2초 이하, 월 전환 100ms 이하, 변화 없는 동기화 요청 1회 | 실제 폰 |

모든 마일스톤은 **실제 폰에서 완료 기준을 확인해야 끝난다.** 빌드 성공만으로 완료 처리하지 않는다.

---

## 6. (선택) P6 — 온디바이스 LLM 폴백

MVP 이후, P4 빠른 입력을 실사용해 **규칙 해석기가 놓치는 문장이 실제로 많을 때만** 진행한다.

- 원칙(데스크톱과 같음): 모델은 **상대 표현 JSON**만 출력(`LlmEventParser.Schema` — `date_kind`·`week_offset`·`weekday`…), 날짜 계산은 `DateResolver`, 값 검증·반복/알림 단어 확인은 기존 코드, 저장 전 확인 카드
- 구현: LiteRT-LM(Kotlin API)을 얇은 Kotlin 래퍼 AAR로 감싸고 .NET for Android 바인딩 → `ILlmClient` 구현. 그러면 `LlmEventParser`를 고치지 않고 재사용
- 모델: 소형 Gemma 계열 후보를 데스크톱 해석기 테스트 문장으로 비교(한국어 정확도·지연·메모리). 사전 체험은 Google AI Edge Gallery 앱으로
- 배포: 모델은 APK에 넣지 않고 설정에서 선택 다운로드(수백 MB~수 GB). 받을 위치와 모델 라이선스 조건을 착수 전에 확정
- 조건: RAM이 충분한 기기에서만 켜기, 입력할 때만 추론
- Gemini Nano(ML Kit GenAI)는 지원 기기가 제한되어 보류

---

## 7. 위험과 대응 (MOBILE_ANDROID_PLAN.md 10장에 추가되는 것)

| 위험 | 대응 |
|---|---|
| D0이 커밋되지 않은 상태에서 다음 작업이 섞임 | R1에서 먼저 커밋 (M-DeskCal 세션) |
| 로컬 소스 참조라 작업 중인 공유 코드가 모바일 빌드를 깨뜨림 | 진행판 3장 상태 확인, 깨지면 진행판 4장에 요청 |
| JDK 21 / Android SDK 버전 불일치로 첫 빌드 실패 | R2에서 빈 앱으로 먼저 확인, 필요하면 Microsoft OpenJDK 17 추가 설치 |
| MAUI 월 달력이 느림 | 처음부터 `GraphicsView`로 직접 그림, P2 초반에 실제 폰으로 측정 |
| WorkManager·AlarmManager를 C#에서 다루기 | AndroidX 바인딩 패키지 사용, 플랫폼 코드는 `Platforms/Android`에만 둠 |
| 시험 저장소와 실사용 저장소를 혼동 | 설정 화면에 저장소 이름을 크게 표시, P2 완료 전엔 시험 저장소만 사용 |
| 연말 연휴로 D3 지연 | P0·MonthView를 먼저 진행해 P 트랙이 놀지 않게 함 |
| 동기화 폴더 형식을 P1 이후에 바꿔야 함 | D1·D2를 P1 전에 끝냄, 이후 변경은 `format.json` 버전 정책 |

---

## 8. 이번 주에 할 일

1. (M-DeskCal 세션) D0 커밋 — 사용자 승인 대기 (R1), D1 착수 (2026-12-02 시작됨)
2. `maui-android` 워크로드와 Android SDK 설치, 빈 앱을 폰에서 실행 (R2)
3. 시험용 비공개 저장소와 토큰 준비, 데스크톱 앱으로 1회 동기화 (R3·R4)
4. M-MobileCal 저장소 생성, `.gitattributes`, 이 문서 커밋 (R5)
5. R2가 끝나는 대로 P0(골격) 착수 — D1과 병행
