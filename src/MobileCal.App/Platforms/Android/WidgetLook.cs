using Android.Content;
using Android.Content.Res;
using Android.Util;
using Android.Widget;
using Microsoft.Maui.ApplicationModel;

namespace MobileCal.App;

/// <summary>
/// The settings' theme, text size and background transparency as the home-screen widgets apply them. With the theme left to the
/// phone, colours stay resources that follow day/night; with "라이트" or "다크" they are fixed values of that theme.
/// </summary>
internal sealed class WidgetLook
{
    private readonly Context _context;
    private readonly Context? _fixed;       // resources forced to the chosen theme

    public WidgetLook(Context context)
    {
        _context = context;
        if (Prefs.Theme == AppTheme.Unspecified || context.Resources?.Configuration is not { } current) return;
        var config = new Configuration(current);
        config.UiMode = (config.UiMode & ~UiMode.NightMask) | (Prefs.Theme == AppTheme.Dark ? UiMode.NightYes : UiMode.NightNo);
        _fixed = context.CreateConfigurationContext(config);
    }

    public float TextScale { get; } = Prefs.TextScale;
    public int Alpha { get; } = (int)Math.Round(Prefs.WidgetOpacity / 100.0 * 255);

    /// <summary>One of three resources, by the theme setting.</summary>
    public int Pick(int followPhone, int light, int dark) => Prefs.Theme switch { AppTheme.Light => light, AppTheme.Dark => dark, _ => followPhone };

    /// <summary>A theme colour for text: following the phone, Android 12+ lets the launcher resolve it.</summary>
    public void Tint(RemoteViews views, int viewId, int colorRes)
    {
        if (_fixed is null && OperatingSystem.IsAndroidVersionAtLeast(31)) views.SetColorStateList(viewId, "setTextColor", colorRes);
        else views.SetTextColor(viewId, new Android.Graphics.Color((_fixed ?? _context).GetColor(colorRes)));
    }

    /// <summary>A theme colour for vector ImageView icons: following the phone, Android 12+ lets the launcher resolve it.</summary>
    public void TintIcon(RemoteViews views, int viewId, int colorRes)
    {
        if (_fixed is null && OperatingSystem.IsAndroidVersionAtLeast(31)) views.SetColorStateList(viewId, "setImageTintList", colorRes);
        else views.SetInt(viewId, "setColorFilter", (_fixed ?? _context).GetColor(colorRes));
    }

    /// <summary>A fixed theme's background colour; following the phone, the layout's own colour stays.</summary>
    public void Paint(RemoteViews views, int viewId, int colorRes)
    {
        if (_fixed is not null) views.SetInt(viewId, "setBackgroundColor", _fixed.GetColor(colorRes));
    }

    public void Size(RemoteViews views, int viewId, float sp) => views.SetTextViewTextSize(viewId, (int)ComplexUnitType.Sp, sp * TextScale);
}
