using Android.App;
using Android.Content;
using Android.OS;
using DeskCal.Data;
using MobileCal.Services;
using MobileCal.Services.Reminders;

namespace MobileCal.App;

/// <summary>The one exact alarm: USE_EXACT_ALARM (calendar app, granted at install on Android 13+), SCHEDULE_EXACT_ALARM below that.</summary>
public sealed class AndroidAlarms(Context context) : IAlarmSink
{
    private const int RequestCode = 4201;

    private PendingIntent Intent() => PendingIntent.GetBroadcast(context, RequestCode,
        new Intent(context, typeof(AlarmReceiver)).SetAction(AlarmReceiver.Action),
        PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;

    public void ScheduleAt(DateTime localTime)
    {
        var am = (AlarmManager)context.GetSystemService(Context.AlarmService)!;
        long ms = new DateTimeOffset(localTime).ToUnixTimeMilliseconds();
        bool exact = !OperatingSystem.IsAndroidVersionAtLeast(31) || am.CanScheduleExactAlarms();
        if (exact) am.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, ms, Intent());
        else am.SetAndAllowWhileIdle(AlarmType.RtcWakeup, ms, Intent());        // permission withdrawn: still ring, a little late
    }

    public void Cancel()
    {
        var am = (AlarmManager)context.GetSystemService(Context.AlarmService)!;
        am.Cancel(Intent());
    }
}

/// <summary>A notification per due reminder on the "일정 알림" channel; tapping it opens the app on that day.</summary>
public sealed class AndroidReminderNotifier(Context context) : IReminderNotifier
{
    public const string Channel = "reminders";

    public static void EnsureChannel(Context context)
    {
        var nm = (NotificationManager)context.GetSystemService(Context.NotificationService)!;
        if (nm.GetNotificationChannel(Channel) is not null) return;
        nm.CreateNotificationChannel(new NotificationChannel(Channel, "일정 알림", NotificationImportance.High)
        {
            Description = "일정과 할 일의 알림",
        });
    }

    public void Show(IReadOnlyList<ReminderMessage> messages)
    {
        EnsureChannel(context);
        var nm = (NotificationManager)context.GetSystemService(Context.NotificationService)!;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu && !nm.AreNotificationsEnabled()) return;
        foreach (var m in messages)
        {
            var open = new Intent(context, typeof(MainActivity)).SetAction(MainActivity.OpenDayAction)
                .PutExtra(MainActivity.DayExtra, CalendarMonth.Day(m.Occurrence)).SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
            var pending = PendingIntent.GetActivity(context, m.ReminderId.GetHashCode(), open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
            string when = (m.StartTime is { } t ? Texts.DateWithWeekday(m.Occurrence) + " " + Texts.Time(t) : Texts.DateWithWeekday(m.Occurrence) + " 종일")
                          + (m.Late ? " · 놓친 알림" : "");
            var n = new Notification.Builder(context, Channel)
                .SetSmallIcon(Resource.Drawable.ic_stat_calendar)
                .SetContentTitle((m.Late ? "(놓친 알림) " : "") + m.Title)
                .SetContentText(when)
                .SetWhen(new DateTimeOffset(m.Trigger).ToUnixTimeMilliseconds())
                .SetShowWhen(true)
                .SetCategory(Notification.CategoryReminder)
                .SetAutoCancel(true)
                .SetContentIntent(pending)
                .Build()!;
            nm.Notify((m.ReminderId + m.Occurrence.ToString("O")).GetHashCode(), n);
        }
    }
}

[BroadcastReceiver(Exported = false)]
public sealed class AlarmReceiver : BroadcastReceiver
{
    public const string Action = "com.mdeskcal.mobilecal.REMINDER";

    public override void OnReceive(Context? context, Intent? intent)
    {
        var pending = GoAsync();
        Task.Run(() =>
        {
            try { AppHost.Reminders.OnAlarm(); }
            catch (Exception ex) { AppHost.Log("alarm", ex); }
            finally { pending?.Finish(); }
        });
    }
}

/// <summary>Alarms do not survive a reboot, and a clock or time-zone change moves local triggers: set the next one again.</summary>
[BroadcastReceiver(Exported = true, Enabled = true)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionLockedBootCompleted, Intent.ActionTimeChanged, Intent.ActionTimezoneChanged, Intent.ActionMyPackageReplaced])]
public sealed class RescheduleReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.Action == Intent.ActionLockedBootCompleted) return;          // storage still locked; BOOT_COMPLETED follows
        var pending = GoAsync();
        Task.Run(() =>
        {
            try
            {
                AppHost.Reminders.OnAlarm();          // shows what came due while off (within 24 h), then sets the next alarm
                Widgets.UpdateAll(AppHost.Context);
                SyncWorker.EnsureScheduled(AppHost.Context);
            }
            catch (Exception ex) { AppHost.Log("reschedule", ex); }
            finally { pending?.Finish(); }
        });
    }
}
