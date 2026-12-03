using Android.Content;
using AndroidX.Work;
using MobileCal.Services.Sync;

namespace MobileCal.App;

/// <summary>
/// The 15-minute background sync (Android's minimum for periodic work; Doze may delay it). Only when a network is available.
/// The same coordinator runs on app start, on return to the app, after edits and on pull-to-refresh.
/// </summary>
public sealed class SyncWorker(Context context, WorkerParameters parameters) : Worker(context, parameters)
{
    private const string UniqueName = "calendar-sync";

    public override Result DoWork()
    {
        try
        {
            if (!AppHost.Sync.Config.IsConfigured) return Result.InvokeSuccess()!;
            AppHost.Sync.RunAsync(SyncTrigger.Periodic).GetAwaiter().GetResult();
            return Result.InvokeSuccess()!;          // failures are recorded and backed off by the coordinator itself
        }
        catch (Exception ex)
        {
            AppHost.Log("sync worker", ex);
            return Result.InvokeRetry()!;
        }
    }

    public static void EnsureScheduled(Context context)
    {
        var constraints = new Constraints.Builder().SetRequiredNetworkType(NetworkType.Connected!).Build();
        var request = new PeriodicWorkRequest.Builder(typeof(SyncWorker), TimeSpan.FromMinutes(15))
            .SetConstraints(constraints)
            .Build();
        WorkManager.GetInstance(context).EnqueueUniquePeriodicWork(UniqueName, ExistingPeriodicWorkPolicy.Keep!, (PeriodicWorkRequest)request);
    }
}
