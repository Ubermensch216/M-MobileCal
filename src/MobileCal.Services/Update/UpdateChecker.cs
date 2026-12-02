using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using MobileCal.Services.Sync;

namespace MobileCal.Services.Update;

public sealed record ReleaseAsset(string Name, string ApiUrl, long Size);

public sealed record AvailableUpdate(string Version, string Notes, ReleaseAsset Apk, ReleaseAsset Checksum, bool Prerelease);

/// <summary>A "major.minor.patch[-label.N]" version; enough of SemVer for our own release tags ("v0.2.3", "v0.3.0-beta.1").</summary>
public readonly record struct AppVersion(int Major, int Minor, int Patch, string? Pre) : IComparable<AppVersion>
{
    public static bool TryParse(string? text, out AppVersion v)
    {
        v = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text.Trim().TrimStart('v', 'V');
        string? pre = null;
        int dash = s.IndexOf('-');
        if (dash >= 0) { pre = s[(dash + 1)..]; s = s[..dash]; }
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        var parts = s.Split('.');
        if (parts.Length is < 2 or > 3) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int a)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int b)) return false;
        int c = 0;
        if (parts.Length == 3 && !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out c)) return false;
        v = new AppVersion(a, b, c, string.IsNullOrEmpty(pre) ? null : pre);
        return true;
    }

    /// <summary>Android versionCode: major*10000 + minor*100 + patch (must only ever grow).</summary>
    public int VersionCode => Major * 10000 + Minor * 100 + Patch;

    public int CompareTo(AppVersion o)
    {
        int c = Major.CompareTo(o.Major);
        if (c == 0) c = Minor.CompareTo(o.Minor);
        if (c == 0) c = Patch.CompareTo(o.Patch);
        if (c != 0) return c;
        if (Pre is null) return o.Pre is null ? 0 : 1;           // 0.2.0 > 0.2.0-beta.1
        if (o.Pre is null) return -1;
        return ComparePre(Pre, o.Pre);
    }

    private static int ComparePre(string a, string b)
    {
        var x = a.Split('.'); var y = b.Split('.');
        for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            bool nx = int.TryParse(x[i], NumberStyles.None, CultureInfo.InvariantCulture, out int ix);
            bool ny = int.TryParse(y[i], NumberStyles.None, CultureInfo.InvariantCulture, out int iy);
            int c = nx && ny ? ix.CompareTo(iy) : nx ? -1 : ny ? 1 : string.CompareOrdinal(x[i], y[i]);
            if (c != 0) return c;
        }
        return x.Length.CompareTo(y.Length);
    }

    public static bool operator >(AppVersion a, AppVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(AppVersion a, AppVersion b) => a.CompareTo(b) < 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}" + (Pre is null ? "" : "-" + Pre);
}

/// <summary>
/// In-app updates from the M-MobileCal repository's GitHub Releases (the app is installed from an APK, not a store):
/// find a newer release with an .apk and its .apk.sha256, download both, and accept the APK only when the checksum matches.
/// Android itself refuses an APK signed with another key.
/// </summary>
public sealed class UpdateChecker(HttpClient http)
{
    public async Task<AvailableUpdate?> CheckAsync(string repoUrl, string? token, AppVersion current, bool includePrereleases, CancellationToken ct)
    {
        if (!GitHubRepo.TryParse(repoUrl, out var owner, out var repo)) throw new ArgumentException("앱 저장소 주소가 올바르지 않습니다.", nameof(repoUrl));
        string url = includePrereleases
            ? $"https://api.github.com/repos/{owner}/{repo}/releases?per_page=10"
            : $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
        using var req = Request(HttpMethod.Get, url, token, "application/vnd.github+json");
        using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;        // no release yet (or no access)
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        var releases = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        AvailableUpdate? best = null;
        AppVersion bestVersion = current;
        foreach (var rel in releases)
        {
            if (rel.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
            bool pre = rel.TryGetProperty("prerelease", out var p) && p.GetBoolean();
            if (pre && !includePrereleases) continue;
            if (!AppVersion.TryParse(Str(rel, "tag_name"), out var v) || !(v > bestVersion)) continue;
            var assets = rel.TryGetProperty("assets", out var a) ? a.EnumerateArray().Select(x => new ReleaseAsset(Str(x, "name") ?? "", Str(x, "url") ?? "",
                x.TryGetProperty("size", out var size) ? size.GetInt64() : 0)).ToList() : [];
            var apk = assets.FirstOrDefault(x => x.Name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase));
            var sum = apk is null ? null : assets.FirstOrDefault(x => x.Name.Equals(apk.Name + ".sha256", StringComparison.OrdinalIgnoreCase));
            if (apk is null || sum is null) continue;
            best = new AvailableUpdate(v.ToString(), Str(rel, "body") ?? "", apk, sum, pre);
            bestVersion = v;
        }
        return best;
    }

    /// <summary>Download the APK into <paramref name="dir"/> and verify it against the published SHA-256. Returns the file path.</summary>
    public async Task<string> DownloadAsync(AvailableUpdate update, string? token, string dir, IProgress<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        string expected = ParseChecksum(await DownloadTextAsync(update.Checksum, token, ct).ConfigureAwait(false));
        string path = Path.Combine(dir, Path.GetFileName(update.Apk.Name));
        using (var req = Request(HttpMethod.Get, update.Apk.ApiUrl, token, "application/octet-stream"))
        using (var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            res.EnsureSuccessStatusCode();
            long total = res.Content.Headers.ContentLength ?? update.Apk.Size;
            await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = File.Create(path);
            var buffer = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        string actual;
        await using (var f = File.OpenRead(path)) actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct).ConfigureAwait(false));
        if (actual != expected)
        {
            File.Delete(path);
            throw new InvalidDataException("내려받은 파일의 SHA-256이 릴리스에 적힌 값과 다릅니다. 설치하지 않았습니다.");
        }
        return path;
    }

    /// <summary>"&lt;64 hex&gt;  file.apk" (sha256sum style) or just the hash.</summary>
    public static string ParseChecksum(string text)
    {
        string first = text.Trim().Split([' ', '\t', '\n', '\r', '*'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (first.Length != 64 || !first.All(Uri.IsHexDigit)) throw new InvalidDataException("체크섬 파일 형식이 올바르지 않습니다.");
        return first.ToLowerInvariant();
    }

    private async Task<string> DownloadTextAsync(ReleaseAsset asset, string? token, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Get, asset.ApiUrl, token, "application/octet-stream");
        using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string? token, string accept)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("M-MobileCal", "1"));
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (!string.IsNullOrEmpty(token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}
