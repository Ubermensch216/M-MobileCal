using Microsoft.Maui.Controls.Shapes;

namespace MobileCal.App.Pages;

/// <summary>Small builders so the code-only pages stay readable.</summary>
internal static class Ui
{
    public static readonly Color Accent = Color.FromArgb("#2F6FDE"), Red = Color.FromArgb("#E5484D"), Blue = Color.FromArgb("#3B82F6"),
        Green = Color.FromArgb("#2E9E5B"), Orange = Color.FromArgb("#F59E0B");

    public static readonly (string Name, string? Hex)[] Palette =
    [
        ("기본", null), ("빨강", "#E5484D"), ("주황", "#F59E0B"), ("초록", "#2E9E5B"), ("파랑", "#3B82F6"), ("보라", "#8B5CF6"), ("회색", "#6B7280"),
    ];

    public static Label Header(string text) => new()
    {
        Text = text, FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Accent, Margin = new Thickness(16, 18, 16, 6),
    };

    public static Label Muted(string text, double size = 13) => new()
    {
        Text = text, FontSize = size, Opacity = 0.65, Margin = new Thickness(16, 4), LineBreakMode = LineBreakMode.WordWrap,
    };

    public static Button Primary(string text, Func<Task> onClick)
    {
        var b = new Button { Text = text, BackgroundColor = Accent, TextColor = Colors.White, CornerRadius = 10, Margin = new Thickness(16, 6) };
        b.Clicked += async (_, _) => await Guard(onClick);
        return b;
    }

    public static Button Plain(string text, Func<Task> onClick)
    {
        var b = new Button { Text = text, BackgroundColor = Colors.Transparent, TextColor = Accent, BorderColor = Accent, BorderWidth = 1, CornerRadius = 10, Margin = new Thickness(16, 4) };
        b.Clicked += async (_, _) => await Guard(onClick);
        return b;
    }

    public static Color? ParseColor(string? hex) =>
        !string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex, out var c) ? c : null;

    /// <summary>A tappable row: title, optional detail, optional leading colour dot.</summary>
    public static View Row(string title, string? detail, Func<Task>? onTap, Color? dot = null, bool strike = false, View? leading = null, Color? titleColor = null)
    {
        var text = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
        text.Add(new Label { Text = title, TextColor = titleColor, FontSize = 15, TextDecorations = strike ? TextDecorations.Strikethrough : TextDecorations.None, Opacity = strike ? 0.55 : 1, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 2 });
        if (!string.IsNullOrEmpty(detail)) text.Add(new Label { Text = detail, FontSize = 12, Opacity = 0.6 });
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 10, Padding = new Thickness(16, 10), MinimumHeightRequest = 48 };
        if (leading is not null) grid.Add(leading, 0);
        else if (dot is not null) grid.Add(new Ellipse { Fill = dot, WidthRequest = 10, HeightRequest = 10, VerticalOptions = LayoutOptions.Center }, 0);
        grid.Add(text, 1);
        if (onTap is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => await Guard(onTap);
            grid.GestureRecognizers.Add(tap);
        }
        return grid;
    }

    public static BoxView Separator() => new() { HeightRequest = 0.5, Opacity = 0.2, Color = Colors.Gray, Margin = new Thickness(16, 0) };

    public static View Labeled(string label, View input) => new VerticalStackLayout
    {
        Spacing = 2, Margin = new Thickness(16, 6), Children = { new Label { Text = label, FontSize = 12, Opacity = 0.7 }, input },
    };

    public static View SwitchRow(string label, bool value, Action<bool> changed, string? detail = null)
    {
        var sw = new Switch { IsToggled = value, VerticalOptions = LayoutOptions.Center };
        sw.Toggled += (_, e) => changed(e.Value);
        var text = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { new Label { Text = label, FontSize = 15 } } };
        if (detail is not null) text.Add(new Label { Text = detail, FontSize = 12, Opacity = 0.6 });
        var g = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Padding = new Thickness(16, 6) };
        g.Add(text, 0); g.Add(sw, 1);
        return g;
    }

    /// <summary>Errors from a handler become an alert instead of a crash.</summary>
    public static async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex)
        {
            AppHost.Log("ui", ex);
            if (Shell.Current?.CurrentPage is { } page) await page.DisplayAlertAsync("오류", ex.Message, "확인");
        }
    }

    public static Task Toast(string message) =>
        MainThread.InvokeOnMainThreadAsync(() => Android.Widget.Toast.MakeText(AppHost.Context, message, Android.Widget.ToastLength.Short)!.Show());
}
