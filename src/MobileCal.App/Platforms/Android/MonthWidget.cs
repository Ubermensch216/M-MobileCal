using System.Globalization;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.OS;
using Android.Widget;
using MobileCal.Services;

namespace MobileCal.App;

/// <summary>
/// Home-screen month calendar, resizable up to the whole screen: one cell per day with the date (today circled, Sundays and holidays
/// red, Saturdays blue), the holiday or lunar date, event bars that run across the days they cover, and to-dos. Taps open the day;
/// ‹ › move the month (per widget), "오늘" comes back, + opens a new event. Lines per cell follow the widget's height.
/// </summary>
[BroadcastReceiver(Label = "M-MobileCal 월간 달력", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_month_info")]
public sealed class MonthWidget : AppWidgetProvider
{
    private const string ActionPrev = "com.mdeskcal.mobilecal.widget.MONTH_PREV";
    private const string ActionNext = "com.mdeskcal.mobilecal.widget.MONTH_NEXT";
    private const string ActionToday = "com.mdeskcal.mobilecal.widget.MONTH_TODAY";
    internal const string ActionRefresh = "com.mdeskcal.mobilecal.widget.REFRESH";
    private const string PrefsName = "month_widget";

    // the line views of widget_month_cell.xml
    private static readonly int[] LineIds =
    [
        Resource.Id.cell_line0, Resource.Id.cell_line1, Resource.Id.cell_line2, Resource.Id.cell_line3, Resource.Id.cell_line4,
        Resource.Id.cell_line5, Resource.Id.cell_line6, Resource.Id.cell_line7, Resource.Id.cell_line8, Resource.Id.cell_line9,
    ];
    private static readonly int[] WeekIds =
        [Resource.Id.month_week0, Resource.Id.month_week1, Resource.Id.month_week2, Resource.Id.month_week3, Resource.Id.month_week4, Resource.Id.month_week5];
    private static readonly int[] WeekdayIds =
        [Resource.Id.month_wd0, Resource.Id.month_wd1, Resource.Id.month_wd2, Resource.Id.month_wd3, Resource.Id.month_wd4, Resource.Id.month_wd5, Resource.Id.month_wd6];

    private const int DefaultEventColor = unchecked((int)0xFF2F6FDE);

    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
    {
        if (context is null || manager is null || ids is null) return;
        Run(() => Update(context, manager, ids));
        Widgets.ScheduleMidnightRefresh(context);
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? manager, int appWidgetId, Bundle? newOptions)
    {
        if (context is null || manager is null) return;
        Run(() => Update(context, manager, [appWidgetId]));      // resized: more or fewer lines per day
    }

    public override void OnDeleted(Context? context, int[]? ids)
    {
        if (context is null || ids is null) return;
        var edit = Store(context).Edit()!;
        foreach (int id in ids) edit.Remove(OffsetKey(id));
        edit.Apply();
    }

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent?.Action is not { } action) { base.OnReceive(context, intent); return; }
        if (action == ActionRefresh) { Run(() => Widgets.UpdateAll(context)); return; }
        int id = intent.GetIntExtra(AppWidgetManager.ExtraAppwidgetId, AppWidgetManager.InvalidAppwidgetId);
        int? delta = action switch { ActionPrev => -1, ActionNext => 1, ActionToday => 0, _ => null };
        if (delta is null || id == AppWidgetManager.InvalidAppwidgetId) { base.OnReceive(context, intent); return; }

        int offset = delta == 0 ? 0 : Store(context).GetInt(OffsetKey(id), 0) + delta.Value;
        Store(context).Edit()!.PutInt(OffsetKey(id), offset)!.Apply();
        Run(() => Update(context, AppWidgetManager.GetInstance(context)!, [id]));
    }

    public static void UpdateAll(Context context)
    {
        var manager = AppWidgetManager.GetInstance(context)!;
        var ids = manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(MonthWidget))));
        if (ids is { Length: > 0 }) Update(context, manager, ids);
    }


    private static void Run(Action action)
    {
        try { action(); } catch (Exception ex) { AppHost.Log("month widget", ex); }
    }

    private static ISharedPreferences Store(Context context) => context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;
    private static string OffsetKey(int id) => "offset_" + id.ToString(CultureInfo.InvariantCulture);

    private static void Update(Context context, AppWidgetManager manager, int[] ids)
    {
        var app = AppHost.App;
        var today = app.Today;
        var firstDay = Prefs.FirstDay;
        var look = new WidgetLook(context);
        float fontScale = (context.Resources?.Configuration?.FontScale ?? 1f) * look.TextScale;
        foreach (int id in ids)
        {
            int offset = Store(context).GetInt(OffsetKey(id), 0);
            var shown = new DateOnly(today.Year, today.Month, 1).AddMonths(offset);
            var month = CalendarMonth.Build(app, shown.Year, shown.Month, firstDay);
            var (_, heightDp) = SizeDp(manager.GetAppWidgetOptions(id));
            var views = Render(context, look, id, month, today, offset, LinesPerCell(heightDp, month.Rows, fontScale));
            manager.UpdateAppWidget(id, views);
        }
    }

    /// <summary>The widget's size in dp: portrait width (min) and height (max), as launchers report them.</summary>
    private static (int Width, int Height) SizeDp(Bundle? options)
    {
        int w = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth) ?? 0;
        int h = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) ?? 0;
        return (w > 0 ? w : 320, h > 0 ? h : 400);
    }

    /// <summary>
    /// How many 9sp lines fit under the date in one cell (header 36dp, weekdays 18dp, padding 8dp, date row 20dp). A line of Korean
    /// text is about 1.5 × its size (measured: 14.5dp at 9sp) plus the 1dp gap.
    /// </summary>
    internal static int LinesPerCell(int heightDp, int rows, float fontScale)
    {
        float cell = (heightDp - 40 - 18 - 8) / (float)Math.Max(1, rows);
        float line = 9 * fontScale * 1.5f + 1;
        return Math.Clamp((int)((cell - 20) / line), 1, LineIds.Length);
    }

    private static RemoteViews Render(Context context, WidgetLook look, int id, CalendarMonth month, DateOnly today, int offset, int maxLines)
    {
        string pkg = context.PackageName!;
        var views = new RemoteViews(pkg, Resource.Layout.widget_month);
        views.SetImageViewResource(Resource.Id.month_bg, look.Pick(Resource.Drawable.widget_month_bg, Resource.Drawable.widget_month_bg_light, Resource.Drawable.widget_month_bg_dark));
        views.SetInt(Resource.Id.month_bg, "setImageAlpha", look.Alpha);
        look.Tint(views, Resource.Id.month_title, Resource.Color.widget_text);
        look.Tint(views, Resource.Id.month_today, Resource.Color.widget_accent);
        look.TintIcon(views, Resource.Id.month_prev, Resource.Color.widget_text);
        look.TintIcon(views, Resource.Id.month_next, Resource.Color.widget_text);
        look.TintIcon(views, Resource.Id.month_settings, Resource.Color.widget_text);
        look.TintIcon(views, Resource.Id.month_add, Resource.Color.widget_text);
        look.Size(views, Resource.Id.month_title, 17);
        look.Size(views, Resource.Id.month_today, 11.9f);
        views.SetTextViewText(Resource.Id.month_title, $"{month.Year}. {month.Month:00}.");
        views.SetViewVisibility(Resource.Id.month_today, offset == 0 ? Android.Views.ViewStates.Gone : Android.Views.ViewStates.Visible);

        views.SetOnClickPendingIntent(Resource.Id.month_title, OpenApp(context, null, null));
        views.SetOnClickPendingIntent(Resource.Id.month_prev, Broadcast(context, id, ActionPrev, 1));
        views.SetOnClickPendingIntent(Resource.Id.month_next, Broadcast(context, id, ActionNext, 2));
        views.SetOnClickPendingIntent(Resource.Id.month_today, Broadcast(context, id, ActionToday, 3));
        views.SetOnClickPendingIntent(Resource.Id.month_settings, OpenApp(context, MainActivity.OpenSettingsAction, null));
        var addDay = offset == 0 ? today : new DateOnly(month.Year, month.Month, 1);
        views.SetOnClickPendingIntent(Resource.Id.month_add, OpenApp(context, MainActivity.NewEventAction, addDay));

        for (int i = 0; i < 7; i++)
        {
            var day = (DayOfWeek)(((int)month.FirstDay + i) % 7);
            views.SetTextViewText(WeekdayIds[i], Texts.Weekday(day));
            look.Tint(views, WeekdayIds[i], day == DayOfWeek.Sunday ? Resource.Color.widget_red : day == DayOfWeek.Saturday ? Resource.Color.widget_blue : Resource.Color.widget_text);
            look.Size(views, WeekdayIds[i], 10);
        }

        var lines = MonthWidgetLayout.Build(month, maxLines);
        for (int row = 0; row < WeekIds.Length; row++)
        {
            int weekId = WeekIds[row];
            views.RemoveAllViews(weekId);
            bool used = row < month.Rows;
            views.SetViewVisibility(weekId, used ? Android.Views.ViewStates.Visible : Android.Views.ViewStates.Gone);
            if (!used) continue;
            for (int col = 0; col < 7; col++)
            {
                int i = row * 7 + col;
                views.AddView(weekId, Cell(context, look, pkg, month.Cells[i], lines[i]));
            }
        }
        return views;
    }

    private static RemoteViews Cell(Context context, WidgetLook look, string pkg, DayCell cell, IReadOnlyList<WidgetLine> lines)
    {
        var v = new RemoteViews(pkg, Resource.Layout.widget_month_cell);
        bool dim = !cell.InMonth;
        look.Paint(v, Resource.Id.cell_divider, Resource.Color.widget_grid);
        look.Size(v, Resource.Id.cell_date, 11);
        look.Size(v, Resource.Id.cell_note, 8);
        v.SetTextViewText(Resource.Id.cell_date, cell.Date.Day.ToString(CultureInfo.InvariantCulture));
        if (cell.IsToday)
        {
            v.SetInt(Resource.Id.cell_date, "setBackgroundResource", Resource.Drawable.widget_today);
            v.SetTextColor(Resource.Id.cell_date, new Android.Graphics.Color(unchecked((int)0xFFFFFFFF)));
        }
        else
        {
            look.Tint(v, Resource.Id.cell_date,
                cell.IsRedDay ? (dim ? Resource.Color.widget_red_dim : Resource.Color.widget_red)
                : cell.Date.DayOfWeek == DayOfWeek.Saturday ? (dim ? Resource.Color.widget_blue_dim : Resource.Color.widget_blue)
                : dim ? Resource.Color.widget_text_dim : Resource.Color.widget_text);
        }

        if (ParseColor(cell.Background) is { } background)
            v.SetInt(Resource.Id.cell_root, "setBackgroundColor", WithAlpha(background, dim ? 0x20 : 0x59));

        var info = cell.Info;
        if ((cell.Annotation ?? cell.LunarText) is { } note)
        {
            v.SetTextViewText(Resource.Id.cell_note, note);
            int color = dim ? Resource.Color.widget_text_dim
                : info.HolidayName is not null ? Resource.Color.widget_red
                : info.FestivalName is not null ? Resource.Color.widget_orange
                : info.Term is not null ? Resource.Color.widget_green
                : Resource.Color.widget_muted;
            look.Tint(v, Resource.Id.cell_note, color);
        }

        for (int i = 0; i < lines.Count && i < LineIds.Length; i++)
        {
            int lineId = LineIds[i];
            var line = lines[i];
            v.SetViewVisibility(lineId, Android.Views.ViewStates.Visible);
            look.Size(v, lineId, 9);
            switch (line.Kind)
            {
                case WidgetLineKind.Event:
                case WidgetLineKind.EventContinued:
                    v.SetTextViewText(lineId, line.Kind == WidgetLineKind.Event ? line.Text : " ");
                    v.SetInt(lineId, "setBackgroundColor", WithAlpha(ParseColor(line.Color) ?? DefaultEventColor, dim || line.Done ? 0x66 : 0xE6));
                    v.SetTextColor(lineId, new Android.Graphics.Color(dim ? unchecked((int)0xCCFFFFFF) : unchecked((int)0xFFFFFFFF)));
                    break;
                case WidgetLineKind.Todo:
                    v.SetTextViewText(lineId, (line.Done ? "✓" : "•") + line.Text);
                    if (!dim && !line.Done && ParseColor(line.Color) is { } c) v.SetTextColor(lineId, new Android.Graphics.Color(c));
                    else look.Tint(v, lineId, dim || line.Done ? Resource.Color.widget_text_dim : Resource.Color.widget_text);
                    break;
                case WidgetLineKind.More:
                    v.SetTextViewText(lineId, line.Text);
                    look.Tint(v, lineId, Resource.Color.widget_muted);
                    break;
                default:                                    // blank slot: same height, nothing drawn
                    v.SetTextViewText(lineId, " ");
                    break;
            }
        }
        v.SetOnClickPendingIntent(Resource.Id.cell_root, OpenApp(context, MainActivity.OpenDayAction, cell.Date));
        return v;
    }

    private static PendingIntent OpenApp(Context context, string? action, DateOnly? day)
    {
        var intent = new Intent(context, typeof(MainActivity)).SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        if (action is not null)
        {
            intent.SetAction(action);
            if (day is { } d)
            {
                string text = CalendarMonth.Day(d);
                // a data URI of its own per day and action: PendingIntents that differ only in extras would replace each other
                intent.PutExtra(MainActivity.DayExtra, text)
                    .SetData(Android.Net.Uri.Parse($"mobilecal://widget/{(action == MainActivity.OpenDayAction ? "day" : "new")}/{text}"));
            }
            else
            {
                intent.SetData(Android.Net.Uri.Parse($"mobilecal://widget/action/{action}"));
            }
        }
        return PendingIntent.GetActivity(context, 0, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    private static PendingIntent Broadcast(Context context, int id, string action, int code)
    {
        var intent = new Intent(context, typeof(MonthWidget))
            .SetAction(action)
            .PutExtra(AppWidgetManager.ExtraAppwidgetId, id);
        return PendingIntent.GetBroadcast(context, id * 10 + code, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    private static int? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try { return Android.Graphics.Color.ParseColor(hex.Trim()).ToArgb(); }
        catch (Java.Lang.IllegalArgumentException) { return null; }
    }

    private static int WithAlpha(int argb, int alpha) => (argb & 0x00FFFFFF) | (alpha << 24);
}

/// <summary>Both home-screen widgets: refreshed after edits and syncs, and just after midnight so "today" moves on.</summary>
public static class Widgets
{
    public static void UpdateAll(Context context)
    {
        try { TodayWidget.UpdateAll(context); } catch (Exception ex) { AppHost.Log("widget", ex); }
        try { MonthWidget.UpdateAll(context); } catch (Exception ex) { AppHost.Log("month widget", ex); }
        try { ScheduleMidnightRefresh(context); } catch (Exception ex) { AppHost.Log("widget alarm", ex); }
    }

    /// <summary>A non-waking alarm a minute after the next local midnight (it fires when the phone is next awake).</summary>
    public static void ScheduleMidnightRefresh(Context context)
    {
        var intent = new Intent(context, typeof(MonthWidget)).SetAction(MonthWidget.ActionRefresh)
            .SetData(Android.Net.Uri.Parse("mobilecal://widget/midnight"));
        var pending = PendingIntent.GetBroadcast(context, 0, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
        var alarms = (AlarmManager)context.GetSystemService(Context.AlarmService)!;
        if (!Placed(context, typeof(MonthWidget)) && !Placed(context, typeof(TodayWidget))) { alarms.Cancel(pending); return; }
        var next = DateTime.Today.AddDays(1).AddMinutes(1);
        alarms.Set(AlarmType.Rtc, new DateTimeOffset(next).ToUnixTimeMilliseconds(), pending);
    }

    private static bool Placed(Context context, Type provider) =>
        AppWidgetManager.GetInstance(context)!.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(provider)))?.Length > 0;
}
