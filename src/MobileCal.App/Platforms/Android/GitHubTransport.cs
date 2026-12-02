using DeskCal.Sync;
using MobileCal.Services.Sync;

namespace MobileCal.App;

/// <summary>
/// Creates the GitHub REST transport for a sync round: M-DeskCal's <see cref="GitHubApiFolder"/> (D3), shared with the desktop and
/// tested there against the same contract as the git transport. One instance is kept per repository/folder/token so its ETag and
/// blob cache carry over between rounds (an unchanged repository costs one request).
/// </summary>
public static class GitHubTransport
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly object Lock = new();
    private static (string Key, GitHubApiFolder Folder)? _current;

    public static Func<SyncConfig, string, ICalendarFolderRemote>? Factory => Create;

    private static ICalendarFolderRemote Create(SyncConfig cfg, string token)
    {
        if (!DeskCal.Sync.GitHubRepo.TryParse(cfg.RepoUrl, out var repo))
            throw new GitException("저장소 주소를 이해할 수 없습니다. https://github.com/아이디/저장소 형식으로 입력하세요.");
        string key = $"{repo}|{cfg.Folder}|{token.GetHashCode()}";
        lock (Lock)
        {
            if (_current is { } c && c.Key == key) return c.Folder;
            string cacheDir = Path.Combine(AppHost.App.SyncDir, "blob-cache");
            var folder = new GitHubApiFolder(Http, new GitHubFolderOptions(repo, cfg.Folder, token, cacheDir));
            _current = (key, folder);
            return folder;
        }
    }
}
