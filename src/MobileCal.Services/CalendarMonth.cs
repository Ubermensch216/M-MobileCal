using DeskCal.Core;
using DeskCal.Core.Calendars;

namespace MobileCal.Services;

/// <summary>Topic and category filter applied by the left panel on the month screen.</summary>
public sealed record CalendarFilter(
    bool ShowAll = true,
    IReadOnlySet<string>? TopicIds = null,
    bool IncludeUntagged = true,
    bool IncludeTodos = true,
    bool ShowHolidays = true)
{
    public static readonly CalendarFilter All = new();

    public bool MatchesEvent(IReadOnlyList<Tag> eventTopics)
    {
        if (ShowAll) return true;
        if (eventTopics.Count == 0) return IncludeUntagged;
        return TopicIds is not null && eventTopics.Any(t => TopicIds.Contains(t.Id));
    }

    public bool MatchesTodos => ShowAll || IncludeTodos;
}

/// <summary>Everything one day cell of the month screen shows.</summary>
public sealed record DayCell(
    DateOnly Date, bool InMonth, bool IsToday, DayInfo Info,
    IReadOnlyList<EventOccurrence> Events, IReadOnlyList<Item> Items,
    IReadOnlyDictionary<string, List<Tag>>? EventTags = null, string? Background = null,
    bool ShowHolidays = true)
{
    /// <summary>The topics of an event, primary first.</summary>
    public IReadOnlyList<Tag> TopicsOf(EventEntry e) => EventTags?.GetValueOrDefault(e.Id) ?? (IReadOnlyList<Tag>)[];

    /// <summary>As on the desktop: the event's own colour, else its primary topic's.</summary>
    public string? ColorOf(EventEntry e) => e.Color ?? TopicsOf(e).FirstOrDefault()?.Color;

    /// <summary>Sunday or a public holiday (drawn red). Saturday is drawn blue separately.</summary>
    public bool IsRedDay => Date.DayOfWeek == DayOfWeek.Sunday || (ShowHolidays && Info.IsDayOff);

    /// <summary>The first annotation worth showing under the date: holiday, then festival, then solar term.</summary>
    public string? Annotation => ShowHolidays ? Info.HolidayName ?? Info.FestivalName ?? Info.Term?.Name : null;

    public string? LunarText => Info.Lunar is { } l && (l.Day == 1 || l.Day == 15 || Date.Day == 1) ? l.ToShortString() : null;

    public int OpenItemCount => Items.Count(i => !i.Done && !i.IsJournal);
}

/// <summary>The month screen: whole weeks covering the month, starting on the configured first weekday.</summary>
public sealed record CalendarMonth(int Year, int Month, DayOfWeek FirstDay, IReadOnlyList<DayCell> Cells)
{
    public int Rows => Cells.Count / 7;

    public DayCell? Find(DateOnly date) => Cells.FirstOrDefault(c => c.Date == date);

    public static CalendarMonth Build(AppServices app, int year, int month, DayOfWeek firstDay = DayOfWeek.Sunday, CalendarFilter? filter = null)
    {
        var first = new DateOnly(year, month, 1);
        var start = BoardLayout.StartOfWeek(first, firstDay);
        int days = DateTime.DaysInMonth(year, month);
        int rows = (int)Math.Ceiling((first.DayNumber - start.DayNumber + days) / 7.0);
        var end = start.AddDays(rows * 7 - 1);
        return new CalendarMonth(year, month, firstDay, BuildRange(app, start, end, d => d.Year == year && d.Month == month, filter));
    }

    /// <summary>The cells of [from, to] with their events and to-dos (also used by the widget and the day screen).</summary>
    public static IReadOnlyList<DayCell> BuildRange(AppServices app, DateOnly from, DateOnly to, Func<DateOnly, bool>? inMonth = null, CalendarFilter? filter = null)
    {
        var activeFilter = filter ?? CalendarFilter.All;
        var today = app.Today;
        var items = activeFilter.MatchesTodos
            ? app.Items.GetRange(Day(from), Day(to))
                .Where(i => !i.Deleted)
                .GroupBy(i => i.Day)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<Item>)g.OrderBy(i => i.Sort).ToList())
            : new Dictionary<string, IReadOnlyList<Item>>();
        var tags = app.Tags.GetAllEntityTags(EntityNames.Event);
        var occurrences = EventOccurrences.Expand(app.Events.GetAllActive(), app.Events.GetExceptions(), from, to, app.IsDayOff);
        if (!activeFilter.ShowAll)
            occurrences = occurrences.Where(o => activeFilter.MatchesEvent(tags.GetValueOrDefault(o.Event.Id) ?? (IReadOnlyList<Tag>)[])).ToList();
        var backgrounds = CellBackgrounds.All(app);

        var cells = new List<DayCell>(to.DayNumber - from.DayNumber + 1);
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var date = d;
            cells.Add(new DayCell(date, inMonth?.Invoke(date) ?? true, date == today, app.Days.Get(date),
                occurrences.Where(o => o.CoversDay(date)).ToList(),
                items.TryGetValue(Day(date), out var list) ? list : [],
                tags, backgrounds.GetValueOrDefault(Day(date)), activeFilter.ShowHolidays));
        }
        return cells;
    }

    public static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
