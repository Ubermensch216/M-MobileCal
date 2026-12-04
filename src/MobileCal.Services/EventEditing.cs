using DeskCal.Core;
using DeskCal.Data;

namespace MobileCal.Services;

/// <summary>The D-day part of the event editor: the countdown's kind and where the desktop shows it.</summary>
public sealed record DdayOptions(CountdownType Type, bool ShowCard = true, bool ShowBottom = false);

/// <summary>Which occurrences of a repeating event an edit applies to.</summary>
public enum EditScope { All, This, Future }

/// <summary>
/// Saving an event together with its linked D-day countdown, in the same order and with the same rules as the desktop's
/// event editor (EventEditorWindow.Save): the countdown belongs to the event, so it follows the chosen scope.
/// </summary>
public static class EventEditing
{
    public static EventEntry Create(AppServices app, EventDraft draft, DdayOptions? dday)
    {
        Require(draft);
        string? countdownId = dday is null ? null : NewId();
        if (countdownId is not null) Upsert(app, countdownId, draft, dday!, null);
        return app.EventSeries.Create(draft with { CountdownId = countdownId });
    }

    /// <param name="occurrence">The day of the occurrence that was opened; <paramref name="draft"/> holds the values as shown for it.</param>
    public static void Update(AppServices app, string id, DateOnly occurrence, EditScope scope, EventDraft draft, DdayOptions? dday)
    {
        Require(draft);
        if (app.EventSeries.Load(id) is not { } old) return;
        var linked = Linked(app, old.CountdownId);
        if (!old.Rule.IsRepeating) scope = EditScope.All;
        bool fromFirst = occurrence <= old.StartDate;

        switch (scope)
        {
            case EditScope.All:
            {
                int delta = old.StartDate.DayNumber - occurrence.DayNumber;     // back to the series' first day
                var d = draft with { StartDate = draft.StartDate.AddDays(delta), EndDate = draft.EndDate?.AddDays(delta) };
                string? countdownId = dday is null ? null : old.CountdownId ?? NewId();
                if (countdownId is not null) Upsert(app, countdownId, d, dday!, linked);
                else if (old.CountdownId is not null) app.Countdowns.Delete(old.CountdownId);
                app.EventSeries.UpdateAll(id, d with { CountdownId = countdownId });
                break;
            }
            case EditScope.This:
            {
                string? countdownId = dday is null ? null : NewId();
                if (countdownId is not null) Upsert(app, countdownId, draft, dday!, linked);
                app.EventSeries.UpdateThis(id, occurrence, draft with { CountdownId = countdownId });
                break;
            }
            case EditScope.Future:
            {
                string? countdownId = dday is null ? null : fromFirst && old.CountdownId is not null ? old.CountdownId : NewId();
                if (countdownId is not null) Upsert(app, countdownId, draft, dday!, linked);
                else if (fromFirst && old.CountdownId is not null) app.Countdowns.Delete(old.CountdownId);
                app.EventSeries.UpdateFuture(id, occurrence, draft with { CountdownId = countdownId });
                break;
            }
        }
    }

    /// <summary>The countdown linked to an event, when it still exists.</summary>
    public static Countdown? Linked(AppServices app, string? countdownId) =>
        string.IsNullOrEmpty(countdownId) ? null : app.Countdowns.List().FirstOrDefault(c => c.Id == countdownId);

    /// <summary>What the countdown of an event on <paramref name="day"/> would read today ("D-12", "3주년" …).</summary>
    public static string DdayPreview(string title, DateOnly day, DdayOptions options, Countdown? linked, DateOnly today)
    {
        var cd = Build("", string.IsNullOrWhiteSpace(title) ? "일정" : title.Trim(), day, options, linked);
        return CountdownCalc.Compute(cd, today) is { } status ? CountdownCalc.Summary(cd, status) : "D-Day";
    }

    /// <summary>
    /// The reminders to store for the offsets ticked in the editor. A reminder that was already there keeps its sound, and its
    /// own clock time unless the editor's time was changed.
    /// </summary>
    public static IReadOnlyList<ReminderSpec> Reminders(
        IReadOnlyList<ReminderSpec> loaded, IEnumerable<int> offsets, bool allDay, string? clock, bool clockChanged) =>
        offsets.Distinct().Order().Select(offset =>
        {
            var prior = loaded.FirstOrDefault(r => r.OffsetMinutes == offset);
            string? time = !allDay ? null : prior is not null && !clockChanged ? prior.CustomTime ?? clock : clock;
            return new ReminderSpec(offset, time, prior?.Sound);
        }).ToList();

    private static Countdown Build(string id, string title, DateOnly day, DdayOptions o, Countdown? linked) =>
        new(id, title, linked is { Lunar: true } ? linked.Date : CountdownCalc.Format(day), o.Type, o.ShowCard, o.ShowBottom, linked?.Lunar ?? false);

    private static void Upsert(AppServices app, string id, EventDraft d, DdayOptions o, Countdown? linked) =>
        app.Countdowns.Upsert(Build(id, d.Title.Trim(), d.StartDate, o, linked));

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static void Require(EventDraft d)
    {
        if (d.Validate() is { Count: > 0 } errors) throw new ArgumentException(string.Join(" ", errors), nameof(d));
    }
}

/// <summary>
/// Start and end of the event being edited. Moving the start keeps the length, as picking a start time on the desktop does.
/// <see cref="EndTime"/> == null is "no end time".
/// </summary>
public sealed record EventSpan(DateOnly Start, TimeOnly StartTime, DateOnly End, TimeOnly? EndTime)
{
    public static EventSpan From(EventDraft d)
    {
        var start = d.StartTime ?? new TimeOnly(9, 0);
        // an all-day draft has no times at all: give it a usual hour, so that switching "all day" off shows something sensible
        if (d.AllDay) return new EventSpan(d.StartDate, start, d.EndDate ?? d.StartDate, start.AddHours(1));
        return new EventSpan(d.StartDate, start, d.EndDate ?? d.StartDate, d.EndTime);
    }

    public EventSpan MoveStart(DateOnly day, TimeOnly time)
    {
        if (EndTime is { } end)
        {
            var length = End.ToDateTime(end) - Start.ToDateTime(StartTime);
            if (length >= TimeSpan.Zero)
            {
                var moved = day.ToDateTime(time) + length;
                return new EventSpan(day, time, DateOnly.FromDateTime(moved), TimeOnly.FromDateTime(moved));
            }
        }
        return this with { Start = day, StartTime = time, End = End.AddDays(day.DayNumber - Start.DayNumber) };
    }

    /// <summary>One of the editor's quick lengths; null removes the end time.</summary>
    public EventSpan WithLength(int? minutes)
    {
        if (minutes is not { } m) return this with { EndTime = null };
        var (time, days) = ClockInput.AddDuration(StartTime, m);
        return this with { End = Start.AddDays(days), EndTime = time };
    }

    /// <summary>The length in minutes of a timed event with an end.</summary>
    public int? Minutes => EndTime is { } e ? (int)(End.ToDateTime(e) - Start.ToDateTime(StartTime)).TotalMinutes : null;

    /// <summary>The badge over the date fields: "1시간 30분", "3일간 · 종일" …</summary>
    public string Describe(bool allDay)
    {
        int days = End.DayNumber - Start.DayNumber + 1;
        if (allDay) return days > 1 ? $"{days}일간 · 종일" : "하루 종일";
        if (Minutes is not { } m) return days > 1 ? $"{days}일간" : "종료 시각 없음";
        if (m <= 0) return "";
        var span = TimeSpan.FromMinutes(m);
        if (span.Days > 0) return span.Hours > 0 ? $"{span.Days}일 {span.Hours}시간" : $"{span.Days}일간";
        if (span.Hours > 0) return span.Minutes > 0 ? $"{span.Hours}시간 {span.Minutes}분" : $"{span.Hours}시간";
        return $"{span.Minutes}분";
    }

    /// <summary>The dates and times of the draft to save.</summary>
    public (DateOnly Start, TimeOnly? StartTime, DateOnly? End, TimeOnly? EndTime) ToDraft(bool allDay) =>
        (Start, allDay ? null : StartTime, End == Start ? null : End, allDay ? null : EndTime);
}

/// <summary>Topic tags typed as "#name" in an event title (the desktop editor reads them the same way).</summary>
public static class Topics
{
    /// <summary>Names in the title that are not topics yet.</summary>
    public static IReadOnlyList<string> UnknownIn(TagRepository tags, string title) =>
        TagSyntax.Parse(title).TagNames.Where(n => tags.FindByName(n) is null).ToList();

    /// <summary>
    /// Move the title's #names into the topic list (after the ones already picked, so a picked primary topic stays primary).
    /// Unknown names become new topics when <paramref name="createUnknown"/> is set, and stay in the title otherwise.
    /// </summary>
    public static (string Title, List<string> TagIds) ApplyTitle(TagRepository tags, string title, IEnumerable<string> picked, bool createUnknown)
    {
        var ids = picked.ToList();
        var parsed = TagSyntax.Parse(title);
        if (parsed.TagNames.Count == 0) return (title, ids);

        int resolved = 0;
        var skipped = new List<string>();
        foreach (var name in parsed.TagNames)
        {
            var tag = tags.FindByName(name) ?? (createUnknown ? tags.GetOrCreate(name) : null);
            if (tag is null) { skipped.Add(name); continue; }
            resolved++;
            if (!ids.Contains(tag.Id, StringComparer.Ordinal)) ids.Add(tag.Id);
        }
        if (resolved > 0 && parsed.CleanText.Length > 0)
            title = skipped.Count == 0 ? parsed.CleanText : TagSyntax.FormatInline(parsed.CleanText, skipped);
        return (title, ids);
    }
}

/// <summary>
/// The background colour of a day cell. As on the desktop this is a setting of the device (same key), not part of the
/// calendar: the sync format does not carry it.
/// </summary>
public static class CellBackgrounds
{
    private const string Prefix = "cell.bg.";

    public static string? Get(AppServices app, DateOnly day) => app.Settings.GetString(Prefix + CalendarMonth.Day(day));

    public static void Set(AppServices app, DateOnly day, string? hex)
    {
        string key = Prefix + CalendarMonth.Day(day);
        if (string.IsNullOrWhiteSpace(hex)) app.Settings.Remove(key);
        else app.Settings.SetString(key, hex);
    }

    /// <summary>Every coloured day, keyed by "yyyy-MM-dd".</summary>
    public static IReadOnlyDictionary<string, string> All(AppServices app) =>
        app.Settings.GetAll(Prefix).ToDictionary(kv => kv.Key[Prefix.Length..], kv => kv.Value);
}
