using System.Reflection;
using Android.Content;
using MobileCal.Services;
using MobileCal.Services.Reminders;
using MobileCal.Services.Sync;

namespace MobileCal.App;

/// <summary>
/// One AppServices per process, reachable from screens, the sync worker, alarm and boot receivers and the widget, whichever
/// starts the process. Data lives in the app's private storage (files/deskcal).
/// </summary>
public static class AppHost
{
    private static readonly object Lock = new();
    private static AppServices? _app;
    private static SyncCoordinator? _sync;
    private static ReminderScheduler? _reminders;

    public static Context Context => Android.App.Application.Context;

    /// <summary>The one HttpClient of the process (GitHub sync and update downloads).</summary>
    public static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    public static string DeskCalVersion =>
        typeof(DeskCal.Core.GitMerge).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public static AppServices App
    {
        get
        {
            lock (Lock)
            {
                if (_app is not null) return _app;
                _app = new AppServices(Path.Combine(Context.FilesDir!.AbsolutePath, "deskcal"));
                _app.ExtendSeries();
                _app.CalendarChanged += OnCalendarChanged;
                return _app;
            }
        }
    }

    public static SyncCoordinator Sync
    {
        get
        {
            lock (Lock)
            {
                return _sync ??= new SyncCoordinator(App, new SecureTokenStore(), GitHubTransport.Create);
            }
        }
    }

    public static ReminderScheduler Reminders
    {
        get
        {
            lock (Lock)
            {
                if (_reminders is not null) return _reminders;
                var sink = new AndroidAlarms(Context);
                return _reminders = new ReminderScheduler(App, sink, new AndroidReminderNotifier(Context));
            }
        }
    }

    /// <summary>Something changed the calendar (an edit here or a sync): alarms, the widget and — after a local edit — a sync soon.</summary>
    private static void OnCalendarChanged()
    {
        try { Reminders.Reschedule(); } catch (Exception ex) { Log("reminders", ex); }
        try { TodayWidget.UpdateAll(Context); } catch (Exception ex) { Log("widget", ex); }
    }

    /// <summary>Call after an edit made on this phone.</summary>
    public static void Edited()
    {
        App.NotifyChanged();
        Sync.RequestSoon();
    }

    public static void Log(string where, Exception ex) => Android.Util.Log.Warn("MobileCal", $"{where}: {ex.GetType().Name}: {ex.Message}");
}
