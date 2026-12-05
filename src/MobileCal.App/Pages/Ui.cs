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

    /// <summary>The colours the desktop's event editor offers (null = default), for events and day cells.</summary>
    public static readonly string?[] EventPalette =
    [
        null, "#FF9AA2", "#FFB86B", "#FFE08A", "#B9F0A2", "#A6D1FF", "#D3B8FF", "#E6C9A8",
        "#212121", "#E53935", "#FB8C00", "#F9C400", "#0B8A00", "#2F54EB", "#6A1B9A", "#26C6A6",
        "#4CAF50", "#8E8E93", "#FFC4D6", "#FFDCC2", "#C8F2EC", "#D6E4FF", "#DCD3F7",
    ];

    /// <summary>Black or white, whichever reads on the colour.</summary>
    public static Color TextOn(Color c) => 0.299f * c.Red + 0.587f * c.Green + 0.114f * c.Blue > 0.65f ? Colors.Black : Colors.White;

    /// <summary>A row of chips or swatches that wraps.</summary>
    public static FlexLayout Wrap() => new()
    {
        Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, AlignItems = Microsoft.Maui.Layouts.FlexAlignItems.Start,
        AlignContent = Microsoft.Maui.Layouts.FlexAlignContent.Start,
    };

    /// <summary>Lays colour choices out in rows of eight. (A FlexLayout leaves empty rows of space under such a grid.)</summary>
    public static void FillSwatches(Grid grid, IReadOnlyList<View> swatches)
    {
        const int columns = 8;
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        grid.RowSpacing = 8;
        grid.ColumnSpacing = 0;
        for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (int i = 0; i < swatches.Count; i++)
        {
            if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Add(swatches[i], i % columns, i / columns);
        }
    }

    /// <summary>A tappable pill, filled with its colour when selected.</summary>
    public static View Chip(string text, bool selected, Action onTap, Color? color = null)
    {
        var c = color ?? Accent;
        var chip = new Border
        {
            Padding = new Thickness(12, 7), Margin = new Thickness(0, 0, 6, 6), StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Stroke = selected || color is not null ? c : Colors.Gray.WithAlpha(0.5f), StrokeThickness = 1,
            BackgroundColor = selected ? c : Colors.Transparent,
            Content = new Label { Text = text, FontSize = 13, TextColor = selected ? TextOn(c) : null },
        };
        SemanticProperties.SetDescription(chip, selected ? text + " 선택됨" : text);
        Tappable(chip, onTap);
        return chip;
    }

    /// <summary>A round colour choice; null is the default colour.</summary>
    public static View Swatch(string? hex, bool selected, Action onTap)
    {
        var fill = ParseColor(hex);
        var swatch = new Border
        {
            WidthRequest = 36, HeightRequest = 36, StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Stroke = selected ? Accent : Colors.Gray.WithAlpha(0.4f), StrokeThickness = selected ? 3 : 1,
            BackgroundColor = fill ?? Colors.Transparent,
            Content = new Label
            {
                Text = selected ? "✓" : fill is null ? "기본" : "", FontSize = selected ? 15 : 10, FontAttributes = FontAttributes.Bold,
                TextColor = fill is null ? null : TextOn(fill), HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center,
            },
        };
        SemanticProperties.SetDescription(swatch, (hex ?? "기본 색") + (selected ? " 선택됨" : ""));
        Tappable(swatch, onTap);
        return swatch;
    }

    /// <summary>The last cell of a colour grid: type a colour of one's own.</summary>
    public static View CustomSwatch(Action onTap)
    {
        var swatch = new Border
        {
            WidthRequest = 36, HeightRequest = 36, StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Stroke = Colors.Gray.WithAlpha(0.4f), StrokeThickness = 1, BackgroundColor = Colors.Transparent,
            Content = new Label { Text = "＋", FontSize = 17, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center },
        };
        SemanticProperties.SetDescription(swatch, "색 직접 입력");
        Tappable(swatch, onTap);
        return swatch;
    }

    private static void Tappable(View view, Action onTap)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await Guard(() => { onTap(); return Task.CompletedTask; });
        view.GestureRecognizers.Add(tap);
    }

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

    /// <summary>
    /// The user's own sync. When the round stops with a question (a mass deletion, another database), the question is shown and the
    /// round runs again only if the user agrees. Returns null when nothing ran to the end.
    /// </summary>
    public static async Task<DeskCal.Sync.GitSyncReport?> SyncByUser(Page page)
    {
        var sync = AppHost.Sync;
        var report = await sync.RunAsync(MobileCal.Services.Sync.SyncTrigger.User);
        if (report is null && sync.Status is { NeedsConfirm: true, LastError: { } question }
            && await page.DisplayAlertAsync("동기화 확인", question, "계속", "취소"))
            report = await sync.RunConfirmedAsync();
        return report;
    }

    public static Task Toast(string message) =>
        MainThread.InvokeOnMainThreadAsync(() => Android.Widget.Toast.MakeText(AppHost.Context, message, Android.Widget.ToastLength.Short)!.Show());
}
