using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using MobileCal.Services.Sync;

namespace MobileCal.App;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    public const string OpenDayAction = "com.mdeskcal.mobilecal.OPEN_DAY";
    public const string NewEventAction = "com.mdeskcal.mobilecal.NEW_EVENT";
    public const string OpenSettingsAction = "com.mdeskcal.mobilecal.OPEN_SETTINGS";
    public const string DayExtra = "day";

    public static MainActivity? Current { get; private set; }

    private Android.Content.Res.UiMode _night;

    /// <summary>The settings' text size: a font scale on this activity's resources, so every control, tab and dialog follows.</summary>
    protected override void AttachBaseContext(Context? @base)
    {
        if (@base?.Resources?.Configuration is { } current && Prefs.TextScale != 1f)
        {
            var scaled = new Android.Content.Res.Configuration(current) { FontScale = current.FontScale * Prefs.TextScale };
            @base = @base.CreateConfigurationContext(scaled);
        }
        base.AttachBaseContext(@base);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Current = this;
        _night = Night(Resources?.Configuration);
        RequestNotificationPermission();
        if (savedInstanceState is null) HandleIntent(Intent);      // a recreated activity must not open the same day again
    }

    /// <summary>The phone switched between light and dark while the app follows it.</summary>
    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        var night = Night(newConfig);
        if (night == _night) return;
        _night = night;
        if (Prefs.Theme == Microsoft.Maui.ApplicationModel.AppTheme.Unspecified) App.Restyle();
    }

    /// <summary>Dark clock and battery icons, for a page without a navigation bar whose light background reaches under the status bar.</summary>
    public static void UseDarkStatusIcons(bool darkIcons)
    {
        if (Current?.Window is { DecorView: { } view } window
            && AndroidX.Core.View.WindowCompat.GetInsetsController(window, view) is { } bars)
            bars.AppearanceLightStatusBars = darkIcons;
    }

    private static Android.Content.Res.UiMode Night(Android.Content.Res.Configuration? config) =>
        (config?.UiMode ?? default) & Android.Content.Res.UiMode.NightMask;

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleIntent(intent);
    }

    protected override void OnResume()
    {
        base.OnResume();
        Current = this;
        _ = Task.Run(() => AppHost.Sync.RunAsync(SyncTrigger.Resume));
    }

    private void HandleIntent(Intent? intent)
    {
        if (intent?.Action == OpenSettingsAction) { App.OpenSettings(); return; }
        if (intent?.Action is not (OpenDayAction or NewEventAction)
            || !DateOnly.TryParse(intent.GetStringExtra(DayExtra), System.Globalization.CultureInfo.InvariantCulture, out var day)) return;
        if (intent.Action == NewEventAction) App.NewEvent(day);
        else App.OpenDay(day);
    }

    private void RequestNotificationPermission()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions([Android.Manifest.Permission.PostNotifications], 1);
    }
}
