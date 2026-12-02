using DeskCal.Core;
using MobileCal.App.Controls;
using MobileCal.Services;

namespace MobileCal.App.Pages;

/// <summary>One day: its events (tap to edit) and to-dos (check, edit, colour, repeat, reminder, move, delete with undo).</summary>
public sealed class DayPage : ContentPage
{
    private static readonly int[] ItemReminderPresets = [0, 1440, 2880, 4320, 10080];
    private readonly DateOnly _day;
    private readonly VerticalStackLayout _list = new();
    private readonly Entry _newItem = new() { Placeholder = "할 일 추가", ReturnType = ReturnType.Done };

    public DayPage(DateOnly day)
    {
        _day = day;
        Title = Texts.DateWithWeekday(day);
        _newItem.Completed += async (_, _) => await Ui.Guard(AddItem);
        var addBtn = new Button { Text = "추가", BackgroundColor = Ui.Accent, TextColor = Colors.White, CornerRadius = 8 };
        addBtn.Clicked += async (_, _) => await Ui.Guard(AddItem);
        var bar = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8, Padding = new Thickness(12, 8) };
        bar.Add(_newItem, 0); bar.Add(addBtn, 1);
        var root = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        root.Add(new ScrollView { Content = _list }, 0, 0);
        root.Add(bar, 0, 1);
        Content = root;
        ToolbarItems.Add(new ToolbarItem("+ 일정", null, async () => await Navigation.PushAsync(new EventEditorPage(null, _day))));
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        AppHost.App.CalendarChanged += OnChanged;
        Render();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        AppHost.App.CalendarChanged -= OnChanged;
    }

    private void OnChanged() => MainThread.BeginInvokeOnMainThread(Render);

    private void Render()
    {
        var app = AppHost.App;
        var cell = CalendarMonth.BuildRange(app, _day, _day)[0];
        _list.Children.Clear();

        var info = cell.Info;
        var facts = new List<string> { Texts.LongDate(_day) };
        if (info.Lunar is { } l) facts.Add($"음력 {(l.IsLeapMonth ? "윤" : "")}{l.Month}월 {l.Day}일");
        _list.Add(Ui.Muted(string.Join(" · ", facts)));
        foreach (var h in info.Holidays) _list.Add(new Label { Text = h.Name, TextColor = h.IsDayOff ? Ui.Red : Color.FromArgb("#F59E0B"), Margin = new Thickness(16, 0) });
        if (info.Term is { } term) _list.Add(new Label { Text = $"{term.Name} {term.Kst:HH:mm}", TextColor = MonthDrawable.Green, Margin = new Thickness(16, 0) });

        _list.Add(Ui.Header("일정"));
        if (cell.Events.Count == 0) _list.Add(Ui.Muted("일정이 없습니다."));
        foreach (var occ in cell.Events)
        {
            var e = occ.Event;
            string when = occ.IsAllDay ? "종일" : Texts.Time(occ.StartTime!.Value) + (occ.EndTime is { } end ? "–" + Texts.Time(end) : "");
            if (occ.IsMultiDay) when += $" ({Texts.DateWithWeekday(occ.Date)}~{Texts.DateWithWeekday(occ.EndDate)})";
            var rule = RecurrenceRule.From(e);
            if (rule.IsRepeating) when += " · ↻ " + Texts.Repeat(rule);
            var reminders = app.Reminders.GetByOwner(DeskCal.Core.ReminderOwner.Event, e.Id);
            if (reminders.Count > 0) when += " · 🔔";
            _list.Add(Ui.Row(e.Title, when, () => Navigation.PushAsync(new EventEditorPage(e.Id, occ.Date)),
                MonthDrawable.ParseColor(e.Color) ?? Ui.Accent, strike: e.Done));
            _list.Add(Ui.Separator());
        }

        _list.Add(Ui.Header("할 일"));
        var items = cell.Items.Where(i => !i.IsJournal).ToList();
        if (items.Count == 0) _list.Add(Ui.Muted("할 일이 없습니다. 아래에서 추가하세요."));
        foreach (var it in items)
        {
            var check = new CheckBox { IsChecked = it.Done, Color = Ui.Accent, VerticalOptions = LayoutOptions.Center };
            check.CheckedChanged += (_, e) => { app.Items.SetDone(it.Id, e.Value); AppHost.Edited(); };
            var marks = new List<string>();
            if (it.SeriesId is not null) marks.Add("↻ 반복");
            if (app.Reminders.GetByOwner(DeskCal.Core.ReminderOwner.Item, it.Id) is { Count: > 0 } rs)
                marks.Add("🔔 " + string.Join(", ", rs.Select(r => Texts.ReminderOffset(r.OffsetMinutes, true) + " " + (r.CustomTime ?? "09:00"))));
            var row = Ui.Row(it.Content, marks.Count > 0 ? string.Join(" · ", marks) : null, () => ItemMenu(it), strike: it.Done, leading: check);
            if (MonthDrawable.ParseColor(it.TextColor) is { } tc && row is Grid g && g.Children[1] is VerticalStackLayout v && v.Children[0] is Label lbl) lbl.TextColor = tc;
            _list.Add(row);
            _list.Add(Ui.Separator());
        }

        var journals = cell.Items.Where(i => i.IsJournal).ToList();
        if (journals.Count > 0)
        {
            _list.Add(Ui.Header("기록"));
            foreach (var j in journals) _list.Add(Ui.Row(j.Content, j.Rating is { } r ? new string('★', r) : null, null));
        }
    }

    private async Task AddItem()
    {
        string text = _newItem.Text?.Trim() ?? "";
        if (text.Length == 0) return;
        AppHost.App.Items.Add(CalendarMonth.Day(_day), text);
        _newItem.Text = "";
        AppHost.Edited();
        await Task.CompletedTask;
    }

    private async Task ItemMenu(DeskCal.Core.Item it)
    {
        var app = AppHost.App;
        string? choice = await DisplayActionSheetAsync(it.Content, "닫기", "삭제", "내용 고치기", "글자 색", "반복", "알림", "다른 날로 옮기기");
        switch (choice)
        {
            case "내용 고치기":
                var text = await DisplayPromptAsync("할 일", null, "저장", "취소", initialValue: it.Content, maxLength: 500);
                if (!string.IsNullOrWhiteSpace(text) && text != it.Content) { app.Items.UpdateContent(it.Id, text.Trim()); AppHost.Edited(); }
                break;
            case "글자 색":
                var color = await DisplayActionSheetAsync("글자 색", "취소", null, Ui.Palette.Select(p => p.Name).ToArray());
                if (Ui.Palette.FirstOrDefault(p => p.Name == color) is { Name: not null } pick) { app.Items.SetTextColor(it.Id, pick.Hex); AppHost.Edited(); }
                break;
            case "반복":
                var kinds = Texts.RepeatKinds.Select(k => k.Name).ToArray();
                var rep = await DisplayActionSheetAsync("반복", "취소", null, kinds);
                if (Texts.RepeatKinds.FirstOrDefault(k => k.Name == rep) is { Name: not null } kind)
                {
                    if (kind.Kind == RepeatKind.None) app.ItemSeries.ClearRepeat(it.Id);
                    else app.ItemSeries.SetRepeat(it.Id, new RecurrenceRule { Kind = kind.Kind }, app.Today);
                    AppHost.Edited();
                }
                break;
            case "알림":
                await ItemReminders(it);
                break;
            case "다른 날로 옮기기":
                var picked = await DatePickerPage.PickAsync(Navigation, _day, "옮길 날짜");
                if (picked is { } d && d != _day) { app.Items.Move(it.Id, CalendarMonth.Day(d)); AppHost.Edited(); }
                break;
            case "삭제":
                app.Items.SoftDelete(it.Id);
                AppHost.Edited();
                if (await DisplayAlertAsync("삭제했습니다", it.Content, "되돌리기", "확인"))
                {
                    app.Items.Undelete(it.Id);
                    AppHost.Edited();
                }
                break;
        }
    }

    private async Task ItemReminders(DeskCal.Core.Item it)
    {
        var app = AppHost.App;
        var current = app.Reminders.GetByOwner(DeskCal.Core.ReminderOwner.Item, it.Id);
        var options = new List<string> { "알림 없음" };
        options.AddRange(ItemReminderPresets.Select(o => Texts.ReminderOffset(o, true)));
        string? pick = await DisplayActionSheetAsync("알림 (지정한 시각에)", "취소", null, options.ToArray());
        if (pick is null or "취소") return;
        if (pick == "알림 없음") { app.Reminders.ReplaceForOwner(DeskCal.Core.ReminderOwner.Item, it.Id, []); AppHost.Edited(); return; }
        int offset = ItemReminderPresets[options.IndexOf(pick) - 1];
        string initial = current.FirstOrDefault()?.CustomTime ?? "09:00";
        string? time = await DisplayPromptAsync("알림 시각", "HH:mm (예: 09:00)", "저장", "취소", initialValue: initial, maxLength: 5, keyboard: Keyboard.Numeric);
        if (time is null) return;
        if (!TimeOnly.TryParseExact(time.Trim(), "H:mm", out var t)) { await DisplayAlertAsync("알림", "시각은 09:00 형식으로 입력하세요.", "확인"); return; }
        var specs = current.Where(r => r.OffsetMinutes != offset).Select(r => (r.OffsetMinutes, r.CustomTime, r.Sound))
            .Append((offset, (string?)Texts.Time(t), (string?)null)).ToList();
        app.Reminders.ReplaceForOwner(DeskCal.Core.ReminderOwner.Item, it.Id, specs);
        AppHost.Edited();
    }
}

/// <summary>A small modal date picker that returns the chosen date (or null).</summary>
public sealed class DatePickerPage : ContentPage
{
    private readonly TaskCompletionSource<DateOnly?> _done = new();

    private DatePickerPage(DateOnly initial, string title)
    {
        Title = title;
        var picker = new DatePicker { Date = initial.ToDateTime(TimeOnly.MinValue), Format = "yyyy-MM-dd", Margin = new Thickness(16) };
        Content = new VerticalStackLayout
        {
            Padding = new Thickness(0, 24),
            Children =
            {
                Ui.Header(title), picker,
                Ui.Primary("확인", async () => { _done.TrySetResult(DateOnly.FromDateTime(picker.Date ?? initial.ToDateTime(TimeOnly.MinValue))); await Navigation.PopModalAsync(); }),
                Ui.Plain("취소", async () => { _done.TrySetResult(null); await Navigation.PopModalAsync(); }),
            },
        };
    }

    public static async Task<DateOnly?> PickAsync(INavigation nav, DateOnly initial, string title)
    {
        var page = new DatePickerPage(initial, title);
        await nav.PushModalAsync(page);
        return await page._done.Task;
    }

    protected override bool OnBackButtonPressed() { _done.TrySetResult(null); return base.OnBackButtonPressed(); }
}
