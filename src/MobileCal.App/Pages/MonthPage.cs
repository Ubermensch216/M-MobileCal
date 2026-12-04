using MobileCal.App.Controls;
using MobileCal.Services;
using MobileCal.Services.Sync;

namespace MobileCal.App.Pages;

/// <summary>The month: swipe or ‹ › to change month, tap a day for its detail, pull down to sync.</summary>
public sealed class MonthPage : ContentPage
{
    private readonly MonthDrawable _drawable = new();
    private readonly GraphicsView _grid;
    private readonly Label _title = new() { FontSize = 20, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
    private readonly Grid _weekdays = new() { ColumnSpacing = 0, Padding = new Thickness(0, 4) };
    private readonly Label _syncLine = new() { FontSize = 11, Opacity = 0.6, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 6) };
    private readonly RefreshView _refresh;
    private readonly Button _today = new() { Text = "오늘", FontSize = 13, Padding = new Thickness(12, 0), HeightRequest = 34 * Prefs.TextScale, CornerRadius = (int)(17 * Prefs.TextScale), BackgroundColor = Ui.Accent, TextColor = Colors.White };
    private int _year, _month;
    private bool _manualSyncing;
    private bool _suppressRefreshEvent;

    public MonthPage()
    {
        Title = "M-Cal";
        var today = AppHost.App.Today;
        (_year, _month) = (today.Year, today.Month);

        _grid = new GraphicsView { Drawable = _drawable, HorizontalOptions = LayoutOptions.Fill };
        var tapDay = new TapGestureRecognizer();
        tapDay.Tapped += OnTap;
        _grid.GestureRecognizers.Add(tapDay);
        var swipeLeft = new SwipeGestureRecognizer { Direction = SwipeDirection.Left };
        swipeLeft.Swiped += (_, _) => Move(1);
        var swipeRight = new SwipeGestureRecognizer { Direction = SwipeDirection.Right };
        swipeRight.Swiped += (_, _) => Move(-1);
        _grid.GestureRecognizers.Add(swipeLeft);
        _grid.GestureRecognizers.Add(swipeRight);
        _grid.SizeChanged += (_, _) => Render();

        var prev = NavButton("‹", () => Move(-1));
        var next = NavButton("›", () => Move(1));
        _today.Clicked += (_, _) => { var t = AppHost.App.Today; (_year, _month) = (t.Year, t.Month); Render(); };
        var header = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)], Padding = new Thickness(12, 8), ColumnSpacing = 4 };
        header.Add(prev, 0); header.Add(_title, 1); header.Add(_today, 2); header.Add(next, 3);
        _title.HorizontalOptions = LayoutOptions.Center;

        _refresh = new RefreshView
        {
            Content = new ScrollView { Content = new VerticalStackLayout { Children = { _weekdays, _grid, _syncLine } } },
        };
        _refresh.Refreshing += async (_, _) =>
        {
            if (_suppressRefreshEvent) return;
            await Ui.Guard(() => RunManualSyncAsync(fromRefreshView: true));
        };

        var root = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        root.Add(header, 0, 0);
        root.Add(_refresh, 0, 1);
        Content = root;

        // icons (Resources/Images); the text stays as the accessibility label
        ToolbarItems.Add(new ToolbarItem("검색", "ic_search.png", async () => await Navigation.PushAsync(new SearchPage())));
        ToolbarItems.Add(new ToolbarItem("동기화", "ic_sync.png", async () => await Ui.Guard(() => RunManualSyncAsync(fromRefreshView: false))));
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        AppHost.App.CalendarChanged += OnChanged;
        AppHost.Sync.StatusChanged += OnChanged;
        Render();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        AppHost.App.CalendarChanged -= OnChanged;
        AppHost.Sync.StatusChanged -= OnChanged;
    }

    private void OnChanged() => MainThread.BeginInvokeOnMainThread(Render);

    private async Task RunManualSyncAsync(bool fromRefreshView)
    {
        if (_manualSyncing)
        {
            if (fromRefreshView) _refresh.IsRefreshing = false;
            return;
        }
        if (!AppHost.Sync.Config.IsConfigured)
        {
            _refresh.IsRefreshing = false;
            Render();
            await Ui.Toast("동기화가 설정되지 않았습니다 (더보기 → 설정).");
            return;
        }
        _manualSyncing = true;
        try
        {
            if (!fromRefreshView)
            {
                _suppressRefreshEvent = true;
                try { _refresh.IsRefreshing = true; }
                finally { _suppressRefreshEvent = false; }
            }
            _syncLine.Text = "동기화하는 중…";
            var report = await AppHost.Sync.RunAsync(SyncTrigger.User);
            Render();
            if (AppHost.Sync.Status.LastError is { } err) await Ui.Toast(err);
            else if (report is not null) await Ui.Toast(report.Summary());
        }
        finally
        {
            _manualSyncing = false;
            _refresh.IsRefreshing = false;
        }
    }

    private void Move(int months)
    {
        var d = new DateOnly(_year, _month, 1).AddMonths(months);
        (_year, _month) = (d.Year, d.Month);
        _drawable.Selected = null;
        Render();
    }

    private void Render()
    {
        var app = AppHost.App;
        var first = Prefs.FirstDay;
        var month = CalendarMonth.Build(app, _year, _month, first);
        _title.Text = $"{_year}년 {_month}월";
        // as on the desktop: "오늘" is off (and faded) while today's month is already shown
        _today.IsEnabled = (app.Today.Year, app.Today.Month) != (_year, _month);
        _today.Opacity = _today.IsEnabled ? 1 : 0.35;
        _drawable.Month = month;
        _drawable.Dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        _drawable.TextScale = Prefs.TextScale;
        double height = Height > 0 ? Height : 700;
        double chrome = 190 + 80 * (Prefs.TextScale - 1);          // header, weekday names and sync line grow with the text
        _drawable.RowHeight = (float)Math.Max(84, (height - chrome) / month.Rows);
        _grid.HeightRequest = _drawable.RowHeight * month.Rows + 1;

        _weekdays.Children.Clear();
        _weekdays.ColumnDefinitions.Clear();
        for (int i = 0; i < 7; i++)
        {
            _weekdays.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var day = (DayOfWeek)(((int)first + i) % 7);
            _weekdays.Add(new Label
            {
                Text = Texts.Weekday(day), FontSize = 12, HorizontalTextAlignment = TextAlignment.Center,
                TextColor = day == DayOfWeek.Sunday ? Ui.Red : day == DayOfWeek.Saturday ? Ui.Blue : null,
            }, i);
        }

        var s = AppHost.Sync.Status;
        _syncLine.Text = !AppHost.Sync.Config.IsConfigured ? "동기화가 설정되지 않았습니다 (더보기 → 설정)"
            : s.Running ? "동기화하는 중…"
            : s.LastError is { } err ? "동기화 실패: " + err
            : s.LastSuccessLocal is { } t ? $"마지막 동기화: {Texts.Ago(t, DateTime.Now)} · {s.LastResult}" : s.LastResult;
        _grid.Invalidate();
    }

    private async void OnTap(object? sender, TappedEventArgs e)
    {
        if (e.GetPosition(_grid) is not { } p || _drawable.HitTest(new PointF((float)p.X, (float)p.Y), (float)_grid.Width) is not { } date) return;
        _drawable.Selected = date;
        _grid.Invalidate();
        await Navigation.PushAsync(new DayPage(date));
    }

    private static Button NavButton(string text, Action onClick)
    {
        var b = new Button { Text = text, FontSize = 22, WidthRequest = 44, HeightRequest = 40, Padding = 0, BackgroundColor = Colors.Transparent, TextColor = Ui.Accent };
        b.Clicked += (_, _) => onClick();
        return b;
    }
}
