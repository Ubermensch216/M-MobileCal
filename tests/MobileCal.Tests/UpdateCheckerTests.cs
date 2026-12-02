using System.Net;
using System.Security.Cryptography;
using System.Text;
using MobileCal.Services.Update;

namespace MobileCal.Tests;

public sealed class UpdateCheckerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mobilecal-upd-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private sealed class FakeGitHub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static readonly byte[] Apk = Encoding.ASCII.GetBytes("pretend this is an APK");

    private static string Releases(string sha) => $$"""
        [
          {"tag_name":"v0.2.0-beta.1","prerelease":true,"draft":false,"body":"beta","assets":[
            {"name":"M-MobileCal-0.2.0-beta.1.apk","url":"https://api/a/3","size":22},{"name":"M-MobileCal-0.2.0-beta.1.apk.sha256","url":"https://api/a/4","size":64}]},
          {"tag_name":"v0.1.1","prerelease":false,"draft":false,"body":"고친 것","assets":[
            {"name":"M-MobileCal-0.1.1.apk","url":"https://api/a/1","size":22},{"name":"M-MobileCal-0.1.1.apk.sha256","url":"https://api/a/2","size":64}]},
          {"tag_name":"v0.1.0","prerelease":false,"draft":false,"body":"","assets":[]}
        ]
        """;

    private static FakeGitHub Server(string sha) => new(req => req.RequestUri!.AbsoluteUri switch
    {
        var u when u.Contains("/releases") => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
            u.EndsWith("/latest") ? System.Text.Json.JsonDocument.Parse(Releases(sha)).RootElement[1].GetRawText() : Releases(sha)) },
        "https://api/a/1" or "https://api/a/3" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Apk) },
        _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sha + "  M-MobileCal-0.1.1.apk\n") },
    });

    [Fact]
    public async Task Finds_the_newest_stable_release_and_verifies_the_download()
    {
        string sha = Convert.ToHexStringLower(SHA256.HashData(Apk));
        var server = Server(sha);
        var checker = new UpdateChecker(new HttpClient(server));
        AppVersion.TryParse("0.1.0", out var current);

        var update = await checker.CheckAsync("me/M-MobileCal", "tok", current, includePrereleases: false, CancellationToken.None);
        Assert.Equal("0.1.1", update!.Version);
        Assert.Equal("Bearer tok", server.Requests[0].Headers.Authorization!.ToString());

        string path = await checker.DownloadAsync(update, "tok", _dir, null, CancellationToken.None);
        Assert.Equal(Apk, File.ReadAllBytes(path));
        Assert.Equal("application/octet-stream", server.Requests.Last().Headers.Accept.Single().MediaType);
    }

    [Fact]
    public async Task Prereleases_only_when_asked()
    {
        var checker = new UpdateChecker(new HttpClient(Server(new string('0', 64))));
        AppVersion.TryParse("0.1.1", out var current);
        Assert.Null(await checker.CheckAsync("me/M-MobileCal", null, current, false, CancellationToken.None));
        Assert.Equal("0.2.0-beta.1", (await checker.CheckAsync("me/M-MobileCal", null, current, true, CancellationToken.None))!.Version);
    }

    [Fact]
    public async Task A_wrong_checksum_deletes_the_file()
    {
        var checker = new UpdateChecker(new HttpClient(Server(new string('a', 64))));
        AppVersion.TryParse("0.1.0", out var current);
        var update = await checker.CheckAsync("me/M-MobileCal", null, current, false, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidDataException>(() => checker.DownloadAsync(update!, null, _dir, null, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("0.2.0", "0.1.9", 1)]
    [InlineData("v0.2.0", "0.2.0-beta.3", 1)]
    [InlineData("0.2.0-beta.2", "0.2.0-beta.10", -1)]
    [InlineData("1.0", "1.0.0", 0)]
    public void Versions_compare_like_semver(string a, string b, int sign)
    {
        Assert.True(AppVersion.TryParse(a, out var x));
        Assert.True(AppVersion.TryParse(b, out var y));
        Assert.Equal(sign, Math.Sign(x.CompareTo(y)));
    }

    [Fact]
    public void Version_code_grows_with_the_version()
    {
        AppVersion.TryParse("0.2.3", out var v);
        Assert.Equal(203, v.VersionCode);
    }
}
