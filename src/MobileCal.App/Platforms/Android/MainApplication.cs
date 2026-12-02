using Android.App;
using Android.Runtime;

namespace MobileCal.App;

[Application(AllowBackup = false, UsesCleartextTraffic = false, DataExtractionRules = "@xml/data_extraction_rules")]
public class MainApplication : MauiApplication
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership) { }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override void OnCreate()
    {
        base.OnCreate();
        AndroidReminderNotifier.EnsureChannel(this);
        try { SyncWorker.EnsureScheduled(this); } catch (Exception ex) { AppHost.Log("worker", ex); }
    }
}
