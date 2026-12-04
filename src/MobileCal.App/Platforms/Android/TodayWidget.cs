using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;
using MobileCal.Services;

namespace MobileCal.App;

/// <summary>Home-screen widget: today and the next days (events with times, open to-dos). Refreshed after every edit and sync.</summary>
[BroadcastReceiver(Label = "M-MobileCal 오늘", Exported = false)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_today_info")]
public sealed class TodayWidget : AppWidgetProvider
{
    private const int Days = 7, MaxLines = 12;

    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
    {
        if (context is null || manager is null || ids is null) return;
        try { Update(context, manager, ids); } catch (Exception ex) { AppHost.Log("widget", ex); }
    }

    public static void UpdateAll(Context context)
    {
        var manager = AppWidgetManager.GetInstance(context)!;
        var ids = manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(TodayWidget))));
        if (ids is { Length: > 0 }) Update(context, manager, ids);
    }

    private static void Update(Context context, AppWidgetManager manager, int[] ids)
    {
        var app = AppHost.App;
        var today = app.Today;
        var (title, body) = Text(app, today);
        var open = PendingIntent.GetActivity(context, 0, new Intent(context, typeof(MainActivity)).SetFlags(ActivityFlags.NewTask),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var look = new WidgetLook(context);
        // dark and see-through by design; only the "라이트" theme turns it light
        bool light = Prefs.Theme == Microsoft.Maui.ApplicationModel.AppTheme.Light;
        foreach (int id in ids)
        {
            var views = new RemoteViews(context.PackageName, Resource.Layout.widget_today);
            views.SetImageViewResource(Resource.Id.widget_today_bg, light ? Resource.Drawable.widget_background_light : Resource.Drawable.widget_background);
            views.SetInt(Resource.Id.widget_today_bg, "setImageAlpha", look.Alpha);
            views.SetTextColor(Resource.Id.widget_title, new Android.Graphics.Color(unchecked((int)(light ? 0xFF111827 : 0xFFFFFFFF))));
            views.SetTextColor(Resource.Id.widget_body, new Android.Graphics.Color(unchecked((int)(light ? 0xE6111827 : 0xE6FFFFFF))));
            look.Size(views, Resource.Id.widget_title, 15);
            look.Size(views, Resource.Id.widget_body, 13);
            views.SetTextViewText(Resource.Id.widget_title, title);
            views.SetTextViewText(Resource.Id.widget_body, body);
            views.SetOnClickPendingIntent(Resource.Id.widget_root, open);
            manager.UpdateAppWidget(id, views);
        }
    }

    internal static (string Title, string Body) Text(AppServices app, DateOnly today)
    {
        var lines = new List<string>();
        foreach (var day in CalendarMonth.BuildRange(app, today, today.AddDays(Days - 1)))
        {
            var entries = day.Events.Select(e => (e.StartTime is { } t && e.Date == day.Date ? Texts.Time(t) + " " : "· ") + e.Event.Title)
                .Concat(day.Items.Where(i => !i.Done && !i.IsJournal).Select(i => "□ " + FirstLine(i.Content)))
                .ToList();
            if (entries.Count == 0 && day.Date != today) continue;
            lines.Add(day.Date == today ? "오늘" : Texts.DateWithWeekday(day.Date) + (day.Info.HolidayName is { } h ? " " + h : ""));
            lines.AddRange(entries.Count == 0 ? ["  일정 없음"] : entries.Select(e => "  " + e));
            if (lines.Count >= MaxLines) break;
        }
        var info = app.Days.Get(today);
        string title = Texts.LongDate(today) + (info.Lunar is { } l ? $"  음 {l.ToShortString()}" : "") + (info.HolidayName is { } hn ? $"  {hn}" : "");
        return (title, string.Join("\n", lines.Take(MaxLines)));
    }

    private static string FirstLine(string s) => s.Split('\n')[0];
}
