using MobileCal.App.Pages;
using MobileCal.Services.Sync;

namespace MobileCal.App;

public sealed class App : Application
{
    private static App? _current;
    private static bool _restyling;      // the activity is being recreated for a new theme or text size
    private static bool _backToSettings;
    private static Func<Shell, Task>? _pendingNav;
    private bool _unlocked;

    public App()
    {
        _current = this;
        UserAppTheme = Prefs.Theme;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var shell = new AppShell();
        shell.Loaded += OnShellLoaded;
        var window = new Window(shell) { Title = "M-MobileCal" };
        window.Created += (_, _) => { if (!_restyling) OnStarted(); };
        window.Resumed += (_, _) => _ = EnsureUnlockedAsync();
        window.Stopped += (_, _) => { if (Prefs.LockEnabled && !_restyling) _unlocked = false; };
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
        NavigateWhenReady(async shell =>
        {
            await shell.GoToAsync("//month");
            await shell.Navigation.PopToRootAsync(false);
            await shell.Navigation.PushAsync(new EventEditorPage(null, day));
        });

    /// <summary>Open a day (from a reminder notification or a widget).</summary>
    public static void OpenDay(DateOnly day) =>
        NavigateWhenReady(async shell =>
        {
            await shell.GoToAsync("//month");
            await shell.Navigation.PopToRootAsync(false);
            if (shell.CurrentPage is MonthPage monthPage) monthPage.OpenDay(day);
            else await shell.Navigation.PushAsync(new DayPage(day));
        });

    /// <summary>Open the settings screen (the month widget's gear button).</summary>
    public static void OpenSettings() =>
        NavigateWhenReady(async shell =>
        {
            if (shell.CurrentPage is SettingsPage) return;
            await shell.GoToAsync("//month");
            await shell.Navigation.PopToRootAsync(false);
            await shell.Navigation.PushAsync(new SettingsPage());
        });

    private static void NavigateWhenReady(Func<Shell, Task> action) =>
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (Shell.Current is { IsLoaded: true } shell) await Ui.Guard(() => action(shell));
            else _pendingNav = action;
        });

    /// <summary>Light, dark or the phone's own, for the app and the widgets.</summary>
    public static void SetTheme(AppTheme theme)
    {
        if (theme == Prefs.Theme || _current is null) return;
        var before = _current.RequestedTheme;
        Prefs.Theme = theme;
        _current.UserAppTheme = theme;
        Widgets.UpdateAll(AppHost.Context);
        if (_current.RequestedTheme != before) Restyle();
    }

    /// <summary>Text size for the app and the widgets (the app's side is applied by MainActivity.AttachBaseContext).</summary>
    public static void SetTextSize(TextSizeChoice size)
    {
        if (size == Prefs.TextSize) return;
        Prefs.TextSize = size;
        Widgets.UpdateAll(AppHost.Context);
        Restyle();
    }

    /// <summary>
    /// Recreate the activity, so that every view is built in the new theme or text size (views already on screen keep their old
    /// colours otherwise). Someone on the settings screen comes back to it.
    /// </summary>
    internal static void Restyle()
    {
        if (_restyling || MainActivity.Current is not { } activity) return;
        _restyling = true;
        _backToSettings = Shell.Current?.CurrentPage is SettingsPage;
        activity.Recreate();
    }

    private static async void OnShellLoaded(object? sender, EventArgs e)
    {
        var shell = (Shell)sender!;
        shell.Loaded -= OnShellLoaded;
        if (_restyling)
        {
            if (_backToSettings)
                await Ui.Guard(() => shell.Navigation.PushAsync(new SettingsPage(), false));
            _restyling = false;
            return;
        }
        if (_pendingNav is { } nav)
        {
            _pendingNav = null;
            await Ui.Guard(() => nav(shell));
        }
    }
}

public sealed class AppShell : Shell
{
    public AppShell()
    {
        FlyoutBehavior = FlyoutBehavior.Disabled;
        Shell.SetTabBarIsVisible(this, false);
        Items.Add(new ShellContent { Title = "달력", Route = "month", ContentTemplate = new DataTemplate(() => new MonthPage()) });
    }
}

/// <summary>The three text sizes of the settings screen.</summary>
public enum TextSizeChoice { Normal, Large, Larger }

/// <summary>Device-local preferences that are not calendar data (theme, text size, lock, update source).</summary>
public static class Prefs
{
    public static AppTheme Theme
    {
        get => (AppTheme)Preferences.Default.Get("theme", (int)AppTheme.Unspecified);
        set => Preferences.Default.Set("theme", (int)value);
    }

    public static TextSizeChoice TextSize
    {
        get => (TextSizeChoice)Math.Clamp(Preferences.Default.Get("text_size", 0), 0, 2);
        set => Preferences.Default.Set("text_size", (int)value);
    }

    /// <summary>What the chosen text size multiplies text by (on top of the phone's own font size).</summary>
    public static float TextScale => TextSize switch { TextSizeChoice.Large => 1.15f, TextSizeChoice.Larger => 1.3f, _ => 1f };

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

    /// <summary>Opacity of the home-screen widgets' background, in percent (the settings screen shows transparency = 100 - this).</summary>
    public static int WidgetOpacity
    {
        get => Math.Clamp(Preferences.Default.Get("widget_opacity", 100), 0, 100);
        set => Preferences.Default.Set("widget_opacity", Math.Clamp(value, 0, 100));
    }

    public static HashSet<string> HiddenTopicIds
    {
        get
        {
            string raw = Preferences.Default.Get("filter_hidden_topics", "");
            return string.IsNullOrEmpty(raw) ? [] : raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        }
        set => Preferences.Default.Set("filter_hidden_topics", string.Join('\n', value));
    }

    public static bool FilterIncludeUntagged
    {
        get => Preferences.Default.Get("filter_untagged", true);
        set => Preferences.Default.Set("filter_untagged", value);
    }

    public static bool FilterIncludeTodos
    {
        get => Preferences.Default.Get("filter_todos", true);
        set => Preferences.Default.Set("filter_todos", value);
    }

    public static bool FilterShowHolidays
    {
        get => Preferences.Default.Get("filter_holidays", true);
        set => Preferences.Default.Set("filter_holidays", value);
    }
}
