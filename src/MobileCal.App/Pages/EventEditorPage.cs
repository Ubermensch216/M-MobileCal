using DeskCal.Core;
using DeskCal.Data;
using MobileCal.Services;

namespace MobileCal.App.Pages;

/// <summary>
/// New event or edit of an existing one (the occurrence that was tapped), with the options of the desktop's event editor: done,
/// topics, time span, repeat rule, reminders, colours, D-day countdown and memo. A repeating event asks whether the change is for
/// this occurrence, this and the following ones, or all — the desktop's EventSeriesService does the work, so both apps agree.
/// </summary>
public sealed class EventEditorPage : ContentPage
{
    // the desktop's reminder choices; all-day events count whole days before a set time
    private static readonly int[] TimedPresets = [0, 5, 10, 15, 30, 60, 120, 1440, 2880, 4320, 7200, 10080];
    private static readonly int[] AllDayPresets = [0, 1440, 2880, 4320, 7200, 10080];
    private static readonly (string Label, int? Minutes)[] Lengths =
        [("30분", 30), ("1시간", 60), ("1시간 30분", 90), ("2시간", 120), ("3시간", 180), ("종료 없음", null)];

    private readonly string? _id;
    private readonly DateOnly _occurrence;
    private readonly bool _wasRepeating;
    private readonly EventDraft _shown;                 // the values the page opened with
    private readonly Countdown? _linked;

    private readonly Entry _title = new() { Placeholder = "제목 (#주제 입력 가능)" };
    private readonly CheckBox _done = new() { Color = Ui.Accent };
    private readonly FlexLayout _topics = Ui.Wrap();

    private readonly Switch _allDay = new();
    private readonly DatePicker _startDate = new() { Format = "yyyy-MM-dd (ddd)" };
    private readonly TimePicker _startTime = new() { Format = "HH:mm" };
    private readonly DatePicker _endDate = new() { Format = "yyyy-MM-dd (ddd)" };
    private readonly TimePicker _endTime = new() { Format = "HH:mm" };
    private readonly Label _noEnd = new() { Text = "시각 없음", Opacity = 0.6, VerticalOptions = LayoutOptions.Center };
    private readonly Grid _endClock = new();            // the end time, or "no end time" in its place
    private readonly Label _duration = new() { FontSize = 12, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 4) };
    private readonly FlexLayout _lengths = Ui.Wrap();

    private readonly Picker _repeat = new() { Title = "반복" };
    private readonly Stepper _interval = new() { Minimum = 1, Maximum = 999, Increment = 1, Value = 1 };
    private readonly Label _intervalLabel = new() { VerticalOptions = LayoutOptions.Center };
    private readonly CheckBox[] _weekdayBoxes = new CheckBox[7];
    private readonly Picker _monthly = new() { Title = "매월 방식" };
    private readonly Picker _repeatEnd = new() { Title = "반복 끝", ItemsSource = new[] { "계속", "횟수", "날짜까지" } };
    private readonly Entry _count = new() { Keyboard = Keyboard.Numeric, Placeholder = "횟수", WidthRequest = 80 };
    private readonly DatePicker _until = new() { Format = "yyyy-MM-dd" };
    private View _repeatDetails = null!, _intervalRow = null!, _weekdayRow = null!, _monthlyRow = null!, _repeatEndRow = null!;

    private readonly VerticalStackLayout _reminderBox = new() { Margin = new Thickness(16, 0) };
    private readonly TimePicker _reminderTime = new() { Format = "HH:mm", Time = new TimeSpan(9, 0, 0) };
    private View _reminderTimeRow = null!;

    private readonly Grid _colors = new();
    private readonly Grid _backgrounds = new();

    private readonly Switch _dday = new();
    private readonly FlexLayout _ddayTypes = Ui.Wrap();
    private readonly Label _ddayPreview = new() { FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = Ui.Accent, Margin = new Thickness(16, 0, 16, 4) };
    private readonly Switch _ddayCard = new() { IsToggled = true };
    private readonly Switch _ddayBottom = new();
    private View _ddayDetails = null!;

    private readonly Editor _body = new() { Placeholder = "메모", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 60 };

    private readonly List<string> _topicIds = [];
    private readonly HashSet<int> _reminders = [];
    private EventSpan _span;
    private CountdownType _ddayType = CountdownType.Custom;
    private string? _color, _background;
    private bool _backgroundPicked, _weekdaysTouched, _reminderTimeChanged;
    private bool _updating = true;                      // the page itself is setting the controls

    public EventEditorPage(string? id, DateOnly occurrence)
    {
        _id = id;
        _occurrence = occurrence;
        Title = id is null ? "새 일정" : "일정 수정";
        var app = AppHost.App;

        if (id is not null && app.EventSeries.Load(id) is { } d)
        {
            _wasRepeating = d.Rule.IsRepeating;
            int shift = occurrence.DayNumber - d.StartDate.DayNumber;      // show the occurrence, not the series' first day (as the desktop does)
            _shown = d with { StartDate = occurrence, EndDate = d.EndDate?.AddDays(shift) };
        }
        else
        {
            _id = null;
            var start = new TimeOnly(Math.Min(23, DateTime.Now.Hour + 1), 0);
            var (end, days) = ClockInput.AddDuration(start, 60);
            _shown = new EventDraft("", "", occurrence, start, days > 0 ? occurrence.AddDays(days) : null, end, RecurrenceRule.None, null, []);
        }
        _span = EventSpan.From(_shown);
        _linked = EventEditing.Linked(app, _shown.CountdownId);

        _repeat.ItemsSource = Texts.RepeatKinds.Select(k => k.Name).ToList();
        Content = new ScrollView { Content = BuildForm() };
        Fill(_shown);
        Wire();
        _updating = false;
        ShowSpan();
        UpdateRepeat();
        RenderTopics();
        RenderReminders();
        RenderColors();
        RenderDday();
    }

    private RepeatKind Kind => _repeat.SelectedIndex >= 0 ? Texts.RepeatKinds[_repeat.SelectedIndex].Kind : RepeatKind.None;
    private bool AllDay => _allDay.IsToggled;

    // ---- layout ----------------------------------------------------------------

    private View BuildForm()
    {
        var form = new VerticalStackLayout { Padding = new Thickness(0, 8, 0, 32) };
        form.Add(Ui.Labeled("제목", _title));
        form.Add(new HorizontalStackLayout { Margin = new Thickness(12, 0), Children = { _done, new Label { Text = "완료", VerticalOptions = LayoutOptions.Center } } });
        form.Add(Ui.Header("주제"));
        _topics.Margin = new Thickness(16, 0);
        form.Add(_topics);

        form.Add(Ui.Header("날짜와 시각"));
        form.Add(SwitchLine("종일", _allDay));
        form.Add(Ui.Labeled("시작", Pair(_startDate, _startTime)));
        _endClock.Add(_endTime);
        _endClock.Add(_noEnd);
        form.Add(Ui.Labeled("끝", Pair(_endDate, _endClock)));
        form.Add(new VerticalStackLayout { Margin = new Thickness(16, 2), Children = { _duration, _lengths } });

        form.Add(Ui.Header("반복"));
        form.Add(new VerticalStackLayout { Margin = new Thickness(16, 0), Children = { _repeat } });
        var weekdays = new HorizontalStackLayout { Spacing = 4 };
        for (int i = 0; i < 7; i++)
        {
            _weekdayBoxes[i] = new CheckBox { Color = Ui.Accent };
            weekdays.Add(new VerticalStackLayout { Children = { new Label { Text = Texts.Weekday((DayOfWeek)i), HorizontalTextAlignment = TextAlignment.Center, FontSize = 12 }, _weekdayBoxes[i] } });
        }
        _intervalRow = Ui.Labeled("간격", new HorizontalStackLayout { Spacing = 8, Children = { _interval, _intervalLabel } });
        _weekdayRow = Ui.Labeled("요일", weekdays);
        _monthlyRow = Ui.Labeled("매월 방식", _monthly);
        _repeatEndRow = Ui.Labeled("반복 끝", new HorizontalStackLayout { Spacing = 8, Children = { _repeatEnd, _count, _until } });
        _repeatDetails = new VerticalStackLayout { Children = { _intervalRow, _weekdayRow, _monthlyRow, _repeatEndRow } };
        form.Add(_repeatDetails);

        form.Add(Ui.Header("알림"));
        form.Add(_reminderBox);
        _reminderTimeRow = Ui.Labeled("알림 시각 (종일 일정)", _reminderTime);
        form.Add(_reminderTimeRow);

        form.Add(Ui.Header("일정 색"));
        _colors.Margin = new Thickness(16, 0);
        form.Add(_colors);
        form.Add(Ui.Header("날짜 칸 배경색"));
        _backgrounds.Margin = new Thickness(16, 0);
        form.Add(_backgrounds);
        form.Add(Ui.Muted("시작 날짜의 칸에 칠합니다. PC와 마찬가지로 이 기기에만 저장되고 동기화되지 않습니다.", 12));

        form.Add(Ui.Header("D-Day"));
        form.Add(SwitchLine("D-Day 카운트다운", _dday));
        _ddayTypes.Margin = new Thickness(16, 0);
        _ddayDetails = new VerticalStackLayout
        {
            Children = { _ddayPreview, _ddayTypes, SwitchLine("PC 바탕화면에 카드로 표시", _ddayCard), SwitchLine("PC 달력 아래 줄에 표시", _ddayBottom) },
        };
        form.Add(_ddayDetails);

        form.Add(Ui.Header("메모"));
        form.Add(new VerticalStackLayout { Margin = new Thickness(16, 0), Children = { _body } });
        form.Add(Ui.Primary("저장", Save));
        if (_id is not null) form.Add(Ui.Plain("삭제", Delete));
        return form;
    }

    private static View Pair(View a, View b)
    {
        b.WidthRequest = 90;
        var g = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        g.Add(a, 0); g.Add(b, 1);
        return g;
    }

    private static View SwitchLine(string label, Switch sw)
    {
        var g = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Padding = new Thickness(16, 4) };
        g.Add(new Label { Text = label, FontSize = 15, VerticalOptions = LayoutOptions.Center }, 0);
        g.Add(sw, 1);
        SemanticProperties.SetDescription(sw, label);
        return g;
    }

    private void Fill(EventDraft d)
    {
        _title.Text = d.Title;
        _body.Text = d.Body;
        _done.IsChecked = d.Done;
        _allDay.IsToggled = d.AllDay;
        _topicIds.AddRange(d.TagIds ?? []);

        _repeat.SelectedIndex = Math.Max(0, Array.FindIndex(Texts.RepeatKinds, k => k.Kind == d.Rule.Kind));
        _interval.Value = Math.Clamp(d.Rule.Interval, 1, 999);
        int mask = d.Rule.WeekdaysMask != 0 ? d.Rule.WeekdaysMask : 1 << (int)d.StartDate.DayOfWeek;
        for (int i = 0; i < 7; i++) _weekdayBoxes[i].IsChecked = (mask & (1 << i)) != 0;
        _weekdaysTouched = d.Rule.WeekdaysMask != 0;
        NameMonthlyModes(d.StartDate);
        _monthly.SelectedIndex = d.Rule.Monthly == MonthlyMode.ByWeekday ? 1 : 0;
        _repeatEnd.SelectedIndex = d.Rule.Count is not null ? 1 : d.Rule.Until is not null ? 2 : 0;
        _count.Text = d.Rule.Count?.ToString() ?? "10";
        _until.Date = (d.Rule.Until ?? d.StartDate.AddMonths(3)).ToDateTime(TimeOnly.MinValue);

        foreach (var r in d.Reminders) _reminders.Add(r.OffsetMinutes);
        if (d.Reminders.FirstOrDefault(r => r.CustomTime is not null)?.CustomTime is { } clock && ClockInput.TryParse(clock, out var t))
            _reminderTime.Time = t.ToTimeSpan();

        _color = d.Color;
        _background = CellBackgrounds.Get(AppHost.App, d.StartDate);

        if (_linked is not null)
        {
            _dday.IsToggled = true;
            _ddayType = _linked.Type;
            _ddayCard.IsToggled = _linked.ShowCard;
            _ddayBottom.IsToggled = _linked.ShowBottom;
        }
    }

    private void Wire()
    {
        _title.TextChanged += (_, _) => UpdateDdayPreview();
        _allDay.Toggled += (_, _) => { ShowSpan(); RenderReminders(); };
        _startDate.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DatePicker.Date)) StartChanged(); };
        _startTime.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TimePicker.Time)) StartChanged(); };
        _endDate.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DatePicker.Date)) EndChanged(); };
        _endTime.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TimePicker.Time)) EndChanged(); };
        var addEnd = new TapGestureRecognizer();
        addEnd.Tapped += (_, _) => { _span = _span.WithLength(60); ShowSpan(); };
        _noEnd.GestureRecognizers.Add(addEnd);

        _repeat.SelectedIndexChanged += (_, _) => UpdateRepeat();
        _repeatEnd.SelectedIndexChanged += (_, _) => UpdateRepeat();
        _interval.ValueChanged += (_, _) => UpdateRepeat();
        foreach (var box in _weekdayBoxes) box.CheckedChanged += (_, _) => { if (!_updating) _weekdaysTouched = true; };
        _reminderTime.PropertyChanged += (_, e) => { if (!_updating && e.PropertyName == nameof(TimePicker.Time)) _reminderTimeChanged = true; };

        _dday.Toggled += (_, _) => RenderDday();
    }

    // ---- date and time ---------------------------------------------------------

    private void StartChanged()
    {
        if (_updating) return;
        var day = DateOnly.FromDateTime(_startDate.Date ?? DateTime.Today);
        var time = TimeOnly.FromTimeSpan(_startTime.Time ?? TimeSpan.FromHours(9));
        bool newDay = day != _span.Start;
        _span = _span.MoveStart(day, time);
        ShowSpan();
        if (!newDay) return;

        _updating = true;
        NameMonthlyModes(day);
        if (!_weekdaysTouched) for (int i = 0; i < 7; i++) _weekdayBoxes[i].IsChecked = i == (int)day.DayOfWeek;
        _updating = false;
        if (!_backgroundPicked) { _background = CellBackgrounds.Get(AppHost.App, day); RenderColors(); }
        UpdateDdayPreview();
    }

    private void EndChanged()
    {
        if (_updating) return;
        _span = _span with
        {
            End = DateOnly.FromDateTime(_endDate.Date ?? DateTime.Today),
            EndTime = _span.EndTime is null ? null : TimeOnly.FromTimeSpan(_endTime.Time ?? TimeSpan.FromHours(10)),
        };
        ShowSpan();
    }

    private void ShowSpan()
    {
        if (_updating) return;
        _updating = true;
        _startDate.Date = _span.Start.ToDateTime(TimeOnly.MinValue);
        _startTime.Time = _span.StartTime.ToTimeSpan();
        _endDate.Date = _span.End.ToDateTime(TimeOnly.MinValue);
        _endTime.Time = (_span.EndTime ?? _span.StartTime).ToTimeSpan();
        _updating = false;

        _startTime.IsVisible = !AllDay;
        _endClock.IsVisible = !AllDay;
        _endTime.IsVisible = !AllDay && _span.EndTime is not null;
        _noEnd.IsVisible = !AllDay && _span.EndTime is null;
        _duration.Text = _span.Describe(AllDay);
        _lengths.IsVisible = !AllDay;
        _lengths.Children.Clear();
        foreach (var (label, minutes) in Lengths)
        {
            int? m = minutes;
            bool selected = m is null ? _span.EndTime is null : _span.Minutes == m;
            _lengths.Add(Ui.Chip(label, selected, () => { _span = _span.WithLength(m); ShowSpan(); }));
        }
    }

    // ---- repeat ----------------------------------------------------------------

    private void NameMonthlyModes(DateOnly day)
    {
        int keep = Math.Max(0, _monthly.SelectedIndex);
        int nth = (day.Day - 1) / 7 + 1;
        string weekday = (nth >= 5 ? "마지막 " : $"{nth}번째 ") + Texts.Weekday(day.DayOfWeek) + "요일";
        _monthly.ItemsSource = new[] { $"매월 {day.Day}일 (31일은 말일로)", $"매월 {weekday}" };
        _monthly.SelectedIndex = keep;
    }

    private void UpdateRepeat()
    {
        var kind = Kind;
        _repeatDetails.IsVisible = kind != RepeatKind.None;
        _intervalRow.IsVisible = kind.UsesInterval();
        _weekdayRow.IsVisible = kind == RepeatKind.Weekly;
        _monthlyRow.IsVisible = kind == RepeatKind.Monthly;
        _repeatEndRow.IsVisible = kind is not (RepeatKind.None or RepeatKind.Ebbinghaus);
        _intervalLabel.Text = $"{(int)_interval.Value}" + kind switch
        {
            RepeatKind.Daily => "일마다", RepeatKind.Weekly => "주마다", RepeatKind.Monthly => "개월마다",
            RepeatKind.MonthLastDay => "개월마다 (월말)", RepeatKind.LunarYearly => "년마다 (음력)", _ => "년마다",
        };
        _count.IsVisible = _repeatEnd.SelectedIndex == 1;
        _until.IsVisible = _repeatEnd.SelectedIndex == 2;
    }

    // ---- topics ----------------------------------------------------------------

    private void RenderTopics()
    {
        var all = AppHost.App.Tags.List();
        _topics.Children.Clear();
        foreach (var tag in all.Where(t => !t.Archived || _topicIds.Contains(t.Id)))
        {
            string id = tag.Id;
            bool selected = _topicIds.Contains(id);
            string name = (selected && _topicIds[0] == id ? "★ " : "") + (string.IsNullOrEmpty(tag.Icon) ? "" : tag.Icon + " ") + "#" + tag.Name;
            _topics.Add(Ui.Chip(name, selected, () =>
            {
                if (!_topicIds.Remove(id)) _topicIds.Add(id);
                RenderTopics();
            }, Ui.ParseColor(tag.Color)));
        }
        _topics.Add(Ui.Chip("+ 새 주제", false, () => _ = Ui.Guard(AddTopic)));
        if (_topicIds.Count > 1) _topics.Add(Ui.Chip("★ 주 주제 바꾸기", false, () => _ = Ui.Guard(PickPrimary)));
    }

    private async Task AddTopic()
    {
        string? name = await DisplayPromptAsync("새 주제", "이름 (# 없이, 32자까지, 공백 없이)", "추가", "취소", maxLength: TagSyntax.MaxNameLength + 1);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (TagSyntax.NormalizeName(name) is not { } clean)
        {
            await DisplayAlertAsync("새 주제", "공백·쉼표·세미콜론은 쓸 수 없고, 숫자로 시작할 수 없습니다.", "확인");
            return;
        }
        var tag = AppHost.App.Tags.GetOrCreate(clean);
        if (!_topicIds.Contains(tag.Id)) _topicIds.Add(tag.Id);
        AppHost.Edited();
        RenderTopics();
    }

    private async Task PickPrimary()
    {
        var chosen = _topicIds.Select(id => AppHost.App.Tags.Get(id)).OfType<Tag>().ToList();
        string? pick = await DisplayActionSheetAsync("주 주제 (달력의 색을 정합니다)", "취소", null, chosen.Select(t => "#" + t.Name).ToArray());
        if (chosen.FirstOrDefault(t => "#" + t.Name == pick) is not { } tag) return;
        _topicIds.Remove(tag.Id);
        _topicIds.Insert(0, tag.Id);
        RenderTopics();
    }

    // ---- reminders -------------------------------------------------------------

    private void RenderReminders()
    {
        bool allDay = AllDay;
        var chips = Ui.Wrap();
        chips.Add(Ui.Chip("없음", _reminders.Count == 0, () => { _reminders.Clear(); RenderReminders(); }));
        foreach (int offset in (allDay ? AllDayPresets : TimedPresets).Concat(_reminders).Distinct().Order())
        {
            int o = offset;
            chips.Add(Ui.Chip(Texts.ReminderOffset(o, allDay), _reminders.Contains(o), () =>
            {
                if (!_reminders.Remove(o)) _reminders.Add(o);
                RenderReminders();
            }));
        }
        _reminderBox.Children.Clear();
        _reminderBox.Add(chips);
        _reminderTimeRow.IsVisible = allDay && _reminders.Count > 0;
    }

    // ---- colours ---------------------------------------------------------------

    private void RenderColors()
    {
        Render(_colors, _color, hex => _color = hex);
        Render(_backgrounds, _background, hex => { _background = hex; _backgroundPicked = true; });

        void Render(Grid target, string? current, Action<string?> pick)
        {
            var choices = Ui.EventPalette.ToList();
            // a colour from elsewhere (typed on the PC, or chosen here earlier) stays on offer
            if (current is not null && !choices.Contains(current, StringComparer.OrdinalIgnoreCase)) choices.Add(current);
            var swatches = choices
                .Select(hex => Ui.Swatch(hex, string.Equals(hex, current, StringComparison.OrdinalIgnoreCase), () => { pick(hex); RenderColors(); }))
                .ToList();
            swatches.Add(Ui.CustomSwatch(() => _ = Ui.Guard(async () =>
            {
                string? text = await DisplayPromptAsync("색 직접 입력", "#RRGGBB", "확인", "취소", initialValue: current ?? "#", maxLength: 7);
                if (text is null) return;
                if (TagRepository.CleanHex(text) is not { } custom) { await DisplayAlertAsync("색", "#2F8CFF 형식으로 입력하세요.", "확인"); return; }
                pick(custom);
                RenderColors();
            })));
            Ui.FillSwatches(target, swatches);
        }
    }

    // ---- D-day -----------------------------------------------------------------

    private DdayOptions? Dday => _dday.IsToggled ? new DdayOptions(_ddayType, _ddayCard.IsToggled, _ddayBottom.IsToggled) : null;

    private void RenderDday()
    {
        _ddayDetails.IsVisible = _dday.IsToggled;
        _ddayTypes.Children.Clear();
        foreach (var (type, name) in Texts.CountdownTypes)
            _ddayTypes.Add(Ui.Chip(name, type == _ddayType, () => { _ddayType = type; RenderDday(); }));
        UpdateDdayPreview();
    }

    private void UpdateDdayPreview()
    {
        if (Dday is { } options) _ddayPreview.Text = EventEditing.DdayPreview(_title.Text ?? "", _span.Start, options, _linked, AppHost.App.Today);
    }

    // ---- saving ----------------------------------------------------------------

    private EventDraft? Read(out string? error)
    {
        error = null;
        var kind = Kind;
        var rule = RecurrenceRule.None;
        if (kind != RepeatKind.None)
        {
            int mask = kind == RepeatKind.Weekly ? Enumerable.Range(0, 7).Where(i => _weekdayBoxes[i].IsChecked).Sum(i => 1 << i) : 0;
            if (kind == RepeatKind.Weekly && mask == 0) { error = "반복할 요일을 하나 이상 선택하세요."; return null; }
            int? count = null;
            DateOnly? until = null;
            if (kind != RepeatKind.Ebbinghaus && _repeatEnd.SelectedIndex == 1)
            {
                if (!int.TryParse(_count.Text, out int n) || n < 1) { error = "반복 횟수는 1 이상의 숫자여야 합니다."; return null; }
                count = n;
            }
            if (kind != RepeatKind.Ebbinghaus && _repeatEnd.SelectedIndex == 2) until = DateOnly.FromDateTime(_until.Date ?? DateTime.Today);
            var monthly = kind == RepeatKind.Monthly && _monthly.SelectedIndex == 1 ? MonthlyMode.ByWeekday : MonthlyMode.ByDate;
            rule = new RecurrenceRule
            {
                Kind = kind, Interval = kind.UsesInterval() ? (int)_interval.Value : 1, WeekdaysMask = mask, Monthly = monthly,
                Nth = monthly == MonthlyMode.ByWeekday && _span.Start == _shown.StartDate ? _shown.Rule.Nth : 0,
                Count = count, Until = until,
            };
        }

        string clock = Texts.Time(TimeOnly.FromTimeSpan(_reminderTime.Time ?? TimeSpan.FromHours(9)));
        var (start, startTime, end, endTime) = _span.ToDraft(AllDay);
        var draft = new EventDraft(_title.Text?.Trim() ?? "", _body.Text ?? "", start, startTime, end, endTime, rule, _color,
            EventEditing.Reminders(_shown.Reminders, _reminders, AllDay, clock, _reminderTimeChanged),
            Done: _done.IsChecked, TagIds: _topicIds.ToList());
        if (draft.Validate() is { Count: > 0 } errors) { error = string.Join("\n", errors); return null; }
        return draft;
    }

    private async Task Save()
    {
        if (Read(out var error) is not { } d) { await DisplayAlertAsync("저장할 수 없습니다", error, "확인"); return; }
        var app = AppHost.App;

        // overlapping or duplicate events on the same day (the desktop shows the same notice)
        string title = Topics.ApplyTitle(app.Tags, d.Title, _topicIds, createUnknown: false).Title;
        var sameDay = EventOccurrences.Expand(app.Events.GetAllActive().Where(e => e.Id != _id), app.Events.GetExceptions(), d.StartDate, d.StartDate, app.IsDayOff);
        var clashes = EventConflicts.Find(sameDay, d.StartDate, title, d.StartTime, d.EndDate is null ? d.EndTime : null);
        if (clashes.Count > 0 && !await DisplayAlertAsync("겹치는 일정", string.Join("\n", clashes.Select(c => c.Describe())), "그래도 저장", "취소")) return;

        var scope = EditScope.All;
        if (_id is not null && _wasRepeating)
        {
            if (await AskScope("수정") is not { } picked) return;
            scope = picked;
        }

        // "#name" typed in the title becomes a topic; the desktop asks before making a new one
        var unknown = Topics.UnknownIn(app.Tags, d.Title);
        bool create = unknown.Count > 0 && await DisplayAlertAsync("새 주제 만들기",
            $"등록되지 않은 주제가 있습니다: {string.Join(", ", unknown.Select(n => "#" + n))}\n새 주제로 만들어 적용할까요?", "만들기", "제목에 두기");
        var (cleanTitle, topicIds) = Topics.ApplyTitle(app.Tags, d.Title, _topicIds, create);
        d = d with { Title = cleanTitle, TagIds = topicIds };

        if (_id is null) EventEditing.Create(app, d, Dday);
        else EventEditing.Update(app, _id, _occurrence, scope, d, Dday);
        if (_backgroundPicked) CellBackgrounds.Set(app, d.StartDate, _background);
        AppHost.Edited();
        await Navigation.PopAsync();
    }

    private async Task Delete()
    {
        if (_id is null) return;
        var app = AppHost.App;
        EditScope? scope = _wasRepeating ? await AskScope("삭제") : await DisplayAlertAsync("일정 삭제", _title.Text, "삭제", "취소") ? EditScope.All : null;
        switch (scope)
        {
            case EditScope.This: app.EventSeries.DeleteThis(_id, _occurrence); break;
            case EditScope.Future: app.EventSeries.DeleteFuture(_id, _occurrence); break;
            case EditScope.All: app.EventSeries.DeleteAll(_id); break;
            default: return;
        }
        AppHost.Edited();
        await Navigation.PopAsync();
    }

    private async Task<EditScope?> AskScope(string verb) =>
        await DisplayActionSheetAsync($"반복 일정 {verb}", "취소", null, "이 일정만", "이 일정과 이후 일정", "모든 일정") switch
        {
            "이 일정만" => EditScope.This,
            "이 일정과 이후 일정" => EditScope.Future,
            "모든 일정" => EditScope.All,
            _ => null,
        };
}
