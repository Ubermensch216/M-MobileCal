using System.Globalization;
using DeskCal.Sync;

namespace MobileCal.Services.Sync;

/// <summary>Where the phone keeps its GitHub token (Android: SecureStorage backed by the Keystore). Never logged.</summary>
public interface ITokenStore
{
    Task<string?> GetAsync();
    Task SetAsync(string? token);
}

/// <summary>What the user typed on the sync screen. Device-local (settings are not part of the shared folder).</summary>
public sealed record SyncConfig(string RepoUrl, string Folder, string DeviceName, bool AutoSync)
{
    public bool IsConfigured => GitHubRepo.TryParse(RepoUrl, out _, out _);
}

/// <summary>Why a round ran: automatic rounds respect the back-off after failures, a user's round never waits.</summary>
public enum SyncTrigger { User, AppStart, Resume, AfterEdit, Periodic }

public sealed record SyncStatus(bool Running, string LastResult, DateTime? LastSuccessLocal, string? LastError, bool NeedsToken, string? LastDetail = null);

/// <summary>Repository addresses, parsed exactly as M-DeskCal's transport parses them ("owner/repo", https or git@ addresses).</summary>
public static class GitHubRepo
{
    public static bool TryParse(string? text, out string owner, out string repo)
    {
        bool ok = DeskCal.Sync.GitHubRepo.TryParse(text, out var r);
        (owner, repo) = (r.Owner, r.Name);
        return ok;
    }
}

/// <summary>
/// Runs the shared sync round (<see cref="CalendarFolderSync"/>, the same merge code the desktop runs) over the GitHub transport.
/// One round at a time; automatic rounds back off after failures; an authentication failure stops automatic rounds until the
/// user saves a token again. Afterwards the calendar is refreshed (holidays, repeating to-dos) and <see cref="AppServices.CalendarChanged"/> fires.
/// </summary>
public sealed class SyncCoordinator(AppServices app, ITokenStore tokens, Func<SyncConfig, string, ICalendarFolderRemote>? remoteFactory)
{
    private const string P = "mobilesync.";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _userWaiting;
    private CancellationTokenSource? _soon;

    /// <summary>Set by the Android project once M-DeskCal's GitHubApiFolder (D3) is available.</summary>
    public Func<SyncConfig, string, ICalendarFolderRemote>? RemoteFactory { get; set; } = remoteFactory;

    public static TimeSpan AfterEditDelay { get; set; } = TimeSpan.FromSeconds(8);

    public event Action? StatusChanged;

    public bool Running { get; private set; }

    public SyncConfig Config
    {
        get => new(app.Settings.GetString(P + "repo") ?? "",
                   app.Settings.GetString(P + "folder") is { Length: > 0 } f ? f : CalendarFolderLayout.DefaultFolder,
                   app.Settings.GetString(P + "device") is { Length: > 0 } d ? d : "Android",
                   app.Settings.GetBool(P + "auto", true));
        set
        {
            app.Settings.SetString(P + "repo", value.RepoUrl.Trim());
            app.Settings.SetString(P + "folder", value.Folder.Trim());
            app.Settings.SetString(P + "device", value.DeviceName.Trim());
            app.Settings.SetBool(P + "auto", value.AutoSync);
            app.Settings.Remove(P + "auth_failed");
            app.Settings.Remove(P + "failures");
            StatusChanged?.Invoke();
        }
    }

    public SyncStatus Status => new(Running,
        app.Settings.GetString(P + "last_result") ?? "아직 동기화하지 않았습니다.",
        app.Settings.GetString(P + "last_ok") is { } ms && long.TryParse(ms, CultureInfo.InvariantCulture, out var v)
            ? DateTimeOffset.FromUnixTimeMilliseconds(v).LocalDateTime : null,
        app.Settings.GetString(P + "last_error"),
        app.Settings.GetBool(P + "auth_failed", false),
        app.Settings.GetString(P + "last_detail"));

    public async Task SaveTokenAsync(string? token)
    {
        await tokens.SetAsync(string.IsNullOrWhiteSpace(token) ? null : token.Trim()).ConfigureAwait(false);
        app.Settings.Remove(P + "auth_failed");
        app.Settings.Remove(P + "failures");
        StatusChanged?.Invoke();
    }

    /// <summary>Sync a few seconds after the last edit (edits in a row make one round).</summary>
    public void RequestSoon()
    {
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _soon, cts)?.Cancel();
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(AfterEditDelay, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            await RunAsync(SyncTrigger.AfterEdit).ConfigureAwait(false);
        });
    }

    /// <summary>One round. Returns the report, or null with the reason in <see cref="SyncStatus.LastError"/>.</summary>
    public async Task<GitSyncReport?> RunAsync(SyncTrigger trigger, CancellationToken ct = default)
    {
        var cfg = Config;
        if (!cfg.IsConfigured) return null;
        bool automatic = trigger != SyncTrigger.User;
        if (automatic && (!cfg.AutoSync || app.Settings.GetBool(P + "auth_failed", false) || app.LocalNow < NextAllowed())) return null;
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            if (automatic || Interlocked.CompareExchange(ref _userWaiting, 1, 0) != 0) return null;       // automatic rounds skip; at most one user round queues behind an in-flight round
            try { await _gate.WaitAsync(ct).ConfigureAwait(false); }
            finally { Interlocked.Exchange(ref _userWaiting, 0); }
        }
        Running = true;
        StatusChanged?.Invoke();
        try
        {
            string? token = await tokens.GetAsync().ConfigureAwait(false);
            if (string.IsNullOrEmpty(token)) { Fail("GitHub 토큰을 입력하세요.", auth: true); return null; }
            if (RemoteFactory is not { } factory) { Fail("GitHub 전송(M-DeskCal D3)이 아직 이 앱에 연결되지 않았습니다.", auth: false); return null; }

            Directory.CreateDirectory(app.SyncDir);
            var options = new FolderSyncOptions(RemoteIdOf(cfg), cfg.Folder, Path.Combine(app.SyncDir, "base.json"), app.BackupDir, cfg.DeviceName);
            var engine = new CalendarFolderSync(app.Db, app.NewSnapshot());
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));       // the first sync of a large calendar downloads many files
            var report = await Task.Run(() =>
            {
                var remote = factory(cfg, token);
                if (!automatic && remote is GitHubApiFolder gh) gh.ClearRefCache();     // manual sync always checks the branch tip fresh
                return engine.RunAsync(remote, options, timeout.Token);
            }, timeout.Token).ConfigureAwait(false);

            app.Settings.SetString(P + "last_result", report.Summary());
            app.Settings.SetString(P + "last_ok", app.Clock.NowMs.ToString(CultureInfo.InvariantCulture));
            app.Settings.Remove(P + "last_error");
            app.Settings.Remove(P + "last_detail");
            app.Settings.Remove(P + "failures");
            if (report.HolidaysChanged) app.ReloadHolidays();
            if (report.ChangedLocal) { app.ExtendSeries(); app.NotifyChanged(); }
            return report;
        }
        catch (GitException ex)
        {
            Fail(ex.Message, auth: IsAuthProblem(ex), detail: ex.Detail);
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Fail("시간이 너무 오래 걸려 중단했습니다. 다음에 다시 시도합니다.", auth: false);
            return null;
        }
        catch (HttpRequestException ex)
        {
            Fail("네트워크에 연결할 수 없습니다. (" + ex.Message + ")", auth: false);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // a bug or an unexpected answer must never take the app down: record it, back off, keep the calendar usable
            Fail($"동기화 중 예상하지 못한 오류가 났습니다: {ex.GetType().Name}: {ex.Message}", auth: false, detail: ex.ToString());
            return null;
        }
        finally
        {
            Running = false;
            _gate.Release();
            StatusChanged?.Invoke();
        }
    }

    /// <summary>The id the agreed-state file is keyed by: the repository, so that pointing at another repository starts a first sync.</summary>
    public static string RemoteIdOf(SyncConfig cfg) =>
        GitHubRepo.TryParse(cfg.RepoUrl, out var o, out var r) ? $"https://github.com/{o}/{r}.git".ToLowerInvariant() : cfg.RepoUrl;

    /// <summary>After n failures in a row, automatic rounds wait 2^n minutes (at most an hour).</summary>
    internal DateTime NextAllowed()
    {
        int failures = app.Settings.GetInt(P + "failures", 0);
        if (failures == 0 || app.Settings.GetString(P + "failed_at") is not { } at || !long.TryParse(at, CultureInfo.InvariantCulture, out var ms)) return DateTime.MinValue;
        return DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime.AddMinutes(Math.Min(60, 1 << Math.Min(failures, 6)));
    }

    private void Fail(string message, bool auth, string? detail = null)
    {
        if (string.IsNullOrEmpty(detail)) app.Settings.Remove(P + "last_detail");
        else app.Settings.SetString(P + "last_detail", detail.Length > 1500 ? detail[..1500] : detail);
        app.Settings.SetString(P + "last_error", message);
        app.Settings.SetString(P + "last_result", "실패: " + message);
        app.Settings.SetInt(P + "failures", app.Settings.GetInt(P + "failures", 0) + 1);
        app.Settings.SetString(P + "failed_at", app.Clock.NowMs.ToString(CultureInfo.InvariantCulture));
        if (auth) app.Settings.SetBool(P + "auth_failed", true);
    }

    private static bool IsAuthProblem(GitException ex) => ex.IsAuthError;
}
