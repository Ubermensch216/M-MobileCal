using Android.Hardware.Biometrics;
using Android.OS;
using AndroidX.Core.Content;

namespace MobileCal.App;

/// <summary>The optional app lock: fingerprint/face or the screen lock (PIN, pattern) on Android 11+, biometrics only before.</summary>
public static class BiometricLock
{
    /// <summary>BiometricPrompt exists from Android 9 (API 28); below that the lock is not offered.</summary>
    public static bool IsSupported => OperatingSystem.IsAndroidVersionAtLeast(28);

    public static Task<bool> AuthenticateAsync(Android.App.Activity activity)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(28)) return Task.FromResult(true);
        var done = new TaskCompletionSource<bool>();
        var executor = ContextCompat.GetMainExecutor(activity)!;
        var builder = new BiometricPrompt.Builder(activity)
            .SetTitle("M-MobileCal 잠금 해제")
            .SetSubtitle("달력 내용을 보려면 본인 확인이 필요합니다");
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            builder.SetAllowedAuthenticators((int)(BiometricManagerAuthenticators.BiometricWeak | BiometricManagerAuthenticators.DeviceCredential));
        else
            builder.SetNegativeButton("취소", executor, new Dismiss(done));
        var prompt = builder.Build();
        prompt.Authenticate(new CancellationSignal(), executor, new Callback(done));
        return done.Task;
    }

    private sealed class Callback(TaskCompletionSource<bool> done) : BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result) => done.TrySetResult(true);
        public override void OnAuthenticationError(BiometricErrorCode errorCode, Java.Lang.ICharSequence? errString) => done.TrySetResult(false);
    }

    private sealed class Dismiss(TaskCompletionSource<bool> done) : Java.Lang.Object, Android.Content.IDialogInterfaceOnClickListener
    {
        public void OnClick(Android.Content.IDialogInterface? dialog, int which) => done.TrySetResult(false);
    }
}
