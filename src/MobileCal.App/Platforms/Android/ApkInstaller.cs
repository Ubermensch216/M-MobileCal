using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;

namespace MobileCal.App;

/// <summary>
/// Installs a downloaded (and checksum-verified) update through a PackageInstaller session. Android shows its own confirmation and
/// refuses an APK signed with a different key. The first time, the user must allow "install unknown apps" for this app.
/// </summary>
public static class ApkInstaller
{
    public static bool CanInstall(Context context) =>
        Build.VERSION.SdkInt < BuildVersionCodes.O || context.PackageManager!.CanRequestPackageInstalls();

    /// <summary>Opens the system screen where the user allows this app to install updates.</summary>
    public static void OpenInstallPermissionSettings(Context context)
    {
        var intent = new Intent(Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse("package:" + context.PackageName))
            .SetFlags(ActivityFlags.NewTask);
        context.StartActivity(intent);
    }

    public static void Install(Context context, string apkPath)
    {
        var installer = context.PackageManager!.PackageInstaller;
        var parameters = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
        parameters.SetAppPackageName(context.PackageName);
        int sessionId = installer.CreateSession(parameters);
        using var session = installer.OpenSession(sessionId);
        using (var output = session.OpenWrite("update.apk", 0, new FileInfo(apkPath).Length))
        using (var input = File.OpenRead(apkPath))
        {
            input.CopyTo(output);
            session.Fsync(output);
        }
        var callback = PendingIntent.GetBroadcast(context, sessionId,
            new Intent(context, typeof(InstallResultReceiver)).SetAction(InstallResultReceiver.Action),
            PendingIntentFlags.UpdateCurrent | (OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0));   // the installer fills in the status extras
        session.Commit(callback!.IntentSender!);
    }
}

[BroadcastReceiver(Exported = false)]
public sealed class InstallResultReceiver : BroadcastReceiver
{
    public const string Action = "com.mdeskcal.mobilecal.INSTALL_RESULT";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent is null) return;
        var status = (PackageInstallStatus)intent.GetIntExtra(PackageInstaller.ExtraStatus, -999);
        if (status == PackageInstallStatus.PendingUserAction)
        {
            // Android asks the user to confirm the update
            var confirm = OperatingSystem.IsAndroidVersionAtLeast(33)
                ? (Intent?)intent.GetParcelableExtra(Intent.ExtraIntent, Java.Lang.Class.FromType(typeof(Intent)))
#pragma warning disable CA1422
                : (Intent?)intent.GetParcelableExtra(Intent.ExtraIntent);
#pragma warning restore CA1422
            if (confirm is not null) context.StartActivity(confirm.AddFlags(ActivityFlags.NewTask));
        }
        else if (status != PackageInstallStatus.Success)
        {
            string message = intent.GetStringExtra(PackageInstaller.ExtraStatusMessage) ?? status.ToString();
            Android.Widget.Toast.MakeText(context, "업데이트를 설치하지 못했습니다: " + message, Android.Widget.ToastLength.Long)!.Show();
        }
    }
}
