using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.OS;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using MobileCal.Services;

namespace MobileCal.App;

/// <summary>
/// 3x2 home-screen widget: today's events (colour bar + title + optional start time) and today's open to-dos.
/// Refreshed after every edit, sync, resize and just after midnight.
/// </summary>
[BroadcastReceiver(Label = "M-MobileCal 오늘", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_today_info")]
public sealed class TodayWidget : AppWidgetProvider
{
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
        Run(() => Update(context, manager, [appWidgetId]));
    }

    public static void UpdateAll(Context context)
    {
        var manager = AppWidgetManager.GetInstance(context)!;
        var ids = manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(TodayWidget))));
        if (ids is { Length: > 0 }) Update(context, manager, ids);
    }

    private static void Run(Action action)
    {
        try { action(); } catch (Exception ex) { AppHost.Log("widget", ex); }
    }

    private static void Update(Context context, AppWidgetManager manager, int[] ids)
    {
        var app = AppHost.App;
        var today = app.Today;
        var cell = CalendarMonth.BuildRange(app, today, today)[0];
        var look = new WidgetLook(context);
        float fontScale = (context.Resources?.Configuration?.FontScale ?? 1f) * look.TextScale;

        foreach (int id in ids)
        {
            var (_, heightDp) = SizeDp(manager.GetAppWidgetOptions(id));
            var content = TodayWidgetLayout.Build(cell, MaxRows(heightDp, fontScale));
            manager.UpdateAppWidget(id, Render(context, look, content));
        }
    }

    /// <summary>The widget's size in dp: portrait width (min) and height (max), as launchers report them.</summary>
    private static (int Width, int Height) SizeDp(Bundle? options)
    {
        int w = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth) ?? 0;
        int h = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) ?? 0;
        return (w > 0 ? w : 210, h > 0 ? h : 140);
    }

    /// <summary>
    /// How many 13sp rows fit under the header (padding 19dp, header >=26dp, divider+margins 11dp). Each row is ~17.5dp text + 4dp padding.
    /// </summary>
    internal static int MaxRows(int heightDp, float fontScale)
    {
        float header = Math.Max(26f, 15f * fontScale * 1.35f);
        float available = heightDp - 19f - header - 11f;
        float row = 13f * fontScale * 1.35f + 4f;
        return Math.Clamp((int)(available / row), 1, 14);
    }

    private static RemoteViews Render(Context context, WidgetLook look, TodayWidgetContent content)
    {
        string pkg = context.PackageName!;
        var views = new RemoteViews(pkg, Resource.Layout.widget_today);

        views.SetImageViewResource(Resource.Id.widget_today_bg,
            look.Pick(Resource.Drawable.widget_month_bg, Resource.Drawable.widget_month_bg_light, Resource.Drawable.widget_month_bg_dark));
        views.SetInt(Resource.Id.widget_today_bg, "setImageAlpha", look.Alpha);

        views.SetTextViewText(Resource.Id.today_date, content.DateText);
        views.SetTextViewText(Resource.Id.today_weekday, content.WeekdayText);
        int dateColor = content.IsRedDay ? Resource.Color.widget_red
            : content.IsSaturday ? Resource.Color.widget_blue
            : Resource.Color.widget_text;
        int weekdayColor = content.IsRedDay ? Resource.Color.widget_red
            : content.IsSaturday ? Resource.Color.widget_blue
            : Resource.Color.widget_subtext;
        look.Tint(views, Resource.Id.today_date, dateColor);
        look.Tint(views, Resource.Id.today_weekday, weekdayColor);
        look.Size(views, Resource.Id.today_date, 15);
        look.Size(views, Resource.Id.today_weekday, 13);

        if (content.Annotation is { } ann)
        {
            views.SetTextViewText(Resource.Id.today_annotation, ann);
            views.SetViewVisibility(Resource.Id.today_annotation, ViewStates.Visible);
            int annColor = content.AnnotationKind switch
            {
                TodayAnnotationKind.Holiday => Resource.Color.widget_red,
                TodayAnnotationKind.Festival => Resource.Color.widget_orange,
                TodayAnnotationKind.Term => Resource.Color.widget_green,
                _ => Resource.Color.widget_subtext,
            };
            look.Tint(views, Resource.Id.today_annotation, annColor);
            look.Size(views, Resource.Id.today_annotation, 11);
        }
        else
        {
            views.SetTextViewText(Resource.Id.today_annotation, "");
            views.SetViewVisibility(Resource.Id.today_annotation, ViewStates.Invisible);
        }

        look.TintIcon(views, Resource.Id.today_add, Resource.Color.widget_subtext);
        look.Paint(views, Resource.Id.today_divider, Resource.Color.widget_grid);

        views.RemoveAllViews(Resource.Id.today_list);
        if (content.Rows.Count == 0)
        {
            views.SetViewVisibility(Resource.Id.today_list, ViewStates.Gone);
            views.SetViewVisibility(Resource.Id.today_empty, ViewStates.Visible);
            views.SetTextViewText(Resource.Id.today_empty, content.EmptyText ?? "오늘 일정과 할 일이 없습니다");
            look.Tint(views, Resource.Id.today_empty, Resource.Color.widget_subtext);
            look.Size(views, Resource.Id.today_empty, 13);
        }
        else
        {
            views.SetViewVisibility(Resource.Id.today_empty, ViewStates.Gone);
            views.SetViewVisibility(Resource.Id.today_list, ViewStates.Visible);

            TodayWidgetRowKind? prevKind = null;
            foreach (var row in content.Rows)
            {
                if (prevKind == TodayWidgetRowKind.Event && row.Kind == TodayWidgetRowKind.Todo)
                    views.AddView(Resource.Id.today_list, new RemoteViews(pkg, Resource.Layout.widget_today_gap));
                views.AddView(Resource.Id.today_list, RenderRow(pkg, look, row));
                prevKind = row.Kind;
            }
        }

        views.SetOnClickPendingIntent(Resource.Id.widget_root, OpenApp(context, MainActivity.OpenDayAction, content.Date));
        views.SetOnClickPendingIntent(Resource.Id.today_add, OpenApp(context, MainActivity.NewEventAction, content.Date));
        return views;
    }

    private static RemoteViews RenderRow(string pkg, WidgetLook look, TodayWidgetRow row)
    {
        switch (row.Kind)
        {
            case TodayWidgetRowKind.Event:
            {
                var v = new RemoteViews(pkg, Resource.Layout.widget_today_event);
                int barColor = WithAlpha(ParseColor(row.Color) ?? DefaultEventColor, row.Done ? 0x66 : 0xFF);
                v.SetInt(Resource.Id.today_row_bar, "setColorFilter", barColor);
                if (row.Done)
                {
                    var s = new SpannableString(row.Title);
                    s.SetSpan(new StrikethroughSpan(), 0, s.Length(), SpanTypes.ExclusiveExclusive);
                    v.SetTextViewText(Resource.Id.today_row_title, s);
                    look.Tint(v, Resource.Id.today_row_title, Resource.Color.widget_text_dim);
                }
                else
                {
                    v.SetTextViewText(Resource.Id.today_row_title, row.Title);
                    look.Tint(v, Resource.Id.today_row_title, Resource.Color.widget_text);
                }
                look.Size(v, Resource.Id.today_row_title, 13);

                if (row.TimeText is { } time)
                {
                    v.SetViewVisibility(Resource.Id.today_row_time, ViewStates.Visible);
                    v.SetTextViewText(Resource.Id.today_row_time, time);
                    look.Tint(v, Resource.Id.today_row_time, row.Done ? Resource.Color.widget_text_dim : Resource.Color.widget_subtext);
                    look.Size(v, Resource.Id.today_row_time, 11.5f);
                }
                else
                {
                    v.SetViewVisibility(Resource.Id.today_row_time, ViewStates.Gone);
                }
                return v;
            }
            case TodayWidgetRowKind.Todo:
            {
                var v = new RemoteViews(pkg, Resource.Layout.widget_today_todo);
                if (ParseColor(row.Color) is { } customColor)
                {
                    v.SetInt(Resource.Id.today_row_check, "setColorFilter", customColor);
                    v.SetTextColor(Resource.Id.today_row_title, new Android.Graphics.Color(customColor));
                }
                else
                {
                    look.TintIcon(v, Resource.Id.today_row_check, Resource.Color.widget_subtext);
                    look.Tint(v, Resource.Id.today_row_title, Resource.Color.widget_text);
                }
                v.SetTextViewText(Resource.Id.today_row_title, row.Title);
                look.Size(v, Resource.Id.today_row_title, 13);
                return v;
            }
            default:
            {
                var v = new RemoteViews(pkg, Resource.Layout.widget_today_more);
                v.SetTextViewText(Resource.Id.today_row_more, row.Title);
                look.Tint(v, Resource.Id.today_row_more, Resource.Color.widget_subtext);
                look.Size(v, Resource.Id.today_row_more, 11.5f);
                return v;
            }
        }
    }

    private static PendingIntent OpenApp(Context context, string action, DateOnly day)
    {
        string text = CalendarMonth.Day(day);
        var intent = new Intent(context, typeof(MainActivity))
            .SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop)
            .SetAction(action)
            .PutExtra(MainActivity.DayExtra, text)
            .SetData(Android.Net.Uri.Parse($"mobilecal://widget/today/{(action == MainActivity.OpenDayAction ? "day" : "new")}/{text}"));
        return PendingIntent.GetActivity(context, 0, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    private static int? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try { return Android.Graphics.Color.ParseColor(hex.Trim()).ToArgb(); }
        catch (Java.Lang.IllegalArgumentException) { return null; }
    }

    private static int WithAlpha(int argb, int alpha) => (argb & 0x00FFFFFF) | (alpha << 24);
}
