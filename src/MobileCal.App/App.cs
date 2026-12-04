using MobileCal.App.Pages;
using MobileCal.Services.Sync;

namespace MobileCal.App;

public sealed class App : Application
{
    private static App? _current;
    private bool _unlocked;

    public App()
    {
        _current = this;
        UserAppTheme = Prefs.Theme;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new AppShell()) { Title = "M-MobileCal" };
        window.Created += (_, _) => OnStarted();
        window.Resumed += (_, _) => _ = EnsureUnlockedAsync();
        window.Stopped += (_, _) => { if (Prefs.LockEnabled) _unlocked = false; };
        return window;
    }

    private void OnStarted()
    {
        _ = EnsureUnlockedAsync();
        _ = Task.Run(() =>
        {
            try
            {
                AppHost.Reminders.OnAlarm();        // anything due while the app was closed, then the next alarm
                Widgets.UpdateAll(AppHost.Context);
            }
            catch (Exception ex) { AppHost.Log("start", ex); }
            return AppHost.Sync.RunAsync(SyncTrigger.AppStart);
        });
    }

    /// <summary>The optional lock: covers the calendar until fingerprint/face/screen lock succeeds.</summary>
    private async Task EnsureUnlockedAsync()
    {
        if (!Prefs.LockEnabled || !BiometricLock.IsSupported || _unlocked || MainActivity.Current is not { } activity) return;
        var shell = Shell.Current;
        if (shell is null) return;
        var cover = new LockPage();
        await shell.Navigation.PushModalAsync(cover, false);
        while (!await BiometricLock.AuthenticateAsync(activity))
            if (!await cover.AskRetryAsync()) { activity.MoveTaskToBack(true); return; }
        _unlocked = true;
        await shell.Navigation.PopModalAsync(false);
    }

    /// <summary>A new event on a day (the month widget's +).</summary>
    public static void NewEvent(DateOnly day) =>
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (Shell.Current is null) return;
            await Shell.Current.GoToAsync("//month");
            await Shell.Current.Navigation.PushAsync(new EventEditorPage(null, day));
        });

    /// <summary>Open a day (from a reminder notification or a widget).</summary>
    public static void OpenDay(DateOnly day) =>
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (Shell.Current is null) return;
            await Shell.Current.GoToAsync("//month");
            await Shell.Current.Navigation.PushAsync(new DayPage(day));
        });

    public static void SetTheme(AppTheme theme)
    {
        Prefs.Theme = theme;
        if (_current is not null) _current.UserAppTheme = theme;
    }
}

public sealed class AppShell : Shell
{
    public AppShell()
    {
        FlyoutBehavior = FlyoutBehavior.Disabled;
        Shell.SetTabBarIsVisible(this, true);
        var tabs = new TabBar();
        tabs.Items.Add(Tab("달력", "month", () => new MonthPage()));
        tabs.Items.Add(Tab("디데이", "countdowns", () => new CountdownsPage()));
        tabs.Items.Add(Tab("메모", "notes", () => new NotesPage()));
        tabs.Items.Add(Tab("더보기", "more", () => new MorePage()));
        Items.Add(tabs);
    }

    private static ShellContent Tab(string title, string route, Func<Page> make) =>
        new() { Title = title, Route = route, ContentTemplate = new DataTemplate(make) };
}

/// <summary>Device-local preferences that are not calendar data (theme, lock, update source).</summary>
public static class Prefs
{
    public static AppTheme Theme
    {
        get => (AppTheme)Preferences.Default.Get("theme", (int)AppTheme.Unspecified);
        set => Preferences.Default.Set("theme", (int)value);
    }

    public static bool LockEnabled
    {
        get => Preferences.Default.Get("lock", false);
        set => Preferences.Default.Set("lock", value);
    }

    public static string UpdateRepo
    {
        get => Preferences.Default.Get("update_repo", "");
        set => Preferences.Default.Set("update_repo", value.Trim());
    }

    public static bool BetaUpdates
    {
        get => Preferences.Default.Get("update_beta", false);
        set => Preferences.Default.Set("update_beta", value);
    }

    public static DayOfWeek FirstDay
    {
        get => (DayOfWeek)Preferences.Default.Get("first_day", (int)DayOfWeek.Sunday);
        set => Preferences.Default.Set("first_day", (int)value);
    }

    /// <summary>Opacity of the month widget's background, in percent.</summary>
    public static int WidgetOpacity
    {
        get => Math.Clamp(Preferences.Default.Get("widget_opacity", 100), 0, 100);
        set => Preferences.Default.Set("widget_opacity", Math.Clamp(value, 0, 100));
    }
}
