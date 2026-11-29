using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;
using ZhuoBrowser.Core.Storage;
using ZhuoBrowser.Core.Suggestions;
using ThemeMode = ZhuoBrowser.Core.Models.ThemeMode;

namespace ZhuoBrowser.App;

public partial class MainWindow : Window
{
    private enum Overlay
    {
        None,
        Settings,
        Library,
        Downloads,
        Extensions,
    }

    private readonly BrowserShell _shell = new();
    private readonly BingWallpaperService _bingWallpapers = new();
    private readonly UpdateService _updates = new();
    private readonly AccountService _account = new();
    private readonly bool _smoke;
    private readonly IReadOnlyList<string> _initialTargets;
    private readonly bool _initialPrivate;
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _findTimer;
    private readonly DispatcherTimer _suggestionCloseTimer;
    private readonly DispatcherTimer _memoryTimer;
    private readonly DispatcherTimer _extensionSyncTimer;
    private readonly DispatcherTimer _extensionPullTimer;
    private BrowserTab? _observedTab;
    private Guid? _boundHomeTab;
    private Guid? _boundHomeTab2;
    private bool _homeDirty = true;
    private bool _syncingAddress;
    private bool _syncingSettings;
    private bool _initialized;
    private Overlay _overlay = Overlay.None;
    private bool _libraryShowsBookmarks = true;
    private bool _libraryShowsReading;
    private int _sidebarSection;
    private string _bookmarkFolderFilter = string.Empty;
    private bool _favoritesOnly;
    private BrowserTab? _dragTab;
    private Point _dragOrigin;
    private bool _dragging;
    private bool _isFullScreen;
    private WindowState _restoreState = WindowState.Normal;
    private WindowStyle _restoreStyle = WindowStyle.SingleBorderWindow;
    private ResizeMode _restoreResize = ResizeMode.CanResize;
    private bool _closingFinal;
    private bool _closingBusy;
    private bool _suppressWallpaperPrompt;
    private bool _overlaySuspended;
    private bool _findSuspended;
    private bool _runtimeFailureShown;
    private ExtensionRow? _selectedExtension;
    private int _updateCheckRunning;
    private int _accountBusy;
    private int _syncBusy;
    private int _extensionSyncRunning;
    private DateTime _lastExtensionSyncAttemptUtc = DateTime.MinValue;

    public MainWindow(
        bool smoke = false,
        IReadOnlyList<string>? initialTargets = null,
        bool initialPrivate = false)
    {
        _smoke = smoke;
        _initialTargets = initialTargets ?? Array.Empty<string>();
        _initialPrivate = initialPrivate;
        InitializeComponent();

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastPopup.IsOpen = false;
        };

        _findTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _findTimer.Tick += (_, _) => UpdateFindCount();

        _suggestionCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _suggestionCloseTimer.Tick += (_, _) =>
        {
            _suggestionCloseTimer.Stop();
            SuggestionPopup.IsOpen = false;
            UpdateAddressGhost();
        };

        _memoryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _memoryTimer.Tick += async (_, _) =>
        {
            try
            {
                await _shell.RefreshResidencyAsync();
                UpdateMemoryState();
            }
            catch (Exception)
            {
                // Pressure sampling must never take the window down.
            }
        };

        // Extension edits sync shortly after the user stops clicking (Chrome-like, not per click).
        _extensionSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _extensionSyncTimer.Tick += async (_, _) =>
        {
            _extensionSyncTimer.Stop();
            await RunExtensionSyncAsync();
        };

        // Pulling on activation and every few minutes keeps the other machine's changes visible
        // without a restart; the pull is throttled so focus changes cannot hammer the service.
        _extensionPullTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _extensionPullTimer.Tick += async (_, _) => await PullExtensionsIfDueAsync();

        for (var budget = BrowserSettings.MinLiveTabBudget; budget <= BrowserSettings.MaxLiveTabBudget; budget++)
        {
            BudgetBox.Items.Add(budget);
        }

        SuggestionList.PreviewMouseLeftButtonUp += OnSuggestionClick;
        ContentArea.SizeChanged += (_, _) => PositionOverlays();
        Loaded += OnLoaded;
        Activated += async (_, _) => await PullExtensionsIfDueAsync();
        Closing += OnClosing;

        // A WPF Popup with StaysOpen=true is its own HWND: it does not follow the window by itself,
        // and it keeps floating above other apps after Alt+Tab. Reposition on every move/resize/DPI
        // change and suspend the floating surfaces while the window is inactive.
        LocationChanged += (_, _) => RefreshPopupPositions();
        SizeChanged += (_, _) => RefreshPopupPositions();
        StateChanged += (_, _) => OnWindowStateChanged();
        DpiChanged += (_, _) => RefreshPopupPositions();
        Deactivated += (_, _) => SuspendFloatingSurfaces();
        Activated += (_, _) => ResumeFloatingSurfaces();

        WireHomePage(HomePage);
        WireHomePage(HomePage2);

        // WPF keeps the native caption, so it has to be repainted whenever the palette changes.
        SourceInitialized += (_, _) => ThemeService.ApplyTitleBar(this);
        ThemeService.Changed += OnThemeChromeChanged;

        if (smoke)
        {
            _suppressWallpaperPrompt = true;
        }
    }

    /// <summary>
    /// Opens whatever the shell handed us. A cold start used to overwrite the restored active tab,
    /// which destroyed the session the user expected back; only an untouched start page is reused.
    /// </summary>
    private async Task OpenStartupTargetsAsync(IReadOnlyList<string> targets)
    {
        var reuseHomeTab = _shell.ActiveTab is { IsHome: true } && !_initialPrivate;
        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];
            if (InternalRoutePolicy.LooksInternal(target))
            {
                _shell.TryHandleInternalRoute(target);
                continue;
            }

            if (index == 0 && reuseHomeTab && _shell.ActiveTab is { } home)
            {
                await _shell.LoadUrlAsync(home, target);
                continue;
            }

            await _shell.NewTabAsync(target, isPrivate: _initialPrivate);
        }
    }

    /// <summary>Opens the Chrome surface a `zhuo://` destination names.</summary>
    private void OnInternalRouteRequested(object? sender, InternalRoute route)
    {
        switch (route)
        {
            case InternalRoute.Settings:
                ShowOverlay(Overlay.Settings);
                break;
            case InternalRoute.Extensions:
                _ = OpenExtensionManagerAsync();
                break;
            case InternalRoute.Downloads:
                ShowOverlay(Overlay.Downloads);
                break;
            case InternalRoute.Library:
                ShowOverlay(Overlay.Library);
                break;
        }
    }

    /// <summary>Surfaces a WebView2 runtime failure once instead of letting it crash the window.</summary>
    private void OnRuntimeFailure(object? sender, Exception exception)
    {
        if (_runtimeFailureShown)
        {
            return;
        }

        _runtimeFailureShown = true;
        ShowToast("页面视图不可用：" + exception.Message);
    }

    private void OnThemeChromeChanged(object? sender, EventArgs e) => ThemeService.ApplyTitleBar(this);

    /// <summary>
    /// The new-tab page raises intent only; the window owns the dialogs and the network so the
    /// page itself stays free of file pickers and Bing calls (both panes get the same wiring).
    /// </summary>
    private void WireHomePage(StartPage page)
    {
        page.WallpaperRequested += OnHomeWallpaperRequested;
        page.AddQuickSiteRequested += OnHomeAddQuickSite;
        page.EditQuickSiteRequested += OnHomeEditQuickSite;
    }

    public BrowserShell Shell => _shell;

    // ------------------------------------------------------------- lifecycle

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        _shell.ContentHost = WebHost;
        _shell.SecondaryContentHost = WebHost2;
        DataContext = _shell;
        TabItems.ItemsSource = _shell.Tabs;
        DownloadsList.ItemsSource = _shell.Downloads;
        _shell.Downloads.CollectionChanged += (_, _) => UpdateDownloadsChrome();
        _shell.Tabs.CollectionChanged += (_, _) => SaveNoop();

        _shell.ActiveTabChanged += OnActiveTabChanged;
        _shell.PaneLayoutChanged += (_, _) => SyncChrome(forceHomeBind: false);
        _shell.PropertyChanged += OnShellPropertyChanged;
        _shell.Toast += (_, message) => ShowToast(message);
        _shell.PermissionPrompt += OnPermissionPrompt;
        _shell.ConfirmDangerousDownload = OnConfirmDangerousDownload;
        _shell.LibraryChanged += OnLibraryChanged;
        _shell.EditBookmarkRequested += OnEditBookmarkRequested;
        _shell.ExtensionStateChanged += OnExtensionStateChanged;
        _shell.FullScreenElementChanged += OnFullScreenElementChanged;
        _shell.ShortcutRequested += OnWebViewShortcut;
        _shell.InternalRouteRequested += OnInternalRouteRequested;
        _shell.RuntimeFailure += OnRuntimeFailure;

        if (!_smoke && BrowserShell.RuntimeVersion is null)
        {
            // Windows 10 does not ship the WebView2 runtime with the OS; without this check the
            // first navigation threw out of the async void handler and closed the window.
            var answer = MessageBox.Show(
                this,
                "未检测到 Microsoft Edge WebView2 运行时，浏览器无法显示网页。\n\n" +
                "是否打开微软官方下载页面安装 Evergreen 运行时？",
                "缺少 WebView2 运行时",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer == MessageBoxResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "https://go.microsoft.com/fwlink/p/?LinkId=2124703",
                        UseShellExecute = true,
                    });
                }
                catch (Exception)
                {
                    // No default browser to open the page with; the message is all we can do.
                }
            }

            Application.Current.Shutdown();
            return;
        }

        try
        {
            await _shell.InitializeAsync(restoreSession: !_smoke);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "浏览器初始化失败：" + ex.Message, "卓阅浏览器", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        ApplyWindowBounds();
        RebuildFolderFilter();
        ReopenMenuRow.IsEnabled = _shell.CanReopenClosed;
        SidebarPanel.Visibility = _shell.Settings.SidebarVisible ? Visibility.Visible : Visibility.Collapsed;
        if (_shell.Settings.SidebarVisible)
        {
            PopulateSidebar();
        }

        UpdateSidebarChrome();
        SyncChrome(forceHomeBind: true);
        UpdateDownloadsChrome();
        UpdateMemoryState();
        PositionOverlays();
        _memoryTimer.Start();
        _extensionPullTimer.Start();

        if (!_smoke && _shell.Settings.WallpaperMode == WallpaperMode.Bing)
        {
            // A pinned archive date is a deliberate choice and stays put; only the "daily" mode
            // follows the calendar. A missing local file always needs a fetch.
            var pinned = _shell.Settings.BingWallpaperPinned &&
                         !string.IsNullOrEmpty(_shell.Settings.BingWallpaperDate);
            var missingFile = !File.Exists(_shell.Settings.WallpaperPath);
            if (pinned)
            {
                if (missingFile)
                {
                    _ = RefreshBingAsync(applyLatest: false);
                }
            }
            else if (missingFile ||
                     !string.Equals(
                         _shell.Settings.BingWallpaperDate,
                         BingWallpaperPolicy.TodayKey(),
                         StringComparison.Ordinal))
            {
                _ = RefreshBingAsync(applyLatest: true);
            }
        }

        if (_shell.Settings.AutoUpdateEnabled && UpdateService.ResolveManifestUrl() is not null)
        {
            _ = DelayedUpdateCheckAsync();
        }

        UpdateAccountChrome();
        if (_account.IsLoggedIn)
        {
            _ = DelayedAccountSyncAsync();
        }

        if (_initialTargets.Count > 0)
        {
            await OpenStartupTargetsAsync(_initialTargets);
        }

        if (_smoke)
        {
            await SmokeRunner.RunAsync(this, _shell);
        }
    }

    private static void SaveNoop()
    {
        // The shell persists the session; this hook only exists so the collection is observed.
    }

    private void ApplyWindowBounds()
    {
        var bounds = _shell.WindowBounds;
        if (bounds.Width >= MinWidth && bounds.Height >= MinHeight)
        {
            Width = bounds.Width;
            Height = bounds.Height;
        }

        if (bounds.Left is { } left && bounds.Top is { } top)
        {
            var right = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
            var bottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
            if (left > SystemParameters.VirtualScreenLeft - 40 && left < right - 80 &&
                top > SystemParameters.VirtualScreenTop - 40 && top < bottom - 80)
            {
                Left = left;
                Top = top;
            }
        }

        if (bounds.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closingFinal)
        {
            FinishClosing();
            return;
        }

        SaveWindowBounds();
        _shell.SaveSessionNow();
        _shell.DownloadsStore.Save();
        _memoryTimer.Stop();
        _extensionSyncTimer.Stop();
        _extensionPullTimer.Stop();

        if (!_shell.Settings.ClearOnExit || _closingBusy)
        {
            FinishClosing();
            return;
        }

        e.Cancel = true;
        _closingBusy = true;
        try
        {
            await _shell.ApplyClearOnExitAsync();
        }
        catch (Exception)
        {
            // A failed wipe must not trap the user in a window that will not close.
        }
        finally
        {
            _closingFinal = true;
            Close();
        }
    }

    private void SaveWindowBounds()
    {
        _shell.WindowBounds = WindowState == WindowState.Normal
            ? new WindowSnapshot { Left = Left, Top = Top, Width = Width, Height = Height }
            : new WindowSnapshot
            {
                Left = RestoreBounds.Left,
                Top = RestoreBounds.Top,
                Width = RestoreBounds.Width,
                Height = RestoreBounds.Height,
                Maximized = true,
            };
    }

    private void FinishClosing()
    {
        ThemeService.Changed -= OnThemeChromeChanged;
        foreach (var tab in _shell.Tabs.ToList())
        {
            _shell.DisposeView(tab);
        }
    }

    /// <summary>Called by the single-instance pipe when a second launch forwards a URL.</summary>
    public void ActivateFromSecondInstance(string payload)
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = _restoreState;
        }

        Show();
        Activate();
        Topmost = true;
        Topmost = false;

        // The forwarding instance joins every target with a newline; each one becomes a tab (or an
        // in-app destination), so a shell that hands over two links does not lose the second.
        foreach (var line in (payload ?? string.Empty)
                     .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (InternalRoutePolicy.LooksInternal(line))
            {
                _shell.TryHandleInternalRoute(line);
                continue;
            }

            if (InternalRoutePolicy.FromArgument(line) is { } target)
            {
                _ = _shell.NewTabAsync(target);
            }
        }
    }

    // ---------------------------------------------------------------- chrome

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BrowserShell.TotalBlocked):
                UpdateShield();
                break;
            case nameof(BrowserShell.MemoryStateLabel):
            case nameof(BrowserShell.LiveTabCount):
                UpdateMemoryState();
                break;
            case nameof(BrowserShell.CanReopenClosed):
                ReopenMenuRow.IsEnabled = _shell.CanReopenClosed;
                break;
            case nameof(BrowserShell.DownloadCount):
            case nameof(BrowserShell.ActiveDownloadCount):
                UpdateDownloadBadge();
                break;
            case nameof(BrowserShell.ExtensionCount):
            case nameof(BrowserShell.PendingExtensionCount):
            case nameof(BrowserShell.ExtensionsSummary):
                UpdateExtensionsSummary();
                break;
        }
    }

    private void OnActiveTabChanged(object? sender, BrowserTab? tab)
    {
        if (_observedTab is not null)
        {
            _observedTab.PropertyChanged -= OnActiveTabPropertyChanged;
        }

        _observedTab = tab;
        if (_observedTab is not null)
        {
            _observedTab.PropertyChanged += OnActiveTabPropertyChanged;
        }

        SyncChrome(forceHomeBind: true);
    }

    private void OnActiveTabPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        SyncChrome(forceHomeBind: false);

    private void SyncChrome(bool forceHomeBind)
    {
        var tab = _shell.ActiveTab;
        if (tab is null)
        {
            return;
        }

        if (!AddressBox.IsKeyboardFocusWithin)
        {
            _syncingAddress = true;
            AddressBox.Text = tab.AddressText;
            _syncingAddress = false;
            AddressHint.Visibility = AddressBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            AddressGhost.Inlines.Clear();
        }

        BackButton.IsEnabled = tab.CanGoBack;
        ForwardButton.IsEnabled = tab.CanGoForward;
        ReloadGlyph.Text = tab.IsLoading ? "\uE711" : "\uE72C";
        LoadProgress.Visibility = tab.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        StarGlyph.Text = tab.IsBookmarked ? "\uE735" : "\uE734";
        StarGlyph.Foreground = (Brush)FindResource(tab.IsBookmarked ? "Brush_accent" : "Brush_text_primary");
        ReaderGlyph.Foreground = (Brush)FindResource(tab.IsReader ? "Brush_accent" : "Brush_text_primary");
        ReaderMenuText.Text = tab.IsReader ? "退出阅读模式" : "进入阅读模式";
        DesktopMenuText.Text = tab.IsDesktop ? "恢复默认版本" : "请求桌面版网站";
        SecurityGlyph.Text = tab.IsSecure ? "\uE72E" : "\uE774";
        SecurityGlyph.ToolTip = tab.IsHome ? "新标签页" : tab.IsSecure ? "安全连接 (HTTPS)" : "非加密连接";
        ZoomMenuLabel.Text = tab.ZoomLabel;
        SiteZoomText.Text = tab.ZoomLabel;
        Title = (tab.IsPrivate ? "卓阅浏览器 · 隐私" : "卓阅浏览器") + (tab.IsHome ? string.Empty : " — " + tab.DisplayTitle);

        UpdateProfileChrome();
        UpdateShield();
        UpdateDownloadBadge();
        UpdateMemoryState();
        SyncPanes(forceHomeBind);

        if (SuggestionPopup.IsOpen && !AddressBox.IsKeyboardFocusWithin)
        {
            SuggestionPopup.IsOpen = false;
        }
    }

    private void SyncPanes(bool forceHomeBind)
    {
        var split = _shell.SplitEnabled;
        SecondaryColumn.Width = split ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        SplitterColumn.Width = split ? GridLength.Auto : new GridLength(0);
        SecondaryPane.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        PaneSplitter.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        PaneBar0.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        PaneBar1.Visibility = split ? Visibility.Visible : Visibility.Collapsed;

        var pane0 = _shell.PaneTab(0) ?? _shell.ActiveTab;
        var pane1 = _shell.PaneTab(1);
        PaneTitle0.Text = PaneTitle(pane0);
        PaneTitle1.Text = PaneTitle(pane1);
        SplitMenuText.Text = split ? "退出分屏" : "分屏";
        SplitGlyph.Foreground = (Brush)FindResource(split ? "Brush_accent" : "Brush_text_primary");
        SplitButton.ToolTip = split ? "退出分屏 (Ctrl+Shift+D)" : "分屏 (Ctrl+Shift+D)";

        var activeBrush = (Brush)FindResource("Brush_accent");
        var borderBrush = (Brush)FindResource("Brush_border");
        var activePane = _shell.ActivePane;
        PaneBar0.BorderBrush = split && activePane == 0 ? activeBrush : borderBrush;
        PaneBar0.BorderThickness = new Thickness(0, 0, 0, split && activePane == 0 ? 2 : 1);
        PaneBar1.BorderBrush = split && activePane == 1 ? activeBrush : borderBrush;
        PaneBar1.BorderThickness = new Thickness(0, 0, 0, split && activePane == 1 ? 2 : 1);

        var boundHome = false;
        boundHome |= BindPaneHome(0, HomePage, pane0, forceHomeBind);
        boundHome |= BindPaneHome(1, HomePage2, pane1, forceHomeBind);
        if (boundHome)
        {
            _homeDirty = false;
        }

        CrashOverlay.Visibility = pane0 is { IsCrashed: true } ? Visibility.Visible : Visibility.Collapsed;
        CrashOverlay2.Visibility = pane1 is { IsCrashed: true } ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool BindPaneHome(int pane, StartPage page, BrowserTab? tab, bool force)
    {
        var boundId = pane == 0 ? _boundHomeTab : _boundHomeTab2;
        if (tab is null || !tab.IsHome)
        {
            page.Visibility = Visibility.Collapsed;
            return false;
        }

        page.Visibility = Visibility.Visible;
        if (!force && boundId == tab.Id && !_homeDirty)
        {
            return false;
        }

        page.Bind(_shell, tab.IsPrivate);
        if (pane == 0)
        {
            _boundHomeTab = tab.Id;
        }
        else
        {
            _boundHomeTab2 = tab.Id;
        }

        return true;
    }

    private static string PaneTitle(BrowserTab? tab)
    {
        if (tab is null)
        {
            return "空窗格";
        }

        return tab.IsHome ? "新标签页" : tab.DisplayTitle;
    }

    private async void OnSplitClick(object sender, RoutedEventArgs e)
    {
        await _shell.ToggleSplitAsync();
        SyncChrome(forceHomeBind: false);
    }

    private void OnSplitMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        _ = ToggleSplitFromMenuAsync();
    }

    private async Task ToggleSplitFromMenuAsync()
    {
        await _shell.ToggleSplitAsync();
        SyncChrome(forceHomeBind: false);
    }

    private async void OnExitSplitClick(object sender, RoutedEventArgs e)
    {
        if (_shell.SplitEnabled)
        {
            await _shell.ToggleSplitAsync();
            SyncChrome(forceHomeBind: false);
        }
    }

    private async void OnPaneBarClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string raw } &&
            int.TryParse(raw, out var pane))
        {
            e.Handled = true;
            await _shell.SetActivePaneAsync(pane);
            SyncChrome(forceHomeBind: false);
        }
    }

    private void OnReloadCrash2Click(object sender, RoutedEventArgs e)
    {
        if (_shell.PaneTab(1) is { } tab)
        {
            _shell.ReloadTabForCrash(tab);
        }
    }

    private void UpdateShield()
    {
        var tab = _shell.ActiveTab;
        var count = tab?.BlockedCount ?? 0;
        ShieldCount.Text = count > 0 ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        ShieldButton.ToolTip = $"本次会话已阻止 {_shell.TotalBlocked} 项请求";

        if (SitePopup.IsOpen && tab is not null)
        {
            SiteHostText.Text = UrlPolicy.DisplayHost(tab.Url);
            SiteSecureText.Text = tab.IsSecure ? "安全连接 · HTTPS" : tab.IsHome ? "新标签页" : "非加密连接 · HTTP";
            SiteBlockedText.Text = $"此页面已阻止 {tab.BlockedCount} 项请求";
            AllowSiteBox.IsChecked = _shell.IsSiteAllowed;
            SiteZoomText.Text = tab.ZoomLabel;
            SitePermissionsText.Text = DescribePermissions(tab);
        }
    }

    private string DescribePermissions(BrowserTab tab)
    {
        var origin = UrlPolicy.RawHost(tab.Url);
        var grants = _shell.Settings.PermissionGrants
            .Where(grant => UrlPolicy.RawHost(grant.Origin) == origin)
            .Select(grant => (grant.Kind switch
            {
                SitePermissionKind.Camera => "摄像头",
                SitePermissionKind.Microphone => "麦克风",
                SitePermissionKind.Location => "位置",
                SitePermissionKind.Notifications => "通知",
                SitePermissionKind.Clipboard => "剪贴板",
                _ => "权限",
            }) + (grant.Allowed ? "：允许" : "：阻止"))
            .ToList();

        return grants.Count == 0
            ? "此站点暂无已记住的权限。"
            : "已记住：" + string.Join(" · ", grants);
    }

    private void UpdateDownloadBadge()
    {
        var active = _shell.Downloads.Count(row => row.CanPause || row.CanResume);
        DownloadBadge.Visibility = active > 0 ? Visibility.Visible : Visibility.Collapsed;
        DownloadBadgeText.Text = active.ToString(System.Globalization.CultureInfo.InvariantCulture);
        DownloadsButton.ToolTip = active > 0 ? $"{active} 个下载进行中" : "下载 (Ctrl+J)";
        UpdateDownloadsEmpty();
    }

    private void UpdateDownloadsChrome()
    {
        UpdateDownloadBadge();
    }

    private void UpdateDownloadsEmpty() =>
        DownloadsEmpty.Visibility = _shell.Downloads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateMemoryState()
    {
        MemoryStateText.Text = _shell.MemoryStateLabel;
        MemorySaverBox.IsChecked = _shell.Settings.TabHibernationEnabled;
        BudgetBox.IsEnabled = _shell.Settings.TabHibernationEnabled;
    }

    private void UpdateProfileChrome()
    {
        ProfileGlyph.Text = _shell.ProfileInitial;
        ProfileButton.ToolTip = $"个人资料：{_shell.ActiveProfile} · 新建标签页使用此资料";
        RemoveProfileButton.IsEnabled = _shell.ActiveProfile != ProfilePolicy.DefaultName &&
                                        _shell.Settings.Profiles.Count > 1;
    }

    private void OnSidebarClick(object sender, RoutedEventArgs e) => ToggleSidebar();

    private void OnSidebarClose(object sender, RoutedEventArgs e) => ToggleSidebar(forceClosed: true);

    private void ToggleSidebar(bool forceClosed = false)
    {
        var visible = !forceClosed && SidebarPanel.Visibility != Visibility.Visible;
        SidebarPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _shell.Settings.SidebarVisible = visible;
        _shell.SaveSettings();
        if (visible)
        {
            PopulateSidebar();
        }

        UpdateSidebarChrome();
        PositionOverlays();
    }

    private void UpdateSidebarChrome()
    {
        var visible = SidebarPanel.Visibility == Visibility.Visible;
        SidebarGlyph.Foreground = (Brush)FindResource(visible ? "Brush_accent" : "Brush_text_primary");
        SidebarButton.ToolTip = visible ? "关闭侧边栏 (Ctrl+Shift+B)" : "打开侧边栏 (Ctrl+Shift+B)";
        SidebarBookmarksTab.Opacity = _sidebarSection == 0 ? 1 : 0.55;
        SidebarReadingTab.Opacity = _sidebarSection == 1 ? 1 : 0.55;
        SidebarHistoryTab.Opacity = _sidebarSection == 2 ? 1 : 0.55;
    }

    private void OnSidebarBookmarks(object sender, RoutedEventArgs e)
    {
        _sidebarSection = 0;
        PopulateSidebar();
    }

    private void OnSidebarReading(object sender, RoutedEventArgs e)
    {
        _sidebarSection = 1;
        PopulateSidebar();
    }

    private void OnSidebarHistory(object sender, RoutedEventArgs e)
    {
        _sidebarSection = 2;
        PopulateSidebar();
    }

    private void OnSidebarSearchChanged(object sender, TextChangedEventArgs e) => PopulateSidebar();

    private void PopulateSidebar()
    {
        if (SidebarPanel.Visibility != Visibility.Visible)
        {
            return;
        }

        var query = SidebarSearch.Text.Trim();
        var rows = new List<SidebarRow>();
        switch (_sidebarSection)
        {
            case 1:
                foreach (var article in _shell.ReadingList.Search(query, 100))
                {
                    rows.Add(new SidebarRow
                    {
                        Title = article.DisplayTitle,
                        Detail = article.DisplayAuthor + " · " + article.StatusText,
                        Url = article.SourceUrl,
                        IsReading = true,
                        Article = article,
                        Glyph = BuildGlyph(article.DisplayTitle, article.SourceUrl),
                    });
                }

                break;
            case 2:
                foreach (var entry in _shell.History.Recent(300).Where(entry =>
                             Matches(query, entry.Title, entry.Url)).Take(100))
                {
                    rows.Add(new SidebarRow
                    {
                        Title = string.IsNullOrWhiteSpace(entry.Title) ? entry.Url : entry.Title,
                        Detail = UrlPolicy.DisplayHost(entry.Url) + " · " + FormatAge(entry.VisitedAtUnix),
                        Url = entry.Url,
                        Glyph = BuildGlyph(entry.Title, entry.Url),
                    });
                }

                break;
            default:
                foreach (var bookmark in _shell.Bookmarks.Entries.Where(bookmark =>
                             Matches(query, bookmark.Title, bookmark.Url)).Take(100))
                {
                    rows.Add(new SidebarRow
                    {
                        Title = string.IsNullOrWhiteSpace(bookmark.Title) ? bookmark.Url : bookmark.Title,
                        Detail = UrlPolicy.DisplayHost(bookmark.Url) + " · " +
                                 _shell.Bookmarks.FolderName(bookmark.FolderId),
                        Url = bookmark.Url,
                        Glyph = BuildGlyph(bookmark.Title, bookmark.Url),
                    });
                }

                break;
        }

        SidebarList.ItemsSource = rows;
        SidebarEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SidebarEmpty.Text = _sidebarSection switch
        {
            1 => "还没有稍后阅读的文章",
            2 => "还没有浏览记录",
            _ => "还没有收藏",
        };
        UpdateSidebarChrome();
    }

    private void OnSidebarSelection(object sender, SelectionChangedEventArgs e)
    {
        if (SidebarList.SelectedItem is not SidebarRow row)
        {
            return;
        }

        SidebarList.SelectedIndex = -1;
        OpenSidebarRow(row);
    }

    private void OnSidebarNewTab(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SidebarRow row })
        {
            return;
        }

        e.Handled = true;
        if (row.IsReading && row.Article is not null)
        {
            _ = _shell.OpenReadingArticleAsync(row.Article);
        }
        else if (!string.IsNullOrWhiteSpace(row.Url))
        {
            _ = _shell.NewTabAsync(row.Url);
        }
    }

    private void OpenSidebarRow(SidebarRow row)
    {
        if (row.IsReading && row.Article is not null)
        {
            _ = _shell.OpenReadingArticleAsync(row.Article);
            return;
        }

        if (_shell.ActiveTab is { } tab)
        {
            _ = _shell.NavigateAsync(tab, row.Url);
            _homeDirty = true;
        }
    }

    private void OnSidebarOpenManager(object sender, RoutedEventArgs e)
    {
        if (_sidebarSection == 1)
        {
            _libraryShowsBookmarks = false;
            _libraryShowsReading = true;
        }
        else if (_sidebarSection == 2)
        {
            _libraryShowsBookmarks = false;
            _libraryShowsReading = false;
        }
        else
        {
            _libraryShowsBookmarks = true;
            _libraryShowsReading = false;
        }

        ShowOverlay(Overlay.Library);
    }

    private void PopulateProfileList()
    {
        ProfileList.ItemsSource = _shell.Settings.Profiles
            .Select(name => new ProfileRow(name, name.Equals(_shell.ActiveProfile, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private void OnProfileClick(object sender, RoutedEventArgs e)
    {
        PopulateProfileList();
        OpenFlyout(ProfilePopup);
    }

    private void OnProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (ProfileList.SelectedItem is not ProfileRow row)
        {
            return;
        }

        if (!row.IsActive)
        {
            _shell.SetActiveProfile(row.Name);
            PopulateProfileList();
            UpdateProfileChrome();
            SyncChrome(forceHomeBind: false);
        }
    }

    private void OnCreateProfile(object sender, RoutedEventArgs e)
    {
        var name = TextPromptDialog.Ask(this, "新建个人资料", "资料名称（独立 Cookie 与登录态）");
        if (name is null)
        {
            return;
        }

        if (_shell.CreateProfile(name))
        {
            PopulateProfileList();
            UpdateProfileChrome();
            if (_overlay == Overlay.Settings)
            {
                PopulateSettings();
            }

            SyncChrome(forceHomeBind: false);
        }
    }

    private async void OnRemoveProfile(object sender, RoutedEventArgs e)
    {
        if (await _shell.RemoveProfileAsync(_shell.ActiveProfile))
        {
            PopulateProfileList();
            UpdateProfileChrome();
            PopulateSettings();
            SyncChrome(forceHomeBind: false);
        }
    }

    private void OnSettingsProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSettings || SettingsProfileBox.SelectedItem is not string name)
        {
            return;
        }

        if (_shell.SetActiveProfile(name))
        {
            UpdateProfileChrome();
            SyncChrome(forceHomeBind: false);
        }
    }

    // ------------------------------------------------------------------ tabs

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null and not T)
        {
            source = VisualTreeHelper.GetParent(source);
        }

        return source as T;
    }

    private void OnTabStripMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        var border = FindAncestor<FrameworkElement>(e.OriginalSource as DependencyObject);
        while (border is not null && border.Tag is not BrowserTab)
        {
            border = FindAncestor<FrameworkElement>(VisualTreeHelper.GetParent(border));
        }

        if (border?.Tag is BrowserTab tab)
        {
            _dragTab = tab;
            _dragOrigin = e.GetPosition(TabItems);
            _dragging = false;
        }
    }

    private void OnTabStripMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragTab is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var position = e.GetPosition(TabItems);
        if (!_dragging && (Math.Abs(position.X - _dragOrigin.X) > 8 || Math.Abs(position.Y - _dragOrigin.Y) > 8))
        {
            _dragging = true;
            TabItems.CaptureMouse();
        }

        if (!_dragging)
        {
            return;
        }

        var hit = TabItems.InputHitTest(position) as DependencyObject;
        var target = FindAncestor<FrameworkElement>(hit);
        while (target is not null && target.Tag is not BrowserTab)
        {
            target = FindAncestor<FrameworkElement>(VisualTreeHelper.GetParent(target));
        }

        if (target?.Tag is BrowserTab hovered && hovered != _dragTab)
        {
            _shell.MoveTab(_dragTab, _shell.Tabs.IndexOf(hovered));
        }
    }

    private void OnTabStripMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            TabItems.ReleaseMouseCapture();
        }

        _dragTab = null;
        _dragging = false;
    }

    /// <summary>
    /// Double-click on the empty part of the tab strip opens a tab (Chrome/Edge behaviour); on a
    /// tab it toggles maximize, which is what a Windows title bar does on the same gesture.
    /// </summary>
    private void OnTabStripDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        var source = e.OriginalSource as DependencyObject;
        if (FindAncestor<System.Windows.Controls.Primitives.ButtonBase>(source) is not null)
        {
            // The new-tab / new-private-tab buttons handle their own clicks.
            return;
        }

        if (FindTabFromSource(source) is not null)
        {
            e.Handled = true;
            ToggleWindowStateFromTabStrip();
            return;
        }

        e.Handled = true;
        StartNewTabFromStrip();
    }

    private BrowserTab? FindTabFromSource(DependencyObject? source)
    {
        var element = FindAncestor<FrameworkElement>(source);
        while (element is not null)
        {
            if (element.Tag is BrowserTab tab)
            {
                return tab;
            }

            element = FindAncestor<FrameworkElement>(VisualTreeHelper.GetParent(element));
        }

        return null;
    }

    /// <summary>Creates the same tab the Ctrl+T shortcut would; kept for the smoke assertion.</summary>
    private void StartNewTabFromStrip() => _ = _shell.NewTabAsync();

    private void ToggleWindowStateFromTabStrip()
    {
        if (_isFullScreen)
        {
            return;
        }

        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnTabMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: BrowserTab tab })
        {
            _ = _shell.ActivateTabAsync(tab);
            e.Handled = true;
        }
    }

    private void OnTabMouseDownMiddle(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && sender is FrameworkElement { Tag: BrowserTab tab })
        {
            _ = _shell.CloseTabAsync(tab);
            e.Handled = true;
        }
    }

    private void OnCloseTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: BrowserTab tab })
        {
            _ = _shell.CloseTabAsync(tab);
            e.Handled = true;
        }
    }

    private void OnTabWheel(object sender, MouseWheelEventArgs e)
    {
        TabScroller.ScrollToHorizontalOffset(TabScroller.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    private static BrowserTab? TabOf(object sender) =>
        (sender as FrameworkElement)?.DataContext as BrowserTab;

    private void OnTabContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not ContextMenu menu)
        {
            return;
        }

        // ContextMenu lives outside the visual tree, so resolve its tab explicitly instead of
        // trusting an inherited DataContext that can still be null on the first open.
        if (menu.PlacementTarget is FrameworkElement { DataContext: BrowserTab tab })
        {
            menu.DataContext = tab;
            return;
        }

        e.Handled = true;
    }

    private void OnTabPinMenu(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab)
        {
            _shell.TogglePin(tab);
        }
    }

    private void OnTabMuteMenu(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab)
        {
            _shell.ToggleMute(tab);
        }
    }

    private void OnTabDuplicateMenu(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab)
        {
            _ = _shell.DuplicateTabAsync(tab);
        }
    }

    private void OnTabCopyUrlMenu(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab && !tab.IsHome)
        {
            try
            {
                Clipboard.SetText(tab.Url);
                ShowToast("已复制链接");
            }
            catch (Exception)
            {
                ShowToast("无法复制链接");
            }
        }
    }

    private void OnTabReaderMenu(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab)
        {
            _ = _shell.ToggleReaderAsync(tab);
        }
    }

    private void OnTabCloseMenu(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab)
        {
            _ = _shell.CloseTabAsync(tab);
        }
    }

    private void OnTabCloseOthersMenu(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab)
        {
            _ = _shell.CloseOtherTabsAsync(tab);
        }
    }

    private void OnTabCloseRightMenu(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab)
        {
            _ = _shell.CloseTabsToRightAsync(tab);
        }
    }

    private async Task OpenNewTabAsync(bool isPrivate)
    {
        await _shell.NewTabAsync(isPrivate: isPrivate);
        SyncChrome(forceHomeBind: true);
        if (!isPrivate)
        {
            AddressBox.Focus();
            AddressBox.SelectAll();
        }
    }

    private void OnNewTabClick(object sender, RoutedEventArgs e) => _ = OpenNewTabAsync(isPrivate: false);

    private void OnNewPrivateTabClick(object sender, RoutedEventArgs e) => _ = OpenNewTabAsync(isPrivate: true);

    private void OnNewTabMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        _ = OpenNewTabAsync(isPrivate: false);
    }

    private void OnNewPrivateTabMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        _ = OpenNewTabAsync(isPrivate: true);
    }

    private void OnReopenClosedMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        _ = _shell.ReopenClosedTabAsync();
    }

    // ------------------------------------------------------------ navigation

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (_shell.ActiveTab is { } tab)
        {
            _shell.GoBack(tab);
        }
    }

    private void OnForwardClick(object sender, RoutedEventArgs e)
    {
        if (_shell.ActiveTab is { } tab)
        {
            _shell.GoForward(tab);
        }
    }

    private void OnReloadClick(object sender, RoutedEventArgs e)
    {
        if (_shell.ActiveTab is not { } tab)
        {
            return;
        }

        if (tab.IsLoading)
        {
            _shell.Stop(tab);
        }
        else
        {
            _shell.Reload(tab);
        }
    }

    private void OnHomeClick(object sender, RoutedEventArgs e)
    {
        if (_shell.ActiveTab is { } tab)
        {
            _shell.ShowHome(tab);
            _homeDirty = true;
            SyncChrome(forceHomeBind: true);
        }
    }

    private void OnReloadCrashClick(object sender, RoutedEventArgs e)
    {
        if (_shell.PaneTab(0) is { } tab)
        {
            _shell.ReloadTabForCrash(tab);
        }
    }

    // ----------------------------------------------------------- address bar

    private void OnAddressFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        AddressBox.SelectAll();
        if (AddressBox.Text.Length > 0)
        {
            ShowSuggestions(AddressBox.Text);
        }

        UpdateAddressGhost();
    }

    private void OnAddressLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _suggestionCloseTimer.Stop();
        _suggestionCloseTimer.Start();
        AddressGhost.Text = string.Empty;
    }

    private void OnAddressTextChanged(object sender, TextChangedEventArgs e)
    {
        AddressHint.Visibility = AddressBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_syncingAddress)
        {
            return;
        }

        if (!AddressBox.IsKeyboardFocusWithin)
        {
            return;
        }

        ShowSuggestions(AddressBox.Text);
        UpdateAddressGhost();
    }

    private void ShowSuggestions(string text)
    {
        if (text.Trim().Length == 0)
        {
            SuggestionPopup.IsOpen = false;
            SuggestionList.ItemsSource = null;
            return;
        }

        var suggestions = _shell.Suggest(text);
        SuggestionList.ItemsSource = suggestions;
        SuggestionList.SelectedIndex = -1;
        // The surface follows the address capsule instead of the fixed 560 px it used to have.
        SuggestionSurface.Width = Math.Max(460, AddressCapsule.ActualWidth);
        SuggestionPopup.HorizontalOffset = 0;
        SuggestionPopup.IsOpen = suggestions.Count > 0;
    }

    private OmniSuggestion? SelectedSuggestion =>
        SuggestionPopup.IsOpen ? SuggestionList.SelectedItem as OmniSuggestion : null;

    private OmniSuggestion? CompletionSuggestion
    {
        get
        {
            if (!SuggestionPopup.IsOpen)
            {
                return null;
            }

            if (SelectedSuggestion is { } selected && !string.IsNullOrEmpty(selected.Completion))
            {
                return selected;
            }

            return SuggestionList.Items.OfType<OmniSuggestion>()
                .FirstOrDefault(item => !string.IsNullOrEmpty(item.Completion));
        }
    }

    private void UpdateAddressGhost()
    {
        var suggestion = CompletionSuggestion;
        if (suggestion is null || !AddressBox.IsKeyboardFocusWithin ||
            AddressBox.CaretIndex != AddressBox.Text.Length)
        {
            AddressGhost.Inlines.Clear();
            return;
        }

        AddressGhost.Inlines.Clear();
        AddressGhost.Inlines.Add(new System.Windows.Documents.Run(AddressBox.Text)
        {
            Foreground = Brushes.Transparent,
        });
        AddressGhost.Inlines.Add(new System.Windows.Documents.Run(suggestion.Completion)
        {
            Foreground = (Brush)FindResource("Brush_text_secondary"),
        });
    }

    private void AcceptCompletion(string completion)
    {
        AddressBox.Text += completion;
        AddressBox.CaretIndex = AddressBox.Text.Length;
        SuggestionPopup.IsOpen = false;
        AddressGhost.Inlines.Clear();
    }

    private async void OnAddressKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when SuggestionPopup.IsOpen:
                SuggestionList.SelectedIndex = Math.Min(
                    SuggestionList.SelectedIndex + 1, SuggestionList.Items.Count - 1);
                UpdateAddressGhost();
                e.Handled = true;
                break;
            case Key.Up when SuggestionPopup.IsOpen:
                SuggestionList.SelectedIndex = Math.Max(SuggestionList.SelectedIndex - 1, 0);
                UpdateAddressGhost();
                e.Handled = true;
                break;
            case Key.Right when AddressBox.CaretIndex == AddressBox.Text.Length:
                if (CompletionSuggestion is { } completion)
                {
                    AcceptCompletion(completion.Completion);
                    e.Handled = true;
                }

                break;
            case Key.Escape:
                SuggestionPopup.IsOpen = false;
                AddressGhost.Inlines.Clear();
                if (_shell.ActiveTab is { } active)
                {
                    _syncingAddress = true;
                    AddressBox.Text = active.AddressText;
                    _syncingAddress = false;
                }

                e.Handled = true;
                break;
            case Key.Tab when CompletionSuggestion is { } tabCompletion:
                AcceptCompletion(tabCompletion.Completion);
                e.Handled = true;
                break;
            case Key.Delete when (Keyboard.Modifiers & ModifierKeys.Shift) != 0:
                if (SelectedSuggestion is { Kind: SuggestionKind.History } history)
                {
                    _shell.History.Remove(history.Url);
                    _shell.History.Save();
                    ShowSuggestions(AddressBox.Text);
                    ShowToast("已从记录中移除");
                    e.Handled = true;
                }

                break;
            case Key.Enter:
                await SubmitAddressAsync();
                e.Handled = true;
                break;
        }
    }

    private async Task SubmitAddressAsync()
    {
        if (_shell.ActiveTab is not { } tab)
        {
            return;
        }

        var target = SelectedSuggestion?.Url ?? AddressBox.Text;

        SuggestionPopup.IsOpen = false;
        SuggestionList.SelectedIndex = -1;
        AddressGhost.Inlines.Clear();
        _syncingAddress = true;
        AddressBox.Text = target;
        AddressBox.CaretIndex = AddressBox.Text.Length;
        _syncingAddress = false;
        await _shell.NavigateAsync(tab, target);
        _homeDirty = true;
        SyncChrome(forceHomeBind: false);
    }

    private void OnSuggestionSelection(object sender, SelectionChangedEventArgs e) => UpdateAddressGhost();

    private async void OnSuggestionClick(object sender, MouseButtonEventArgs e)
    {
        if (SuggestionList.SelectedItem is OmniSuggestion suggestion)
        {
            await SubmitAddressAsync();
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------- reader etc

    private async void OnReaderClick(object sender, RoutedEventArgs e) => await ToggleReaderAsync();

    private async void OnReaderMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        await ToggleReaderAsync();
    }

    private async Task ToggleReaderAsync()
    {
        if (_shell.ActiveTab is not { } tab)
        {
            return;
        }

        await _shell.ToggleReaderAsync(tab);
        SyncChrome(forceHomeBind: false);
    }

    private async void OnDesktopMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        if (_shell.ActiveTab is { } tab)
        {
            await _shell.ToggleDesktopAsync(tab);
            SyncChrome(forceHomeBind: false);
        }
    }

    private void OnStarClick(object sender, RoutedEventArgs e)
    {
        if (_shell.ActiveTab is not { } tab)
        {
            return;
        }

        if (tab.IsHome)
        {
            ShowToast("请先打开网页");
            return;
        }

        if (!_shell.Bookmarks.Contains(tab.Url))
        {
            _shell.AddBookmark(tab);
        }

        PopulateStar(tab);
        OpenFlyout(StarPopup);
    }

    private void PopulateStar(BrowserTab tab)
    {
        var bookmark = _shell.Bookmarks.Find(tab.Url);
        StarTitleBox.Text = bookmark?.Title ?? tab.DisplayTitle;
        StarFavoriteBox.IsChecked = bookmark?.IsFavorite == true;

        StarFolderBox.Items.Clear();
        StarFolderBox.Items.Add(new FolderChoice(string.Empty, "书签栏"));
        foreach (var folder in _shell.Bookmarks.Folders)
        {
            StarFolderBox.Items.Add(new FolderChoice(folder.Id, folder.Name));
        }

        var selected = StarFolderBox.Items.Cast<FolderChoice>()
            .FirstOrDefault(choice => choice.Id == (bookmark?.FolderId ?? string.Empty));
        StarFolderBox.SelectedItem = selected ?? StarFolderBox.Items[0];
    }

    private void OnSaveStar(object sender, RoutedEventArgs e)
    {
        if (_shell.ActiveTab is not { } tab || tab.IsHome)
        {
            StarPopup.IsOpen = false;
            return;
        }

        var folderId = (StarFolderBox.SelectedItem as FolderChoice)?.Id ?? string.Empty;
        _shell.AddBookmark(tab, StarTitleBox.Text, folderId, StarFavoriteBox.IsChecked == true);
        StarPopup.IsOpen = false;
        _homeDirty = true;
        SyncChrome(forceHomeBind: false);
    }

    private void OnRemoveStar(object sender, RoutedEventArgs e)
    {
        if (_shell.ActiveTab is { } tab && !tab.IsHome)
        {
            _shell.RemoveBookmark(new Bookmark { Url = tab.Url });
            StarPopup.IsOpen = false;
            _homeDirty = true;
            SyncChrome(forceHomeBind: false);
        }
    }

    private void OnCloseStar(object sender, RoutedEventArgs e) => StarPopup.IsOpen = false;

    // --------------------------------------------------------------- zoom

    private void OnZoomIn(object sender, RoutedEventArgs e)
    {
        _shell.ZoomIn();
        SyncChrome(forceHomeBind: false);
        if (SitePopup.IsOpen)
        {
            UpdateShield();
        }
    }

    private void OnZoomOut(object sender, RoutedEventArgs e)
    {
        _shell.ZoomOut();
        SyncChrome(forceHomeBind: false);
        if (SitePopup.IsOpen)
        {
            UpdateShield();
        }
    }

    private void OnZoomReset(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        _shell.ResetZoom();
        SyncChrome(forceHomeBind: false);
    }

    // ------------------------------------------------------------------- find

    private void OnFindMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        OpenFind();
    }

    private void OpenFind()
    {
        if (_shell.ActiveTab?.Core is null)
        {
            ShowToast("请先打开一个网页");
            return;
        }

        FindPopup.IsOpen = true;
        PositionOverlays();
        FindBox.Focus();
        FindBox.SelectAll();
        if (FindBox.Text.Length > 0)
        {
            _shell.Find(FindBox.Text);
            _findTimer.Start();
        }
    }

    private void OnFindTextChanged(object sender, TextChangedEventArgs e)
    {
        FindHint.Visibility = FindBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (FindBox.Text.Length == 0)
        {
            _shell.StopFind();
            FindCount.Text = string.Empty;
            _findTimer.Stop();
            return;
        }

        _shell.Find(FindBox.Text);
        _findTimer.Start();
        UpdateFindCount();
    }

    private void OnFindCaseChanged(object sender, RoutedEventArgs e)
    {
        _shell.SetFindCaseSensitive(FindCaseButton.IsChecked == true);
        if (FindBox.Text.Length > 0)
        {
            _shell.Find(FindBox.Text);
            _findTimer.Start();
        }
    }

    private void UpdateFindCount()
    {
        var find = _shell.ActiveTab?.Core?.Find;
        if (find is null)
        {
            FindCount.Text = string.Empty;
            return;
        }

        var count = find.MatchCount;
        FindCount.Text = count > 0 ? $"{find.ActiveMatchIndex + 1}/{count}" : "无结果";
    }

    private void OnFindNext(object sender, RoutedEventArgs e) => _shell.FindNext();

    private void OnFindPrevious(object sender, RoutedEventArgs e) => _shell.FindPrevious();

    private void OnFindClose(object sender, RoutedEventArgs e) => CloseFind();

    private void CloseFind()
    {
        _findTimer.Stop();
        _shell.StopFind();
        FindPopup.IsOpen = false;
        FindBox.Text = string.Empty;
    }

    private void OnFindKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                {
                    _shell.FindPrevious();
                }
                else
                {
                    _shell.FindNext();
                }

                e.Handled = true;
                break;
            case Key.Escape:
                CloseFind();
                e.Handled = true;
                break;
        }
    }

    // --------------------------------------------------------------- flyouts

    private void OnMenuClick(object sender, RoutedEventArgs e) => OpenFlyout(MenuPopup);

    private void OnShieldClick(object sender, RoutedEventArgs e)
    {
        UpdateShield();
        OpenFlyout(SitePopup);
    }

    private void OnDownloadsClick(object sender, RoutedEventArgs e)
    {
        UpdateDownloadBadge();
        ShowOverlay(Overlay.Downloads);
    }

    private static void OpenFlyout(System.Windows.Controls.Primitives.Popup popup)
    {
        popup.IsOpen = false;
        Application.Current.Dispatcher.BeginInvoke(
            new Action(() => popup.IsOpen = true), DispatcherPriority.Background);
    }

    private void OnAllowSiteToggle(object sender, RoutedEventArgs e)
    {
        if (_shell.ActiveTab is not { } tab)
        {
            return;
        }

        var desired = AllowSiteBox.IsChecked == true;
        if (desired != _shell.IsSiteAllowed)
        {
            _shell.ToggleSiteAllow(tab);
            UpdateShield();
        }
    }

    // ---------------------------------------------------------------- panels

    private void OnSettingsMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        ShowOverlay(Overlay.Settings);
    }

    private void OnLibraryMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        ShowOverlay(Overlay.Library);
    }

    private void OnDownloadsMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        ShowOverlay(Overlay.Downloads);
    }

    private void ShowOverlay(Overlay overlay)
    {
        _overlay = overlay;
        SettingsContent.Visibility = overlay == Overlay.Settings ? Visibility.Visible : Visibility.Collapsed;
        LibraryContent.Visibility = overlay == Overlay.Library ? Visibility.Visible : Visibility.Collapsed;
        DownloadsContent.Visibility = overlay == Overlay.Downloads ? Visibility.Visible : Visibility.Collapsed;
        ExtensionsContent.Visibility = overlay == Overlay.Extensions ? Visibility.Visible : Visibility.Collapsed;
        // The extension manager needs room for permission rows next to the enable toggle.
        Sheet.Width = overlay == Overlay.Extensions ? 560 : 430;

        switch (overlay)
        {
            case Overlay.Settings:
                SheetTitle.Text = "设置";
                PopulateSettings();
                break;
            case Overlay.Library:
                SheetTitle.Text = "书签与浏览记录";
                PopulateLibrary();
                break;
            case Overlay.Downloads:
                SheetTitle.Text = "下载";
                UpdateDownloadsChrome();
                break;
            case Overlay.Extensions:
                SheetTitle.Text = "扩展程序";
                PopulateExtensions();
                break;
        }

        OverlayPopup.IsOpen = true;
        PositionOverlays();
    }

    private void CloseOverlay()
    {
        OverlayPopup.IsOpen = false;
        _overlay = Overlay.None;
    }

    private void OnScrimClick(object sender, MouseButtonEventArgs e)
    {
        CloseOverlay();
        e.Handled = true;
    }

    private void OnSheetClose(object sender, RoutedEventArgs e) => CloseOverlay();

    /// <summary>Forces open popups to re-evaluate against the moved/rescaled placement target.</summary>
    private void RefreshPopupPositions()
    {
        PositionOverlays();
        foreach (var popup in new[] { OverlayPopup, SuggestionPopup, FindPopup, ToastPopup, MenuPopup, StarPopup })
        {
            if (!popup.IsOpen)
            {
                continue;
            }

            var offset = popup.HorizontalOffset;
            popup.HorizontalOffset = offset + 0.1;
            popup.HorizontalOffset = offset;
        }
    }

    private void OnWindowStateChanged()
    {
        if (WindowState == WindowState.Minimized)
        {
            SuspendFloatingSurfaces();
        }
        else
        {
            RefreshPopupPositions();
        }
    }

    /// <summary>
    /// Closes the popups that would otherwise float over whatever app the user switched to. The
    /// overlay/find state is remembered so returning to the window restores the same sheet.
    /// </summary>
    private void SuspendFloatingSurfaces()
    {
        _findSuspended = FindPopup.IsOpen;
        _overlaySuspended = OverlayPopup.IsOpen;
        SuggestionPopup.IsOpen = false;
        MenuPopup.IsOpen = false;
        StarPopup.IsOpen = false;
        SitePopup.IsOpen = false;
        ProfilePopup.IsOpen = false;
        FindPopup.IsOpen = false;
        OverlayPopup.IsOpen = false;
        ToastPopup.IsOpen = false;
        UpdateAddressGhost();
    }

    private void ResumeFloatingSurfaces()
    {
        if (_overlaySuspended && _overlay != Overlay.None)
        {
            OverlayPopup.IsOpen = true;
            PositionOverlays();
        }

        if (_findSuspended)
        {
            FindPopup.IsOpen = true;
            PositionOverlays();
        }

        _overlaySuspended = false;
        _findSuspended = false;
    }

    private void PositionOverlays()
    {
        if (ContentArea.ActualWidth <= 0 || ContentArea.ActualHeight <= 0)
        {
            return;
        }

        OverlayRoot.Width = ContentArea.ActualWidth;
        OverlayRoot.Height = ContentArea.ActualHeight;

        FindPopup.HorizontalOffset = Math.Max(0, ContentArea.ActualWidth - 456);
        FindPopup.VerticalOffset = 10;

        ToastPopup.HorizontalOffset = Math.Max(24, (ContentArea.ActualWidth / 2) - 150);
        ToastPopup.VerticalOffset = Math.Max(24, ContentArea.ActualHeight - 92);
    }

    private void PopulateSettings()
    {
        _syncingSettings = true;
        try
        {
            ThemeBox.SelectedIndex = (int)_shell.Settings.Theme;
            EngineBox.SelectedIndex = (int)_shell.Settings.Engine;
            TrackingBox.SelectedIndex = (int)_shell.Settings.TrackingPrevention;
            WallpaperBox.SelectedIndex = (int)_shell.Settings.WallpaperMode;
            BudgetBox.SelectedItem = _shell.Settings.LiveTabBudget;
            BlockBox.IsChecked = _shell.AdsBlockEnabled;
            CleanupBox.IsChecked = _shell.Settings.CosmeticCleanupEnabled;
            SecureConnectionsBox.IsChecked = _shell.Settings.AlwaysUseSecureConnections;
            DoNotTrackBox.IsChecked = _shell.Settings.SendDoNotTrack;
            AutofillBox.IsChecked = _shell.Settings.AutofillEnabled;
            ClearOnExitBox.IsChecked = _shell.Settings.ClearOnExit;
            MemorySaverBox.IsChecked = _shell.Settings.TabHibernationEnabled;
            RestoreSessionBox.IsChecked = _shell.Settings.RestoreSessionOnLaunch;
            QuickSitesBox.IsChecked = _shell.Settings.ShowQuickSites;
            AddressSuggestionsBox.IsChecked = _shell.Settings.AddressSuggestionsEnabled;
            ReaderSizeText.Text = _shell.Settings.Reader.FontSize + "px";
            PaperBox.SelectedIndex = (int)_shell.Settings.Reader.Paper;
            UpdateWallpaperControls();
            UpdateDefaultBrowserStatus();
            UpdateExtensionsSummary();
            UpdateAccountChrome();
            AutoUpdateBox.IsChecked = _shell.Settings.AutoUpdateEnabled;
            UpdateUpdateStatus();
            _ = _shell.RefreshExtensionsAsync();
            BudgetBox.IsEnabled = _shell.Settings.TabHibernationEnabled;
            MemoryStateText.Text = _shell.MemoryStateLabel;
            SettingsProfileBox.ItemsSource = null;
            SettingsProfileBox.ItemsSource = _shell.Settings.Profiles;
            SettingsProfileBox.SelectedItem = _shell.ActiveProfile;
            UpdateProfileChrome();
            AllowList.ItemsSource = null;
            AllowList.ItemsSource = _shell.Settings.BlockAllowHosts;
            AboutText.Text = $"卓阅浏览器 Windows 桌面版\n"
                             + $"拦截规则 {_shell.Rules.RuleCount:N0} 条 · 站点 {_shell.Rules.HostCount:N0} 个\n"
                             + $"数据目录 {AppPaths.Root}";
        }
        finally
        {
            _syncingSettings = false;
        }
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSettings)
        {
            return;
        }

        _shell.SetTheme((ThemeMode)ThemeBox.SelectedIndex);
        // The new-tab page repaints itself on ThemeService.Changed; the flag only keeps the
        // home binding in sync on the next chrome pass.
        _homeDirty = true;
    }

    private void OnEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSettings)
        {
            return;
        }

        _shell.SetSearchEngine((SearchEngine)EngineBox.SelectedIndex);
    }

    private void OnTrackingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSettings)
        {
            return;
        }

        _shell.SetTrackingPrevention((TrackingPreventionLevel)TrackingBox.SelectedIndex);
    }

    private void OnBudgetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSettings || BudgetBox.SelectedItem is not int budget)
        {
            return;
        }

        _shell.SetLiveTabBudget(budget);
        UpdateMemoryState();
    }

    private void OnBlockToggle(object sender, RoutedEventArgs e) =>
        _shell.SetAdsBlockEnabled(BlockBox.IsChecked == true);

    private void OnCleanupToggle(object sender, RoutedEventArgs e) =>
        _shell.SetCosmeticCleanup(CleanupBox.IsChecked == true);

    private void OnSecureConnectionsToggle(object sender, RoutedEventArgs e) =>
        _shell.SetSecureConnections(SecureConnectionsBox.IsChecked == true);

    private void OnDoNotTrackToggle(object sender, RoutedEventArgs e) =>
        _shell.SetDoNotTrack(DoNotTrackBox.IsChecked == true);

    private void OnAutofillToggle(object sender, RoutedEventArgs e) =>
        _shell.SetAutofill(AutofillBox.IsChecked == true);

    private void OnClearOnExitToggle(object sender, RoutedEventArgs e) =>
        _shell.SetClearOnExit(ClearOnExitBox.IsChecked == true);

    private void OnMemorySaverToggle(object sender, RoutedEventArgs e)
    {
        _shell.SetMemorySaver(MemorySaverBox.IsChecked == true);
        UpdateMemoryState();
    }

    private void OnRestoreSessionToggle(object sender, RoutedEventArgs e) =>
        _shell.SetRestoreSession(RestoreSessionBox.IsChecked == true);

    private void OnQuickSitesToggle(object sender, RoutedEventArgs e)
    {
        _shell.SetShowQuickSites(QuickSitesBox.IsChecked == true);
        _homeDirty = true;
        HomePage.RefreshChrome();
        HomePage2.RefreshChrome();
    }

    private void OnAddressSuggestionsToggle(object sender, RoutedEventArgs e) =>
        _shell.SetAddressSuggestions(AddressSuggestionsBox.IsChecked == true);

    private void OnWallpaperChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSettings || _suppressWallpaperPrompt)
        {
            return;
        }

        var mode = (WallpaperMode)Math.Clamp(WallpaperBox.SelectedIndex, 0, 3);
        if (mode == WallpaperMode.Bing)
        {
            var existing = _shell.BingWallpapers.Find(_shell.Settings.BingWallpaperDate);
            _shell.SetWallpaper(
                WallpaperMode.Bing,
                existing?.FilePath ?? string.Empty,
                pinned: existing is not null && _shell.Settings.BingWallpaperPinned);
            UpdateWallpaperControls();
            _ = RefreshBingAsync(applyLatest: existing is null || !File.Exists(existing.FilePath));
            return;
        }

        if (mode == WallpaperMode.Custom)
        {
            if (!ChooseWallpaperFile(out var path))
            {
                _syncingSettings = true;
                WallpaperBox.SelectedIndex = (int)_shell.Settings.WallpaperMode;
                _syncingSettings = false;
                return;
            }

            _shell.SetWallpaper(WallpaperMode.Custom, StoreCustomWallpaper(path));
        }
        else
        {
            _shell.SetWallpaper(mode, string.Empty);
        }

        UpdateWallpaperControls();
        _homeDirty = true;
        HomePage.RefreshChrome();
        HomePage2.RefreshChrome();
    }

    private void UpdateWallpaperControls()
    {
        var mode = _shell.Settings.WallpaperMode;
        BingPanel.Visibility = mode == WallpaperMode.Bing ? Visibility.Visible : Visibility.Collapsed;
        ChooseWallpaperButton.Content = mode == WallpaperMode.Bing ? "刷新归档" : "选择图片";
        ChooseWallpaperButton.IsEnabled = mode is WallpaperMode.Bing or WallpaperMode.Custom;
        WallpaperLabel.Text = mode switch
        {
            WallpaperMode.Custom => Path.GetFileName(_shell.Settings.WallpaperPath),
            WallpaperMode.Bing => string.IsNullOrEmpty(_shell.Settings.BingWallpaperDate)
                ? "加载必应壁纸…"
                : "必应 · " + BingWallpaperPolicy.DisplayDate(_shell.Settings.BingWallpaperDate),
            WallpaperMode.Accent => "品牌色渐变",
            _ => "浅色/深色纯色背景",
        };
        if (mode == WallpaperMode.Bing)
        {
            PopulateBingList();
        }
    }

    // ----------------------------------------------------- new-tab page intent

    /// <summary>Applies a wallpaper choice made from the new-tab page's 背景 menu.</summary>
    private void OnHomeWallpaperRequested(object? sender, WallpaperMode mode)
    {
        if (mode == WallpaperMode.Custom)
        {
            if (!ChooseWallpaperFile(out var path))
            {
                return;
            }

            _shell.SetWallpaper(WallpaperMode.Custom, StoreCustomWallpaper(path));
        }
        else if (mode == WallpaperMode.Bing)
        {
            // Re-picking Bing keeps the chosen archive date; switching from another source must
            // drop the old image/date so the page cannot paint a stale local file as "Bing".
            var fromBing = _shell.Settings.WallpaperMode == WallpaperMode.Bing;
            _shell.SetWallpaper(
                WallpaperMode.Bing,
                fromBing ? _shell.Settings.WallpaperPath : string.Empty,
                fromBing ? _shell.Settings.BingWallpaperDate : string.Empty);
            _syncingSettings = true;
            WallpaperBox.SelectedIndex = (int)WallpaperMode.Bing;
            _syncingSettings = false;
            UpdateWallpaperControls();
            RefreshHomePages();
            _ = RefreshBingAsync(applyLatest: true);
            return;
        }
        else
        {
            _shell.SetWallpaper(mode, string.Empty);
        }

        _syncingSettings = true;
        WallpaperBox.SelectedIndex = (int)_shell.Settings.WallpaperMode;
        _syncingSettings = false;
        UpdateWallpaperControls();
        RefreshHomePages();
    }

    private void RefreshHomePages()
    {
        _homeDirty = true;
        HomePage.RefreshChrome();
        HomePage2.RefreshChrome();
    }

    private void OnHomeAddQuickSite(object? sender, EventArgs e)
    {
        var dialog = new QuickSiteDialog(null) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _shell.AddQuickSite(dialog.SiteTitle, dialog.SiteUrl);
        RefreshHomePages();
    }

    private void OnQuickSitesReset(object sender, RoutedEventArgs e) => _shell.ResetQuickSites();

    private void OnHomeEditQuickSite(object? sender, QuickSite site)
    {
        var dialog = new QuickSiteDialog(site) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (dialog.DeleteRequested)
        {
            _shell.RemoveQuickSite(site.Url);
        }
        else
        {
            _shell.UpdateQuickSite(site.Url, dialog.SiteTitle, dialog.SiteUrl);
        }

        RefreshHomePages();
    }

    private void PopulateBingList()
    {
        var rows = _shell.BingWallpapers.Entries
            .Select(record => new BingRow(
                record,
                BingWallpaperPolicy.DisplayTitle(record),
                BingWallpaperPolicy.DisplayDate(record.Date) +
                (string.IsNullOrWhiteSpace(record.Copyright) ? string.Empty : " · " + record.Copyright)))
            .ToList();
        BingList.ItemsSource = rows;
    }

    private async Task RefreshBingAsync(bool applyLatest)
    {
        WallpaperLabel.Text = "正在加载必应壁纸…";
        var archive = await _bingWallpapers.FetchArchiveAsync();
        if (archive.Count == 0)
        {
            WallpaperLabel.Text = "必应壁纸加载失败";
            ShowToast("无法获取必应壁纸（网络不可用？）");
            return;
        }

        _shell.RememberBingArchive(archive);
        PopulateBingList();
        if (applyLatest)
        {
            // Re-fetching on startup must not re-apply (and toast) the image already on screen.
            var alreadyShown = string.Equals(
                    archive[0].Date,
                    _shell.Settings.BingWallpaperDate,
                    StringComparison.Ordinal) &&
                File.Exists(_shell.Settings.WallpaperPath);
            if (!alreadyShown)
            {
                await ApplyBingAsync(archive[0]);
            }
            else
            {
                UpdateWallpaperControls();
            }
        }
        else
        {
            ShowToast($"已更新 {archive.Count} 张必应壁纸");
        }
    }

    private async Task ApplyBingAsync(BingWallpaper wallpaper)
    {
        WallpaperLabel.Text = "正在下载必应壁纸…";
        var path = await _bingWallpapers.DownloadAsync(wallpaper);
        if (string.IsNullOrEmpty(path))
        {
            WallpaperLabel.Text = "必应壁纸下载失败";
            ShowToast("必应壁纸下载失败");
            return;
        }

        _shell.ApplyBingWallpaper(wallpaper, path);
        PopulateBingList();
        UpdateWallpaperControls();
        _homeDirty = true;
        HomePage.RefreshChrome();
        HomePage2.RefreshChrome();
    }

    private void OnRefreshBing(object sender, RoutedEventArgs e) => _ = RefreshBingAsync(applyLatest: false);

    private void OnBingSelection(object sender, SelectionChangedEventArgs e)
    {
        if (BingList.SelectedItem is not BingRow row)
        {
            return;
        }

        BingList.SelectedIndex = -1;
        if (!string.IsNullOrEmpty(row.Record.FilePath) && File.Exists(row.Record.FilePath))
        {
            _shell.ApplyBingWallpaper(
                new BingWallpaper
                {
                    Date = row.Record.Date,
                    Title = row.Record.Title,
                    Copyright = row.Record.Copyright,
                    ImageUrl = row.Record.ImageUrl,
                },
                row.Record.FilePath,
                pinned: true);
            UpdateWallpaperControls();
            _homeDirty = true;
            HomePage.RefreshChrome();
            return;
        }

        _ = ApplyBingAsync(new BingWallpaper
        {
            Date = row.Record.Date,
            Title = row.Record.Title,
            Copyright = row.Record.Copyright,
            UrlBase = string.Empty,
            ImageUrl = row.Record.ImageUrl,
        });
    }

    private void OnChooseWallpaper(object sender, RoutedEventArgs e)
    {
        if (_shell.Settings.WallpaperMode == WallpaperMode.Bing)
        {
            _ = RefreshBingAsync(applyLatest: false);
            return;
        }

        if (!ChooseWallpaperFile(out var path))
        {
            return;
        }

        _shell.SetWallpaper(WallpaperMode.Custom, path);
        _syncingSettings = true;
        WallpaperBox.SelectedIndex = (int)WallpaperMode.Custom;
        _syncingSettings = false;
        UpdateWallpaperControls();
        _homeDirty = true;
        HomePage.RefreshChrome();
        HomePage2.RefreshChrome();
    }

    /// <summary>
    /// Copies a user-chosen image into the state folder and caps its long edge. Storing the raw
    /// external path broke as soon as the file moved or lived on a removable/network drive.
    /// </summary>
    private static string StoreCustomWallpaper(string source)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(source);
            image.DecodePixelWidth = 2560;
            image.EndInit();
            image.Freeze();

            var folder = AppPaths.WallpaperCacheFolder;
            var stamp = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(source))))[..12];
            var target = Path.Combine(folder, "custom-" + stamp + ".jpg");

            foreach (var stale in Directory.EnumerateFiles(folder, "custom-*.jpg"))
            {
                if (!stale.Equals(target, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(stale);
                }
            }

            var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(target);
            encoder.Save(stream);
            return target;
        }
        catch (Exception)
        {
            // An unreadable image keeps working through the original path the way it used to.
            return source;
        }
    }

    private bool ChooseWallpaperFile(out string path)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择新标签页背景图片",
            Filter = "图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp|所有文件|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            path = dialog.FileName;
            return true;
        }

        path = string.Empty;
        return false;
    }

    private void OnReaderShrink(object sender, RoutedEventArgs e)
    {
        _shell.UpdateReaderSettings(reader => reader.Shrink());
        ReaderSizeText.Text = _shell.Settings.Reader.FontSize + "px";
    }

    private void OnReaderGrow(object sender, RoutedEventArgs e)
    {
        _shell.UpdateReaderSettings(reader => reader.Grow());
        ReaderSizeText.Text = _shell.Settings.Reader.FontSize + "px";
    }

    private void OnPaperChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSettings)
        {
            return;
        }

        var paper = (ReaderPaper)Math.Clamp(PaperBox.SelectedIndex, 0, 2);
        _shell.UpdateReaderSettings(reader => reader.WithPaper(paper));
    }

    private void OnRemoveAllowHost(object sender, RoutedEventArgs e)
    {
        if (AllowList.SelectedItem is not string host)
        {
            return;
        }

        _shell.Settings.BlockHost(host);
        _shell.SaveSettings();
        PopulateSettings();
        UpdateShield();
    }

    private void OnClearAllowHosts(object sender, RoutedEventArgs e)
    {
        _shell.Settings.BlockAllowHosts.Clear();
        _shell.SaveSettings();
        PopulateSettings();
        UpdateShield();
    }

    private void OnClearHistory(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "清除全部浏览记录？此操作不可撤销。", "卓阅浏览器",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        _shell.ClearHistory();
        _homeDirty = true;
        if (_overlay == Overlay.Library)
        {
            PopulateLibrary();
        }
    }

    private async void OnClearSiteData(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "清除 Cookie、缓存与站点权限？已登录的网站需要重新登录。", "卓阅浏览器",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        await _shell.ClearBrowsingDataAsync(
            BrowsingDataKinds.Cookies | BrowsingDataKinds.Cache | BrowsingDataKinds.SiteSettings);
        PopulateSettings();
        UpdateShield();
    }

    private void OnClearPermissions(object sender, RoutedEventArgs e)
    {
        _shell.Settings.PermissionGrants.Clear();
        _shell.SaveSettings();
        ShowToast("已清除站点权限");
    }

    private void UpdateDefaultBrowserStatus()
    {
        DefaultBrowserStatus.Text = DefaultBrowserService.IsDefaultBrowser
            ? "当前已是默认浏览器。"
            : DefaultBrowserService.IsRegistered()
                ? "已登记为可选浏览器，但 Windows 尚未把 http/https 指向本应用；请在系统设置中确认默认应用。"
                : "尚未注册为默认浏览器。注册后可接收 http/https 链接与本地 HTML 文件。";
    }

    private void UpdateAccountChrome()
    {
        if (_account.IsLoggedIn && _account.User is { } user)
        {
            AccountStatus.Text = "已登录：" + user;
            if (AccountEmailBox.Text.Length == 0)
            {
                AccountEmailBox.Text = user.Email;
            }

            if (AccountNameBox.Text.Length == 0)
            {
                AccountNameBox.Text = user.DisplayName;
            }
        }
        else
        {
            AccountStatus.Text = "未登录。可注册/登录账号，跨设备同步设置。";
        }

        if (AccountBookmarkStatus.Text.Length == 0)
        {
            AccountBookmarkStatus.Text = _account.IsLoggedIn ? "书签同步：等待同步" : "书签同步：未登录";
        }

        if (ExtensionSyncStatus.Text.Length == 0)
        {
            ExtensionSyncStatus.Text = _account.IsLoggedIn ? "扩展同步：等待同步" : "扩展同步：未登录";
        }
    }

    private async Task DelayedAccountSyncAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            await SyncAccountAsync(manual: false);
        }
        catch (Exception)
        {
            // Background sync is best-effort.
        }
    }

    private async Task RunAccountActionAsync(Func<Task<(bool Ok, string Message)>> action)
    {
        if (Interlocked.Exchange(ref _accountBusy, 1) == 1)
        {
            return;
        }

        try
        {
            AccountMessage.Text = "正在处理…";
            var (ok, message) = await action();
            AccountMessage.Text = message;
            if (ok)
            {
                UpdateAccountChrome();
                if (_account.IsLoggedIn)
                {
                    await SyncAccountAsync(manual: false);
                }
            }
        }
        catch (Exception ex)
        {
            AccountMessage.Text = "操作失败：" + ex.Message;
        }
        finally
        {
            Interlocked.Exchange(ref _accountBusy, 0);
        }
    }

    private async void OnAccountLogin(object sender, RoutedEventArgs e)
    {
        var email = AccountEmailBox.Text.Trim();
        var password = AccountPasswordBox.Password;
        if (email.Length == 0 || password.Length == 0)
        {
            AccountMessage.Text = "请输入邮箱与密码";
            return;
        }

        await RunAccountActionAsync(() => _account.LoginAsync(email, password));
    }

    private async void OnAccountRegister(object sender, RoutedEventArgs e)
    {
        var email = AccountEmailBox.Text.Trim();
        var password = AccountPasswordBox.Password;
        var name = AccountNameBox.Text.Trim();
        if (email.Length == 0 || password.Length == 0)
        {
            AccountMessage.Text = "请输入邮箱与密码";
            return;
        }

        await RunAccountActionAsync(() => _account.RegisterAsync(email, password, name));
    }

    private async void OnSendOtp(object sender, RoutedEventArgs e)
    {
        var email = AccountEmailBox.Text.Trim();
        if (email.Length == 0)
        {
            AccountMessage.Text = "请输入邮箱";
            return;
        }

        await RunAccountActionAsync(() => _account.SendOtpAsync(email));
    }

    private async void OnVerifyOtp(object sender, RoutedEventArgs e)
    {
        var email = AccountEmailBox.Text.Trim();
        var code = AccountCodeBox.Text.Trim();
        var name = AccountNameBox.Text.Trim();
        if (email.Length == 0 || code.Length == 0)
        {
            AccountMessage.Text = "请输入邮箱与验证码";
            return;
        }

        await RunAccountActionAsync(() => _account.VerifyOtpAsync(email, code, name));
    }

    private async void OnAccountLogout(object sender, RoutedEventArgs e)
    {
        await _account.LogoutAsync();
        AccountMessage.Text = "已退出账号";
        AccountPasswordBox.Clear();
        UpdateAccountChrome();
    }

    private async void OnAccountSync(object sender, RoutedEventArgs e) =>
        await SyncAccountAsync(manual: true);

    private async Task SyncBookmarksAsync()
    {
        if (!_account.IsLoggedIn)
        {
            AccountBookmarkStatus.Text = "书签同步：未登录";
            return;
        }

        try
        {
            var hadLocalChanges = _shell.BookmarksDirty;
            var (remote, pullError) = await _account.PullBookmarksAsync();
            var baseVersion = remote?.Version ?? 0;
            if (remote is not null && remote.PayloadJson.Length > 0)
            {
                _shell.MergeRemoteBookmarks(remote.PayloadJson);
            }

            // A device with nothing local to contribute must not rewrite the shared document; an
            // unconditional push is what let a stale Windows view clobber newer remote state. The
            // pulled version still has to be acknowledged, otherwise every later edit would retry
            // from a base the server already moved past.
            if (!hadLocalChanges)
            {
                _shell.MarkBookmarksSynced(baseVersion);
                AccountBookmarkStatus.Text = remote?.PayloadJson.Length > 0
                    ? "书签同步：已是最新"
                    : pullError is null ? "书签同步：已是最新" : "书签同步：" + pullError;
                return;
            }

            var payload = _shell.BuildBookmarksSyncPayload();
            var pushed = await _account.PushBookmarksAsync(payload, baseVersion);
            if (pushed.Conflict is { } conflict)
            {
                if (conflict.PayloadJson.Length > 0)
                {
                    _shell.MergeRemoteBookmarks(conflict.PayloadJson);
                }

                var retry = await _account.PushBookmarksAsync(
                    _shell.BuildBookmarksSyncPayload(), conflict.Version);
                if (retry.Ok)
                {
                    _shell.MarkBookmarksSynced(retry.Version);
                    AccountBookmarkStatus.Text = "书签同步：已完成";
                }
                else
                {
                    AccountBookmarkStatus.Text = "书签同步：" + (retry.Error ?? "版本冲突");
                }

                return;
            }

            if (pushed.Ok)
            {
                _shell.MarkBookmarksSynced(pushed.Version);
                AccountBookmarkStatus.Text = "书签同步：已完成";
            }
            else
            {
                AccountBookmarkStatus.Text = "书签同步：" + (pushed.Error ?? pullError ?? "失败");
            }
        }
        catch (Exception ex)
        {
            AccountBookmarkStatus.Text = "书签同步失败：" + ex.Message;
        }
    }

    /// <summary>
    /// Extensions scope: pull, merge, push with one conflict retry, exactly like bookmarks. Code
    /// never travels — only identity plus the user's enable/host choices, so a device that lacks
    /// the extension keeps a "来自其他设备" row instead of installing anything silently.
    /// </summary>
    private void OnExtensionStateChanged(object? sender, EventArgs e)
    {
        if (!_account.IsLoggedIn || _smoke)
        {
            return;
        }

        // Collapse install → reload → toggle bursts into one scope push.
        _extensionSyncTimer.Stop();
        _extensionSyncTimer.Start();
    }

    private async Task RunExtensionSyncAsync()
    {
        if (!_account.IsLoggedIn || Interlocked.Exchange(ref _extensionSyncRunning, 1) == 1)
        {
            return;
        }

        _lastExtensionSyncAttemptUtc = DateTime.UtcNow;
        try
        {
            await SyncExtensionsAsync();
            if (_overlay == Overlay.Settings)
            {
                UpdateExtensionsSummary();
            }
        }
        catch (Exception ex)
        {
            ExtensionSyncStatus.Text = "扩展同步失败：" + ex.Message;
        }
        finally
        {
            Interlocked.Exchange(ref _extensionSyncRunning, 0);
        }
    }

    /// <summary>Pull on window activation / every five minutes, throttled to one attempt a minute.</summary>
    private async Task PullExtensionsIfDueAsync()
    {
        if (!_account.IsLoggedIn || _smoke)
        {
            return;
        }

        if (DateTime.UtcNow - _lastExtensionSyncAttemptUtc < TimeSpan.FromSeconds(60))
        {
            return;
        }

        await RunExtensionSyncAsync();
    }

    private async Task SyncExtensionsAsync()
    {
        if (!_account.IsLoggedIn)
        {
            ExtensionSyncStatus.Text = "扩展同步：未登录";
            return;
        }

        try
        {
            var (remote, pullError) = await _account.PullExtensionsAsync();
            if (remote is { Supported: false })
            {
                // The scope ships in this build but the deployed Worker does not list it yet.
                ExtensionSyncStatus.Text = "扩展同步：服务端尚未启用 extensions 范围（部署后生效）";
                return;
            }

            var baseVersion = remote?.Version ?? 0;
            if (remote is not null && remote.PayloadJson.Length > 0)
            {
                _shell.MergeRemoteExtensions(remote.PayloadJson);
            }

            var pushed = await _account.PushExtensionsAsync(
                _shell.BuildExtensionsSyncPayload(), baseVersion);
            if (pushed.Conflict is { } conflict)
            {
                if (conflict.PayloadJson.Length > 0)
                {
                    _shell.MergeRemoteExtensions(conflict.PayloadJson);
                }

                var retry = await _account.PushExtensionsAsync(
                    _shell.BuildExtensionsSyncPayload(), conflict.Version);
                if (retry.Ok)
                {
                    _shell.MarkExtensionsSynced(retry.Version);
                    ExtensionSyncStatus.Text = "扩展同步：已完成";
                }
                else
                {
                    ExtensionSyncStatus.Text = "扩展同步：" + (retry.Error ?? "版本冲突");
                }
            }
            else if (pushed.Ok)
            {
                _shell.MarkExtensionsSynced(pushed.Version);
                ExtensionSyncStatus.Text = "扩展同步：已完成";
            }
            else
            {
                ExtensionSyncStatus.Text = "扩展同步：" + (pushed.Error ?? pullError ?? "失败");
            }

            if (_overlay == Overlay.Extensions)
            {
                await _shell.RefreshExtensionsAsync();
                PopulateExtensions();
            }
        }
        catch (Exception ex)
        {
            ExtensionSyncStatus.Text = "扩展同步失败：" + ex.Message;
        }
    }

    private async Task SyncAccountAsync(bool manual)
    {
        if (!_account.IsLoggedIn)
        {
            if (manual)
            {
                AccountMessage.Text = "请先登录账号";
            }

            return;
        }

        if (Interlocked.Exchange(ref _syncBusy, 1) == 1)
        {
            return;
        }

        try
        {
            await SyncBookmarksAsync();
            await SyncExtensionsAsync();
            AccountMessage.Text = "正在同步设置…";
            var (remote, pullError) = await _account.PullSettingsAsync();
            if (remote is not null && remote.PayloadJson.Length > 0)
            {
                // Remember the pulled document (even when it is older) so the push below keeps the
                // fields this shell does not model.
                _shell.RememberRemoteSettingsPayload(remote.PayloadJson, remote.UpdatedAtMs, remote.Version);
            }

            if (remote is not null &&
                remote.PayloadJson.Length > 0 &&
                remote.UpdatedAtMs > _shell.Settings.UpdatedAtMs)
            {
                var applied = _shell.ApplyRemoteSettingsPayload(remote.PayloadJson);
                _shell.MarkSettingsSynced(remote.Version);
                AccountMessage.Text = applied ? "已从云端更新设置" : "云端设置已是最新";
                if (_overlay == Overlay.Settings)
                {
                    PopulateSettings();
                }

                return;
            }

            var payload = _shell.BuildSettingsSyncPayload();
            var pushed = await _account.PushSettingsAsync(
                payload, _shell.Settings.SyncedSettingsVersion);
            if (pushed.Conflict is { } conflict)
            {
                if (conflict.PayloadJson.Length > 0)
                {
                    _shell.RememberRemoteSettingsPayload(
                        conflict.PayloadJson, conflict.UpdatedAtMs, conflict.Version);
                }

                if (conflict.PayloadJson.Length > 0 &&
                    conflict.UpdatedAtMs > _shell.Settings.UpdatedAtMs)
                {
                    var applied = _shell.ApplyRemoteSettingsPayload(conflict.PayloadJson);
                    _shell.MarkSettingsSynced(conflict.Version);
                    AccountMessage.Text = applied ? "已合并云端设置" : "云端设置已是最新";
                    if (_overlay == Overlay.Settings)
                    {
                        PopulateSettings();
                    }

                    return;
                }

                var retry = await _account.PushSettingsAsync(payload, conflict.Version);
                if (retry.Ok)
                {
                    _shell.MarkSettingsSynced(retry.Version);
                    AccountMessage.Text = "设置已同步";
                }
                else
                {
                    AccountMessage.Text = retry.Error ?? "设置同步失败";
                }

                return;
            }

            if (pushed.Ok)
            {
                _shell.MarkSettingsSynced(pushed.Version);
                AccountMessage.Text = "设置已同步";
            }
            else
            {
                AccountMessage.Text = pushed.Error ?? pullError ?? "设置同步失败";
            }
        }
        catch (Exception ex)
        {
            AccountMessage.Text = "同步失败：" + ex.Message;
        }
        finally
        {
            Interlocked.Exchange(ref _syncBusy, 0);
        }
    }

    private async Task DelayedUpdateCheckAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            await CheckForUpdatesAsync(manual: false);
        }
        catch (Exception)
        {
            // A background check must never surface a dialog the user did not ask for.
        }
    }

    private void UpdateUpdateStatus()
    {
        var source = UpdateService.ResolveManifestUrl();
        var last = _shell.Settings.LastUpdateCheckUnix > 0
            ? DateTimeOffset.FromUnixTimeSeconds(_shell.Settings.LastUpdateCheckUnix).ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm")
            : "从未检查";
        UpdateStatus.Text = $"当前版本 {UpdateService.CurrentVersion} · 上次检查：{last}";
        UpdateSourceText.Text = source is null
            ? "未配置更新源。可设置 ZHUOBROWSER_UPDATE_URL，或把 update.json 放在程序目录/状态目录。"
            : "更新源：" + source;
    }

    private void OnAutoUpdateToggle(object sender, RoutedEventArgs e)
    {
        _shell.Settings.AutoUpdateEnabled = AutoUpdateBox.IsChecked == true;
        _shell.SaveSettings();
        UpdateUpdateStatus();
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e) =>
        await CheckForUpdatesAsync(manual: true);

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (Interlocked.Exchange(ref _updateCheckRunning, 1) == 1)
        {
            return;
        }

        try
        {
            UpdateStatus.Text = "正在检查更新…";
            var (manifest, error) = await _updates.CheckAsync();
            _shell.Settings.LastUpdateCheckUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _shell.SaveSettings();
            UpdateUpdateStatus();

            if (manifest is null)
            {
                if (manual)
                {
                    MessageBox.Show(this, error ?? "没有可用更新", "卓阅浏览器",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }

                return;
            }

            var notes = string.IsNullOrWhiteSpace(manifest.Notes)
                ? string.Empty
                : "\n\n更新内容：\n" + manifest.Notes;
            var answer = MessageBox.Show(
                this,
                $"发现新版本 {manifest.Version}（当前 {UpdateService.CurrentVersion}）。{notes}\n\n是否下载并安装？",
                "卓阅浏览器 · 更新",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            UpdateStatus.Text = "正在下载更新…";
            var (path, downloadError) = await _updates.DownloadAsync(manifest);
            if (path is null)
            {
                UpdateStatus.Text = downloadError ?? "下载失败";
                MessageBox.Show(this, downloadError ?? "下载失败", "卓阅浏览器",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            UpdateStatus.Text = "更新已下载并通过校验";
            if (MessageBox.Show(this, "更新已下载并通过 SHA-256 校验。现在退出并运行安装程序？",
                    "卓阅浏览器 · 更新", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            if (!UpdateService.LaunchInstaller(path))
            {
                MessageBox.Show(this, "无法启动安装程序：" + path, "卓阅浏览器",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _shell.SaveSessionNow();
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatus.Text = "检查更新失败";
            if (manual)
            {
                MessageBox.Show(this, "检查更新失败：" + ex.Message, "卓阅浏览器",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _updateCheckRunning, 0);
        }
    }

    // ------------------------------------------------------------- extensions

    private void UpdateExtensionsSummary()
    {
        var installed = _shell.ExtensionCount;
        var pending = _shell.PendingExtensionCount;
        ExtensionsSummary.Text = installed == 0
            ? "尚未安装扩展。支持 Chrome/Edge 解压扩展、.zip/.crx 扩展包与 .user.js 用户脚本。"
            : _shell.ExtensionsSummary + " · 当前资料：" + _shell.ActiveProfile;
        if (ExtensionsSummaryText is not null)
        {
            ExtensionsSummaryText.Text = _shell.ExtensionsSummary +
                " · 当前资料：" + _shell.ActiveProfile;
        }

        // The toolbar puzzle dot only flags records waiting from another device.
        if (ExtensionsButton is not null)
        {
            ExtensionsButton.ToolTip = installed == 0 && pending == 0
                ? "扩展程序 (Ctrl+Shift+E)"
                : $"扩展程序 · {installed} 个已安装 · {pending} 个来自其他设备 (Ctrl+Shift+E)";
            ExtensionsBadge.Visibility = pending > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        if (ExtensionSyncLine is not null)
        {
            ExtensionSyncLine.Text = ExtensionSyncStatus.Text;
        }
    }

    private async void OnOpenExtensionManager(object sender, RoutedEventArgs e) =>
        await OpenExtensionManagerAsync();

    private async void OnExtensionsMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        await OpenExtensionManagerAsync();
    }

    private async Task OpenExtensionManagerAsync()
    {
        ShowOverlay(Overlay.Extensions);
        await _shell.RefreshExtensionsAsync();
        PopulateExtensions();
    }

    private void PopulateExtensions()
    {
        UpdateExtensionsSummary();
        ExtensionList.ItemsSource = null;
        ExtensionList.ItemsSource = _shell.InstalledExtensions;
        ExtensionsEmpty.Visibility = _shell.InstalledExtensions.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (_selectedExtension is not null &&
            _shell.InstalledExtensions.All(row => row.Id != _selectedExtension.Id))
        {
            CloseExtensionDetails();
        }
    }

    private async void OnAddExtension(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择解压扩展文件夹（包含 manifest.json）",
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await _shell.AddExtensionAsync(dialog.FolderName);
        PopulateExtensions();
        if (_overlay == Overlay.Settings)
        {
            UpdateExtensionsSummary();
        }
    }

    private async void OnInstallExtensionPackage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择扩展程序包",
            Filter = "Chrome 扩展包|*.crx;*.zip|所有文件|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await _shell.InstallExtensionPackageAsync(dialog.FileName);
        PopulateExtensions();
    }

    private async void OnExtensionToggle(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: ExtensionRow row } box)
        {
            await _shell.SetExtensionEnabledAsync(row.Id, box.IsChecked == true);
            PopulateExtensions();
        }
    }

    private async void OnImportChromeExtensions(object sender, RoutedEventArgs e)
    {
        var candidates = _shell.DiscoverChromeExtensions();
        if (candidates.Count == 0)
        {
            ShowToast("没有在 Chrome/Edge 中找到可导入的扩展");
            return;
        }

        var names = string.Join(
            "\n",
            candidates.Take(10).Select(candidate => "• " + candidate.Name + "（" + candidate.Detail + "）"));
        if (candidates.Count > 10)
        {
            names += $"\n… 另有 {candidates.Count - 10} 个";
        }

        var confirmation = MessageBox.Show(
            this,
            $"从 Chrome/Edge 导入 {candidates.Count} 个扩展？\n\n{names}\n\n导入的是扩展目录本身，之后仍可停用、重新加载或移除。",
            "导入扩展",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (confirmation != MessageBoxResult.OK)
        {
            return;
        }

        var (imported, failed) = await _shell.ImportChromeExtensionsAsync(candidates);
        PopulateExtensions();
        ShowToast(failed == 0
            ? $"已导入 {imported} 个扩展"
            : $"已导入 {imported} 个扩展，{failed} 个失败");
    }

    private async void OnImportUserScript(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择用户脚本",
            Filter = "用户脚本|*.user.js;*.js|所有文件|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await _shell.InstallUserScriptAsync(dialog.FileName);
        PopulateExtensions();
    }

    private async void OnReloadExtension(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ExtensionRow row })
        {
            await _shell.ReloadExtensionAsync(row.Id);
            PopulateExtensions();        }
    }

    private async void OnRemoveExtension(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ExtensionRow row })
        {
            return;
        }

        if (MessageBox.Show(this, $"移除扩展「{row.Name}」？", "卓阅浏览器",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        await _shell.RemoveExtensionAsync(row.Id);
        CloseExtensionDetails();
        PopulateExtensions();
    }

    private void OnExtensionDetails(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ExtensionRow row })
        {
            ShowExtensionDetails(row);
        }
    }

    private void ShowExtensionDetails(ExtensionRow row)
    {
        _selectedExtension = row;
        ExtensionDetailTitle.Text = row.Name + "  v" + row.Version;
        ExtensionDetailMeta.Text = row.Detail;
        ExtensionDetailPermissions.Text = row.PermissionsText;
        ExtensionDetailAccess.Text = row.SiteAccessText;
        ExtensionDetailFolder.Text = row.IsPending
            ? "该扩展来自其他设备的同步记录，本机尚未安装。"
            : "安装位置：" + row.FolderPath;
        ExtensionDetailPanel.Visibility = Visibility.Visible;
    }

    private void OnCloseExtensionDetails(object sender, RoutedEventArgs e) => CloseExtensionDetails();

    private void CloseExtensionDetails()
    {
        _selectedExtension = null;
        ExtensionDetailPanel.Visibility = Visibility.Collapsed;
    }

    private void OnOpenExtensionsFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = AppPaths.ExtensionsFolder, UseShellExecute = true });
        }
        catch (Exception)
        {
            ShowToast("无法打开扩展目录");
        }
    }

    private void OnSetDefaultBrowser(object sender, RoutedEventArgs e)
    {
        if (!DefaultBrowserService.Register())
        {
            ShowToast("注册默认浏览器失败");
            return;
        }

        UpdateDefaultBrowserStatus();
        DefaultBrowserService.OpenDefaultAppsSettings();
        ShowToast("已注册，请在系统设置中选择「卓阅浏览器」");
    }

    private void OnUnregisterDefaultBrowser(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "取消注册默认浏览器？系统当前默认设置不会自动改回。", "卓阅浏览器",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        if (DefaultBrowserService.Unregister())
        {
            UpdateDefaultBrowserStatus();
            ShowToast("已取消默认浏览器注册");
        }
    }

    private void OnOpenDownloadsFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = AppPaths.DownloadsFolder, UseShellExecute = true });
        }
        catch (Exception)
        {
            ShowToast("无法打开下载文件夹");
        }
    }

    // ---------------------------------------------------------------- library

    private void OnShowBookmarks(object sender, RoutedEventArgs e)
    {
        _libraryShowsBookmarks = true;
        _libraryShowsReading = false;
        PopulateLibrary();
    }

    private void OnShowHistory(object sender, RoutedEventArgs e)
    {
        _libraryShowsBookmarks = false;
        _libraryShowsReading = false;
        PopulateLibrary();
    }

    private void OnShowReading(object sender, RoutedEventArgs e)
    {
        _libraryShowsBookmarks = false;
        _libraryShowsReading = true;
        PopulateLibrary();
    }

    private void OnMarkAllReadingRead(object sender, RoutedEventArgs e)
    {
        _shell.MarkAllReadingRead();
        PopulateLibrary();
    }

    private void OnClearReading(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "清空稍后阅读？离线文章文件也会删除。", "卓阅浏览器",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        _shell.ClearReadingList();
        PopulateLibrary();
    }

    private void OnLibrarySearchChanged(object sender, TextChangedEventArgs e)
    {
        LibrarySearchHint.Visibility = LibrarySearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PopulateLibrary();
    }

    private void OnFolderFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FolderFilter.SelectedItem is FolderChoice choice)
        {
            _bookmarkFolderFilter = choice.Id;
            if (_overlay == Overlay.Library)
            {
                PopulateLibrary();
            }
        }
    }

    private void OnFavoritesOnlyChanged(object sender, RoutedEventArgs e)
    {
        _favoritesOnly = FavoritesOnlyBox.IsChecked == true;
        PopulateLibrary();
    }

    private void OnCreateFolder(object sender, RoutedEventArgs e)
    {
        var name = TextPromptDialog.Ask(this, "新建文件夹", "文件夹名称");
        if (name is null)
        {
            return;
        }

        var folder = _shell.CreateBookmarkFolder(name);
        RebuildFolderFilter(folder?.Id);
        PopulateLibrary();
    }

    private void OnRenameFolder(object sender, RoutedEventArgs e)
    {
        if (FolderFilter.SelectedItem is not FolderChoice choice || choice.Id.Length == 0)
        {
            ShowToast("请先选择一个文件夹");
            return;
        }

        var folder = _shell.Bookmarks.FindFolder(choice.Id);
        if (folder is null)
        {
            return;
        }

        var name = TextPromptDialog.Ask(this, "重命名文件夹", "新的文件夹名称", folder.Name);
        if (name is null)
        {
            return;
        }

        _shell.RenameBookmarkFolder(folder, name);
        RebuildFolderFilter(folder.Id);
        PopulateLibrary();
    }

    private void OnDeleteFolder(object sender, RoutedEventArgs e)
    {
        if (FolderFilter.SelectedItem is not FolderChoice choice || choice.Id.Length == 0)
        {
            ShowToast("请先选择一个文件夹");
            return;
        }

        if (MessageBox.Show(this, $"删除文件夹「{choice.Name}」？其中的书签会回到书签栏。", "卓阅浏览器",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        var folder = _shell.Bookmarks.FindFolder(choice.Id);
        if (folder is not null)
        {
            _shell.DeleteBookmarkFolder(folder);
        }

        _bookmarkFolderFilter = string.Empty;
        RebuildFolderFilter();
        PopulateLibrary();
    }

    private void RebuildFolderFilter(string? selectId = null)
    {
        var previous = selectId ?? _bookmarkFolderFilter;
        FolderFilter.Items.Clear();
        FolderFilter.Items.Add(new FolderChoice(string.Empty, "全部书签"));
        foreach (var folder in _shell.Bookmarks.Folders)
        {
            FolderFilter.Items.Add(new FolderChoice(folder.Id, folder.Name));
        }

        var selected = FolderFilter.Items.Cast<FolderChoice>().FirstOrDefault(choice => choice.Id == previous)
                       ?? (FolderChoice)FolderFilter.Items[0];
        _bookmarkFolderFilter = selected.Id;
        FolderFilter.SelectedItem = selected;
    }

    private void PopulateLibrary()
    {
        BookmarksTab.Opacity = _libraryShowsBookmarks ? 1 : 0.55;
        HistoryTab.Opacity = !_libraryShowsBookmarks && !_libraryShowsReading ? 1 : 0.55;
        ReadingTab.Opacity = _libraryShowsReading ? 1 : 0.55;
        BookmarkTools.Visibility = _libraryShowsBookmarks ? Visibility.Visible : Visibility.Collapsed;
        FavoritesOnlyBox.Visibility = _libraryShowsBookmarks ? Visibility.Visible : Visibility.Collapsed;
        ReadingTools.Visibility = _libraryShowsReading ? Visibility.Visible : Visibility.Collapsed;
        LibrarySearchHint.Text = _libraryShowsReading
            ? "搜索稍后阅读的标题、作者或正文"
            : "搜索书签或浏览记录";

        var query = LibrarySearch.Text.Trim();
        var rows = new List<LibraryRow>();

        if (_libraryShowsReading)
        {
            foreach (var article in _shell.ReadingList.Search(query))
            {
                rows.Add(new LibraryRow
                {
                    Title = article.DisplayTitle,
                    Detail = $"{article.DisplayAuthor} · {article.StatusText}",
                    Url = article.SourceUrl,
                    IsReading = true,
                    Article = article,
                    Group = FormatDateGroup(article.CreatedAtUnix),
                    Glyph = BuildGlyph(article.DisplayTitle, article.SourceUrl),
                });
            }
        }
        else if (_libraryShowsBookmarks)
        {
            foreach (var bookmark in _shell.Bookmarks.Entries)
            {
                if (_bookmarkFolderFilter.Length > 0 && bookmark.FolderId != _bookmarkFolderFilter)
                {
                    continue;
                }

                if (_favoritesOnly && !bookmark.IsFavorite)
                {
                    continue;
                }

                if (!Matches(query, bookmark.Title, bookmark.Url))
                {
                    continue;
                }

                rows.Add(new LibraryRow
                {
                    Title = string.IsNullOrWhiteSpace(bookmark.Title) ? bookmark.Url : bookmark.Title,
                    Detail = $"{UrlPolicy.DisplayHost(bookmark.Url)} · {_shell.Bookmarks.FolderName(bookmark.FolderId)}"
                             + (bookmark.IsFavorite ? " · 主页收藏" : string.Empty),
                    Url = bookmark.Url,
                    IsBookmark = true,
                    Group = _shell.Bookmarks.FolderName(bookmark.FolderId),
                    Glyph = BuildGlyph(bookmark.Title, bookmark.Url),
                });
            }
        }
        else
        {
            foreach (var entry in _shell.History.Recent(500))
            {
                if (!Matches(query, entry.Title, entry.Url))
                {
                    continue;
                }

                rows.Add(new LibraryRow
                {
                    Title = string.IsNullOrWhiteSpace(entry.Title) ? entry.Url : entry.Title,
                    Detail = $"{UrlPolicy.DisplayHost(entry.Url)} · {entry.Visits} 次 · {FormatAge(entry.VisitedAtUnix)}",
                    Url = entry.Url,
                    IsBookmark = false,
                    Group = FormatDateGroup(entry.VisitedAtUnix),
                    Glyph = BuildGlyph(entry.Title, entry.Url),
                });
            }
        }

        var view = new ListCollectionView(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LibraryRow.Group)));
        LibraryList.ItemsSource = view;
        LibraryEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LibraryEmpty.Text = _libraryShowsReading
            ? "还没有保存的文章。右键页面或使用菜单保存到稍后阅读。"
            : _libraryShowsBookmarks ? "还没有符合条件的书签" : "还没有符合条件的浏览记录";
    }

    private static bool Matches(string query, string title, string url) =>
        query.Length == 0 ||
        (title?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (url?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

    private static SiteGlyph BuildGlyph(string title, string url) => new()
    {
        Icon = FaviconCache.Load(url),
        Letter = FaviconPolicy.Monogram(title, UrlPolicy.RawHost(url)),
        TintIndex = FaviconPolicy.ColorIndex(UrlPolicy.RawHost(url)),
        Host = UrlPolicy.DisplayHost(url),
    };

    private static string FormatDateGroup(long unixSeconds)
    {
        var date = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().Date;
        var today = DateTimeOffset.Now.Date;
        if (date == today)
        {
            return "今天";
        }

        if (date == today.AddDays(-1))
        {
            return "昨天";
        }

        return date.Year == today.Year ? date.ToString("M月d日") : date.ToString("yyyy年M月d日");
    }

    private static string FormatAge(long unixSeconds)
    {
        var visited = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime();
        var delta = DateTimeOffset.Now - visited;
        if (delta.TotalMinutes < 1)
        {
            return "刚刚";
        }

        if (delta.TotalHours < 1)
        {
            return (int)delta.TotalMinutes + " 分钟前";
        }

        if (delta.TotalDays < 1)
        {
            return (int)delta.TotalHours + " 小时前";
        }

        return delta.TotalDays < 8 ? (int)delta.TotalDays + " 天前" : visited.ToString("yyyy-MM-dd");
    }

    private void OnLibrarySelection(object sender, SelectionChangedEventArgs e)
    {
        // Selection is a highlight only; opening is explicit (double-click or the row button) so
        // browsing the library cannot navigate the page the user is reading.
    }

    private void OnLibraryDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LibraryList.SelectedItem is LibraryRow row)
        {
            OpenLibraryRow(row);
        }
    }

    private void OnOpenLibraryRow(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LibraryRow row })
        {
            OpenLibraryRow(row);
        }
        else if (LibraryList.SelectedItem is LibraryRow selected)
        {
            OpenLibraryRow(selected);
        }
    }

    private void OpenLibraryRow(LibraryRow row)
    {
        CloseOverlay();
        if (row.IsReading && row.Article is not null)
        {
            _ = _shell.OpenReadingArticleAsync(row.Article);
            return;
        }

        if (_shell.ActiveTab is { } tab)
        {
            _ = _shell.NavigateAsync(tab, row.Url);
            _homeDirty = true;
        }
    }

    private void OnEditLibraryRow(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LibraryRow row } || !row.IsBookmark)
        {
            return;
        }

        var bookmark = _shell.Bookmarks.Find(row.Url);
        if (bookmark is null)
        {
            return;
        }

        var dialog = new BookmarkEditDialog(bookmark, _shell.Bookmarks.Folders) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (dialog.DeleteRequested)
        {
            _shell.RemoveBookmark(bookmark);
        }
        else
        {
            _shell.UpdateBookmark(bookmark.Url, dialog.BookmarkTitle, dialog.FolderId, dialog.IsFavorite);
        }

        _homeDirty = true;
        PopulateLibrary();
    }

    private void OnRemoveLibraryRow(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LibraryRow row })
        {
            return;
        }

        e.Handled = true;
        if (row.IsReading && row.Article is not null)
        {
            _shell.RemoveReadingArticle(row.Article);
        }
        else if (row.IsBookmark)
        {
            _shell.RemoveBookmark(new Bookmark { Url = row.Url });
        }
        else
        {
            _shell.History.Remove(row.Url);
            _shell.History.Save();
        }

        _homeDirty = true;
        PopulateLibrary();
    }

    private void OnLibraryChanged(object? sender, EventArgs e)
    {
        _homeDirty = true;
        UpdateProfileChrome();
        if (SidebarPanel.Visibility == Visibility.Visible)
        {
            PopulateSidebar();
        }

        if (_overlay == Overlay.Library)
        {
            RebuildFolderFilter();
            PopulateLibrary();
        }

        if (_overlay == Overlay.Downloads)
        {
            UpdateDownloadsChrome();
        }

        if (_shell.ActiveTab is { IsHome: true } homeTab && _boundHomeTab == homeTab.Id)
        {
            HomePage.Bind(_shell, homeTab.IsPrivate);
        }

        SyncPanes(forceHomeBind: true);
    }

    // -------------------------------------------------------------- downloads

    private static DownloadRow? RowOf(object sender) =>
        (sender as FrameworkElement)?.Tag as DownloadRow;

    private void OnPauseDownload(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            _shell.PauseDownload(row);
            UpdateDownloadBadge();
        }
    }

    private void OnResumeDownload(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            _shell.ResumeDownload(row);
            UpdateDownloadBadge();
        }
    }

    private void OnCancelDownload(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            _shell.CancelDownload(row);
            UpdateDownloadBadge();
        }
    }

    private void OnOpenDownload(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            _shell.OpenDownload(row);
        }
    }

    private void OnShowDownloadInFolder(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            _shell.ShowDownloadInFolder(row);
        }
    }

    private void OnRemoveDownload(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            _shell.RemoveDownload(row);
            UpdateDownloadBadge();
        }
    }

    private void OnClearDownloads(object sender, RoutedEventArgs e)
    {
        _shell.ClearFinishedDownloads();
        UpdateDownloadBadge();
    }

    // ---------------------------------------------------------------- fullscreen

    private void OnFullScreenMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        ToggleFullScreen();
    }

    private void OnFullScreenElementChanged(object? sender, bool entering)
    {
        if (entering != _isFullScreen)
        {
            ToggleFullScreen();
        }
    }

    private void ToggleFullScreen()
    {
        if (_isFullScreen)
        {
            TabStripRoot.Visibility = Visibility.Visible;
            ToolbarRoot.Visibility = Visibility.Visible;
            WindowStyle = _restoreStyle;
            ResizeMode = _restoreResize;
            WindowState = _restoreState;
            _isFullScreen = false;
            FullScreenMenuText.Text = "全屏";
        }
        else
        {
            _restoreState = WindowState;
            _restoreStyle = WindowStyle;
            _restoreResize = ResizeMode;
            TabStripRoot.Visibility = Visibility.Collapsed;
            ToolbarRoot.Visibility = Visibility.Collapsed;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            _isFullScreen = true;
            FullScreenMenuText.Text = "退出全屏";
        }
    }

    // -------------------------------------------------------------- print etc

    private void OnPrintMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        _shell.PrintActive();
    }

    private async void OnSaveReadingMenu(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        if (_shell.ActiveTab is { } tab)
        {
            await _shell.CaptureReadingAsync(tab);
            _homeDirty = true;
        }
    }

    // ------------------------------------------------------------------ toast

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        ToastPopup.IsOpen = true;
        PositionOverlays();
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // ------------------------------------------------------------ permission

    /// <summary>
    /// WebView2 only runs its own danger prompt for downloads it manages; this shell writes the
    /// file itself, so executables and disk images get an explicit confirmation here.
    /// </summary>
    private bool OnConfirmDangerousDownload(DownloadRecord record)
    {
        if (_smoke)
        {
            return true;
        }

        var answer = MessageBox.Show(
            this,
            $"「{record.FileName}」是可能危害设备的文件类型。\n\n来源：{record.SourceUrl}\n\n仅在确认来源可信时继续。",
            "确认下载",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }

    /// <summary>Opens the star popover for a page the WebView2 context menu asked to bookmark.</summary>
    private void OnEditBookmarkRequested(object? sender, BrowserTab tab)
    {
        PopulateStar(tab);
        OpenFlyout(StarPopup);
    }

    private void OnPermissionPrompt(object? sender, PermissionPromptEventArgs e)
    {
        var dialog = new PermissionDialog(e.Origin, e.Kind, e.IsPrivate) { Owner = this };
        dialog.ShowDialog();
        e.Answer?.Invoke(dialog.Allowed, dialog.Remember);
    }

    // --------------------------------------------------------------- keyboard

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (HandleBrowserShortcut(e.Key, ctrl, shift, alt))
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    /// <summary>
    /// The single shortcut table. It is shared with the WebView2 accelerator path below, because
    /// keys typed while a page has focus never reach <see cref="OnPreviewKeyDown"/> on their own.
    /// </summary>
    private bool HandleBrowserShortcut(Key key, bool ctrl, bool shift, bool alt)
    {
        if (key == Key.Escape)
        {
            if (OverlayPopup.IsOpen)
            {
                CloseOverlay();
                return true;
            }

            if (FindPopup.IsOpen)
            {
                CloseFind();
                return true;
            }

            if (SuggestionPopup.IsOpen)
            {
                SuggestionPopup.IsOpen = false;
                UpdateAddressGhost();
                return true;
            }

            // Esc inside an HTML5 fullscreen player must leave the page's fullscreen first; only a
            // second Esc is about the window chrome.
            if (_shell.ExitHtmlFullScreen())
            {
                return true;
            }

            if (_isFullScreen)
            {
                ToggleFullScreen();
                return true;
            }
        }

        if (ctrl && shift && key == Key.B)
        {
            ToggleSidebar();
            e.Handled = true;
            return;
        }

        if (ctrl && shift && key == Key.E)
        {
            _ = OpenExtensionManagerAsync();
            e.Handled = true;
            return;
        }

        if (ctrl && shift && key == Key.D)
        {
            _ = ToggleSplitFromMenuAsync();
            e.Handled = true;
            return;
        }

        if (ctrl && shift && key == Key.T)
        {
            _ = _shell.ReopenClosedTabAsync();
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.T)
        {
            _ = OpenNewTabAsync(isPrivate: false);
            e.Handled = true;
            return;
        }

        if (ctrl && shift && key == Key.N)
        {
            _ = OpenNewTabAsync(isPrivate: true);
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.W)
        {
            if (_shell.ActiveTab is { } closing)
            {
                _ = _shell.CloseTabAsync(closing);
            }

            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.L)
        {
            AddressBox.Focus();
            AddressBox.SelectAll();
            e.Handled = true;
            return;
        }

        if ((ctrl && key == Key.R) || key == Key.F5)
        {
            if (_shell.ActiveTab is { } reloading)
            {
                _shell.Reload(reloading);
            }

            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.F)
        {
            OpenFind();
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.D)
        {
            OnStarClick(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.H)
        {
            ShowOverlay(Overlay.Library);
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.J)
        {
            ShowOverlay(Overlay.Downloads);
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.OemComma)
        {
            ShowOverlay(Overlay.Settings);
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.P)
        {
            _shell.PrintActive();
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.S)
        {
            if (shift)
            {
                if (_shell.ActiveTab is { } articleTab)
                {
                    _ = _shell.CaptureReadingAsync(articleTab);
                }
            }
            else
            {
                _shell.SavePageActive();
            }

            e.Handled = true;
            return;
        }

        if (ctrl && (key == Key.OemPlus || key == Key.Add))
        {
            _shell.ZoomIn();
            SyncChrome(forceHomeBind: false);
            e.Handled = true;
            return;
        }

        if (ctrl && (key == Key.OemMinus || key == Key.Subtract))
        {
            _shell.ZoomOut();
            SyncChrome(forceHomeBind: false);
            e.Handled = true;
            return;
        }

        if (ctrl && (key == Key.D0 || key == Key.NumPad0))
        {
            _shell.ResetZoom();
            SyncChrome(forceHomeBind: false);
            e.Handled = true;
            return;
        }

        if (key == Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
            return;
        }

        if (key == Key.F9)
        {
            _ = ToggleReaderAsync();
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.Tab)
        {
            _ = _shell.SelectRelativeTabAsync(shift ? -1 : 1);
            e.Handled = true;
            return;
        }

        if (ctrl && key >= Key.D1 && key <= Key.D8)
        {
            _ = _shell.SelectTabAtAsync(key - Key.D0);
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.D9)
        {
            _ = _shell.SelectTabAtAsync(_shell.Tabs.Count);
            e.Handled = true;
            return;
        }

        if (alt && key == Key.Left)
        {
            OnBackClick(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (alt && key == Key.Right)
        {
            OnForwardClick(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        return false;
    }

    /// <summary>Accelerator keys the WebView2 wrapper forwards from the focused page.</summary>
    private void OnWebViewShortcut(object? sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (HandleBrowserShortcut(e.Key, ctrl, shift, alt))
        {
            e.Handled = true;
        }
    }


    // ------------------------------------------------------------------ smoke

    /// <summary>Smoke-test hook: opens a panel so the overlay can be captured over a live page.</summary>
    public void ShowSettingsForSmoke() => ShowOverlay(Overlay.Settings);

    /// <summary>Smoke-test hook: opens the bookmarks/history panel.</summary>
    public void ShowLibraryForSmoke() => ShowOverlay(Overlay.Library);

    /// <summary>Smoke-test hook: opens the docked sidebar.</summary>
    public void OpenSidebarForSmoke()
    {
        if (SidebarPanel.Visibility != Visibility.Visible)
        {
            ToggleSidebar();
        }
    }

    /// <summary>Smoke-test hook: closes the docked sidebar.</summary>
    public void CloseSidebarForSmoke()
    {
        if (SidebarPanel.Visibility == Visibility.Visible)
        {
            ToggleSidebar(forceClosed: true);
        }
    }

    /// <summary>Smoke-test hook: number of rows currently in the docked sidebar.</summary>
    public int SidebarItemCountForSmoke => SidebarList.Items.Count;

    /// <summary>Opens the bookmark library, optionally filtered to one folder (start-page tiles).</summary>
    public void ShowLibraryForUser(string folderId = "")
    {
        _libraryShowsBookmarks = true;
        _libraryShowsReading = false;
        _bookmarkFolderFilter = folderId ?? string.Empty;
        ShowOverlay(Overlay.Library);
        RebuildFolderFilter(string.IsNullOrEmpty(folderId) ? null : folderId);
        PopulateLibrary();
    }

    /// <summary>Smoke-test hook: opens the library on the reading-list tab.</summary>
    public void ShowReadingLibraryForSmoke()
    {
        _libraryShowsBookmarks = false;
        _libraryShowsReading = true;
        ShowOverlay(Overlay.Library);
    }

    /// <summary>Smoke-test hook: opens the downloads panel.</summary>
    public void ShowDownloadsForSmoke() => ShowOverlay(Overlay.Downloads);

    /// <summary>Smoke-test hook: opens the profile switcher.</summary>
    public void OpenProfileForSmoke()
    {
        PopulateProfileList();
        OpenFlyout(ProfilePopup);
    }

    /// <summary>Smoke-test hook: opens the toolbar overflow menu.</summary>
    public void OpenMainMenuForSmoke() => OpenFlyout(MenuPopup);

    /// <summary>Smoke-test hook: opens the per-site shield popover.</summary>
    public void OpenSitePopupForSmoke()
    {
        UpdateShield();
        OpenFlyout(SitePopup);
    }

    /// <summary>
    /// Smoke-test hook: opens the active tab's context menu. This exercises the context-menu
    /// template and the DataContext hand-off, which are otherwise easy to break silently.
    /// </summary>
    public bool OpenActiveTabMenuForSmoke()
    {
        if (_shell.ActiveTab is not { } tab ||
            TabItems.ItemContainerGenerator.ContainerFromItem(tab) is not DependencyObject container)
        {
            return false;
        }

        var owner = FindContextMenuOwner(container);
        if (owner?.ContextMenu is null)
        {
            return false;
        }

        owner.ContextMenu.PlacementTarget = owner;
        owner.ContextMenu.IsOpen = true;
        return true;
    }

    private static FrameworkElement? FindContextMenuOwner(DependencyObject root)
    {
        if (root is FrameworkElement element && element.ContextMenu is not null)
        {
            return element;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var found = FindContextMenuOwner(VisualTreeHelper.GetChild(root, index));
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private void CloseOpenTabMenus()
    {
        foreach (var tab in _shell.Tabs)
        {
            if (TabItems.ItemContainerGenerator.ContainerFromItem(tab) is not DependencyObject container)
            {
                continue;
            }

            var owner = FindContextMenuOwner(container);
            if (owner?.ContextMenu is not null)
            {
                owner.ContextMenu.IsOpen = false;
            }
        }
    }

    /// <summary>Smoke-test hook: opens the star editor for the active page.</summary>
    public void OpenStarForSmoke() => OnStarClick(this, new RoutedEventArgs());

    /// <summary>Smoke-test hook: rebinds the new-tab page after bookmarks changed.</summary>
    public void RefreshHomeForSmoke()
    {
        SyncPanes(forceHomeBind: true);
    }

    /// <summary>Smoke-test hook: the bound new-tab page, for wallpaper / quick-access assertions.</summary>
    public StartPage HomeForSmoke => HomePage;

    /// <summary>Smoke-test hook: runs exactly what the tab strip's double-click handler runs.</summary>
    public void StartNewTabFromStripForSmoke() => StartNewTabFromStrip();

    /// <summary>Smoke-test hook: opens the extension manager page.</summary>
    public void ShowExtensionsForSmoke() => ShowOverlay(Overlay.Extensions);

    /// <summary>Smoke-test hook: number of manager rows (installed + pending).</summary>
    public int ExtensionRowCountForSmoke => ExtensionList.Items.Count;

    /// <summary>Smoke-test hook: opens the detail panel for one extension row.</summary>
    public bool ShowExtensionDetailForSmoke(string id)
    {
        var row = _shell.InstalledExtensions.FirstOrDefault(item => item.Id == id);
        if (row is null)
        {
            return false;
        }

        ShowExtensionDetails(row);
        return ExtensionDetailPanel.Visibility == Visibility.Visible;
    }

    /// <summary>Smoke-test hook: the panel host, which lives in its own HWND.</summary>
    public System.Windows.Controls.Primitives.Popup OverlayForSmoke => OverlayPopup;

    /// <summary>Smoke-test hook: the star popover (also its own HWND).</summary>
    public System.Windows.Controls.Primitives.Popup StarForSmoke => StarPopup;

    /// <summary>Smoke-test hook: the profile switcher popover.</summary>
    public System.Windows.Controls.Primitives.Popup ProfileForSmoke => ProfilePopup;

    /// <summary>Smoke-test hook: closes any open panel.</summary>
    public void ClosePanelsForSmoke()
    {
        CloseOverlay();
        CloseOpenTabMenus();
        StarPopup.IsOpen = false;
        ProfilePopup.IsOpen = false;
        MenuPopup.IsOpen = false;
        SitePopup.IsOpen = false;
    }

    public async Task<string?> CaptureAsync(string path)
    {
        if (_shell.ActiveTab?.Core is not { } core)
        {
            return null;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var stream = File.Create(path);
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        return path;
    }
}

public sealed class LibraryRow
{
    public string Title { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    public bool IsBookmark { get; init; }

    public bool IsReading { get; init; }

    public ReadingArticle? Article { get; init; }

    public string Group { get; init; } = string.Empty;

    public SiteGlyph Glyph { get; init; } = new();
}

public sealed record ProfileRow(string Name, bool IsActive);

public sealed record BingRow(BingWallpaperRecord Record, string Title, string Detail);

public sealed class ExtensionRow
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string Version { get; init; } = "0";

    public string Description { get; init; } = string.Empty;

    /// <summary>"v1.2.0 · 开发者目录 · 已停用".</summary>
    public string Detail { get; init; } = string.Empty;

    public string Source { get; init; } = string.Empty;

    public string Initial { get; init; } = "扩";

    public ImageSource? Icon { get; init; }

    public bool IsEnabled { get; init; }

    public bool IsPending { get; init; }

    public bool CanRemove { get; init; } = true;

    public string FolderPath { get; init; } = string.Empty;

    public string WebViewId { get; init; } = string.Empty;

    public string PermissionsText { get; init; } = string.Empty;

    public string SiteAccessText { get; init; } = string.Empty;

    public string LastError { get; init; } = string.Empty;

    public bool HasError => LastError.Length > 0;

    public bool HasDescription => Description.Length > 0;

    /// <summary>Pending records from another device have no local install to toggle or remove.</summary>
    public bool CanToggle => !IsPending;

    public ImageSource? Glyph => Icon;
}

public sealed class SidebarRow
{
    public string Title { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    public bool IsReading { get; init; }

    public ReadingArticle? Article { get; init; }

    public SiteGlyph Glyph { get; init; } = new();
}
