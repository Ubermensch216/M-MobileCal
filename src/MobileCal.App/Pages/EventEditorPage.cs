using DeskCal.Core;
using DeskCal.Data;
using MobileCal.Services;

namespace MobileCal.App.Pages;

/// <summary>
/// New event or edit of an existing one (the occurrence that was tapped). A repeating event asks whether the change is for this
/// occurrence, this and the following ones, or all — the desktop's EventSeriesService does the work, so both apps agree.
/// </summary>
public sealed class EventEditorPage : ContentPage
{
    private static readonly int[] TimedPresets = [0, 5, 10, 15, 30, 60, 120, 1440];
    private static readonly int[] AllDayPresets = [0, 1440, 2880, 10080];

    private readonly string? _id;
    private readonly DateOnly _occurrence;
    private readonly DateOnly _seriesStart;
    private readonly bool _wasRepeating;
    private readonly EventDraft? _loaded;

    private readonly Entry _title = new() { Placeholder = "제목" };
    private readonly Editor _body = new() { Placeholder = "메모", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 60 };
    private readonly Switch _allDay = new();
    private readonly DatePicker _startDate = new() { Format = "yyyy-MM-dd (ddd)" };
    private readonly TimePicker _startTime = new() { Format = "HH:mm" };
    private readonly DatePicker _endDate = new() { Format = "yyyy-MM-dd (ddd)" };
    private readonly TimePicker _endTime = new() { Format = "HH:mm" };
    private readonly Picker _repeat = new() { Title = "반복" };
    private readonly Stepper _interval = new() { Minimum = 1, Maximum = 99, Increment = 1, Value = 1 };
    private readonly Label _intervalLabel = new() { VerticalOptions = LayoutOptions.Center };
    private readonly HorizontalStackLayout _weekdays = new() { Spacing = 4 };
    private readonly CheckBox[] _weekdayBoxes = new CheckBox[7];
    private readonly Picker _repeatEnd = new() { Title = "반복 끝", ItemsSource = new[] { "계속", "횟수", "날짜까지" } };
    private readonly Entry _count = new() { Keyboard = Keyboard.Numeric, Placeholder = "횟수", WidthRequest = 80 };
    private readonly DatePicker _until = new() { Format = "yyyy-MM-dd" };
    private readonly Picker _color = new() { Title = "색", ItemsSource = Ui.Palette.Select(p => p.Name).ToList() };
    private readonly VerticalStackLayout _reminderBox = new();
    private readonly Entry _reminderTime = new() { Text = "09:00", WidthRequest = 80, Keyboard = Keyboard.Numeric };
    private readonly CheckBox _done = new() { Color = Ui.Accent };
    private readonly HashSet<int> _reminders = [];
    private View _repeatDetails = null!;

    public EventEditorPage(string? id, DateOnly occurrence)
    {
        _id = id;
        _occurrence = occurrence;
        Title = id is null ? "새 일정" : "일정 수정";
        var app = AppHost.App;

        _repeat.ItemsSource = Texts.RepeatKinds.Select(k => k.Name).ToList();
        for (int i = 0; i < 7; i++)
        {
            var box = new CheckBox { Color = Ui.Accent };
            _weekdayBoxes[i] = box;
            _weekdays.Add(new VerticalStackLayout { Children = { new Label { Text = Texts.Weekday((DayOfWeek)i), HorizontalTextAlignment = TextAlignment.Center, FontSize = 12 }, box } });
        }

        EventDraft draft;
        if (id is not null && app.EventSeries.Load(id) is { } d)
        {
            _loaded = d;
            _seriesStart = d.StartDate;
            _wasRepeating = d.Rule.IsRepeating;
            int shift = occurrence.DayNumber - d.StartDate.DayNumber;      // show the occurrence, not the series' first day (as the desktop does)
            draft = d with { StartDate = occurrence, EndDate = d.EndDate?.AddDays(shift) };
        }
        else
        {
            var now = DateTime.Now;
            var start = new TimeOnly(Math.Min(23, now.Hour + 1), 0);
            draft = new EventDraft("", "", occurrence, start, null, start.AddHours(1), RecurrenceRule.None, null, []);
            _seriesStart = occurrence;
        }
        Fill(draft);

        _allDay.Toggled += (_, _) => { UpdateVisibility(); RenderReminders(); };
        _repeat.SelectedIndexChanged += (_, _) => UpdateVisibility();
        _repeatEnd.SelectedIndexChanged += (_, _) => UpdateVisibility();
        _interval.ValueChanged += (_, _) => UpdateVisibility();
        _startDate.DateSelected += (_, e) => { if (EndDate < StartDate) _endDate.Date = _startDate.Date; };

        var form = new VerticalStackLayout { Padding = new Thickness(0, 8, 0, 32) };
        form.Add(Ui.Labeled("제목", _title));
        form.Add(Ui.SwitchRow("종일", _allDay.IsToggled, v => _allDay.IsToggled = v));
        form.Add(Ui.Labeled("시작", Pair(_startDate, _startTime)));
        form.Add(Ui.Labeled("끝", Pair(_endDate, _endTime)));
        form.Add(Ui.Labeled("반복", _repeat));
        _repeatDetails = new VerticalStackLayout
        {
            Children =
            {
                Ui.Labeled("간격", new HorizontalStackLayout { Spacing = 8, Children = { _interval, _intervalLabel } }),
                Ui.Labeled("요일 (매주)", _weekdays),
                Ui.Labeled("반복 끝", new HorizontalStackLayout { Spacing = 8, Children = { _repeatEnd, _count, _until } }),
            },
        };
        form.Add(_repeatDetails);
        form.Add(Ui.Header("알림"));
        form.Add(_reminderBox);
        form.Add(Ui.Labeled("색", _color));
        form.Add(Ui.Labeled("메모", _body));
        if (id is not null) form.Add(new HorizontalStackLayout { Margin = new Thickness(12, 4), Children = { _done, new Label { Text = "완료", VerticalOptions = LayoutOptions.Center } } });
        form.Add(Ui.Primary("저장", Save));
        if (id is not null) form.Add(Ui.Plain("삭제", Delete));
        Content = new ScrollView { Content = form };
        UpdateVisibility();
        RenderReminders();
    }

    private DateOnly StartDate => DateOnly.FromDateTime(_startDate.Date ?? DateTime.Today);
    private DateOnly EndDate => DateOnly.FromDateTime(_endDate.Date ?? DateTime.Today);

    private static View Pair(View a, View b)
    {
        var g = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        g.Add(a, 0); g.Add(b, 1);
        return g;
    }

    private void Fill(EventDraft d)
    {
        _title.Text = d.Title;
        _body.Text = d.Body;
        _allDay.IsToggled = d.AllDay;
        _startDate.Date = d.StartDate.ToDateTime(TimeOnly.MinValue);
        _startTime.Time = (d.StartTime ?? new TimeOnly(9, 0)).ToTimeSpan();
        _endDate.Date = (d.EndDate ?? d.StartDate).ToDateTime(TimeOnly.MinValue);
        _endTime.Time = (d.EndTime ?? (d.StartTime ?? new TimeOnly(9, 0)).AddHours(1)).ToTimeSpan();
        _repeat.SelectedIndex = Math.Max(0, Array.FindIndex(Texts.RepeatKinds, k => k.Kind == d.Rule.Kind));
        _interval.Value = Math.Max(1, d.Rule.Interval);
        for (int i = 0; i < 7; i++) _weekdayBoxes[i].IsChecked = (d.Rule.WeekdaysMask & (1 << i)) != 0;
        if (d.Rule.Kind == RepeatKind.Weekly && d.Rule.WeekdaysMask == 0) _weekdayBoxes[(int)d.StartDate.DayOfWeek].IsChecked = true;
        _repeatEnd.SelectedIndex = d.Rule.Count is not null ? 1 : d.Rule.Until is not null ? 2 : 0;
        _count.Text = d.Rule.Count?.ToString() ?? "10";
        _until.Date = (d.Rule.Until ?? d.StartDate.AddMonths(3)).ToDateTime(TimeOnly.MinValue);
        _color.SelectedIndex = Math.Max(0, Array.FindIndex(Ui.Palette, p => string.Equals(p.Hex, d.Color, StringComparison.OrdinalIgnoreCase)));
        _done.IsChecked = d.Done;
        foreach (var r in d.Reminders) _reminders.Add(r.OffsetMinutes);
        if (d.Reminders.FirstOrDefault(r => r.CustomTime is not null)?.CustomTime is { } ct) _reminderTime.Text = ct;
    }

    private RepeatKind Kind => _repeat.SelectedIndex >= 0 ? Texts.RepeatKinds[_repeat.SelectedIndex].Kind : RepeatKind.None;

    private void UpdateVisibility()
    {
        _startTime.IsVisible = _endTime.IsVisible = !_allDay.IsToggled;
        var kind = Kind;
        _repeatDetails.IsVisible = kind != RepeatKind.None;
        _interval.IsVisible = _intervalLabel.IsVisible = kind.UsesInterval();
        _intervalLabel.Text = $"{(int)_interval.Value}" + kind switch
        {
            RepeatKind.Daily => "일마다", RepeatKind.Weekly => "주마다", RepeatKind.Monthly or RepeatKind.MonthLastDay => "개월마다",
            _ => "년마다",
        };
        ((View)_weekdays.Parent).IsVisible = kind == RepeatKind.Weekly;
        ((View)_interval.Parent.Parent).IsVisible = kind.UsesInterval();
        _count.IsVisible = _repeatEnd.SelectedIndex == 1;
        _until.IsVisible = _repeatEnd.SelectedIndex == 2;
    }

    private void RenderReminders()
    {
        _reminderBox.Children.Clear();
        bool allDay = _allDay.IsToggled;
        var presets = (allDay ? AllDayPresets : TimedPresets).Concat(_reminders).Distinct().Order().ToList();
        var flex = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, Margin = new Thickness(12, 0) };
        foreach (int offset in presets)
        {
            var box = new CheckBox { IsChecked = _reminders.Contains(offset), Color = Ui.Accent };
            int o = offset;
            box.CheckedChanged += (_, e) => { if (e.Value) _reminders.Add(o); else _reminders.Remove(o); };
            flex.Add(new HorizontalStackLayout { Children = { box, new Label { Text = Texts.ReminderOffset(offset, allDay), VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 10, 0) } } });
        }
        _reminderBox.Add(flex);
        if (allDay) _reminderBox.Add(Ui.Labeled("알림 시각 (종일 일정)", _reminderTime));
    }

    private EventDraft? Read(out string? error)
    {
        error = null;
        bool allDay = _allDay.IsToggled;
        var kind = Kind;
        var rule = kind == RepeatKind.None ? RecurrenceRule.None : new RecurrenceRule
        {
            Kind = kind,
            Interval = kind.UsesInterval() ? (int)_interval.Value : 1,
            WeekdaysMask = kind == RepeatKind.Weekly ? Enumerable.Range(0, 7).Where(i => _weekdayBoxes[i].IsChecked).Sum(i => 1 << i) : 0,
            Count = _repeatEnd.SelectedIndex == 1 && int.TryParse(_count.Text, out int n) ? n : null,
            Until = _repeatEnd.SelectedIndex == 2 ? DateOnly.FromDateTime(_until.Date ?? DateTime.Today) : null,
        };
        string? customTime = null;
        if (allDay && _reminders.Count > 0)
        {
            if (!TimeOnly.TryParseExact(_reminderTime.Text?.Trim(), "H:mm", out var rt)) { error = "알림 시각은 09:00 형식으로 입력하세요."; return null; }
            customTime = Texts.Time(rt);
        }
        TimeOnly? start = allDay ? null : TimeOnly.FromTimeSpan(_startTime.Time ?? TimeSpan.FromHours(9));
        TimeOnly? end = allDay ? null : TimeOnly.FromTimeSpan(_endTime.Time ?? TimeSpan.FromHours(10));
        var draft = new EventDraft(_title.Text?.Trim() ?? "", _body.Text ?? "", StartDate, start, EndDate, end, rule,
            _color.SelectedIndex >= 0 ? Ui.Palette[_color.SelectedIndex].Hex : null,
            _reminders.Order().Select(o => new ReminderSpec(o, customTime)).ToList(),
            Done: _done.IsChecked, CountdownId: _loaded?.CountdownId, TagIds: _loaded?.TagIds);
        if (draft.Validate() is { Count: > 0 } errors) { error = string.Join("\n", errors); return null; }
        return draft;
    }

    private async Task Save()
    {
        if (Read(out var error) is not { } d) { await DisplayAlertAsync("저장할 수 없습니다", error, "확인"); return; }
        var app = AppHost.App;

        // overlapping or duplicate events on the same day (the desktop shows the same notice)
        var sameDay = EventOccurrences.Expand(app.Events.GetAllActive().Where(e => e.Id != _id), app.Events.GetExceptions(), d.StartDate, d.StartDate, app.IsDayOff);
        var clashes = EventConflicts.Find(sameDay, d.StartDate, d.Title, d.StartTime, d.EndTime);
        if (clashes.Count > 0 && !await DisplayAlertAsync("겹치는 일정", string.Join("\n", clashes.Select(c => c.Describe())), "그래도 저장", "취소")) return;

        if (_id is null) app.EventSeries.Create(d);
        else
        {
            string scope = _wasRepeating ? await AskScope("수정") : "모든 일정";
            switch (scope)
            {
                case "이 일정만": app.EventSeries.UpdateThis(_id, _occurrence, d with { Rule = RecurrenceRule.None }); break;
                case "이 일정과 이후 일정": app.EventSeries.UpdateFuture(_id, _occurrence, d); break;
                case "모든 일정":
                    int delta = _seriesStart.DayNumber - _occurrence.DayNumber;        // back to the series' first day
                    app.EventSeries.UpdateAll(_id, _wasRepeating ? d with { StartDate = d.StartDate.AddDays(delta), EndDate = d.EndDate?.AddDays(delta) } : d);
                    break;
                default: return;
            }
        }
        AppHost.Edited();
        await Navigation.PopAsync();
    }

    private async Task Delete()
    {
        if (_id is null) return;
        var app = AppHost.App;
        string scope = _wasRepeating ? await AskScope("삭제") : (await DisplayAlertAsync("일정 삭제", _title.Text, "삭제", "취소") ? "모든 일정" : "취소");
        switch (scope)
        {
            case "이 일정만": app.EventSeries.DeleteThis(_id, _occurrence); break;
            case "이 일정과 이후 일정": app.EventSeries.DeleteFuture(_id, _occurrence); break;
            case "모든 일정": app.EventSeries.DeleteAll(_id); break;
            default: return;
        }
        AppHost.Edited();
        await Navigation.PopAsync();
    }

    private async Task<string> AskScope(string verb) =>
        await DisplayActionSheetAsync($"반복 일정 {verb}", "취소", null, "이 일정만", "이 일정과 이후 일정", "모든 일정") ?? "취소";
}
