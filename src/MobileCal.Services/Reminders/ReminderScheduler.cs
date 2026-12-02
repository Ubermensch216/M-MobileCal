using DeskCal.Data;

namespace MobileCal.Services.Reminders;

/// <summary>One exact alarm at a time (Android: AlarmManager.setExactAndAllowWhileIdle with USE_EXACT_ALARM).</summary>
public interface IAlarmSink
{
    void ScheduleAt(DateTime localTime);
    void Cancel();
}

/// <summary>Shows due reminders (Android: a notification per reminder on the reminders channel).</summary>
public interface IReminderNotifier
{
    void Show(IReadOnlyList<ReminderMessage> messages);
}

/// <summary>
/// Reminders on the phone are the desktop's <see cref="ReminderProcessor"/>: the next trigger becomes the one alarm; when it rings,
/// everything due is collected (and marked handled in this device's database — <c>fired_at</c> is per device and never synced),
/// shown, and the next alarm is set. Call <see cref="Reschedule"/> after edits, syncs, boot and time changes.
/// </summary>
public sealed class ReminderScheduler(AppServices app, IAlarmSink alarms, IReminderNotifier notifier)
{
    private const string EnabledKey = "mobile.reminders_enabled";
    public static readonly TimeSpan MissedWindow = TimeSpan.FromHours(24);
    private readonly object _lock = new();

    /// <summary>"이 기기에서 알림 받기" — off on a device that should stay quiet while the PC rings.</summary>
    public bool Enabled
    {
        get => app.Settings.GetBool(EnabledKey, true);
        set
        {
            lock (_lock)
            {
                if (value && !Enabled) app.ReminderProcessor.CollectDue(app.LocalNow, TimeSpan.Zero);   // what came due while off is not shown late
                app.Settings.SetBool(EnabledKey, value);
            }
            Reschedule();
        }
    }

    /// <summary>The next alarm time, or null when nothing is scheduled.</summary>
    public DateTime? Reschedule()
    {
        lock (_lock)
        {
            if (!Enabled) { alarms.Cancel(); return null; }
            var next = app.ReminderProcessor.NextWake(app.LocalNow);
            if (next is { } t) alarms.ScheduleAt(t); else alarms.Cancel();
            return next;
        }
    }

    /// <summary>The alarm rang (or the app started): show what is due, then set the next alarm.</summary>
    public IReadOnlyList<ReminderMessage> OnAlarm()
    {
        IReadOnlyList<ReminderMessage> due;
        lock (_lock)
        {
            due = Enabled ? app.ReminderProcessor.CollectDue(app.LocalNow, MissedWindow) : [];
        }
        if (due.Count > 0) notifier.Show(due);
        Reschedule();
        return due;
    }
}
