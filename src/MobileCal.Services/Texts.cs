using System.Globalization;
using DeskCal.Core;

namespace MobileCal.Services;

/// <summary>Korean wording shared by the screens, the widget and notifications.</summary>
public static class Texts
{
    private static readonly string[] WeekdayNames = ["일", "월", "화", "수", "목", "금", "토"];

    public static string Weekday(DayOfWeek d) => WeekdayNames[(int)d];

    public static string DateWithWeekday(DateOnly d) => $"{d.Month}/{d.Day}({Weekday(d.DayOfWeek)})";

    public static string LongDate(DateOnly d) => $"{d.Year}년 {d.Month}월 {d.Day}일 ({Weekday(d.DayOfWeek)})";

    public static string Time(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Ago(DateTime when, DateTime now)
    {
        var span = now - when;
        if (span < TimeSpan.FromMinutes(1)) return "방금";
        if (span < TimeSpan.FromHours(1)) return $"{(int)span.TotalMinutes}분 전";
        if (span < TimeSpan.FromDays(1)) return $"{(int)span.TotalHours}시간 전";
        return $"{(int)span.TotalDays}일 전";
    }

    /// <summary>Reminder offsets as the desktop words them (to-dos and all-day events count whole days before a set time).</summary>
    public static string ReminderOffset(int minutes, bool dayBased = false)
    {
        if (minutes == 0) return dayBased ? "당일" : "정시";
        if (minutes % 10080 == 0) return $"{minutes / 10080}주 전";
        if (minutes % 1440 == 0) return $"{minutes / 1440}일 전";
        if (minutes % 60 == 0) return $"{minutes / 60}시간 전";
        return $"{minutes}분 전";
    }

    public static readonly (RepeatKind Kind, string Name)[] RepeatKinds =
    [
        (RepeatKind.None, "반복 안 함"), (RepeatKind.Daily, "매일"), (RepeatKind.Weekly, "매주"), (RepeatKind.Monthly, "매월"),
        (RepeatKind.Yearly, "매년"), (RepeatKind.Weekday, "평일(월–금)"), (RepeatKind.LegalWorkDay, "법정 근무일"),
        (RepeatKind.MonthLastDay, "월말"), (RepeatKind.SeasonLastDay, "분기말"), (RepeatKind.LunarYearly, "음력 매년"),
        (RepeatKind.Ebbinghaus, "에빙하우스 복습"),
    ];

    /// <summary>The D-day kinds, named as in the desktop's event editor.</summary>
    public static readonly (CountdownType Type, string Name)[] CountdownTypes =
    [
        (CountdownType.Custom, "일반"), (CountdownType.Exam, "시험"), (CountdownType.Birthday, "생일"),
        (CountdownType.Festival, "기념일"), (CountdownType.Memorial, "시작일"),
    ];

    public static string Repeat(RecurrenceRule rule)
    {
        string name = RepeatKinds.FirstOrDefault(k => k.Kind == rule.Kind).Name ?? rule.Kind.ToString();
        if (rule.Kind.UsesInterval() && rule.Interval > 1)
            name = rule.Kind switch
            {
                RepeatKind.Daily => $"{rule.Interval}일마다", RepeatKind.Weekly => $"{rule.Interval}주마다",
                RepeatKind.Monthly => $"{rule.Interval}개월마다", RepeatKind.Yearly => $"{rule.Interval}년마다", _ => name,
            };
        if (rule.Kind == RepeatKind.Weekly && rule.WeekdaysMask != 0)
            name += " " + string.Concat(Enumerable.Range(0, 7).Where(i => (rule.WeekdaysMask & (1 << i)) != 0).Select(i => WeekdayNames[i]));
        if (rule.Count is { } n) name += $", {n}회";
        if (rule.Until is { } u) name += $", {u.Year}-{u.Month:00}-{u.Day:00}까지";
        return name;
    }
}
