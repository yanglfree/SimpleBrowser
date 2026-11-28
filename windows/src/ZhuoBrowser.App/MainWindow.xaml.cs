using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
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
    }

    private readonly BrowserShell _shell = new();
    private readonly bool _smoke;
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _findTimer;
    private readonly DispatcherTimer _suggestionCloseTimer;
    private BrowserTab? _observedTab;
    private Guid? _boundHomeTab;
    private bool _homeDirty = true;
    private bool _syncingAddress;
    private bool _syncingSettings;
    private bool _initialized;
    private Overlay _overlay = Overlay.None;
    private bool _libraryShowsBookmarks = true;

    public MainWindow(bool smoke = false)
    {
        _smoke = smoke;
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
        };

        for (var budget = BrowserSettings.MinLiveTabBudget; budget <= BrowserSettings.MaxLiveTabBudget; budget++)
        {
            BudgetBox.Items.Add(budget);
        }

        ContentArea.SizeChanged += (_, _) => PositionOverlays();
        Loaded += OnLoaded;
        Closing += OnClosing;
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
        DataContext = _shell;
        TabItems.ItemsSource = _shell.Tabs;
        DownloadsList.ItemsSource = _shell.Downloads;
        _shell.Downloads.CollectionChanged += (_, _) => UpdateDownloadsEmpty();

        _shell.ActiveTabChanged += OnActiveTabChanged;
        _shell.PropertyChanged += OnShellPropertyChanged;
        _shell.Toast += (_, message) => ShowToast(message);
        _shell.PermissionPrompt += OnPermissionPrompt;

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
        SyncChrome(forceHomeBind: true);
        UpdateDownloadsEmpty();
        PositionOverlays();

        if (_smoke)
        {
            await SmokeRunner.RunAsync(this, _shell);
        }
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
            if (left > SystemParameters.VirtualScreenLeft - 40 && left < right - 80)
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

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        var bounds = WindowState == WindowState.Normal
            ? new WindowSnapshot { Left = Left, Top = Top, Width = Width, Height = Height }
            : new WindowSnapshot
            {
                Left = RestoreBounds.Left,
                Top = RestoreBounds.Top,
                Width = RestoreBounds.Width,
                Height = RestoreBounds.Height,
                Maximized = true,
            };

        _shell.WindowBounds = bounds;
        _shell.SaveSessionNow();
        foreach (var tab in _shell.Tabs.ToList())
        {
            _shell.DisposeView(tab);
        }
    }

    // ---------------------------------------------------------------- chrome

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BrowserShell.TotalBlocked))
        {
            UpdateShield();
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
        }

        BackButton.IsEnabled = tab.CanGoBack;
        ForwardButton.IsEnabled = tab.CanGoForward;
        ReloadGlyph.Text = tab.IsLoading ? "\uE711" : "\uE72C";
        LoadProgress.Visibility = tab.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        HomePage.Visibility = tab.IsHome ? Visibility.Visible : Visibility.Collapsed;
        CrashOverlay.Visibility = tab.IsCrashed ? Visibility.Visible : Visibility.Collapsed;
        StarGlyph.Text = tab.IsBookmarked ? "\uE735" : "\uE734";
        StarGlyph.Foreground = (Brush)FindResource(tab.IsBookmarked ? "Brush_accent" : "Brush_text_primary");
        ReaderGlyph.Foreground = (Brush)FindResource(tab.IsReader ? "Brush_accent" : "Brush_text_primary");
        ReaderMenuText.Text = tab.IsReader ? "退出阅读模式" : "进入阅读模式";
        DesktopMenuText.Text = tab.IsDesktop ? "恢复默认版本" : "请求桌面版网站";
        Title = tab.IsPrivate ? "卓阅浏览器 · 隐私" : "卓阅浏览器";

        UpdateShield();

        if (tab.IsHome && (forceHomeBind || _boundHomeTab != tab.Id || _homeDirty))
        {
            HomePage.Bind(_shell, tab.IsPrivate);
            _boundHomeTab = tab.Id;
            _homeDirty = false;
        }

        if (SuggestionPopup.IsOpen && !AddressBox.IsKeyboardFocusWithin)
        {
            SuggestionPopup.IsOpen = false;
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
            SiteBlockedText.Text = $"此页面已阻止 {tab.BlockedCount} 项请求";
            AllowSiteBox.IsChecked = _shell.IsSiteAllowed;
        }
    }

    // ------------------------------------------------------------------ tabs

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
        }
    }

    private void OnReloadCrashClick(object sender, RoutedEventArgs e)
    {
        if (_shell.ActiveTab is { } tab)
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
    }

    private void OnAddressLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _suggestionCloseTimer.Stop();
        _suggestionCloseTimer.Start();
    }

    private void OnAddressTextChanged(object sender, TextChangedEventArgs e)
    {
        AddressHint.Visibility = AddressBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_syncingAddress || !AddressBox.IsKeyboardFocusWithin)
        {
            return;
        }

        ShowSuggestions(AddressBox.Text);
    }

    private void ShowSuggestions(string text)
    {
        var suggestions = _shell.Suggest(text);
        if (suggestions.Count == 0 || text.Trim().Length == 0)
        {
            SuggestionPopup.IsOpen = false;
            return;
        }

        SuggestionList.ItemsSource = suggestions;
        SuggestionList.SelectedIndex = -1;
        SuggestionPopup.Width = Math.Max(460, AddressCapsule.ActualWidth);
        SuggestionPopup.HorizontalOffset = 0;
        SuggestionPopup.IsOpen = true;
    }

    private async void OnAddressKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when SuggestionPopup.IsOpen:
                SuggestionList.SelectedIndex = Math.Min(
                    SuggestionList.SelectedIndex + 1, SuggestionList.Items.Count - 1);
                e.Handled = true;
                break;
            case Key.Up when SuggestionPopup.IsOpen:
                SuggestionList.SelectedIndex = Math.Max(SuggestionList.SelectedIndex - 1, 0);
                e.Handled = true;
                break;
            case Key.Escape:
                SuggestionPopup.IsOpen = false;
                if (_shell.ActiveTab is { } active)
                {
                    _syncingAddress = true;
                    AddressBox.Text = active.AddressText;
                    _syncingAddress = false;
                }

                e.Handled = true;
                break;
            case Key.Tab when SuggestionPopup.IsOpen && SuggestionList.SelectedItem is OmniSuggestion guess:
                AddressBox.Text = guess.Url;
                AddressBox.CaretIndex = AddressBox.Text.Length;
                SuggestionPopup.IsOpen = false;
                e.Handled = true;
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

        var target = SuggestionList.SelectedItem is OmniSuggestion choice && SuggestionPopup.IsOpen
            ? choice.Url
            : AddressBox.Text;

        SuggestionPopup.IsOpen = false;
        SuggestionList.SelectedIndex = -1;
        AddressBox.Text = target;
        AddressBox.CaretIndex = AddressBox.Text.Length;
        await _shell.NavigateAsync(tab, target);
        _homeDirty = true;
        SyncChrome(forceHomeBind: false);
    }

    private void OnSuggestionSelection(object sender, SelectionChangedEventArgs e)
    {
        if (!SuggestionPopup.IsOpen || SuggestionList.SelectedItem is not OmniSuggestion suggestion)
        {
            return;
        }

        SuggestionList.SelectedIndex = -1;
        SuggestionPopup.IsOpen = false;
        AddressBox.Text = suggestion.Url;
        if (_shell.ActiveTab is { } tab)
        {
            _ = _shell.NavigateAsync(tab, suggestion.Url);
            _homeDirty = true;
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
        if (_shell.ActiveTab is { } tab)
        {
            _shell.ToggleBookmark(tab);
            _homeDirty = true;
            SyncChrome(forceHomeBind: false);
        }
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

        switch (overlay)
        {
            case Overlay.Settings:
                SheetTitle.Text = "设置";
                PopulateSettings();
                break;
            case Overlay.Library:
                SheetTitle.Text = "书签与浏览记录";
                PopulateLibrary(_libraryShowsBookmarks);
                break;
            case Overlay.Downloads:
                SheetTitle.Text = "下载";
                UpdateDownloadsEmpty();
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

    private void PositionOverlays()
    {
        if (ContentArea.ActualWidth <= 0 || ContentArea.ActualHeight <= 0)
        {
            return;
        }

        OverlayRoot.Width = ContentArea.ActualWidth;
        OverlayRoot.Height = ContentArea.ActualHeight;

        FindPopup.HorizontalOffset = Math.Max(0, ContentArea.ActualWidth - 396);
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
            BlockBox.IsChecked = _shell.AdsBlockEnabled;
            BudgetBox.SelectedItem = _shell.Settings.LiveTabBudget;
            ReaderSizeText.Text = _shell.Settings.Reader.FontSize + "px";
            PaperBox.SelectedIndex = (int)_shell.Settings.Reader.Paper;
            AllowList.ItemsSource = null;
            AllowList.ItemsSource = _shell.Settings.BlockAllowHosts;
            AboutText.Text = $"卓阅浏览器 Windows 预览版\n"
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
    }

    private void OnEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSettings)
        {
            return;
        }

        _shell.SetSearchEngine((SearchEngine)EngineBox.SelectedIndex);
    }

    private void OnBudgetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSettings || BudgetBox.SelectedItem is not int budget)
        {
            return;
        }

        _shell.SetLiveTabBudget(budget);
    }

    private void OnBlockToggle(object sender, RoutedEventArgs e) =>
        _shell.SetAdsBlockEnabled(BlockBox.IsChecked == true);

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
        _shell.ClearHistory();
        _homeDirty = true;
        if (_overlay == Overlay.Library)
        {
            PopulateLibrary(showBookmarks: false);
        }
    }

    private void OnClearPermissions(object sender, RoutedEventArgs e)
    {
        _shell.Settings.PermissionGrants.Clear();
        _shell.SaveSettings();
        ShowToast("已清除站点权限");
    }

    private void OnShowBookmarks(object sender, RoutedEventArgs e) => PopulateLibrary(showBookmarks: true);

    private void OnShowHistory(object sender, RoutedEventArgs e) => PopulateLibrary(showBookmarks: false);

    private void PopulateLibrary(bool showBookmarks)
    {
        _libraryShowsBookmarks = showBookmarks;
        BookmarksTab.Opacity = showBookmarks ? 1 : 0.55;
        HistoryTab.Opacity = showBookmarks ? 0.55 : 1;

        var rows = new List<LibraryRow>();
        if (showBookmarks)
        {
            rows.AddRange(_shell.Bookmarks.Entries.Select(bookmark => new LibraryRow
            {
                Title = string.IsNullOrWhiteSpace(bookmark.Title) ? bookmark.Url : bookmark.Title,
                Detail = UrlPolicy.DisplayHost(bookmark.Url),
                Url = bookmark.Url,
                IsBookmark = true,
            }));
        }
        else
        {
            rows.AddRange(_shell.History.Recent(200).Select(entry => new LibraryRow
            {
                Title = string.IsNullOrWhiteSpace(entry.Title) ? entry.Url : entry.Title,
                Detail = $"{UrlPolicy.DisplayHost(entry.Url)} · {entry.Visits} 次 · {FormatAge(entry.VisitedAtUnix)}",
                Url = entry.Url,
                IsBookmark = false,
            }));
        }

        LibraryList.ItemsSource = rows;
        LibraryEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
        if (LibraryList.SelectedItem is not LibraryRow row)
        {
            return;
        }

        LibraryList.SelectedIndex = -1;
        CloseOverlay();
        if (_shell.ActiveTab is { } tab)
        {
            _ = _shell.NavigateAsync(tab, row.Url);
        }
    }

    private void OnRemoveLibraryRow(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LibraryRow row })
        {
            return;
        }

        e.Handled = true;
        if (row.IsBookmark)
        {
            _shell.RemoveBookmark(new Bookmark { Url = row.Url });
        }
        else
        {
            _shell.History.Remove(row.Url);
            _shell.History.Save();
        }

        _homeDirty = true;
        PopulateLibrary(row.IsBookmark);
    }

    private void UpdateDownloadsEmpty() =>
        DownloadsEmpty.Visibility = _shell.Downloads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnOpenDownloadsFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = AppPaths.DownloadsFolder,
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
            ShowToast("无法打开下载文件夹");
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

        if (e.Key == Key.Escape)
        {
            if (OverlayPopup.IsOpen)
            {
                CloseOverlay();
                e.Handled = true;
                return;
            }

            if (FindPopup.IsOpen)
            {
                CloseFind();
                e.Handled = true;
                return;
            }

            if (SuggestionPopup.IsOpen)
            {
                SuggestionPopup.IsOpen = false;
                e.Handled = true;
                return;
            }
        }

        if (ctrl && e.Key == Key.T)
        {
            _ = OpenNewTabAsync(isPrivate: false);
            e.Handled = true;
            return;
        }

        if (ctrl && shift && e.Key == Key.N)
        {
            _ = OpenNewTabAsync(isPrivate: true);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.W)
        {
            if (_shell.ActiveTab is { } closing)
            {
                _ = _shell.CloseTabAsync(closing);
            }

            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.L)
        {
            AddressBox.Focus();
            AddressBox.SelectAll();
            e.Handled = true;
            return;
        }

        if ((ctrl && e.Key == Key.R) || e.Key == Key.F5)
        {
            if (_shell.ActiveTab is { } reloading)
            {
                _shell.Reload(reloading);
            }

            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.F)
        {
            OpenFind();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.D)
        {
            OnStarClick(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.H)
        {
            ShowOverlay(Overlay.Library);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.J)
        {
            ShowOverlay(Overlay.Downloads);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.OemComma)
        {
            ShowOverlay(Overlay.Settings);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F9)
        {
            _ = ToggleReaderAsync();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.Tab)
        {
            _ = _shell.SelectRelativeTabAsync(shift ? -1 : 1);
            e.Handled = true;
            return;
        }

        if (alt && e.Key == Key.Left)
        {
            OnBackClick(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (alt && e.Key == Key.Right)
        {
            OnForwardClick(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    // ------------------------------------------------------------------ smoke

    /// <summary>Smoke-test hook: opens a panel so the overlay can be captured over a live page.</summary>
    public void ShowSettingsForSmoke() => ShowOverlay(Overlay.Settings);

    /// <summary>Smoke-test hook: the panel host, which lives in its own HWND.</summary>
    public System.Windows.Controls.Primitives.Popup OverlayForSmoke => OverlayPopup;

    /// <summary>Smoke-test hook: closes any open panel.</summary>
    public void ClosePanelsForSmoke() => CloseOverlay();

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
}
