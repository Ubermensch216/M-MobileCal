using DeskCal.Core;
using MobileCal.App.Controls;
using MobileCal.Services;

namespace MobileCal.App.Pages;

/// <summary>Base for pages that rebuild a simple list whenever the calendar changes.</summary>
public abstract class ListPage : ContentPage
{
    protected readonly VerticalStackLayout List = new() { Padding = new Thickness(0, 0, 0, 24) };

    protected ListPage() => Content = new ScrollView { Content = List };

    protected override void OnAppearing()
    {
        base.OnAppearing();
        AppHost.App.CalendarChanged += Changed;
        Rebuild();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        AppHost.App.CalendarChanged -= Changed;
    }

    private void Changed() => MainThread.BeginInvokeOnMainThread(Rebuild);

    private void Rebuild()
    {
        List.Children.Clear();
        Render();
    }

    protected abstract void Render();
}

/// <summary>D-days, nearest first (lunar dates and yearly days roll to their next occurrence, as on the desktop).</summary>
public sealed class CountdownsPage : ListPage
{
    public CountdownsPage()
    {
        Title = "디데이";
        ToolbarItems.Add(new ToolbarItem("+ 추가", null, async () => await Navigation.PushAsync(new CountdownEditorPage(null))));
    }

    protected override void Render()
    {
        var app = AppHost.App;
        var ordered = CountdownCalc.Ordered(app.Countdowns.List(), app.Today);
        if (ordered.Count == 0) List.Add(Ui.Muted("디데이가 없습니다. 오른쪽 위 + 추가를 누르세요."));
        foreach (var (cd, status) in ordered)
        {
            var badge = new Label
            {
                Text = status.Label, FontSize = 18, FontAttributes = FontAttributes.Bold, MinimumWidthRequest = 72,
                TextColor = status.Elapsed ? Colors.Gray : status.Days <= 7 ? Ui.Red : Ui.Accent, VerticalOptions = LayoutOptions.Center,
            };
            List.Add(Ui.Row(cd.Title, $"{status.Target:yyyy-MM-dd} · {status.Detail}", () => Navigation.PushAsync(new CountdownEditorPage(cd)), leading: badge));
            List.Add(Ui.Separator());
        }
    }
}

public sealed class CountdownEditorPage : ContentPage
{
    private static readonly (CountdownType Type, string Name)[] Types =
        [(CountdownType.Custom, "일반"), (CountdownType.Exam, "시험"), (CountdownType.Birthday, "생일"), (CountdownType.Memorial, "기념일"), (CountdownType.Festival, "명절")];

    public CountdownEditorPage(Countdown? existing)
    {
        Title = existing is null ? "새 디데이" : "디데이 수정";
        var title = new Entry { Text = existing?.Title, Placeholder = "이름" };
        var date = new DatePicker { Format = "yyyy-MM-dd", Date = CountdownCalc.TryParseDate(existing?.Date, out var d) ? d.ToDateTime(TimeOnly.MinValue) : DateTime.Today };
        var type = new Picker { ItemsSource = Types.Select(t => t.Name).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(Types, t => t.Type == existing?.Type)) };
        var lunar = existing?.Lunar ?? false;
        var form = new VerticalStackLayout { Padding = new Thickness(0, 8) };
        form.Add(Ui.Labeled("이름", title));
        form.Add(Ui.Labeled("날짜 (음력이면 음력 날짜)", date));
        form.Add(Ui.Labeled("종류", type));
        form.Add(Ui.SwitchRow("음력", lunar, v => lunar = v, "생일·명절을 음력으로 셉니다"));
        form.Add(Ui.Primary("저장", async () =>
        {
            string dateText = CountdownCalc.Format(DateOnly.FromDateTime(date.Date ?? DateTime.Today));
            if (CountdownCalc.Validate(title.Text, dateText, lunar) is { } problem) { await DisplayAlertAsync("저장할 수 없습니다", problem, "확인"); return; }
            var kind = Types[Math.Max(0, type.SelectedIndex)].Type;
            if (existing is null) AppHost.App.Countdowns.Add(title.Text!.Trim(), dateText, kind, lunar: lunar);
            else AppHost.App.Countdowns.Upsert(existing with { Title = title.Text!.Trim(), Date = dateText, Type = kind, Lunar = lunar });
            AppHost.Edited();
            await Navigation.PopAsync();
        }));
        if (existing is not null)
            form.Add(Ui.Plain("삭제", async () =>
            {
                if (!await DisplayAlertAsync("디데이 삭제", existing.Title, "삭제", "취소")) return;
                AppHost.App.Countdowns.Delete(existing.Id);
                AppHost.Edited();
                await Navigation.PopAsync();
            }));
        Content = new ScrollView { Content = form };
    }
}

public sealed class NotesPage : ListPage
{
    public NotesPage()
    {
        Title = "메모";
        ToolbarItems.Add(new ToolbarItem("+ 새 메모", null, async () => await Navigation.PushAsync(new NoteEditorPage(null))));
    }

    protected override void Render()
    {
        var notes = AppHost.App.Notes.List().Where(n => !n.Deleted).OrderByDescending(n => n.UpdatedAt).ToList();
        if (notes.Count == 0) List.Add(Ui.Muted("메모가 없습니다."));
        foreach (var n in notes)
        {
            string preview = n.Content.Replace('\n', ' ');
            List.Add(Ui.Row(string.IsNullOrWhiteSpace(n.Title) ? "(제목 없음)" : n.Title, preview.Length > 60 ? preview[..60] + "…" : preview,
                () => Navigation.PushAsync(new NoteEditorPage(n)), MonthDrawable.ParseColor(n.Color)));
            List.Add(Ui.Separator());
        }
    }
}

public sealed class NoteEditorPage : ContentPage
{
    public NoteEditorPage(Note? existing)
    {
        Title = existing is null ? "새 메모" : "메모";
        var title = new Entry { Text = existing?.Title, Placeholder = "제목" };
        var body = new Editor { Text = existing?.Content, Placeholder = "내용", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 240 };
        var form = new VerticalStackLayout { Padding = new Thickness(0, 8) };
        form.Add(Ui.Labeled("제목", title));
        form.Add(Ui.Labeled("내용", body));
        form.Add(Ui.Primary("저장", async () =>
        {
            var app = AppHost.App;
            if (existing is null) app.Notes.Add(title.Text?.Trim() ?? "", body.Text ?? "");
            else app.Notes.Update(existing.Id, title.Text?.Trim() ?? "", body.Text ?? "");
            AppHost.Edited();
            await Navigation.PopAsync();
        }));
        if (existing is not null)
            form.Add(Ui.Plain("삭제", async () =>
            {
                AppHost.App.Notes.SoftDelete(existing.Id);
                AppHost.Edited();
                await Navigation.PopAsync();
            }));
        Content = new ScrollView { Content = form };
    }
}

public sealed class MorePage : ContentPage
{
    public MorePage()
    {
        Title = "더보기";
        var list = new VerticalStackLayout();
        void Link(string title, string detail, Func<Page> make)
        {
            list.Add(Ui.Row(title, detail, () => Navigation.PushAsync(make())));
            list.Add(Ui.Separator());
        }
        Link("빠른 입력", "\"내일 오후 3시 치과\"처럼 문장으로 일정 등록", () => new QuickInputPage(AppHost.App.Today));
        Link("검색", "할 일과 일정 찾기", () => new SearchPage());
        Link("시간표", "주간 수업 시간표", () => new TimetablePage());
        Link("설정", "동기화 · 알림 · 잠금 · 화면 · 업데이트", () => new SettingsPage());
        Link("자체 점검", "음력·절기·공휴일·동기화 형식이 PC와 같은지 확인", () => new SelfCheckPage());
        Content = new ScrollView { Content = list };
    }
}

/// <summary>Covers the screen until the app lock is passed.</summary>
public sealed class LockPage : ContentPage
{
    public LockPage()
    {
        Content = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Children = { new Label { Text = "🔒", FontSize = 48, HorizontalOptions = LayoutOptions.Center }, Ui.Muted("M-MobileCal이 잠겨 있습니다.", 15) },
        };
    }

    public Task<bool> AskRetryAsync() => DisplayAlertAsync("잠금 해제 실패", "다시 시도할까요?", "다시 시도", "닫기");

    protected override bool OnBackButtonPressed() => true;
}
