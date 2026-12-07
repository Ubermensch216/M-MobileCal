namespace MobileCal.Services;

public enum TodayWidgetRowKind
{
    Event,
    Todo,
    More,
}

public enum TodayAnnotationKind
{
    None,
    Holiday,
    Festival,
    Term,
}

public sealed record TodayWidgetRow(
    TodayWidgetRowKind Kind,
    string Title,
    string? TimeText,
    string? Color,
    bool Done);

public sealed record TodayWidgetContent(
    DateOnly Date,
    string DateText,
    string WeekdayText,
    bool IsRedDay,
    bool IsSaturday,
    string? Annotation,
    TodayAnnotationKind AnnotationKind,
    IReadOnlyList<TodayWidgetRow> Rows,
    string? EmptyText);

/// <summary>
/// Content of the 3x2 home-screen widget: strictly today's events (all-day first, then chronological) followed by today's open
/// to-dos, trimmed to the rows that fit with a category-aware overflow summary.
/// </summary>
public static class TodayWidgetLayout
{
    public static TodayWidgetContent Build(AppServices app, DateOnly today, int maxRows)
    {
        var cell = CalendarMonth.BuildRange(app, today, today)[0];
        return Build(cell, maxRows);
    }

    public static TodayWidgetContent Build(DayCell cell, int maxRows)
    {
        var today = cell.Date;
        var info = cell.Info;
        var (annotation, annotationKind) = info.HolidayName is { } h ? (h, TodayAnnotationKind.Holiday)
            : info.FestivalName is { } f ? (f, TodayAnnotationKind.Festival)
            : info.Term is { } t ? (t.Name, TodayAnnotationKind.Term)
            : ((string?)null, TodayAnnotationKind.None);

        var rows = new List<TodayWidgetRow>();

        var events = cell.Events
            .OrderBy(o => o.StartTime is null || o.Date != today ? 0 : 1)
            .ThenBy(o => o.Date == today ? o.StartTime : null)
            .ThenBy(o => o.Date == today ? o.EndTime : null)
            .ThenBy(o => o.Event.Title, StringComparer.CurrentCulture);

        foreach (var occ in events)
        {
            var e = occ.Event;
            string? time = occ.StartTime is { } st && occ.Date == today ? Texts.Time(st) : null;
            rows.Add(new TodayWidgetRow(TodayWidgetRowKind.Event, OneLine(e.Title), time, cell.ColorOf(e), e.Done));
        }

        var todos = cell.Items.Where(i => !i.IsJournal).ToList();
        int doneTodoCount = 0;
        foreach (var it in todos)
        {
            if (it.Done) { doneTodoCount++; continue; }
            rows.Add(new TodayWidgetRow(TodayWidgetRowKind.Todo, OneLine(it.Content), null, it.TextColor, false));
        }

        string? emptyText = rows.Count == 0
            ? (doneTodoCount > 0 ? "오늘 할 일을 모두 마쳤습니다" : "오늘 일정과 할 일이 없습니다")
            : null;

        return new TodayWidgetContent(
            Date: today,
            DateText: $"{today.Month}월 {today.Day}일",
            WeekdayText: Texts.Weekday(today.DayOfWeek),
            IsRedDay: cell.IsRedDay,
            IsSaturday: today.DayOfWeek == DayOfWeek.Saturday,
            Annotation: annotation,
            AnnotationKind: annotationKind,
            Rows: Fit(rows, Math.Max(1, maxRows)),
            EmptyText: emptyText);
    }

    private static IReadOnlyList<TodayWidgetRow> Fit(List<TodayWidgetRow> rows, int maxRows)
    {
        if (rows.Count <= maxRows) return rows;
        int visibleCount = Math.Max(0, maxRows - 1);
        var shown = rows.Take(visibleCount).ToList();
        int hiddenEvents = 0, hiddenTodos = 0;
        for (int i = visibleCount; i < rows.Count; i++)
        {
            if (rows[i].Kind == TodayWidgetRowKind.Event) hiddenEvents++;
            else if (rows[i].Kind == TodayWidgetRowKind.Todo) hiddenTodos++;
        }

        string prefix = visibleCount > 0 ? "+" : "";
        var parts = new List<string>(2);
        if (hiddenEvents > 0) parts.Add($"일정 {prefix}{hiddenEvents}");
        if (hiddenTodos > 0) parts.Add($"할 일 {prefix}{hiddenTodos}");
        shown.Add(new TodayWidgetRow(TodayWidgetRowKind.More, string.Join(" · ", parts), null, null, false));
        return shown;
    }

    private static string OneLine(string s)
    {
        foreach (var line in s.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0) return trimmed;
        }
        return s.Trim();
    }
}
