using DeskCal.Core;
using Microsoft.Maui.Controls.Shapes;
using MobileCal.App.Controls;
using MobileCal.Services;
using MobileCal.Services.Sync;

namespace MobileCal.App.Pages;

/// <summary>
/// Full-screen month calendar with horizontal swipe (right = previous month, left = next month),
/// 50:50 split view when a date is tapped (top: full month, bottom: selected day's events &amp; to-dos;
/// swipe left/right on the day panel for next/previous day, swipe down to close back to the full month),
/// left slide-out drawer for topic filtering and bottom navigation menus, and transient system message overlay.
/// </summary>
public sealed class MonthPage : ContentPage
{
    private static readonly int[] ItemReminderPresets = [0, 1440, 2880, 4320, 10080];
    private const double DrawerWidth = 300;
    private const int MinPickerYear = 1950;
    private const int MaxPickerYear = 2100;
    private const double SheetSlideOffset = 340;

    private readonly MonthDrawable _drawable = new();
    private readonly GraphicsView _grid;
    private readonly Grid _gridContainer;
    private readonly Grid _bodyGrid;
    private readonly Grid _weekdays = new() { ColumnSpacing = 0, Padding = new Thickness(0, 4) };

    // Top bar
    private readonly Label _title = new() { FontSize = 20, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center };
    private readonly Label _filterSubtitle = new() { FontSize = 11, Opacity = 0.6, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly View _todayBtn;
    private readonly Button _collapseSplitBtn;

    // Split view bottom panel
    private readonly SwipeContainer _splitSheet;
    private readonly Grid _splitBottomPanel;
    private readonly ScrollView _dayScroll;
    private readonly Label _dayHeaderTitle = new() { FontSize = 16, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
    private readonly Label _dayHeaderSub = new() { FontSize = 12, Opacity = 0.6, VerticalOptions = LayoutOptions.Center };
    private readonly VerticalStackLayout _dayList = new() { Padding = new Thickness(0, 0, 0, 12) };
    private readonly Entry _newItem = new() { Placeholder = "할 일 추가", ReturnType = ReturnType.Done, FontSize = 14 };
    private readonly Border _fab;

    // Transient system message overlay
    private readonly Border _banner;
    private readonly Label _bannerLabel = new() { TextColor = Colors.White, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.WordWrap };
    private CancellationTokenSource? _bannerCts;

    // Left drawer
    private readonly BoxView _scrim;
    private readonly Grid _drawerPanel;
    private readonly VerticalStackLayout _drawerTopics = new() { Spacing = 2 };
    private readonly Border _showAllBtn;
    private bool _drawerOpen;

    // Year/Month bottom sheet
    private readonly BoxView _ymScrim;
    private readonly Border _ymSheet;
    private readonly WheelPicker _yearWheel;
    private readonly WheelPicker _monthWheel;
    private bool _ymOpen;

    // State
    private int _year, _month;
    private DateOnly? _selectedDay;
    private CalendarMonth? _currentMonth;
    private bool _manualSyncing;
    private string? _lastBannerSyncKey;

    // Horizontal pan & split-sheet swipe state
    private double _panTotalX, _panTotalY;
    private bool _isHorizontalPan;
    private bool _animatingMonth;
    private bool _animatingSplit;

    public MonthPage()
    {
        Title = "M-Cal";
        Shell.SetNavBarIsVisible(this, false);
        Shell.SetTabBarIsVisible(this, false);

        var today = AppHost.App.Today;
        (_year, _month) = (today.Year, today.Month);

        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        Color surface = dark ? Color.FromArgb("#121212") : Colors.White;
        Color cardBg = dark ? Color.FromArgb("#1F2937") : Color.FromArgb("#F3F4F6");
        Color dividerColor = dark ? Color.FromArgb("#374151") : Color.FromArgb("#E5E7EB");
        BackgroundColor = surface;

        // ---- Top bar ----
        var menuBtn = IconButton("☰", 22, () => _ = SetDrawerOpenAsync(true), "메뉴 열기");
        var todayLabel = new Label
        {
            Text = "오늘", FontSize = 13,
            TextColor = dark ? Color.FromArgb("#E5E7EB") : Color.FromArgb("#111827"),
            Padding = new Thickness(6, 8),
            VerticalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.Center,
            IsVisible = false,
        };
        SemanticProperties.SetDescription(todayLabel, "오늘로 이동");
        var todayTap = new TapGestureRecognizer();
        todayTap.Tapped += (_, _) => JumpToToday();
        todayLabel.GestureRecognizers.Add(todayTap);
        _todayBtn = todayLabel;

        _collapseSplitBtn = IconButton("⊞", 18, CloseSplitView, "월 전체 보기");
        _collapseSplitBtn.IsVisible = false;

        var syncBtn = ImageIconButton("ic_sync.png", "동기화", async () => await Ui.Guard(RunManualSyncAsync));
        var searchBtn = ImageIconButton("ic_search.png", "검색", async () => await Navigation.PushAsync(new SearchPage()));

        var titleStack = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center };
        titleStack.Add(_title);
        titleStack.Add(_filterSubtitle);
        var titleTap = new TapGestureRecognizer();
        titleTap.Tapped += async (_, _) => await Ui.Guard(() => SetYearMonthSheetOpenAsync(true));
        titleStack.GestureRecognizers.Add(titleTap);

        var leftActions = new HorizontalStackLayout
        {
            Spacing = 2, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Start,
            Children = { menuBtn, _todayBtn },
        };

        var rightActions = new HorizontalStackLayout
        {
            Spacing = 2, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.End,
            Children = { _collapseSplitBtn, syncBtn, searchBtn },
        };

        var topBar = new Grid
        {
            Padding = new Thickness(6, 6, 6, 2),
            MinimumHeightRequest = 48,
        };
        topBar.Add(leftActions);
        topBar.Add(titleStack);
        topBar.Add(rightActions);

        // ---- Calendar grid + gestures ----
        _grid = new GraphicsView { Drawable = _drawable, HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
        var tapDay = new TapGestureRecognizer();
        tapDay.Tapped += OnGridTapped;
        _grid.GestureRecognizers.Add(tapDay);

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnGridPanUpdated;
        _grid.GestureRecognizers.Add(pan);
        _grid.SizeChanged += (_, _) => _grid.Invalidate();

        _gridContainer = new Grid { IsClippedToBounds = true };
        _gridContainer.Add(_grid);

        // ---- Split view divider handle ----
        var handlePill = new Border
        {
            WidthRequest = 40, HeightRequest = 4, StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 2 },
            BackgroundColor = Colors.Gray.WithAlpha(0.45f),
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 7),
        };
        var dividerGrid = new Grid
        {
            RowDefinitions = [new(1), new(GridLength.Auto)],
        };
        dividerGrid.Add(new BoxView { HeightRequest = 1, Color = dividerColor }, 0, 0);
        dividerGrid.Add(handlePill, 0, 1);
        var handleTap = new TapGestureRecognizer();
        handleTap.Tapped += (_, _) => CloseSplitView();
        dividerGrid.GestureRecognizers.Add(handleTap);

        // ---- Split view bottom panel (selected day events & to-dos) ----
        var addEventBtn = new Button
        {
            Text = "+ 일정", FontSize = 13, Padding = new Thickness(10, 0),
            HeightRequest = 30 * Prefs.TextScale, CornerRadius = (int)(15 * Prefs.TextScale),
            BackgroundColor = Ui.Accent.WithAlpha(0.14f), TextColor = Ui.Accent,
            VerticalOptions = LayoutOptions.Center,
        };
        addEventBtn.Clicked += async (_, _) =>
        {
            if (_selectedDay is { } d) await Navigation.PushAsync(new EventEditorPage(null, d));
        };

        var dayHeaderLeft = new HorizontalStackLayout
        {
            Spacing = 8, VerticalOptions = LayoutOptions.Center,
            Children = { _dayHeaderTitle, _dayHeaderSub },
        };
        var dayHeader = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Padding = new Thickness(16, 4, 12, 6),
        };
        dayHeader.Add(dayHeaderLeft, 0);
        dayHeader.Add(addEventBtn, 1);

        _newItem.Completed += async (_, _) => await Ui.Guard(AddItemAsync);
        var addTodoBtn = new Button
        {
            Text = "추가", FontSize = 13, BackgroundColor = Ui.Accent, TextColor = Colors.White,
            CornerRadius = 8, Padding = new Thickness(12, 0), HeightRequest = 36 * Prefs.TextScale,
        };
        addTodoBtn.Clicked += async (_, _) => await Ui.Guard(AddItemAsync);
        var addTodoBar = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            ColumnSpacing = 8, Padding = new Thickness(12, 4, 12, 8),
        };
        addTodoBar.Add(_newItem, 0);
        addTodoBar.Add(addTodoBtn, 1);

        _dayScroll = new ScrollView { Content = _dayList };
        _splitBottomPanel = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
        };
        _splitBottomPanel.Add(dayHeader, 0, 0);
        _splitBottomPanel.Add(_dayScroll, 0, 1);
        _splitBottomPanel.Add(addTodoBar, 0, 2);

        _splitSheet = new SwipeContainer
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            BackgroundColor = surface,
            IsClippedToBounds = true,
            IsVisible = false,
            ScrollableChild = _dayScroll,
            InputChild = _newItem,
            CanStartGesture = () => _selectedDay is not null && !_animatingSplit && !_animatingMonth && !_drawerOpen && !_ymOpen,
        };
        _splitSheet.Add(dividerGrid, 0, 0);
        _splitSheet.Add(_splitBottomPanel, 0, 1);
        _splitSheet.SwipeMoved += OnSplitSwipeMoved;
        _splitSheet.SwipeEnded += OnSplitSwipeEnded;

        // ---- Body grid (switches between full month and 50:50 split) ----
        _bodyGrid = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(0)],
            IsClippedToBounds = true,
        };
        _bodyGrid.Add(_weekdays, 0, 0);
        _bodyGrid.Add(_gridContainer, 0, 1);
        _bodyGrid.Add(_splitSheet, 0, 2);

        // ---- Floating "+" button for quick new event ----
        _fab = new Border
        {
            WidthRequest = 52, HeightRequest = 52,
            StrokeShape = new RoundRectangle { CornerRadius = 26 },
            StrokeThickness = 0,
            BackgroundColor = Ui.Accent,
            HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 16, 18),
            Shadow = new Shadow { Brush = Brush.Black, Offset = new Point(0, 3), Radius = 6, Opacity = 0.25f },
            Content = new Label { Text = "＋", FontSize = 24, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center },
        };
        SemanticProperties.SetDescription(_fab, "새 일정 추가");
        var fabTap = new TapGestureRecognizer();
        fabTap.Tapped += async (_, _) => await Navigation.PushAsync(new EventEditorPage(null, _selectedDay ?? AppHost.App.Today));
        _fab.GestureRecognizers.Add(fabTap);

        // ---- Main layer ----
        var mainLayer = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        mainLayer.Add(topBar, 0, 0);
        mainLayer.Add(_bodyGrid, 0, 1);
        mainLayer.Add(_fab, 0, 1);

        // ---- Transient system message overlay ----
        _banner = new Border
        {
            BackgroundColor = Color.FromArgb("#E61F2937"),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Padding = new Thickness(16, 10),
            Margin = new Thickness(24, 0, 24, 24),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            IsVisible = false,
            Opacity = 0,
            InputTransparent = true,
            Content = _bannerLabel,
        };

        // ---- Left drawer + scrim ----
        _scrim = new BoxView
        {
            Color = Colors.Black.WithAlpha(0.45f),
            IsVisible = false,
            Opacity = 0,
        };
        var scrimTap = new TapGestureRecognizer();
        scrimTap.Tapped += (_, _) => _ = SetDrawerOpenAsync(false);
        _scrim.GestureRecognizers.Add(scrimTap);

        // Drawer header
        var settingsBtn = IconButton("⚙", 20, async () =>
        {
            await SetDrawerOpenAsync(false);
            await Navigation.PushAsync(new SettingsPage());
        }, "설정");
        var drawerHeader = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Padding = new Thickness(18, 16, 8, 10),
        };
        drawerHeader.Add(new Label { Text = "M-Cal", FontSize = 20, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center }, 0);
        drawerHeader.Add(settingsBtn, 1);

        _showAllBtn = new Border
        {
            BackgroundColor = cardBg,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            StrokeThickness = 0,
            Padding = new Thickness(14, 12),
            Margin = new Thickness(14, 4, 14, 10),
            Content = new HorizontalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new Label { Text = "📅", FontSize = 16, VerticalOptions = LayoutOptions.Center },
                    new Label { Text = "전체 일정 보기", FontSize = 15, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center },
                },
            },
        };
        var showAllTap = new TapGestureRecognizer();
        showAllTap.Tapped += async (_, _) =>
        {
            ResetFilterToAll();
            await SetDrawerOpenAsync(false);
        };
        _showAllBtn.GestureRecognizers.Add(showAllTap);

        var drawerTop = new VerticalStackLayout { Spacing = 0, Children = { drawerHeader, new BoxView { HeightRequest = 0.5, Color = dividerColor }, _showAllBtn } };

        // Drawer bottom menu bar: 달력, 디데이, 메모, 시간표
        var bottomBar = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star), new(GridLength.Star), new(GridLength.Star)],
            Padding = new Thickness(4, 8, 4, 10),
        };
        bottomBar.Add(DrawerMenuButton("📅", "달력", () => SetDrawerOpenAsync(false)), 0);
        bottomBar.Add(DrawerMenuButton("🎂", "디데이", () => NavigateFromDrawer(() => new CountdownsPage())), 1);
        bottomBar.Add(DrawerMenuButton("📝", "메모", () => NavigateFromDrawer(() => new NotesPage())), 2);
        bottomBar.Add(DrawerMenuButton("🕒", "시간표", () => NavigateFromDrawer(() => new TimetablePage())), 3);

        var drawerBottom = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { new BoxView { HeightRequest = 0.5, Color = dividerColor }, bottomBar },
        };

        _drawerPanel = new Grid
        {
            WidthRequest = DrawerWidth,
            HorizontalOptions = LayoutOptions.Start,
            BackgroundColor = surface,
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            IsVisible = false,
            TranslationX = -DrawerWidth,
            Shadow = new Shadow { Brush = Brush.Black, Offset = new Point(4, 0), Radius = 12, Opacity = 0.25f },
        };
        _drawerPanel.Add(drawerTop, 0, 0);
        _drawerPanel.Add(new ScrollView { Content = _drawerTopics, Padding = new Thickness(0, 0, 0, 12) }, 0, 1);
        _drawerPanel.Add(drawerBottom, 0, 2);

        // ---- Year/Month bottom sheet ----
        _ymScrim = new BoxView
        {
            Color = Colors.Black.WithAlpha(0.45f),
            IsVisible = false,
            Opacity = 0,
        };
        var ymScrimTap = new TapGestureRecognizer();
        ymScrimTap.Tapped += (_, _) => _ = SetYearMonthSheetOpenAsync(false);
        _ymScrim.GestureRecognizers.Add(ymScrimTap);

        var years = Enumerable.Range(MinPickerYear, MaxPickerYear - MinPickerYear + 1).Select(y => y.ToString()).ToList();
        var months = Enumerable.Range(1, 12).Select(m => $"{m}월").ToList();
        _yearWheel = new WheelPicker(years, Math.Clamp(_year - MinPickerYear, 0, years.Count - 1), wrap: false) { Dark = dark, TextScale = Prefs.TextScale };
        _monthWheel = new WheelPicker(months, _month - 1, wrap: true) { Dark = dark, TextScale = Prefs.TextScale };

        var highlightBar = new Border
        {
            HeightRequest = 42,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = dark ? Color.FromArgb("#27272A") : Color.FromArgb("#F3F4F6"),
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Fill,
            InputTransparent = true,
        };

        var wheelsGrid = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)],
            Margin = new Thickness(8, 12, 8, 14),
        };
        wheelsGrid.Add(highlightBar, 0, 0);
        Grid.SetColumnSpan(highlightBar, 2);
        wheelsGrid.Add(_yearWheel, 0, 0);
        wheelsGrid.Add(_monthWheel, 1, 0);

        var ymCancelBtn = new Button
        {
            Text = "취소", FontSize = 15, HeightRequest = 48, CornerRadius = 12,
            BackgroundColor = dark ? Color.FromArgb("#1F2937") : Colors.White,
            TextColor = dark ? Colors.White : Color.FromArgb("#111827"),
            BorderColor = dividerColor, BorderWidth = 1,
        };
        ymCancelBtn.Clicked += (_, _) => _ = SetYearMonthSheetOpenAsync(false);

        var ymConfirmBtn = new Button
        {
            Text = "확인", FontSize = 15, FontAttributes = FontAttributes.Bold, HeightRequest = 48, CornerRadius = 12,
            BackgroundColor = dark ? Ui.Accent : Color.FromArgb("#1F2937"),
            TextColor = Colors.White,
        };
        ymConfirmBtn.Clicked += async (_, _) => await ConfirmYearMonthAsync();

        var ymButtons = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)],
            ColumnSpacing = 10,
        };
        ymButtons.Add(ymCancelBtn, 0);
        ymButtons.Add(ymConfirmBtn, 1);

        _ymSheet = new Border
        {
            BackgroundColor = surface,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(22, 22, 0, 0) },
            Padding = new Thickness(16, 12, 16, 18),
            VerticalOptions = LayoutOptions.End,
            HorizontalOptions = LayoutOptions.Fill,
            IsVisible = false,
            TranslationY = SheetSlideOffset,
            Shadow = new Shadow { Brush = Brush.Black, Offset = new Point(0, -4), Radius = 14, Opacity = 0.2f },
            Content = new VerticalStackLayout { Spacing = 6, Children = { wheelsGrid, ymButtons } },
        };

        // ---- Root overlay grid ----
        var root = new Grid();
        root.Add(mainLayer);
        root.Add(_banner);
        root.Add(_ymScrim);
        root.Add(_ymSheet);
        root.Add(_scrim);
        root.Add(_drawerPanel);
        Content = root;
    }

    /// <summary>Opens the split view directly on a specific date (used by widgets and reminder notifications).</summary>
    public void OpenDay(DateOnly day)
    {
        (_year, _month) = (day.Year, day.Month);
        SetSplitDay(day);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        MainActivity.UseDarkStatusIcons(Application.Current?.RequestedTheme != AppTheme.Dark);
        AppHost.App.CalendarChanged += OnCalendarChanged;
        AppHost.Sync.StatusChanged += OnSyncStatusChanged;
        Render();
        if (AppHost.Sync.Status.NeedsConfirm) ShowBanner(ConfirmNeededBanner, durationMs: 5000);     // automatic rounds are waiting
    }

    private const string ConfirmNeededBanner = "⚠ 동기화 확인이 필요합니다. 위쪽의 동기화 버튼을 눌러 주세요.";

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        MainActivity.UseDarkStatusIcons(false);     // the other pages have a dark navigation bar up there
        AppHost.App.CalendarChanged -= OnCalendarChanged;
        AppHost.Sync.StatusChanged -= OnSyncStatusChanged;
    }

    protected override bool OnBackButtonPressed()
    {
        if (_drawerOpen)
        {
            _ = SetDrawerOpenAsync(false);
            return true;
        }
        if (_ymOpen)
        {
            _ = SetYearMonthSheetOpenAsync(false);
            return true;
        }
        if (_selectedDay is not null)
        {
            CloseSplitView();
            return true;
        }
        return base.OnBackButtonPressed();
    }

    private void OnCalendarChanged() => MainThread.BeginInvokeOnMainThread(Render);

    private void OnSyncStatusChanged() => MainThread.BeginInvokeOnMainThread(() =>
    {
        var s = AppHost.Sync.Status;
        if (!AppHost.Sync.Config.IsConfigured) return;
        string? message = null;
        string key;
        if (s.Running)
        {
            key = "running";
            message = "동기화하는 중…";
        }
        else if (s.NeedsConfirm)
        {
            key = "confirm:" + s.LastError;
            message = ConfirmNeededBanner;
        }
        else if (s.LastError is { } err)
        {
            key = "err:" + err;
            message = "동기화 실패: " + err;
        }
        else if (s.LastSuccessLocal is { } t)
        {
            key = $"ok:{t.Ticks}:{s.LastResult}";
            if (!string.IsNullOrWhiteSpace(s.LastResult) && _lastBannerSyncKey is not null)
                message = $"동기화 완료 · {s.LastResult}";
        }
        else return;

        if (key == _lastBannerSyncKey) return;
        _lastBannerSyncKey = key;
        if (message is not null) ShowBanner(message);
    });

    // ---- Navigation & swipe ----

    private void JumpToToday()
    {
        var t = AppHost.App.Today;
        (_year, _month) = (t.Year, t.Month);
        if (_selectedDay is not null) _selectedDay = t;
        _drawable.Selected = _selectedDay;
        Render();
    }

    private async Task SetYearMonthSheetOpenAsync(bool open)
    {
        if (_ymOpen == open) return;
        _ymOpen = open;
        if (open)
        {
            _yearWheel.Dark = Application.Current?.RequestedTheme == AppTheme.Dark;
            _monthWheel.Dark = _yearWheel.Dark;
            _yearWheel.TextScale = Prefs.TextScale;
            _monthWheel.TextScale = Prefs.TextScale;
            _yearWheel.SelectedIndex = Math.Clamp(_year - MinPickerYear, 0, MaxPickerYear - MinPickerYear);
            _monthWheel.SelectedIndex = _month - 1;

            _ymScrim.IsVisible = true;
            _ymSheet.IsVisible = true;
            await Task.WhenAll(
                _ymScrim.FadeToAsync(1, 180, Easing.CubicOut),
                _ymSheet.TranslateToAsync(0, 0, 220, Easing.CubicOut));
        }
        else
        {
            await Task.WhenAll(
                _ymScrim.FadeToAsync(0, 160, Easing.CubicIn),
                _ymSheet.TranslateToAsync(0, SheetSlideOffset, 180, Easing.CubicIn));
            if (!_ymOpen)
            {
                _ymScrim.IsVisible = false;
                _ymSheet.IsVisible = false;
            }
        }
    }

    private async Task ConfirmYearMonthAsync()
    {
        int newYear = MinPickerYear + _yearWheel.SelectedIndex;
        int newMonth = _monthWheel.SelectedIndex + 1;
        (_year, _month) = (newYear, newMonth);
        if (_selectedDay is { } sel)
        {
            int day = Math.Min(sel.Day, DateTime.DaysInMonth(_year, _month));
            _selectedDay = new DateOnly(_year, _month, day);
        }
        _drawable.Selected = _selectedDay;
        Render();
        await SetYearMonthSheetOpenAsync(false);
    }

    private void Move(int months)
    {
        var d = new DateOnly(_year, _month, 1).AddMonths(months);
        (_year, _month) = (d.Year, d.Month);
        if (_selectedDay is { } sel)
        {
            int day = Math.Min(sel.Day, DateTime.DaysInMonth(_year, _month));
            _selectedDay = new DateOnly(_year, _month, day);
        }
        _drawable.Selected = _selectedDay;
        Render();
    }

    private async void OnGridPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        if (_animatingMonth || _animatingSplit || _drawerOpen || _ymOpen) return;
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _panTotalX = 0;
                _panTotalY = 0;
                _isHorizontalPan = false;
                break;

            case GestureStatus.Running:
                _panTotalX = e.TotalX;
                _panTotalY = e.TotalY;
                if (!_isHorizontalPan && Math.Abs(_panTotalX) > 12 && Math.Abs(_panTotalX) > Math.Abs(_panTotalY) * 1.2)
                    _isHorizontalPan = true;
                if (_isHorizontalPan)
                    _grid.TranslationX = Math.Clamp(_panTotalX * 0.45, -120, 120);
                break;

            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                if (_isHorizontalPan && Math.Abs(_panTotalX) > 45)
                {
                    // Finger dragged right (> 0) -> previous month (-1); finger dragged left (< 0) -> next month (+1)
                    int delta = _panTotalX > 0 ? -1 : 1;
                    _animatingMonth = true;
                    try
                    {
                        double w = _gridContainer.Width > 0 ? _gridContainer.Width : 360;
                        await _grid.TranslateToAsync(delta < 0 ? w * 0.35 : -w * 0.35, 0, 90, Easing.CubicIn);
                        Move(delta);
                        _grid.TranslationX = delta < 0 ? -w * 0.25 : w * 0.25;
                        await _grid.TranslateToAsync(0, 0, 140, Easing.CubicOut);
                    }
                    finally
                    {
                        _grid.TranslationX = 0;
                        _animatingMonth = false;
                        _isHorizontalPan = false;
                    }
                }
                else
                {
                    await _grid.TranslateToAsync(0, 0, 100, Easing.CubicOut);
                    _isHorizontalPan = false;
                }
                break;
        }
    }

    private void OnGridTapped(object? sender, TappedEventArgs e)
    {
        if (_isHorizontalPan || _animatingMonth || _animatingSplit || _drawerOpen || _ymOpen) return;
        if (e.GetPosition(_grid) is not { } p) return;
        if (_drawable.HitTest(new PointF((float)p.X, (float)p.Y), (float)_grid.Width, (float)_grid.Height) is not { } date) return;

        if (_selectedDay == date)
        {
            CloseSplitView();
            return;
        }
        if (date.Year != _year || date.Month != _month)
            (_year, _month) = (date.Year, date.Month);
        SetSplitDay(date);
    }

    private void MoveDay(int days)
    {
        if (_selectedDay is not { } current) return;
        var next = current.AddDays(days);
        (_year, _month) = (next.Year, next.Month);
        _selectedDay = next;
        _drawable.Selected = next;
        Render();
        _ = _dayScroll.ScrollToAsync(0, 0, false);
    }

    private void OnSplitSwipeMoved(SwipeAxis axis, double deltaDp)
    {
        if (_animatingSplit || _selectedDay is null) return;
        if (axis == SwipeAxis.Horizontal)
        {
            _splitBottomPanel.TranslationX = Math.Clamp(deltaDp * 0.65, -160, 160);
        }
        else if (axis == SwipeAxis.VerticalDown)
        {
            double dy = Math.Max(0, deltaDp);
            double h = _splitSheet.Height > 0 ? _splitSheet.Height : 360;
            _splitSheet.TranslationY = dy;
            _splitSheet.Opacity = Math.Clamp(1.0 - dy / Math.Max(220, h * 1.15), 0.35, 1.0);
        }
    }

    private async void OnSplitSwipeEnded(SwipeAxis axis, double deltaDp, double velocityDpPerSec, bool canceled)
    {
        if (_animatingSplit || _selectedDay is null) return;
        _animatingSplit = true;
        try
        {
            if (axis == SwipeAxis.Horizontal)
            {
                double w = _splitSheet.Width > 0 ? _splitSheet.Width : 360;
                double distThreshold = Math.Clamp(w * 0.16, 48, 84);
                bool movingSameWayOrSlow = Math.Sign(velocityDpPerSec) == Math.Sign(deltaDp) || Math.Abs(velocityDpPerSec) < 250;
                bool commit = !canceled && (
                    (Math.Abs(deltaDp) >= distThreshold && movingSameWayOrSlow)
                    || (Math.Abs(deltaDp) >= 24 && Math.Abs(velocityDpPerSec) >= 350 && Math.Sign(deltaDp) == Math.Sign(velocityDpPerSec)));
                if (commit)
                {
                    // Finger dragged right (> 0) -> previous day (-1); finger dragged left (< 0) -> next day (+1)
                    int delta = deltaDp > 0 ? -1 : 1;
                    await Task.WhenAll(
                        _splitBottomPanel.TranslateToAsync(delta < 0 ? w * 0.35 : -w * 0.35, 0, 90, Easing.CubicIn),
                        _splitBottomPanel.FadeToAsync(0.25, 90, Easing.CubicIn));
                    MoveDay(delta);
                    _splitBottomPanel.TranslationX = delta < 0 ? -w * 0.25 : w * 0.25;
                    await Task.WhenAll(
                        _splitBottomPanel.TranslateToAsync(0, 0, 140, Easing.CubicOut),
                        _splitBottomPanel.FadeToAsync(1, 140, Easing.CubicOut));
                }
                else
                {
                    await _splitBottomPanel.TranslateToAsync(0, 0, 120, Easing.CubicOut);
                }
            }
            else if (axis == SwipeAxis.VerticalDown)
            {
                double h = _splitSheet.Height > 0 ? _splitSheet.Height : 360;
                double distThreshold = Math.Clamp(h * 0.22, 64, 110);
                bool commit = !canceled && (
                    (deltaDp >= distThreshold && velocityDpPerSec >= -250)
                    || (deltaDp >= 28 && velocityDpPerSec >= 400));
                if (commit)
                {
                    await Task.WhenAll(
                        _splitSheet.TranslateToAsync(0, h, 140, Easing.CubicIn),
                        _splitSheet.FadeToAsync(0, 130, Easing.CubicIn));
                    CloseSplitView();
                }
                else
                {
                    await Task.WhenAll(
                        _splitSheet.TranslateToAsync(0, 0, 140, Easing.CubicOut),
                        _splitSheet.FadeToAsync(1, 140, Easing.CubicOut));
                }
            }
        }
        finally
        {
            _splitBottomPanel.TranslationX = 0;
            _splitBottomPanel.Opacity = 1;
            _splitSheet.TranslationY = 0;
            _splitSheet.Opacity = 1;
            _animatingSplit = false;
        }
    }

    private void SetSplitDay(DateOnly date)
    {
        bool changed = _selectedDay != date;
        _selectedDay = date;
        _drawable.Compact = true;
        _drawable.Selected = date;
        _splitSheet.TranslationY = 0;
        _splitSheet.Opacity = 1;
        _splitBottomPanel.TranslationX = 0;
        _splitBottomPanel.Opacity = 1;
        _splitSheet.IsVisible = true;
        _collapseSplitBtn.IsVisible = true;
        _fab.IsVisible = false;
        _bodyGrid.RowDefinitions[1].Height = GridLength.Star;
        _bodyGrid.RowDefinitions[2].Height = GridLength.Star;
        Render();
        if (changed) _ = _dayScroll.ScrollToAsync(0, 0, false);
    }

    private void CloseSplitView()
    {
        _newItem.Unfocus();
        _selectedDay = null;
        _drawable.Compact = false;
        _drawable.Selected = null;
        _splitSheet.TranslationY = 0;
        _splitSheet.Opacity = 1;
        _splitBottomPanel.TranslationX = 0;
        _splitBottomPanel.Opacity = 1;
        _splitSheet.IsVisible = false;
        _collapseSplitBtn.IsVisible = false;
        _fab.IsVisible = true;
        _bodyGrid.RowDefinitions[1].Height = GridLength.Star;
        _bodyGrid.RowDefinitions[2].Height = new GridLength(0);
        Render();
    }

    // ---- Sync & transient banner ----

    private async Task RunManualSyncAsync()
    {
        if (_manualSyncing) return;
        if (!AppHost.Sync.Config.IsConfigured)
        {
            ShowBanner("동기화가 설정되지 않았습니다 (메뉴 → ⚙ 설정)");
            return;
        }
        _manualSyncing = true;
        try
        {
            ShowBanner("동기화하는 중…", durationMs: 5000);
            var report = await Ui.SyncByUser(this);
            Render();
            if (AppHost.Sync.Status.NeedsConfirm) ShowBanner("동기화를 보류했습니다. 아무것도 바꾸지 않았습니다.", durationMs: 3500);
            else if (AppHost.Sync.Status.LastError is { } err) ShowBanner("동기화 실패: " + err, durationMs: 3500);
            else if (report is not null) ShowBanner(report.Summary(), durationMs: 2800);
        }
        finally
        {
            _manualSyncing = false;
        }
    }

    private void ShowBanner(string message, int durationMs = 2800)
    {
        _bannerCts?.Cancel();
        var cts = new CancellationTokenSource();
        _bannerCts = cts;
        _ = ShowBannerAsync(message, durationMs, cts.Token);
    }

    private async Task ShowBannerAsync(string message, int durationMs, CancellationToken ct)
    {
        try
        {
            _bannerLabel.Text = message;
            _banner.IsVisible = true;
            await _banner.FadeToAsync(1, 160, Easing.CubicOut);
            await Task.Delay(durationMs, ct);
            await _banner.FadeToAsync(0, 240, Easing.CubicIn);
            if (!ct.IsCancellationRequested) _banner.IsVisible = false;
        }
        catch (TaskCanceledException) { }
    }

    // ---- Filter logic ----

    private CalendarFilter BuildFilter(out string subtitle)
    {
        var tags = AppHost.App.Tags.List().Where(t => !t.Archived).ToList();
        var hidden = Prefs.HiddenTopicIds;
        bool includeUntagged = Prefs.FilterIncludeUntagged;
        bool includeTodos = Prefs.FilterIncludeTodos;
        bool showHolidays = Prefs.FilterShowHolidays;

        var selectedTags = tags.Where(t => !hidden.Contains(t.Id)).ToList();
        bool allTagsSelected = selectedTags.Count == tags.Count;
        bool showAll = allTagsSelected && includeUntagged && includeTodos && showHolidays;

        if (showAll)
        {
            subtitle = "전체 일정";
            return CalendarFilter.All;
        }

        var parts = new List<string>();
        if (includeUntagged) parts.Add("기본");
        foreach (var t in selectedTags) parts.Add("#" + t.Name);
        if (includeTodos && parts.Count == 0) parts.Add("할 일");
        subtitle = parts.Count switch
        {
            0 => "선택된 주제 없음",
            1 => parts[0],
            _ => $"{parts[0]} 외 {parts.Count - 1}개",
        };

        return new CalendarFilter(
            ShowAll: false,
            TopicIds: selectedTags.Select(t => t.Id).ToHashSet(StringComparer.Ordinal),
            IncludeUntagged: includeUntagged,
            IncludeTodos: includeTodos,
            ShowHolidays: showHolidays);
    }

    private void ResetFilterToAll()
    {
        Prefs.HiddenTopicIds = [];
        Prefs.FilterIncludeUntagged = true;
        Prefs.FilterIncludeTodos = true;
        Prefs.FilterShowHolidays = true;
        Render();
    }

    // ---- Rendering ----

    private void Render()
    {
        var app = AppHost.App;
        var first = Prefs.FirstDay;
        var filter = BuildFilter(out string subtitle);
        var month = CalendarMonth.Build(app, _year, _month, first, filter);
        _currentMonth = month;

        _title.Text = $"{_year}. {_month:00}. ▾";
        _filterSubtitle.Text = subtitle;

        bool onToday = (app.Today.Year, app.Today.Month) == (_year, _month) && (_selectedDay is null || _selectedDay == app.Today);
        _todayBtn.IsVisible = !onToday;

        _drawable.Month = month;
        _drawable.Dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        _drawable.TextScale = Prefs.TextScale;
        _drawable.Compact = _selectedDay is not null;
        _drawable.Selected = _selectedDay;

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

        _grid.Invalidate();
        if (_selectedDay is { } selected) RenderSelectedDay(selected, filter);
        if (_drawerOpen) RenderDrawerTopics();
    }

    private void RenderSelectedDay(DateOnly day, CalendarFilter filter)
    {
        var app = AppHost.App;
        var cell = _currentMonth?.Find(day) ?? CalendarMonth.BuildRange(app, day, day, filter: filter)[0];

        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        _dayHeaderTitle.Text = $"{day.Month}. {day.Day}. {Texts.Weekday(day.DayOfWeek)}";
        _dayHeaderTitle.TextColor = cell.IsRedDay ? Ui.Red
            : day.DayOfWeek == DayOfWeek.Saturday ? Ui.Blue
            : dark ? Color.FromArgb("#E5E7EB") : Color.FromArgb("#111827");
        var subParts = new List<string>();
        if (cell.Info.Lunar is { } l) subParts.Add($"음력 {(l.IsLeapMonth ? "윤" : "")}{l.Month}. {l.Day}.");
        _dayHeaderSub.Text = string.Join(" · ", subParts);

        _dayList.Children.Clear();

        if (filter.ShowHolidays)
        {
            foreach (var h in cell.Info.Holidays)
                _dayList.Add(new Label { Text = h.Name, FontSize = 13, TextColor = h.IsDayOff ? Ui.Red : Ui.Orange, Margin = new Thickness(16, 2) });
            if (cell.Info.Term is { } term)
                _dayList.Add(new Label { Text = $"{term.Name} {term.Kst:HH:mm}", FontSize = 13, TextColor = Ui.Green, Margin = new Thickness(16, 2) });
        }

        var items = cell.Items.Where(i => !i.IsJournal).ToList();
        var journals = cell.Items.Where(i => i.IsJournal).ToList();

        if (cell.Events.Count == 0 && items.Count == 0 && journals.Count == 0)
        {
            var emptyRow = new HorizontalStackLayout
            {
                Spacing = 10, Margin = new Thickness(16, 12),
                Children =
                {
                    new BoxView { WidthRequest = 3, HeightRequest = 20, Color = Colors.Gray.WithAlpha(0.35f), VerticalOptions = LayoutOptions.Center },
                    new Label { Text = "일정이 없습니다.", FontSize = 14, Opacity = 0.55, VerticalOptions = LayoutOptions.Center },
                },
            };
            _dayList.Add(emptyRow);
            return;
        }

        if (cell.Events.Count > 0)
        {
            foreach (var occ in cell.Events)
            {
                var e = occ.Event;
                string when = occ.IsAllDay ? "종일" : Texts.Time(occ.StartTime!.Value) + (occ.EndTime is { } end ? "–" + Texts.Time(end) : "");
                if (occ.IsMultiDay) when += $" ({Texts.DateWithWeekday(occ.Date)}~{Texts.DateWithWeekday(occ.EndDate)})";
                var rule = RecurrenceRule.From(e);
                if (rule.IsRepeating) when += " · ↻ " + Texts.Repeat(rule);
                if (app.Reminders.GetByOwner(ReminderOwner.Event, e.Id).Count > 0) when += " · 🔔";
                var topics = cell.TopicsOf(e);
                if (topics.Count > 0) when += " · " + string.Join(" ", topics.Select(t => "#" + t.Name));
                _dayList.Add(Ui.Row(e.Title, when, () => Navigation.PushAsync(new EventEditorPage(e.Id, occ.Date)),
                    Ui.ParseColor(cell.ColorOf(e)) ?? Ui.Accent, strike: e.Done));
                _dayList.Add(Ui.Separator());
            }
        }

        if (items.Count > 0)
        {
            _dayList.Add(new Label { Text = "할 일", FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Ui.Accent, Margin = new Thickness(16, 10, 16, 2) });
            foreach (var it in items)
            {
                var check = new CheckBox { IsChecked = it.Done, Color = Ui.Accent, VerticalOptions = LayoutOptions.Center };
                check.CheckedChanged += (_, ev) => { app.Items.SetDone(it.Id, ev.Value); AppHost.Edited(); };
                var marks = new List<string>();
                if (it.SeriesId is not null) marks.Add("↻ 반복");
                if (app.Reminders.GetByOwner(ReminderOwner.Item, it.Id) is { Count: > 0 } rs)
                    marks.Add("🔔 " + string.Join(", ", rs.Select(r => Texts.ReminderOffset(r.OffsetMinutes, true) + " " + (r.CustomTime ?? "09:00"))));
                _dayList.Add(Ui.Row(it.Content, marks.Count > 0 ? string.Join(" · ", marks) : null, () => ItemMenuAsync(it), strike: it.Done, leading: check,
                    titleColor: Ui.ParseColor(it.TextColor)));
                _dayList.Add(Ui.Separator());
            }
        }

        if (journals.Count > 0)
        {
            _dayList.Add(new Label { Text = "기록", FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Ui.Accent, Margin = new Thickness(16, 10, 16, 2) });
            foreach (var j in journals)
                _dayList.Add(Ui.Row(j.Content, j.Rating is { } r ? new string('★', r) : null, null));
        }
    }

    private Task AddItemAsync()
    {
        if (_selectedDay is not { } day) return Task.CompletedTask;
        string text = _newItem.Text?.Trim() ?? "";
        if (text.Length == 0) return Task.CompletedTask;
        AppHost.App.Items.Add(CalendarMonth.Day(day), text);
        _newItem.Text = "";
        AppHost.Edited();
        return Task.CompletedTask;
    }

    private async Task ItemMenuAsync(Item it)
    {
        if (_selectedDay is not { } day) return;
        var app = AppHost.App;
        string? choice = await DisplayActionSheetAsync(it.Content, "닫기", "삭제", "내용 고치기", "글자 색", "반복", "알림", "다른 날로 옮기기");
        switch (choice)
        {
            case "내용 고치기":
                var text = await DisplayPromptAsync("할 일", null, "저장", "취소", initialValue: it.Content, maxLength: 500);
                if (!string.IsNullOrWhiteSpace(text) && text != it.Content) { app.Items.UpdateContent(it.Id, text.Trim()); AppHost.Edited(); }
                break;
            case "글자 색":
                var color = await DisplayActionSheetAsync("글자 색", "취소", null, Ui.Palette.Select(p => p.Name).ToArray());
                if (Ui.Palette.FirstOrDefault(p => p.Name == color) is { Name: not null } pick) { app.Items.SetTextColor(it.Id, pick.Hex); AppHost.Edited(); }
                break;
            case "반복":
                var kinds = Texts.RepeatKinds.Select(k => k.Name).ToArray();
                var rep = await DisplayActionSheetAsync("반복", "취소", null, kinds);
                if (Texts.RepeatKinds.FirstOrDefault(k => k.Name == rep) is { Name: not null } kind)
                {
                    if (kind.Kind == RepeatKind.None) app.ItemSeries.ClearRepeat(it.Id);
                    else app.ItemSeries.SetRepeat(it.Id, new RecurrenceRule { Kind = kind.Kind }, app.Today);
                    AppHost.Edited();
                }
                break;
            case "알림":
                await ItemRemindersAsync(it);
                break;
            case "다른 날로 옮기기":
                var picked = await DatePickerPage.PickAsync(Navigation, day, "옮길 날짜");
                if (picked is { } d && d != day) { app.Items.Move(it.Id, CalendarMonth.Day(d)); AppHost.Edited(); }
                break;
            case "삭제":
                app.Items.SoftDelete(it.Id);
                AppHost.Edited();
                if (await DisplayAlertAsync("삭제했습니다", it.Content, "되돌리기", "확인"))
                {
                    app.Items.Undelete(it.Id);
                    AppHost.Edited();
                }
                break;
        }
    }

    private async Task ItemRemindersAsync(Item it)
    {
        var app = AppHost.App;
        var current = app.Reminders.GetByOwner(ReminderOwner.Item, it.Id);
        var options = new List<string> { "알림 없음" };
        options.AddRange(ItemReminderPresets.Select(o => Texts.ReminderOffset(o, true)));
        string? pick = await DisplayActionSheetAsync("알림 (지정한 시각에)", "취소", null, options.ToArray());
        if (pick is null or "취소") return;
        if (pick == "알림 없음") { app.Reminders.ReplaceForOwner(ReminderOwner.Item, it.Id, []); AppHost.Edited(); return; }
        int offset = ItemReminderPresets[options.IndexOf(pick) - 1];
        string initial = current.FirstOrDefault()?.CustomTime ?? "09:00";
        string? time = await DisplayPromptAsync("알림 시각", "HH:mm (예: 09:00)", "저장", "취소", initialValue: initial, maxLength: 5, keyboard: Keyboard.Numeric);
        if (time is null) return;
        if (!TimeOnly.TryParseExact(time.Trim(), "H:mm", out var t)) { await DisplayAlertAsync("알림", "시각은 09:00 형식으로 입력하세요.", "확인"); return; }
        var specs = current.Where(r => r.OffsetMinutes != offset).Select(r => (r.OffsetMinutes, r.CustomTime, r.Sound))
            .Append((offset, (string?)Texts.Time(t), (string?)null)).ToList();
        app.Reminders.ReplaceForOwner(ReminderOwner.Item, it.Id, specs);
        AppHost.Edited();
    }

    // ---- Left drawer ----

    private async Task SetDrawerOpenAsync(bool open)
    {
        if (_drawerOpen == open) return;
        _drawerOpen = open;
        if (open)
        {
            RenderDrawerTopics();
            _scrim.IsVisible = true;
            _drawerPanel.IsVisible = true;
            await Task.WhenAll(
                _scrim.FadeToAsync(1, 180, Easing.CubicOut),
                _drawerPanel.TranslateToAsync(0, 0, 200, Easing.CubicOut));
        }
        else
        {
            await Task.WhenAll(
                _scrim.FadeToAsync(0, 160, Easing.CubicIn),
                _drawerPanel.TranslateToAsync(-DrawerWidth, 0, 180, Easing.CubicIn));
            if (!_drawerOpen)
            {
                _scrim.IsVisible = false;
                _drawerPanel.IsVisible = false;
            }
        }
    }

    private async Task NavigateFromDrawer(Func<Page> makePage)
    {
        await SetDrawerOpenAsync(false);
        await Navigation.PushAsync(makePage());
    }

    private void RenderDrawerTopics()
    {
        _drawerTopics.Children.Clear();
        var tags = AppHost.App.Tags.List().Where(t => !t.Archived).ToList();
        var hidden = Prefs.HiddenTopicIds;

        // Section: 내 주제 (All 토글 · +)
        bool allTopicsChecked = Prefs.FilterIncludeUntagged && Prefs.FilterIncludeTodos && tags.All(t => !hidden.Contains(t.Id));

        var allToggleBtn = AllToggleChip(allTopicsChecked, () =>
        {
            if (allTopicsChecked)
            {
                Prefs.HiddenTopicIds = tags.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
                Prefs.FilterIncludeUntagged = false;
                Prefs.FilterIncludeTodos = false;
            }
            else
            {
                Prefs.HiddenTopicIds = [];
                Prefs.FilterIncludeUntagged = true;
                Prefs.FilterIncludeTodos = true;
            }
            Render();
        });
        var addTopicBtn = IconButton("＋", 18, () => _ = Ui.Guard(AddTopicFromDrawerAsync), "새 주제 추가");

        var topicActions = new HorizontalStackLayout
        {
            Spacing = 4, VerticalOptions = LayoutOptions.Center,
            Children = { allToggleBtn, addTopicBtn },
        };
        var topicHeader = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Padding = new Thickness(18, 6, 8, 4),
        };
        topicHeader.Add(new Label { Text = "내 주제", FontSize = 13, Opacity = 0.6, VerticalOptions = LayoutOptions.Center }, 0);
        topicHeader.Add(topicActions, 1);
        _drawerTopics.Add(topicHeader);

        // [기본] 주제 없음
        _drawerTopics.Add(DrawerCheckRow("[기본] 주제 없음", Color.FromArgb("#9CA3AF"), Prefs.FilterIncludeUntagged, () =>
        {
            Prefs.FilterIncludeUntagged = !Prefs.FilterIncludeUntagged;
            Render();
        }));

        // User topics
        foreach (var tag in tags)
        {
            string id = tag.Id;
            bool isChecked = !hidden.Contains(id);
            string label = (string.IsNullOrEmpty(tag.Icon) ? "" : tag.Icon + " ") + tag.Name;
            var color = Ui.ParseColor(tag.Color) ?? Ui.Accent;
            _drawerTopics.Add(DrawerCheckRow(label, color, isChecked, () =>
            {
                var next = Prefs.HiddenTopicIds;
                if (!next.Remove(id)) next.Add(id);
                Prefs.HiddenTopicIds = next;
                Render();
            }));
        }

        // 내 할 일
        _drawerTopics.Add(DrawerCheckRow("내 할 일", Ui.Red, Prefs.FilterIncludeTodos, () =>
        {
            Prefs.FilterIncludeTodos = !Prefs.FilterIncludeTodos;
            Render();
        }));

        // Divider + 공휴일 · 절기
        _drawerTopics.Add(new BoxView { HeightRequest = 0.5, Opacity = 0.2, Color = Colors.Gray, Margin = new Thickness(16, 12, 16, 8) });
        _drawerTopics.Add(new Label { Text = "공휴일 · 절기", FontSize = 13, Opacity = 0.6, Margin = new Thickness(18, 4, 18, 4) });
        _drawerTopics.Add(DrawerCheckRow("공휴일 · 절기", Color.FromArgb("#9CA3AF"), Prefs.FilterShowHolidays, () =>
        {
            Prefs.FilterShowHolidays = !Prefs.FilterShowHolidays;
            Render();
        }));
    }

    private async Task AddTopicFromDrawerAsync()
    {
        string? name = await DisplayPromptAsync("새 주제", "이름 (# 없이, 32자까지, 공백 없이)", "추가", "취소", maxLength: TagSyntax.MaxNameLength + 1);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (TagSyntax.NormalizeName(name) is not { } clean)
        {
            await DisplayAlertAsync("새 주제", "공백·쉼표·세미콜론은 쓸 수 없고, 숫자로 시작할 수 없습니다.", "확인");
            return;
        }
        AppHost.App.Tags.GetOrCreate(clean);
        AppHost.Edited();
        RenderDrawerTopics();
    }

    // ---- Small UI builders ----

    private static View DrawerCheckRow(string label, Color color, bool isChecked, Action onToggle)
    {
        var box = new Border
        {
            WidthRequest = 22, HeightRequest = 22,
            StrokeShape = new RoundRectangle { CornerRadius = 5 },
            Stroke = color,
            StrokeThickness = 1.5,
            BackgroundColor = isChecked ? color : Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            Content = isChecked
                ? new Label { Text = "✓", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Ui.TextOn(color), HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center }
                : null,
        };
        var row = new Grid
        {
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            ColumnSpacing = 14,
            Padding = new Thickness(18, 11),
        };
        row.Add(box, 0);
        row.Add(new Label { Text = label, FontSize = 15, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation }, 1);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onToggle();
        row.GestureRecognizers.Add(tap);
        return row;
    }

    private static View DrawerMenuButton(string icon, string label, Func<Task> onTap)
    {
        var stack = new VerticalStackLayout
        {
            Spacing = 2, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            Padding = new Thickness(4, 4),
            Children =
            {
                new Label { Text = icon, FontSize = 18, HorizontalTextAlignment = TextAlignment.Center },
                new Label { Text = label, FontSize = 11, HorizontalTextAlignment = TextAlignment.Center, Opacity = 0.85 },
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await Ui.Guard(onTap);
        stack.GestureRecognizers.Add(tap);
        return stack;
    }

    private static View AllToggleChip(bool selected, Action onTap)
    {
        var box = new Border
        {
            Padding = new Thickness(10, 4),
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Stroke = selected ? Ui.Accent : Colors.Gray.WithAlpha(0.45f),
            StrokeThickness = 1,
            BackgroundColor = selected ? Ui.Accent : Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            Content = new Label
            {
                Text = "All",
                FontSize = 12,
                FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None,
                TextColor = selected ? Colors.White : null,
                Opacity = selected ? 1 : 0.65,
                VerticalTextAlignment = TextAlignment.Center,
                HorizontalTextAlignment = TextAlignment.Center,
            },
        };
        SemanticProperties.SetDescription(box, selected ? "주제 전체 해제" : "주제 전체 선택");
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onTap();
        box.GestureRecognizers.Add(tap);
        return box;
    }

    private static Button IconButton(string glyph, double fontSize, Action onClick, string description)
    {
        var b = new Button
        {
            Text = glyph, FontSize = fontSize, WidthRequest = 40, HeightRequest = 40, Padding = 0,
            BackgroundColor = Colors.Transparent,
            TextColor = Application.Current?.RequestedTheme == AppTheme.Dark ? Colors.White : Color.FromArgb("#111827"),
            VerticalOptions = LayoutOptions.Center,
        };
        SemanticProperties.SetDescription(b, description);
        b.Clicked += (_, _) => onClick();
        return b;
    }

    private static ImageButton ImageIconButton(string source, string description, Func<Task> onClick)
    {
        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var tint = dark ? Android.Graphics.Color.White : Android.Graphics.Color.ParseColor("#111827");
        var b = new ImageButton
        {
            Source = source, WidthRequest = 38, HeightRequest = 38, Padding = new Thickness(8),
            BackgroundColor = Colors.Transparent, VerticalOptions = LayoutOptions.Center,
        };
        b.HandlerChanged += (_, _) =>
        {
            if (b.Handler?.PlatformView is Android.Widget.ImageView iv)
                iv.SetColorFilter(tint, Android.Graphics.PorterDuff.Mode.SrcIn);
        };
        SemanticProperties.SetDescription(b, description);
        b.Clicked += async (_, _) => await onClick();
        return b;
    }
}
