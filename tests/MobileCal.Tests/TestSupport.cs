using System.Text;
using DeskCal.Core;
using DeskCal.Sync;
using MobileCal.Services;
using MobileCal.Services.Sync;

namespace MobileCal.Tests;

public sealed class FakeClock(DateTime local) : IClock
{
    public DateTime Local { get; set; } = local;
    public long NowMs => new DateTimeOffset(Local).ToUnixTimeMilliseconds();
}

/// <summary>A data folder + AppServices that is deleted afterwards.</summary>
public sealed class AppFixture : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "mobilecal-test-" + Guid.NewGuid().ToString("N"));
    public FakeClock Clock { get; } = new(new DateTime(2026, 12, 2, 9, 0, 0, DateTimeKind.Local));
    public AppServices App { get; }

    public AppFixture(string? dir = null)
    {
        if (dir is not null) Dir = dir;
        App = new AppServices(Dir, Clock);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>The shared folder held in memory: a stand-in for the GitHub transport with the same contract (fast-forward only).</summary>
public sealed class MemoryRemote : ICalendarFolderRemote
{
    private sealed record Read(string Branch, IReadOnlyList<FolderFile> Files, int Revision) : RemoteFolder(Branch, Files);

    public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);
    public List<string> Messages { get; } = [];
    public int Revision { get; private set; }
    public Action? BeforePush { get; set; }

    public Task<RemoteFolder> FetchAsync(CancellationToken ct) =>
        Task.FromResult<RemoteFolder>(new Read("main", Files.Select(kv => new FolderFile(kv.Key, kv.Value)).ToList(), Revision));

    public Task<PushOutcome> PushAsync(RemoteFolder from, FolderChanges changes, string message, CancellationToken ct)
    {
        BeforePush?.Invoke();
        if (((Read)from).Revision != Revision) return Task.FromResult(PushOutcome.Overtaken);
        bool changed = false;
        foreach (var (path, text) in changes.Writes)
            if (!Files.TryGetValue(path, out var old) || old != text) { Files[path] = text; changed = true; }
        foreach (var path in changes.Deletes) changed |= Files.Remove(path);
        if (!changed) return Task.FromResult(PushOutcome.NothingToPush);
        Revision++;
        Messages.Add(message);
        return Task.FromResult(PushOutcome.Pushed);
    }
}

public sealed class MemoryTokens(string? token = "test-token") : ITokenStore
{
    public string? Token { get; private set; } = token;
    public Task<string?> GetAsync() => Task.FromResult(Token);
    public Task SetAsync(string? token) { Token = token; return Task.CompletedTask; }
}

public static class GoldenFiles
{
    /// <summary>M-DeskCal's golden sync folder (relative path → exact text), read from the sibling checkout.</summary>
    public static IReadOnlyDictionary<string, string> Load()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string root = Path.Combine(dir.FullName, "M-DeskCal", "tests", "DeskCal.Tests", "fixtures", "sync-format-v1", CalendarFolderLayout.DefaultFolder);
            if (!Directory.Exists(root)) continue;
            return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), f => new UTF8Encoding(false, true).GetString(File.ReadAllBytes(f)), StringComparer.Ordinal);
        }
        throw new DirectoryNotFoundException("M-DeskCal 정답 파일 폴더를 찾지 못했습니다.");
    }
}
