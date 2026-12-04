using DeskCal.Core;
using DeskCal.Data;
using MobileCal.Services;

namespace MobileCal.Tests;

public sealed class EventEditingTests : IDisposable
{
    private readonly AppFixture _f = new();
    public void Dispose() => _f.Dispose();

    private static readonly DateOnly Dec7 = new(2026, 12, 7);

    private static EventDraft Draft(string title, DateOnly day, RecurrenceRule? rule = null, IReadOnlyList<string>? tags = null) =>
        new(title, "", day, new TimeOnly(10, 0), null, new TimeOnly(11, 0), rule ?? RecurrenceRule.None, null, [], TagIds: tags);

    private static readonly RecurrenceRule Weekly = new() { Kind = RepeatKind.Weekly };

    [Fact]
    public void Dday_is_created_with_the_event_follows_it_and_goes_with_it()
    {
        var app = _f.App;
        var e = EventEditing.Create(app, Draft("시험", Dec7), new DdayOptions(CountdownType.Exam, ShowCard: false, ShowBottom: true));
        var cd = Assert.Single(app.Countdowns.List());
        Assert.Equal((e.CountdownId, "시험", "2026-12-07", CountdownType.Exam, false, true), (cd.Id, cd.Title, cd.Date, cd.Type, cd.ShowCard, cd.ShowBottom));

        EventEditing.Update(app, e.Id, Dec7, EditScope.All, Draft("기말시험", Dec7.AddDays(1)), new DdayOptions(CountdownType.Exam));
        cd = Assert.Single(app.Countdowns.List());
        Assert.Equal((e.CountdownId, "기말시험", "2026-12-08"), (cd.Id, cd.Title, cd.Date));

        EventEditing.Update(app, e.Id, Dec7.AddDays(1), EditScope.All, Draft("기말시험", Dec7.AddDays(1)), null);
        Assert.Empty(app.Countdowns.List());
        Assert.Null(app.EventSeries.Load(e.Id)!.CountdownId);
    }

    [Fact]
    public void Editing_the_whole_series_from_a_later_occurrence_keeps_its_first_day()
    {
        var app = _f.App;
        var e = EventEditing.Create(app, Draft("회의", Dec7, Weekly), null);
        var later = Dec7.AddDays(14);
        EventEditing.Update(app, e.Id, later, EditScope.All, Draft("주간 회의", later, Weekly), null);
        var d = app.EventSeries.Load(e.Id)!;
        Assert.Equal(("주간 회의", Dec7), (d.Title, d.StartDate));
    }

    [Fact]
    public void One_occurrence_gets_a_countdown_of_its_own_and_keeps_the_topics()
    {
        var app = _f.App;
        var tag = app.Tags.Create("업무", "#4C8DFF");
        var e = EventEditing.Create(app, Draft("회의", Dec7, Weekly, [tag.Id]), new DdayOptions(CountdownType.Custom));
        var later = Dec7.AddDays(7);
        EventEditing.Update(app, e.Id, later, EditScope.This, Draft("발표", later, Weekly, [tag.Id]), new DdayOptions(CountdownType.Custom));

        Assert.Equal(2, app.Countdowns.List().Count);
        var cell = CalendarMonth.Build(app, 2026, 12).Find(later)!;
        var moved = Assert.Single(cell.Events).Event;
        Assert.NotEqual(e.CountdownId, moved.CountdownId);
        Assert.Equal("업무", Assert.Single(cell.TopicsOf(moved)).Name);
    }

    [Fact]
    public void An_event_without_a_colour_takes_its_primary_topics_colour_on_the_month_and_widget()
    {
        var app = _f.App;
        var first = app.Tags.Create("업무", "#112233");
        var second = app.Tags.Create("개인", "#445566");
        EventEditing.Create(app, Draft("회의", Dec7, tags: [second.Id, first.Id]), null);
        CellBackgrounds.Set(app, Dec7, "#FFE08A");

        var month = CalendarMonth.Build(app, 2026, 12);
        var cell = month.Find(Dec7)!;
        Assert.Equal("#445566", cell.ColorOf(cell.Events[0].Event));
        Assert.Equal("#FFE08A", cell.Background);
        Assert.Contains(MonthWidgetLayout.Build(month, 5).SelectMany(l => l), l => l.Color == "#445566");

        CellBackgrounds.Set(app, Dec7, null);
        Assert.Null(CalendarMonth.Build(app, 2026, 12).Find(Dec7)!.Background);
    }

    [Fact]
    public void Topics_typed_in_the_title_follow_the_picked_ones_and_unknown_names_can_stay()
    {
        var tags = _f.App.Tags;
        var work = tags.Create("업무");
        var home = tags.Create("가족");
        Assert.Equal(["새것"], Topics.UnknownIn(tags, "저녁 #가족 #새것"));

        var kept = Topics.ApplyTitle(tags, "저녁 #가족 #새것", [work.Id], createUnknown: false);
        Assert.Equal("저녁 #새것", kept.Title);
        Assert.Equal([work.Id, home.Id], kept.TagIds);

        var made = Topics.ApplyTitle(tags, "저녁 #새것", [], createUnknown: true);
        Assert.Equal("저녁", made.Title);
        Assert.Equal(tags.FindByName("새것")!.Id, Assert.Single(made.TagIds));
    }

    [Fact]
    public void Moving_the_start_keeps_the_length_and_no_end_stays_no_end()
    {
        var span = EventSpan.From(Draft("a", Dec7)).WithLength(90).MoveStart(Dec7, new TimeOnly(23, 0));
        Assert.Equal((Dec7.AddDays(1), new TimeOnly(0, 30), 90), (span.End, span.EndTime!.Value, span.Minutes!.Value));

        var open = span.WithLength(null).MoveStart(Dec7.AddDays(3), new TimeOnly(8, 0));
        Assert.Null(open.EndTime);
        Assert.Equal(Dec7.AddDays(4), open.End);
        Assert.Equal("종료 시각 없음", (open with { End = open.Start }).Describe(false));

        var noEnd = new EventDraft("a", "", Dec7, new TimeOnly(9, 0), null, null, RecurrenceRule.None, null, []);
        var (_, _, end, endTime) = EventSpan.From(noEnd).ToDraft(false);
        Assert.Null(end);
        Assert.Null(endTime);
    }

    [Fact]
    public void Reminders_keep_their_sound_and_own_time_until_the_time_is_changed()
    {
        ReminderSpec[] loaded = [new(1440, "18:00", "bell")];
        var same = EventEditing.Reminders(loaded, [0, 1440], allDay: true, "09:00", clockChanged: false);
        Assert.Equal([new ReminderSpec(0, "09:00"), new ReminderSpec(1440, "18:00", "bell")], same);

        var changed = EventEditing.Reminders(loaded, [1440], allDay: true, "07:30", clockChanged: true);
        Assert.Equal([new ReminderSpec(1440, "07:30", "bell")], changed);
    }
}
