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
    public const string DayExtra = "day";

    public static MainActivity? Current { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Current = this;
        RequestNotificationPermission();
        HandleIntent(Intent);
    }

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
