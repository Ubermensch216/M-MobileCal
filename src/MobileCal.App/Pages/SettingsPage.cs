using DeskCal.Sync;
using MobileCal.Services;
using MobileCal.Services.Sync;
using MobileCal.Services.Update;

namespace MobileCal.App.Pages;

public sealed class SettingsPage : ContentPage
{
    private readonly Label _syncStatus = Ui.Muted("");
    private readonly Label _updateStatus = Ui.Muted("");

    public SettingsPage()
    {
        Title = "설정";
        var sync = AppHost.Sync;
        var cfg = sync.Config;
        var repo = new Entry { Text = cfg.RepoUrl, Placeholder = "https://github.com/아이디/저장소.git", Keyboard = Keyboard.Url };
        var folder = new Entry { Text = cfg.Folder };
        var device = new Entry { Text = cfg.DeviceName, Placeholder = "예: 갤럭시 S25" };
        var token = new Entry { IsPassword = true, Placeholder = "새 토큰을 입력할 때만 (저장된 토큰은 보이지 않음)" };
        bool auto = cfg.AutoSync;

        var page = new VerticalStackLayout { Padding = new Thickness(0, 0, 0, 32) };

        page.Add(Ui.Header("동기화 (GitHub 비공개 저장소)"));
        page.Add(Ui.Muted("PC의 M-DeskCal과 같은 저장소·같은 폴더를 쓰면 할 일·일정·디데이·메모·시간표가 합쳐집니다. 토큰은 저장소 1개에 Contents 읽기/쓰기만 허용한 fine-grained 토큰을 쓰세요.", 12));
        page.Add(Ui.Labeled("저장소 주소", repo));
        page.Add(Ui.Labeled("폴더 (PC와 같게)", folder));
        page.Add(Ui.Labeled("이 기기 이름 (커밋 메시지에 표시)", device));
        page.Add(Ui.Labeled("GitHub 토큰", token));
        page.Add(Ui.SwitchRow("자동 동기화", auto, v => auto = v, "15분마다·앱을 열 때·고친 직후"));
        page.Add(Ui.Primary("저장", async () =>
        {
            var next = new SyncConfig(repo.Text ?? "", string.IsNullOrWhiteSpace(folder.Text) ? CalendarFolderLayout.DefaultFolder : folder.Text, device.Text ?? "Android", auto);
            if (!next.IsConfigured) { await DisplayAlertAsync("저장소 주소", "https://github.com/아이디/저장소 형식으로 입력하세요.", "확인"); return; }
            if (!CalendarFolderLayout.IsValidFolder(next.Folder)) { await DisplayAlertAsync("폴더", "폴더 이름에 쓸 수 없는 문자가 있습니다.", "확인"); return; }
            sync.Config = next;
            if (!string.IsNullOrWhiteSpace(token.Text)) { await sync.SaveTokenAsync(token.Text); token.Text = ""; }
            await Ui.Toast("저장했습니다.");
            RenderSync();
        }));
        page.Add(Ui.Plain("지금 동기화", async () =>
        {
            if (!sync.Config.IsConfigured) { await DisplayAlertAsync("동기화", "먼저 저장소 주소를 입력하고 저장하세요.", "확인"); return; }
            _syncStatus.Text = "동기화하는 중…";
            var report = await sync.RunAsync(SyncTrigger.User);
            RenderSync();
            if (report is not null && report.Warnings.Count > 0) await DisplayAlertAsync("동기화 경고", string.Join("\n", report.Warnings), "확인");
        }));
        page.Add(Ui.Plain("토큰 지우기", async () =>
        {
            if (!await DisplayAlertAsync("토큰 지우기", "이 폰에 저장된 GitHub 토큰을 지웁니다. 휴대폰을 잃어버렸다면 GitHub 설정에서 토큰을 폐기하세요.", "지우기", "취소")) return;
            await sync.SaveTokenAsync(null);
            RenderSync();
        }));
        page.Add(_syncStatus);

        page.Add(Ui.Header("알림"));
        page.Add(Ui.SwitchRow("이 기기에서 알림 받기", AppHost.Reminders.Enabled, v => AppHost.Reminders.Enabled = v,
            "PC에서도 같은 알림이 울립니다. 한쪽만 받으려면 끄세요."));
        page.Add(Ui.Muted(AlarmStatus(), 12));

        if (BiometricLock.IsSupported)
        {
            page.Add(Ui.Header("잠금"));
            page.Add(Ui.SwitchRow("앱 잠금 (지문·얼굴·화면 잠금)", Prefs.LockEnabled, v => Prefs.LockEnabled = v));
        }

        page.Add(Ui.Header("화면"));
        var theme = new Picker { ItemsSource = new[] { "시스템 설정", "밝게", "어둡게" }, SelectedIndex = Prefs.Theme switch { AppTheme.Light => 1, AppTheme.Dark => 2, _ => 0 } };
        theme.SelectedIndexChanged += (_, _) => App.SetTheme(theme.SelectedIndex switch { 1 => AppTheme.Light, 2 => AppTheme.Dark, _ => AppTheme.Unspecified });
        page.Add(Ui.Labeled("테마", theme));
        var firstDay = new Picker { ItemsSource = new[] { "일요일", "월요일" }, SelectedIndex = Prefs.FirstDay == DayOfWeek.Monday ? 1 : 0 };
        firstDay.SelectedIndexChanged += (_, _) =>
        {
            Prefs.FirstDay = firstDay.SelectedIndex == 1 ? DayOfWeek.Monday : DayOfWeek.Sunday;
            Widgets.UpdateAll(AppHost.Context);
        };
        page.Add(Ui.Labeled("한 주의 시작", firstDay));
        int[] opacities = [100, 85, 60, 30, 0];
        var widgetBg = new Picker
        {
            ItemsSource = new[] { "불투명", "조금 투명", "반투명", "많이 투명", "투명" },
            SelectedIndex = Math.Max(0, Array.IndexOf(opacities, Prefs.WidgetOpacity)),
        };
        widgetBg.SelectedIndexChanged += (_, _) =>
        {
            if (widgetBg.SelectedIndex < 0) return;
            Prefs.WidgetOpacity = opacities[widgetBg.SelectedIndex];
            Widgets.UpdateAll(AppHost.Context);
        };
        page.Add(Ui.Labeled("월간 위젯 배경", widgetBg));

        page.Add(Ui.Header("앱 업데이트 (GitHub Releases)"));
        var updateRepo = new Entry { Text = Prefs.UpdateRepo, Placeholder = "https://github.com/아이디/M-MobileCal", Keyboard = Keyboard.Url };
        updateRepo.Unfocused += (_, _) => Prefs.UpdateRepo = updateRepo.Text ?? "";
        page.Add(Ui.Labeled("앱 저장소 (비우면 확인 안 함)", updateRepo));
        page.Add(Ui.SwitchRow("베타 버전 받기", Prefs.BetaUpdates, v => Prefs.BetaUpdates = v));
        page.Add(Ui.Plain("업데이트 확인", () => { Prefs.UpdateRepo = updateRepo.Text ?? ""; return CheckUpdate(); }));
        page.Add(_updateStatus);

        page.Add(Ui.Header("정보"));
        page.Add(Ui.Muted($"M-MobileCal {AppInfo.Current.VersionString} (빌드 {AppInfo.Current.BuildString})\n" +
                          $"DeskCal 라이브러리 {AppHost.DeskCalVersion}\n" +
                          $"데이터 스키마 v{AppHost.App.Db.SchemaVersion()} · 동기화 형식 v{CalendarFolderLayout.FormatVersion}"));

        Content = new ScrollView { Content = page };
        RenderSync();
    }

    private void RenderSync()
    {
        var s = AppHost.Sync.Status;
        _syncStatus.Text = (s.NeedsToken ? "⚠ 토큰이 없거나 거부되어 자동 동기화를 멈췄습니다. 토큰을 다시 입력하세요.\n" : "")
                           + (s.LastSuccessLocal is { } t ? $"마지막 성공: {t:yyyy-MM-dd HH:mm}\n" : "")
                           + "결과: " + s.LastResult
                           + (string.IsNullOrEmpty(s.LastDetail) ? "" : "\n\n상세: " + s.LastDetail);
    }

    private static string AlarmStatus()
    {
        var ctx = AppHost.Context;
        var am = (Android.App.AlarmManager)ctx.GetSystemService(Android.Content.Context.AlarmService)!;
        bool exact = !OperatingSystem.IsAndroidVersionAtLeast(31) || am.CanScheduleExactAlarms();
        var nm = (Android.App.NotificationManager)ctx.GetSystemService(Android.Content.Context.NotificationService)!;
        var next = AppHost.Reminders.Reschedule();
        return (nm.AreNotificationsEnabled() ? "알림 허용됨" : "⚠ 알림이 꺼져 있습니다 (Android 설정 → 앱 → M-MobileCal → 알림)")
               + " · " + (exact ? "정시 알림 가능" : "⚠ 정확한 알람 권한 없음 (조금 늦게 울릴 수 있음)")
               + (next is { } n ? $"\n다음 알림: {n:M/d HH:mm}" : "\n예정된 알림 없음");
    }

    private async Task CheckUpdate()
    {
        if (string.IsNullOrWhiteSpace(Prefs.UpdateRepo)) { _updateStatus.Text = "앱 저장소 주소를 입력하세요."; return; }
        _updateStatus.Text = "확인하는 중…";
        AppVersion.TryParse(AppInfo.Current.VersionString, out var current);
        string? token = await new SecureTokenStore().GetAsync();
        var checker = new UpdateChecker(AppHost.Http);
        var update = await checker.CheckAsync(Prefs.UpdateRepo, token, current, Prefs.BetaUpdates, CancellationToken.None);
        if (update is null) { _updateStatus.Text = $"최신 버전입니다 ({current})."; return; }
        _updateStatus.Text = $"새 버전 {update.Version}";
        if (!await DisplayAlertAsync($"새 버전 {update.Version}", string.IsNullOrWhiteSpace(update.Notes) ? "업데이트할까요?" : update.Notes, "업데이트", "나중에")) return;
        if (!ApkInstaller.CanInstall(AppHost.Context))
        {
            await DisplayAlertAsync("설치 허용 필요", "다음 화면에서 'M-MobileCal에서 앱 설치 허용'을 켠 뒤 다시 업데이트를 누르세요.", "확인");
            ApkInstaller.OpenInstallPermissionSettings(AppHost.Context);
            return;
        }
        var progress = new Progress<double>(p => _updateStatus.Text = $"내려받는 중… {p:P0}");
        string path = await checker.DownloadAsync(update, token, Path.Combine(FileSystem.CacheDirectory, "update"), progress, CancellationToken.None);
        _updateStatus.Text = "체크섬 확인 완료 — 설치 화면을 엽니다.";
        ApkInstaller.Install(AppHost.Context, path);
    }
}
