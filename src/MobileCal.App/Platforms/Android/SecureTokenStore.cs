using MobileCal.Services.Sync;

namespace MobileCal.App;

/// <summary>The GitHub token in MAUI SecureStorage (Android Keystore-backed). The app has backups off, so it never leaves the phone.</summary>
public sealed class SecureTokenStore : ITokenStore
{
    private const string Key = "github_token";

    public async Task<string?> GetAsync()
    {
        try { return await SecureStorage.Default.GetAsync(Key).ConfigureAwait(false); }
        catch (Exception ex) { AppHost.Log("token", ex); return null; }       // a keystore reset (e.g. after restore) loses the token: ask again
    }

    public async Task SetAsync(string? token)
    {
        if (token is null) SecureStorage.Default.Remove(Key);
        else await SecureStorage.Default.SetAsync(Key, token).ConfigureAwait(false);
    }
}
