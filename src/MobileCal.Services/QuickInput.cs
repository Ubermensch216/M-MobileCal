using DeskCal.Ai.Intent;
using DeskCal.Core;
using DeskCal.Data;

namespace MobileCal.Services;

/// <summary>
/// Natural-language entry on the phone: the desktop's rule-based Korean parser (instant, offline), then a confirmation card.
/// Dates are computed by code, never guessed; a sentence without a date opens the editor instead of saving anything.
/// </summary>
public static class QuickInput
{
    public static ParseResult Parse(string text, DateOnly today) => KoreanEventParser.Parse(text, today, DayOfWeek.Monday);

    /// <summary>The event the confirmation card would save, or null when the sentence lacks a date.</summary>
    public static EventDraft? ToDraft(ParsedEvent e)
    {
        if (e.Date is not { } date) return null;
        return new EventDraft(e.Title, "", date, e.Start, e.EndDate, e.End, e.Rule, null,
            e.ReminderMinutes.Select(m => new ReminderSpec(m)).ToList());
    }

    /// <summary>One line for the confirmation card: "12/8(화) 15:00–16:00 팀 회의 · 매주 · 15분 전 알림".</summary>
    public static string Describe(EventDraft d)
    {
        var parts = new List<string> { Texts.DateWithWeekday(d.StartDate) + (d.StartTime is { } s ? " " + Texts.Time(s) + (d.EndTime is { } e ? "–" + Texts.Time(e) : "") : " 종일") };
        if (d.EndDate is { } end && end > d.StartDate) parts[0] += " ~ " + Texts.DateWithWeekday(end);
        parts.Add(d.Title);
        if (d.Rule.IsRepeating) parts.Add(Texts.Repeat(d.Rule));
        parts.AddRange(d.Reminders.Select(r => Texts.ReminderOffset(r.OffsetMinutes, d.AllDay) + " 알림"));
        return string.Join(" · ", parts);
    }
}
