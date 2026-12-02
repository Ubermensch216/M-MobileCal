using System.Reflection;
using System.Text;
using DeskCal.Core;
using MobileCal.App.Controls;
using MobileCal.Services;

namespace MobileCal.App.Pages;

/// <summary>Sentence → confirmation card → saved. A sentence without a date goes to the editor instead (nothing is guessed).</summary>
public sealed class QuickInputPage : ContentPage
{
    private readonly DateOnly _fallbackDay;
    private readonly Entry _input = new() { Placeholder = "예: 다음 주 화요일 오후 3시 팀 회의 1시간, 15분 전 알림", ReturnType = ReturnType.Go };
    private readonly VerticalStackLayout _card = new();
    private DeskCal.Data.EventDraft? _draft;

    public QuickInputPage(DateOnly fallbackDay)
    {
        _fallbackDay = fallbackDay;
        Title = "빠른 입력";
        _input.Completed += async (_, _) => await Ui.Guard(Parse);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(0, 12),
                Children =
                {
                    Ui.Labeled("문장", _input), Ui.Primary("해석", Parse), _card,
                    Ui.Muted("날짜·시각·반복·알림은 PC 앱과 같은 규칙 해석기가 계산합니다. 날짜를 찾지 못하면 저장하지 않고 일정 편집기를 엽니다."),
                },
            },
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _input.Focus();
    }

    private async Task Parse()
    {
        _card.Children.Clear();
        string text = _input.Text?.Trim() ?? "";
        if (text.Length == 0) return;
        var result = QuickInput.Parse(text, AppHost.App.Today);
        _draft = QuickInput.ToDraft(result.Event);
        if (_draft is null)
        {
            _card.Add(Ui.Muted(result.Problem ?? "날짜를 찾지 못했습니다."));
            _card.Add(Ui.Plain("일정 편집기에서 입력", () => Navigation.PushAsync(new EventEditorPage(null, _fallbackDay))));
            return;
        }
        var border = new Border
        {
            Stroke = Ui.Accent, StrokeThickness = 1, Padding = 12, Margin = new Thickness(16, 8),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    new Label { Text = QuickInput.Describe(_draft), FontSize = 15 },
                    new Label { Text = result.Problem is null ? "이대로 추가할까요?" : result.Problem, FontSize = 12, Opacity = 0.7 },
                },
            },
        };
        _card.Add(border);
        foreach (var note in result.Event.Notes) _card.Add(Ui.Muted("· " + note, 12));
        _card.Add(Ui.Primary("캘린더에 추가", async () =>
        {
            AppHost.App.EventSeries.Create(_draft!);
            AppHost.Edited();
            await Ui.Toast("추가했습니다: " + _draft!.Title);
            await Navigation.PopAsync();
        }));
        await Task.CompletedTask;
    }
}

public sealed class SearchPage : ContentPage
{
    private readonly VerticalStackLayout _results = new();

    public SearchPage()
    {
        Title = "검색";
        var bar = new SearchBar { Placeholder = "할 일·일정 검색 (#태그도 가능)" };
        bar.SearchButtonPressed += (_, _) => Run(bar.Text);
        bar.TextChanged += (_, e) => { if ((e.NewTextValue ?? "").Length >= 2) Run(e.NewTextValue); };
        Content = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            Children = { bar, new ScrollView { Content = _results } },
        };
        Grid.SetRow((BindableObject)((Grid)Content).Children[1], 1);
    }

    private void Run(string? text)
    {
        _results.Children.Clear();
        if (string.IsNullOrWhiteSpace(text)) return;
        var hits = AppHost.App.Search.Run(new SearchQuery(text.Trim()), 200);
        if (hits.Count == 0) { _results.Add(Ui.Muted("찾은 것이 없습니다.")); return; }
        foreach (var h in hits)
        {
            string kind = h.Kind == SearchKind.Event ? "일정" : "할 일";
            _results.Add(Ui.Row(h.Text, $"{Texts.LongDate(h.Date)} · {kind}" + (h.Repeating ? " · ↻" : ""),
                () => Navigation.PushAsync(new DayPage(h.Date)), h.Kind == SearchKind.Event ? Ui.Accent : null, strike: h.Done));
            _results.Add(Ui.Separator());
        }
    }
}

/// <summary>The weekly timetable (shared with the desktop's timetable widget). Tap a cell to set its subject.</summary>
public sealed class TimetablePage : ContentPage
{
    private readonly Grid _grid = new() { ColumnSpacing = 1, RowSpacing = 1, Padding = new Thickness(8) };

    public TimetablePage()
    {
        Title = "시간표";
        Content = new ScrollView { Orientation = ScrollOrientation.Both, Content = _grid };
        ToolbarItems.Add(new ToolbarItem("교시 설정", null, async () => await Ui.Guard(EditConfig)));
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Render();
    }

    private void Render()
    {
        var app = AppHost.App;
        var config = app.Timetable.LoadConfig(app.Settings).Sanitized();
        var days = TimetableSchedule.Days(config);
        var slots = TimetableSchedule.Slots(config);
        var cells = app.Timetable.GetCells();
        int? current = TimetableSchedule.Current(config, TimeOnly.FromDateTime(DateTime.Now));
        var today = DateTime.Today.DayOfWeek;

        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        _grid.ColumnDefinitions.Add(new ColumnDefinition(64));
        foreach (var _ in days) _grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        _grid.RowDefinitions.Add(new RowDefinition(28));
        foreach (var _ in slots) _grid.RowDefinitions.Add(new RowDefinition(56));

        for (int c = 0; c < days.Length; c++)
            _grid.Add(new Label { Text = Texts.Weekday(days[c]), HorizontalTextAlignment = TextAlignment.Center, FontAttributes = days[c] == today ? FontAttributes.Bold : FontAttributes.None, TextColor = days[c] == today ? Ui.Accent : null }, c + 1, 0);
        for (int r = 0; r < slots.Count; r++)
        {
            var s = slots[r];
            _grid.Add(new Label { Text = $"{s.Number}교시\n{Texts.Time(s.Start)}", FontSize = 11, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center }, 0, r + 1);
            for (int c = 0; c < days.Length; c++)
            {
                var day = days[c];
                var cell = cells.FirstOrDefault(x => x.Day == day && x.Period == s.Number);
                bool now = day == today && current == s.Number;
                var box = new Border
                {
                    BackgroundColor = (MonthDrawable.ParseColor(cell?.Color) ?? Colors.Gray).WithAlpha(cell is null ? 0.08f : 0.25f),
                    Stroke = now ? Ui.Accent : Colors.Transparent, StrokeThickness = now ? 2 : 0,
                    Content = new Label { Text = cell is null ? "" : cell.Subject + (string.IsNullOrEmpty(cell.Room) ? "" : "\n" + cell.Room), FontSize = 12, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center },
                };
                var tap = new TapGestureRecognizer();
                int period = s.Number;
                tap.Tapped += async (_, _) => await Ui.Guard(() => EditCell(day, period, cell));
                box.GestureRecognizers.Add(tap);
                _grid.Add(box, c + 1, r + 1);
            }
        }
    }

    private async Task EditCell(DayOfWeek day, int period, TimetableCell? cell)
    {
        string? subject = await DisplayPromptAsync($"{Texts.Weekday(day)}요일 {period}교시", "과목 (비우면 지움)", "저장", "취소", initialValue: cell?.Subject ?? "");
        if (subject is null) return;
        string? room = string.IsNullOrWhiteSpace(subject) ? "" : await DisplayPromptAsync("강의실", null, "저장", "건너뛰기", initialValue: cell?.Room ?? "") ?? cell?.Room ?? "";
        AppHost.App.Timetable.SetCell(day, period, subject.Trim(), room.Trim(), cell?.Color);
        AppHost.Edited();
        Render();
    }

    private async Task EditConfig()
    {
        var app = AppHost.App;
        var c = app.Timetable.LoadConfig(app.Settings);
        string? periods = await DisplayPromptAsync("교시 수", null, "다음", "취소", initialValue: c.Periods.ToString(), keyboard: Keyboard.Numeric);
        if (periods is null || !int.TryParse(periods, out int p)) return;
        string? first = await DisplayPromptAsync("1교시 시작", "HH:mm", "다음", "취소", initialValue: Texts.Time(c.FirstStart));
        if (first is null || !TimeOnly.TryParseExact(first.Trim(), "H:mm", out var f)) return;
        string? minutes = await DisplayPromptAsync("수업 시간(분)", null, "다음", "취소", initialValue: c.ClassMinutes.ToString(), keyboard: Keyboard.Numeric);
        if (minutes is null || !int.TryParse(minutes, out int m)) return;
        bool weekend = await DisplayAlertAsync("주말", "토·일요일도 표시할까요?", "표시", "숨김");
        app.Timetable.SaveConfig(app.Settings, c with { Periods = p, FirstStart = f, ClassMinutes = m, ShowWeekend = weekend });
        AppHost.Edited();
        Render();
    }
}

/// <summary>P0 self check: calendar math and the sync format must come out exactly as on the PC.</summary>
public sealed class SelfCheckPage : ContentPage
{
    public SelfCheckPage()
    {
        Title = "자체 점검";
        var list = new VerticalStackLayout();
        Content = new ScrollView { Content = list };
        list.Add(Ui.Muted("점검하는 중…"));
        Task.Run(() =>
        {
            var results = SelfCheck.Run(LoadFixtures());
            MainThread.BeginInvokeOnMainThread(() =>
            {
                list.Children.Clear();
                int failed = results.Count(r => !r.Passed);
                list.Add(new Label
                {
                    Text = failed == 0 ? $"✓ {results.Count}개 항목이 모두 PC와 같습니다." : $"✗ {failed}개 항목이 PC와 다릅니다.",
                    FontSize = 17, FontAttributes = FontAttributes.Bold, TextColor = failed == 0 ? MonthDrawable.Green : Ui.Red, Margin = new Thickness(16, 16, 16, 4),
                });
                list.Add(Ui.Muted($"스키마 v{AppHost.App.Db.SchemaVersion()} · DeskCal {DeskCalVersion} · 앱 {AppInfo.Current.VersionString}"));
                foreach (var g in results.GroupBy(r => r.Group))
                {
                    list.Add(Ui.Header(g.Key));
                    foreach (var r in g)
                        list.Add(Ui.Row((r.Passed ? "✓ " : "✗ ") + r.Name, r.Passed ? r.Actual : $"기대 {r.Expected}\n실제 {r.Actual}", null));
                }
            });
        });
    }

    private static string DeskCalVersion =>
        typeof(DeskCal.Core.GitMerge).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    /// <summary>The golden files embedded at build time from M-DeskCal (logical name "fixtures/&lt;relative path&gt;").</summary>
    internal static IReadOnlyDictionary<string, string> LoadFixtures()
    {
        var asm = typeof(SelfCheckPage).Assembly;
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in asm.GetManifestResourceNames().Where(n => n.StartsWith("fixtures/", StringComparison.Ordinal) || n.StartsWith("fixtures\\", StringComparison.Ordinal)))
        {
            using var s = asm.GetManifestResourceStream(name)!;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            files[name["fixtures/".Length..].Replace('\\', '/')] = new UTF8Encoding(false, true).GetString(ms.ToArray());
        }
        return files;
    }
}
