using DeskCal.Core;
using DeskCal.Data;
using MobileCal.Services;
using MobileCal.Services.Reminders;
using MobileCal.Services.Sync;

namespace MobileCal.Tests;

public sealed class SelfCheckTests
{
    [Fact]
    public void Every_check_passes_on_the_reference_runtime()
    {
        // The expected values are the desktop's; on the PC (the runtime M-DeskCal is tested on) all of them must hold.
        var results = SelfCheck.Run(GoldenFiles.Load());
        Assert.All(results, r => Assert.True(r.Passed, $"{r.Group} / {r.Name}: 기대 {r.Expected}, 실제 {r.Actual}"));
        Assert.Contains(results, r => r.Group == "동기화 형식");
    }
}

public sealed class CalendarMonthTests : IDisposable
{
    private readonly AppFixture _f = new();
    public void Dispose() => _f.Dispose();

    [Fact]
    public void Month_covers_whole_weeks_and_marks_today_holidays_and_content()
    {
        var app = _f.App;
        app.Items.Add("2026-12-02", "장보기");
        app.EventSeries.Create(new EventDraft("팀 회의", "", new DateOnly(2026, 12, 3), new TimeOnly(15, 0), null, new TimeOnly(16, 0),
            new RecurrenceRule { Kind = RepeatKind.Weekly }, null, []));

        var m = CalendarMonth.Build(app, 2026, 12);
        Assert.Equal(0, m.Cells.Count % 7);
        Assert.Equal(DayOfWeek.Sunday, m.Cells[0].Date.DayOfWeek);
        Assert.True(m.Find(new DateOnly(2026, 12, 2))!.IsToday);
        Assert.Equal("장보기", Assert.Single(m.Find(new DateOnly(2026, 12, 2))!.Items).Content);
        Assert.Equal(["팀 회의"], m.Find(new DateOnly(2026, 12, 10))!.Events.Select(e => e.Event.Title));   // repeats weekly
        Assert.True(m.Find(new DateOnly(2026, 12, 25))!.IsRedDay);
        Assert.False(m.Find(new DateOnly(2026, 11, 30))!.InMonth);
    }

    [Fact]
    public void Filter_limits_events_to_selected_topics_and_controls_todos_and_holidays()
    {
        var app = _f.App;
        var work = app.Tags.GetOrCreate("업무");
        var home = app.Tags.GetOrCreate("개인");
        app.EventSeries.Create(new EventDraft("보고", "", new DateOnly(2026, 12, 5), null, null, null, RecurrenceRule.None, null, [], TagIds: [work.Id]));
        app.EventSeries.Create(new EventDraft("저녁", "", new DateOnly(2026, 12, 5), null, null, null, RecurrenceRule.None, null, [], TagIds: [home.Id]));
        app.EventSeries.Create(new EventDraft("기타", "", new DateOnly(2026, 12, 5), null, null, null, RecurrenceRule.None, null, []));
        app.Items.Add("2026-12-05", "우유 사기");

        var onlyWork = CalendarMonth.Build(app, 2026, 12, filter: new CalendarFilter(
            ShowAll: false, TopicIds: new HashSet<string> { work.Id }, IncludeUntagged: false, IncludeTodos: false, ShowHolidays: false));
        var fifth = onlyWork.Find(new DateOnly(2026, 12, 5))!;
        Assert.Equal(["보고"], fifth.Events.Select(e => e.Event.Title));
        Assert.Empty(fifth.Items);
        Assert.False(onlyWork.Find(new DateOnly(2026, 12, 25))!.IsRedDay);
        Assert.Null(onlyWork.Find(new DateOnly(2026, 12, 25))!.Annotation);

        var workAndUntagged = CalendarMonth.Build(app, 2026, 12, filter: new CalendarFilter(
            ShowAll: false, TopicIds: new HashSet<string> { work.Id }, IncludeUntagged: true, IncludeTodos: true, ShowHolidays: true));
        var fifth2 = workAndUntagged.Find(new DateOnly(2026, 12, 5))!;
        Assert.Equal(["기타", "보고"], fifth2.Events.Select(e => e.Event.Title).OrderBy(x => x).ToArray());
        Assert.Single(fifth2.Items);
        Assert.True(workAndUntagged.Find(new DateOnly(2026, 12, 25))!.IsRedDay);
    }
}

public sealed class MonthWidgetLayoutTests : IDisposable
{
    private readonly AppFixture _f = new();
    public void Dispose() => _f.Dispose();

    private void Event(string title, DateOnly start, DateOnly? end = null, TimeOnly? time = null, string? color = null) =>
        _f.App.EventSeries.Create(new EventDraft(title, "", start, time, end, null, new RecurrenceRule(), color, []));

    private static IReadOnlyList<WidgetLine> At(CalendarMonth m, IReadOnlyList<IReadOnlyList<WidgetLine>> lines, int day) =>
        lines[m.Cells.ToList().FindIndex(c => c.Date == new DateOnly(2026, 12, day) && c.InMonth)];

    [Fact]
    public void Multi_day_event_keeps_one_line_across_its_days_and_shows_its_title_once_per_week()
    {
        // December 2026: Sunday 6 .. Saturday 12 is one week row; 8 .. 15 crosses into the next one
        Event("학회", new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 8));
        Event("출장", new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 15), color: "#E64980");
        Event("점심", new DateOnly(2026, 12, 10), time: new TimeOnly(12, 0));
        _f.App.Items.Add("2026-12-09", "장보기\n우유");

        var m = CalendarMonth.Build(_f.App, 2026, 12);
        var lines = MonthWidgetLayout.Build(m, 5);
        Assert.Equal(m.Cells.Count, lines.Count);

        // 학회 holds line 0 on the 7th and 8th, so 출장 starts on line 1 and stays there for the rest of the week
        Assert.Equal(["학회"], At(m, lines, 7).Select(l => l.Text));
        Assert.Equal([WidgetLineKind.EventContinued, WidgetLineKind.Event], At(m, lines, 8).Select(l => l.Kind));
        Assert.Equal("출장", At(m, lines, 8)[1].Text);
        Assert.Equal("#E64980", At(m, lines, 8)[1].Color);
        var ninth = At(m, lines, 9);
        Assert.Equal([WidgetLineKind.Blank, WidgetLineKind.EventContinued, WidgetLineKind.Todo], ninth.Select(l => l.Kind));
        Assert.Equal("장보기", ninth[2].Text);                         // first line of the to-do
        // a later one-day event fills the free line 0 instead of going under the bar
        Assert.Equal([WidgetLineKind.Event, WidgetLineKind.EventContinued], At(m, lines, 10).Select(l => l.Kind));
        Assert.Equal("점심", At(m, lines, 10)[0].Text);
        Assert.Equal([WidgetLineKind.Blank, WidgetLineKind.EventContinued], At(m, lines, 12).Select(l => l.Kind));

        // next week: the title again on its first day there, then a plain bar
        Assert.Equal(WidgetLineKind.Event, At(m, lines, 13)[0].Kind);
        Assert.Equal("출장", At(m, lines, 13)[0].Text);
        Assert.Equal(WidgetLineKind.EventContinued, At(m, lines, 15)[0].Kind);
        Assert.Empty(At(m, lines, 16));
    }

    [Fact]
    public void Entries_that_do_not_fit_become_a_count()
    {
        for (int i = 0; i < 5; i++) _f.App.Items.Add("2026-12-10", "할 일 " + i);

        var m = CalendarMonth.Build(_f.App, 2026, 12);
        var tenth = At(m, MonthWidgetLayout.Build(m, 3), 10);
        Assert.Equal(["할 일 0", "할 일 1", "+3"], tenth.Select(l => l.Text));
        Assert.Equal(WidgetLineKind.More, tenth[^1].Kind);
        Assert.Equal(["할 일 0", "할 일 1", "할 일 2", "할 일 3", "할 일 4"], At(m, MonthWidgetLayout.Build(m, 5), 10).Select(l => l.Text));
    }
}

public sealed class TodayWidgetLayoutTests : IDisposable
{
    private readonly AppFixture _f = new();
    public void Dispose() => _f.Dispose();

    private void Event(string title, DateOnly start, DateOnly? end = null, TimeOnly? time = null, string? color = null) =>
        _f.App.EventSeries.Create(new EventDraft(title, "", start, time, end, null, new RecurrenceRule(), color, []));

    [Fact]
    public void Includes_only_todays_events_and_open_todos_in_clean_order()
    {
        var today = new DateOnly(2026, 12, 7);
        // yesterday and tomorrow must not appear
        Event("어제 일정", today.AddDays(-1), time: new TimeOnly(10, 0));
        Event("내일 일정", today.AddDays(1), time: new TimeOnly(9, 0));
        _f.App.Items.Add("2026-12-06", "어제 할 일");
        _f.App.Items.Add("2026-12-08", "내일 할 일");

        // today: multi-day continuing from yesterday, timed events out of order, all-day event, open & done todos
        Event("오후 회의", today, time: new TimeOnly(15, 0), color: "#2F54EB");
        Event("오전 치과", today, time: new TimeOnly(9, 30));
        Event("출장", today.AddDays(-1), end: today.AddDays(1), time: new TimeOnly(8, 0), color: "#E64980");
        Event("워크숍", today);

        var openTodo = _f.App.Items.Add("2026-12-07", "장보기\n우유");
        _f.App.Items.SetTextColor(openTodo.Id, "#2E9E5B");
        var doneTodo = _f.App.Items.Add("2026-12-07", "이미 끝난 할 일");
        _f.App.Items.SetDone(doneTodo.Id, true);

        var content = TodayWidgetLayout.Build(_f.App, today, maxRows: 10);

        Assert.Equal("12월 7일", content.DateText);
        Assert.Equal("월", content.WeekdayText);
        Assert.False(content.IsRedDay);
        Assert.False(content.IsSaturday);
        Assert.Null(content.EmptyText);

        Assert.Equal(5, content.Rows.Count);
        // all-day / continuing multi-day first, then chronological timed events, then open todos
        Assert.Equal(["워크숍", "출장", "오전 치과", "오후 회의", "장보기"], content.Rows.Select(r => r.Title));
        Assert.Equal([TodayWidgetRowKind.Event, TodayWidgetRowKind.Event, TodayWidgetRowKind.Event, TodayWidgetRowKind.Event, TodayWidgetRowKind.Todo],
            content.Rows.Select(r => r.Kind));
        Assert.Equal([null, null, "09:30", "15:00", null], content.Rows.Select(r => r.TimeText));
        Assert.Equal("#E64980", content.Rows[1].Color);
        Assert.Equal("#2F54EB", content.Rows[3].Color);
        Assert.Equal("#2E9E5B", content.Rows[4].Color);
    }

    [Fact]
    public void Overflow_summarizes_hidden_events_and_todos_by_category()
    {
        var today = new DateOnly(2026, 12, 7);
        Event("회의 1", today, time: new TimeOnly(9, 0));
        Event("회의 2", today, time: new TimeOnly(11, 0));
        Event("회의 3", today, time: new TimeOnly(14, 0));
        _f.App.Items.Add("2026-12-07", "할 일 1");
        _f.App.Items.Add("2026-12-07", "할 일 2");

        var fit3 = TodayWidgetLayout.Build(_f.App, today, maxRows: 3);
        Assert.Equal(["회의 1", "회의 2", "일정 +1 · 할 일 +2"], fit3.Rows.Select(r => r.Title));
        Assert.Equal(TodayWidgetRowKind.More, fit3.Rows[^1].Kind);

        var fit4 = TodayWidgetLayout.Build(_f.App, today, maxRows: 4);
        Assert.Equal(["회의 1", "회의 2", "회의 3", "할 일 +2"], fit4.Rows.Select(r => r.Title));

        var fit1 = TodayWidgetLayout.Build(_f.App, today, maxRows: 1);
        Assert.Equal(["일정 3 · 할 일 2"], fit1.Rows.Select(r => r.Title));
    }

    [Fact]
    public void Empty_state_distinguishes_no_items_from_all_todos_completed_and_marks_holidays()
    {
        var christmas = new DateOnly(2026, 12, 25);
        var empty = TodayWidgetLayout.Build(_f.App, christmas, maxRows: 5);
        Assert.True(empty.IsRedDay);
        Assert.Equal(TodayAnnotationKind.Holiday, empty.AnnotationKind);
        Assert.False(string.IsNullOrEmpty(empty.Annotation));
        Assert.Empty(empty.Rows);
        Assert.Equal("오늘 일정과 할 일이 없습니다", empty.EmptyText);

        var done = _f.App.Items.Add("2026-12-25", "선물 포장");
        _f.App.Items.SetDone(done.Id, true);
        var allDone = TodayWidgetLayout.Build(_f.App, christmas, maxRows: 5);
        Assert.Empty(allDone.Rows);
        Assert.Equal("오늘 할 일을 모두 마쳤습니다", allDone.EmptyText);
    }
}

public sealed class SyncCoordinatorTests : IDisposable
{
    private readonly AppFixture _phone = new();
    private readonly AppFixture _pc = new();
    public void Dispose() { _phone.Dispose(); _pc.Dispose(); }

    private static SyncCoordinator Coordinator(AppFixture f, MemoryRemote remote, ITokenStore? tokens = null)
    {
        var c = new SyncCoordinator(f.App, tokens ?? new MemoryTokens(), (_, _) => remote);
        c.Config = new SyncConfig("https://github.com/me/calendar.git", "my_calendar_sync", "test", AutoSync: true);
        return c;
    }

    [Fact]
    public async Task Two_devices_exchange_edits_and_then_stay_quiet()
    {
        var remote = new MemoryRemote();
        var phone = Coordinator(_phone, remote);
        var pc = Coordinator(_pc, remote);

        _pc.App.Items.Add("2026-12-05", "PC에서 쓴 할 일");
        await pc.RunAsync(SyncTrigger.User);
        bool changed = false;
        _phone.App.CalendarChanged += () => changed = true;
        var r = await phone.RunAsync(SyncTrigger.User);
        Assert.NotNull(r);
        Assert.True(changed);
        Assert.Equal("PC에서 쓴 할 일", Assert.Single(_phone.App.Items.GetByDay("2026-12-05")).Content);

        _phone.App.Countdowns.Add("시험", "2027-01-20", CountdownType.Exam);
        await phone.RunAsync(SyncTrigger.User);
        await pc.RunAsync(SyncTrigger.User);
        Assert.Equal("시험", Assert.Single(_pc.App.Countdowns.List()).Title);

        int commits = remote.Messages.Count;
        await phone.RunAsync(SyncTrigger.User);
        await pc.RunAsync(SyncTrigger.User);
        Assert.Equal(commits, remote.Messages.Count);       // no ping-pong
    }

    [Fact]
    public async Task User_sync_waits_for_in_flight_automatic_sync_and_fetches_new_pc_changes()
    {
        var inner = new MemoryRemote();
        var pc = Coordinator(_pc, inner);
        var enteredFirstFetch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstFetch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int fetches = 0;

        var blockingRemote = new GatedRemote(inner, async ct =>
        {
            if (Interlocked.Increment(ref fetches) == 1)
            {
                enteredFirstFetch.TrySetResult();
                await releaseFirstFetch.Task.WaitAsync(ct);
            }
        });

        var phone = new SyncCoordinator(_phone.App, new MemoryTokens(), (_, _) => blockingRemote);
        phone.Config = new SyncConfig("https://github.com/me/calendar.git", "my_calendar_sync", "test", AutoSync: true);

        // 1. Automatic sync (e.g. OnResume) starts and holds the sync gate.
        var autoTask = phone.RunAsync(SyncTrigger.Resume);
        await enteredFirstFetch.Task;

        // 2. While Resume sync is in flight, PC adds a new item and pushes it.
        _pc.App.Items.Add("2026-12-06", "Resume 도중 PC에서 추가");
        await pc.RunAsync(SyncTrigger.User);

        // 3. User presses the '동기화' button while Resume is still running.
        var userTask = phone.RunAsync(SyncTrigger.User);

        // 4. Release the in-flight Resume sync; User sync must then run a fresh round and receive PC's item.
        releaseFirstFetch.TrySetResult();
        await autoTask;
        var userReport = await userTask;

        Assert.NotNull(userReport);
        Assert.Equal("Resume 도중 PC에서 추가", Assert.Single(_phone.App.Items.GetByDay("2026-12-06")).Content);
        Assert.True(fetches >= 2);
    }

    private sealed class GatedRemote(DeskCal.Sync.ICalendarFolderRemote inner, Func<CancellationToken, Task> beforeFetch) : DeskCal.Sync.ICalendarFolderRemote
    {
        public async Task<DeskCal.Sync.RemoteFolder> FetchAsync(CancellationToken ct)
        {
            await beforeFetch(ct);
            return await inner.FetchAsync(ct);
        }

        public Task<DeskCal.Sync.PushOutcome> PushAsync(DeskCal.Sync.RemoteFolder from, DeskCal.Sync.FolderChanges changes, string message, CancellationToken ct) =>
            inner.PushAsync(from, changes, message, ct);
    }

    [Fact]
    public async Task Missing_token_stops_automatic_rounds_until_a_token_is_saved()
    {
        var remote = new MemoryRemote();
        var tokens = new MemoryTokens(null);
        var c = Coordinator(_phone, remote, tokens);
        Assert.Null(await c.RunAsync(SyncTrigger.Periodic));
        Assert.True(c.Status.NeedsToken);
        Assert.Null(await c.RunAsync(SyncTrigger.Periodic));     // still paused
        await c.SaveTokenAsync("ghp_new");
        Assert.False(c.Status.NeedsToken);
        Assert.NotNull(await c.RunAsync(SyncTrigger.Periodic));
    }

    [Fact]
    public async Task Failures_back_off_automatic_rounds_but_not_the_users()
    {
        var c = new SyncCoordinator(_phone.App, new MemoryTokens(), (_, _) => throw new DeskCal.Sync.GitException("네트워크 오류", isTransientNetwork: true));
        c.Config = new SyncConfig("me/calendar", "my_calendar_sync", "test", true);
        Assert.Null(await c.RunAsync(SyncTrigger.User));
        Assert.True(c.NextAllowed() > _phone.App.LocalNow);
        Assert.Null(await c.RunAsync(SyncTrigger.Periodic));
        Assert.Equal("네트워크 오류", c.Status.LastError);
        _phone.Clock.Local = _phone.Clock.Local.AddHours(2);
        Assert.False(c.NextAllowed() > _phone.App.LocalNow);
    }

    /// <summary>Phone and PC share 20 to-dos; then the PC deletes 15 of them and publishes that.</summary>
    private async Task<(SyncCoordinator Phone, MemoryRemote Remote)> MassDeletionOnThePc()
    {
        var remote = new MemoryRemote();
        var phone = Coordinator(_phone, remote);
        var pc = Coordinator(_pc, remote);
        var ids = Enumerable.Range(0, 20).Select(i => _pc.App.Items.Add("2026-12-05", $"할 일 {i}").Id).ToList();
        await pc.RunAsync(SyncTrigger.User);
        await phone.RunAsync(SyncTrigger.User);
        Assert.Equal(20, _phone.App.Items.GetByDay("2026-12-05").Count);

        _pc.Clock.Local = _pc.Clock.Local.AddMinutes(5);
        foreach (var id in ids.Take(15)) _pc.App.Items.SoftDelete(id);
        await pc.RunConfirmedAsync();
        return (phone, remote);
    }

    [Fact]
    public async Task A_mass_deletion_changes_nothing_and_stops_automatic_rounds_until_the_user_agrees()
    {
        var (phone, remote) = await MassDeletionOnThePc();
        int commits = remote.Messages.Count;

        Assert.Null(await phone.RunAsync(SyncTrigger.Periodic));
        Assert.True(phone.Status.NeedsConfirm);
        Assert.Contains("이 폰에서 15개", phone.Status.LastError);
        Assert.Equal(20, _phone.App.Items.GetByDay("2026-12-05").Count);
        Assert.False(phone.NextAllowed() > _phone.App.LocalNow);       // a question is not a failure

        Assert.Null(await phone.RunAsync(SyncTrigger.Resume));         // waits for the user
        Assert.Null(await phone.RunAsync(SyncTrigger.User));           // the user's button asks, it does not go ahead by itself
        Assert.True(phone.Status.NeedsConfirm);
        Assert.Equal(20, _phone.App.Items.GetByDay("2026-12-05").Count);
        Assert.Equal(commits, remote.Messages.Count);

        Assert.NotNull(await phone.RunConfirmedAsync());
        Assert.False(phone.Status.NeedsConfirm);
        Assert.Null(phone.Status.LastError);
        Assert.Equal(5, _phone.App.Items.GetByDay("2026-12-05").Count);
        Assert.NotNull(await phone.RunAsync(SyncTrigger.Periodic));
    }

    [Fact]
    public async Task A_database_other_than_the_last_synced_one_is_asked_about_in_the_phones_words()
    {
        var remote = new MemoryRemote();
        var phone = Coordinator(_phone, remote);
        _phone.App.Items.Add("2026-12-05", "폰의 할 일");
        await phone.RunAsync(SyncTrigger.User);
        _phone.App.Settings.SetString(DeskCal.Sync.CalendarFolderSync.BaseIdKey, "an-older-copy");

        Assert.Null(await phone.RunAsync(SyncTrigger.AppStart));
        Assert.True(phone.Status.NeedsConfirm);
        Assert.StartsWith("이 폰의 달력이", phone.Status.LastError);
        phone.Config = phone.Config;                                   // saving the settings lets automatic rounds look again
        Assert.False(phone.Status.NeedsConfirm);
    }

    [Theory]
    [InlineData("https://github.com/Ubermensch216/my-cal.git", "Ubermensch216", "my-cal")]
    [InlineData("https://github.com/a/b", "a", "b")]
    [InlineData("a/b.c", "a", "b.c")]
    public void Repository_addresses_are_understood(string text, string owner, string repo)
    {
        Assert.True(GitHubRepo.TryParse(text, out var o, out var r));
        Assert.Equal((owner, repo), (o, r));
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://gitlab.com/a/b")]
    [InlineData("https://github.com/a")]
    [InlineData("a/b/c")]
    public void Other_addresses_are_rejected(string text) => Assert.False(GitHubRepo.TryParse(text, out _, out _));
}

public sealed class ReminderSchedulerTests : IDisposable
{
    private readonly AppFixture _f = new();
    public void Dispose() => _f.Dispose();

    private sealed class Sink : IAlarmSink, IReminderNotifier
    {
        public DateTime? At;
        public List<ReminderMessage> Shown = [];
        public void ScheduleAt(DateTime t) => At = t;
        public void Cancel() => At = null;
        public void Show(IReadOnlyList<ReminderMessage> m) => Shown.AddRange(m);
    }

    [Fact]
    public void The_next_reminder_becomes_the_alarm_and_ringing_shows_it_once()
    {
        var app = _f.App;
        app.EventSeries.Create(new EventDraft("치과", "", new DateOnly(2026, 12, 2), new TimeOnly(10, 0), null, null, RecurrenceRule.None, null,
            [new ReminderSpec(15)]));
        var sink = new Sink();
        var s = new ReminderScheduler(app, sink, sink);
        Assert.Equal(new DateTime(2026, 12, 2, 9, 45, 0), s.Reschedule());
        Assert.Equal(new DateTime(2026, 12, 2, 9, 45, 0), sink.At);

        _f.Clock.Local = new DateTime(2026, 12, 2, 9, 45, 10);
        Assert.Equal("치과", Assert.Single(s.OnAlarm()).Title);
        Assert.Empty(s.OnAlarm());          // handled
        Assert.Null(sink.At);
    }

    [Fact]
    public void Turning_reminders_off_cancels_the_alarm_and_turning_on_does_not_replay_old_ones()
    {
        var app = _f.App;
        app.EventSeries.Create(new EventDraft("회의", "", new DateOnly(2026, 12, 2), new TimeOnly(9, 30), null, null, RecurrenceRule.None, null,
            [new ReminderSpec(10)]));
        var sink = new Sink();
        var s = new ReminderScheduler(app, sink, sink) { Enabled = false };
        Assert.Null(sink.At);
        _f.Clock.Local = new DateTime(2026, 12, 2, 9, 25, 0);
        s.Enabled = true;
        Assert.Empty(s.OnAlarm());
        Assert.Empty(sink.Shown);
    }
}

public sealed class QuickInputTests
{
    [Fact]
    public void A_sentence_becomes_a_draft_with_code_computed_date()
    {
        var today = new DateOnly(2026, 12, 2);     // Wednesday
        var result = QuickInput.Parse("다음 주 화요일 오후 3시 팀 회의 1시간, 15분 전 알림", today);
        var draft = QuickInput.ToDraft(result.Event);
        Assert.NotNull(draft);
        Assert.Equal(new DateOnly(2026, 12, 8), draft!.StartDate);
        Assert.Equal(new TimeOnly(15, 0), draft.StartTime);
        Assert.Contains("팀 회의", draft.Title);
        Assert.Equal([15], draft.Reminders.Select(r => r.OffsetMinutes));
        Assert.Contains("12/8(화) 15:00", QuickInput.Describe(draft));
    }

    [Fact]
    public void A_sentence_without_a_date_is_not_saved() =>
        Assert.Null(QuickInput.ToDraft(QuickInput.Parse("팀 회의", new DateOnly(2026, 12, 2)).Event));
}

public sealed class AuthFailureTests : IDisposable
{
    private readonly AppFixture _f = new();
    public void Dispose() => _f.Dispose();

    [Fact]
    public async Task A_refused_token_from_the_transport_pauses_automatic_sync()
    {
        var c = new SyncCoordinator(_f.App, new MemoryTokens(), (_, _) => throw new DeskCal.Sync.GitException("토큰이 거부되었습니다.", "401", isAuthError: true));
        c.Config = new SyncConfig("git@github.com:me/calendar.git", "my_calendar_sync", "test", true);
        Assert.True(c.Config.IsConfigured);
        Assert.Null(await c.RunAsync(SyncTrigger.User));
        Assert.True(c.Status.NeedsToken);
        _f.Clock.Local = _f.Clock.Local.AddDays(1);
        Assert.Null(await c.RunAsync(SyncTrigger.Periodic));     // still paused after the back-off has passed
    }
}

public sealed class UnexpectedFailureTests : IDisposable
{
    private readonly AppFixture _f = new();
    public void Dispose() => _f.Dispose();

    [Fact]
    public async Task An_unexpected_exception_is_recorded_not_thrown()
    {
        var c = new SyncCoordinator(_f.App, new MemoryTokens(), (_, _) => throw new NullReferenceException("boom"));
        c.Config = new SyncConfig("me/calendar", "my_calendar_sync", "test", true);
        Assert.Null(await c.RunAsync(SyncTrigger.Periodic));
        Assert.Contains("NullReferenceException", c.Status.LastError);
        Assert.False(c.Status.NeedsToken);
        Assert.False(c.Status.Running);
    }
}
