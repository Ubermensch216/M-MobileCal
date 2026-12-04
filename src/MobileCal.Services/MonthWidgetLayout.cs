using DeskCal.Core;

namespace MobileCal.Services;

public enum WidgetLineKind
{
    /// <summary>An event bar that shows its title (its first day, or the first day of a week it continues into).</summary>
    Event,
    /// <summary>The same event bar on a later day of the same week: coloured, without text, so the bar reads as one span.</summary>
    EventContinued,
    Todo,
    /// <summary>An empty slot that keeps a later multi-day bar on the same line as on the neighbouring days.</summary>
    Blank,
    /// <summary>"+n": n entries that did not fit.</summary>
    More,
}

public sealed record WidgetLine(WidgetLineKind Kind, string Text, string? Color, bool Done);

/// <summary>
/// The lines of each day cell of the month widget. Events of a week get fixed slots (multi-day first) so a bar stays on the same
/// line across the days it covers, like on the month screen of most calendar widgets; to-dos follow the events.
/// </summary>
public static class MonthWidgetLayout
{
    public static IReadOnlyList<IReadOnlyList<WidgetLine>> Build(CalendarMonth month, int maxLines)
    {
        maxLines = Math.Max(1, maxLines);
        var result = new List<IReadOnlyList<WidgetLine>>(month.Cells.Count);
        for (int w = 0; w + 7 <= month.Cells.Count; w += 7)
        {
            var week = month.Cells.Skip(w).Take(7).ToList();
            var slots = AssignSlots(week);
            for (int i = 0; i < 7; i++) result.Add(Fit(CellLines(week[i], slots[i]), maxLines));
        }
        return result;
    }

    /// <summary>Per day of the week: slot index → (occurrence, whether this day shows its title).</summary>
    private static List<Dictionary<int, (EventOccurrence Occ, bool Titled)>> AssignSlots(List<DayCell> week)
    {
        DateOnly first = week[0].Date, last = week[^1].Date;
        var occurrences = week.SelectMany(c => c.Events)
            .DistinctBy(o => (o.Event.Id, o.Date))
            .Select(o => (Occ: o, From: o.Date < first ? first : o.Date, To: o.EndDate > last ? last : o.EndDate))
            .OrderBy(x => x.From)
            .ThenByDescending(x => x.To.DayNumber - x.From.DayNumber)
            .ThenBy(x => x.Occ.StartTime is null ? 0 : 1)
            .ThenBy(x => x.Occ.StartTime)
            .ThenBy(x => x.Occ.Event.Title, StringComparer.CurrentCulture)
            .ToList();

        var days = week.Select(_ => new Dictionary<int, (EventOccurrence, bool)>()).ToList();
        foreach (var (occ, from, to) in occurrences)
        {
            int a = from.DayNumber - first.DayNumber, b = to.DayNumber - first.DayNumber;
            int slot = 0;
            while (Enumerable.Range(a, b - a + 1).Any(d => days[d].ContainsKey(slot))) slot++;
            for (int d = a; d <= b; d++) days[d][slot] = (occ, d == a);
        }
        return days;
    }

    private static List<WidgetLine> CellLines(DayCell cell, Dictionary<int, (EventOccurrence Occ, bool Titled)> slots)
    {
        var lines = new List<WidgetLine>();
        int top = slots.Count == 0 ? -1 : slots.Keys.Max();
        for (int s = 0; s <= top; s++)
        {
            if (!slots.TryGetValue(s, out var x)) { lines.Add(new WidgetLine(WidgetLineKind.Blank, "", null, false)); continue; }
            var e = x.Occ.Event;
            lines.Add(new WidgetLine(x.Titled ? WidgetLineKind.Event : WidgetLineKind.EventContinued, x.Titled ? OneLine(e.Title) : "", cell.ColorOf(e), e.Done));
        }
        foreach (var it in cell.Items.Where(i => !i.IsJournal))
            lines.Add(new WidgetLine(WidgetLineKind.Todo, OneLine(it.Content), it.TextColor, it.Done));
        return lines;
    }

    /// <summary>At most <paramref name="maxLines"/>: when more do not fit, the last line becomes "+n" for the entries left out.</summary>
    private static IReadOnlyList<WidgetLine> Fit(List<WidgetLine> lines, int maxLines)
    {
        if (lines.Count <= maxLines) return lines;
        var shown = lines.Take(maxLines - 1).ToList();
        int hidden = lines.Skip(maxLines - 1).Count(l => l.Kind != WidgetLineKind.Blank);
        // trailing blanks before "+n" carry nothing
        while (shown.Count > 0 && shown[^1].Kind == WidgetLineKind.Blank) shown.RemoveAt(shown.Count - 1);
        shown.Add(new WidgetLine(WidgetLineKind.More, $"+{hidden}", null, false));
        return shown;
    }

    private static string OneLine(string s) => s.Split('\n')[0].Trim();
}
