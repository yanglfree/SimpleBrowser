using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ZhuoBrowser.Core.Blocking;
using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;
using ZhuoBrowser.Core.Scripts;
using ZhuoBrowser.Core.Storage;
using ZhuoBrowser.Core.Suggestions;
using ThemeMode = ZhuoBrowser.Core.Models.ThemeMode;

namespace ZhuoBrowser.App;

public sealed class PermissionPromptEventArgs : EventArgs
{
    public required string Origin { get; init; }

    public required SitePermissionKind Kind { get; init; }

    public required bool IsPrivate { get; init; }

    /// <summary>Complete(true, remember) grants the request and optionally stores the decision.</summary>
    public Action<bool, bool>? Answer { get; set; }
}

/// <summary>
/// Owns tabs, the WebView2 environment, blocking, persistence and every browser policy decision.
/// The window is a thin view over this class (mirroring "decisions live in Index.ets" on Harmony).
/// </summary>
public sealed class BrowserShell : INotifyPropertyChanged
{
    private readonly DispatcherTimer _saveTimer;
    private BrowserTab? _activeTab;
    private Panel? _contentHost;
    private Task<CoreWebView2Environment>? _environmentTask;
    private bool _isDark;

    public BrowserShell()
    {
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(700),
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            PersistSession();
        };
    }

    public ObservableCollection<BrowserTab> Tabs { get; } = new();

    public ObservableCollection<DownloadItem> Downloads { get; } = new();

    public HistoryStore History { get; private set; } = new(Path.Combine(Path.GetTempPath(), "zhuo-unused.json"));

    public BookmarkStore Bookmarks { get; private set; } = new(Path.Combine(Path.GetTempPath(), "zhuo-unused.json"));

    public ScriptBundle Scripts { get; private set; } = ScriptBundle.Empty;

    public NetworkBlockRules Rules { get; private set; } = NetworkBlockRules.Empty;

    public BrowserSettings Settings { get; private set; } = BrowserSettings.Default();

    public WindowSnapshot WindowBounds { get; set; } = new();

    public BrowserTab? ActiveTab => _activeTab;

    public Panel? ContentHost
    {
        get => _contentHost;
        set => _contentHost = value;
    }

    public int TotalBlocked => Tabs.Sum(tab => tab.BlockedCount);

    public bool IsDark => _isDark;

    public bool AdsBlockEnabled
    {
        get => Settings.AdsBlockEnabled;
        set
        {
            if (Settings.AdsBlockEnabled == value)
            {
                return;
            }

            Settings.AdsBlockEnabled = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public string ReaderLabel => Settings.Reader.FontSize + "px";

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler<BrowserTab?>? ActiveTabChanged;

    public event EventHandler<string>? Toast;

    public event EventHandler<PermissionPromptEventArgs>? PermissionPrompt;

    /// <summary>True when the active tab's host is on the allow-list (requests bypass blocking).</summary>
    public bool IsSiteAllowed
    {
        get
        {
            var host = _activeTab is null ? string.Empty : UrlPolicy.RawHost(_activeTab.Url);
            return host.Length > 0 && Settings.IsHostAllowed(host);
        }
    }

    public async Task InitializeAsync(bool restoreSession = true)
    {
        History = HistoryStore.Load(AppPaths.HistoryPath);
        Bookmarks = BookmarkStore.Load(AppPaths.BookmarksPath);
        Settings = BrowserSettings.Normalize(JsonStore.Load<BrowserSettings>(AppPaths.SettingsPath));
        Scripts = ScriptBundle.Load(Path.Combine(AppPaths.AssetsFolder, "js"));
        Rules = await NetworkBlockRules.LoadAsync(
            Path.Combine(AppPaths.AssetsFolder, "rules", "android-network.json")).ConfigureAwait(true);

        ThemeService.Apply(Settings.Theme);
        _isDark = ThemeService.IsDark;
        OnPropertyChanged(nameof(IsDark));

        if (!restoreSession)
        {
            await ActivateTabAsync(AddTab()).ConfigureAwait(true);
            return;
        }

        var session = (JsonStore.Load<SessionSnapshot>(AppPaths.SessionPath) ?? new SessionSnapshot()).Sanitized();
        WindowBounds = session.Window;

        var restored = new List<BrowserTab>();
        foreach (var snapshot in session.Tabs)
        {
            var tab = AddTab(snapshot.Url, snapshot.Title, isPrivate: false, isDesktop: snapshot.IsDesktop);
            restored.Add(tab);
        }

        var active = restored[Math.Clamp(session.ActiveIndex, 0, restored.Count - 1)];
        await ActivateTabAsync(active).ConfigureAwait(true);
    }

    // ---------------------------------------------------------------- tabs

    public BrowserTab AddTab(string? url = null, string title = "", bool isPrivate = false, bool isDesktop = false)
    {
        var tab = new BrowserTab(isPrivate)
        {
            Url = string.IsNullOrWhiteSpace(url) ? UrlPolicy.HomeUrl : url,
            Title = title,
            IsDesktop = isDesktop,
        };
        tab.IsBookmarked = !tab.IsHome && Bookmarks.Contains(tab.Url);
        tab.PropertyChanged += OnTabPropertyChanged;
        Tabs.Add(tab);
        OnPropertyChanged(nameof(TotalBlocked));
        SaveSessionSoon();
        return tab;
    }

    public async Task<BrowserTab> NewTabAsync(string? url = null, bool isPrivate = false, bool activate = true)
    {
        var tab = AddTab(url, isPrivate: isPrivate);
        if (activate)
        {
            await ActivateTabAsync(tab).ConfigureAwait(true);
        }

        return tab;
    }

    public async Task ActivateTabAsync(BrowserTab tab)
    {
        if (!Tabs.Contains(tab))
        {
            return;
        }

        _activeTab = tab;
        tab.LastActiveTicks = Stopwatch.GetTimestamp();
        foreach (var other in Tabs)
        {
            other.IsActive = other == tab;
        }

        if (!tab.IsHome)
        {
            await EnsureViewAsync(tab).ConfigureAwait(true);
            NavigateCoreIfNeeded(tab);
        }

        UpdateVisibility();
        EnforceLiveBudget();
        ActiveTabChanged?.Invoke(this, tab);
        OnPropertyChanged(nameof(ActiveTab));
        OnPropertyChanged(nameof(IsSiteAllowed));
        SaveSessionSoon();
    }

    public async Task CloseTabAsync(BrowserTab tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        var wasActive = tab == _activeTab;
        tab.PropertyChanged -= OnTabPropertyChanged;
        DisposeView(tab);
        Tabs.Remove(tab);

        if (Tabs.Count == 0)
        {
            var replacement = AddTab();
            await ActivateTabAsync(replacement).ConfigureAwait(true);
            return;
        }

        if (wasActive)
        {
            var next = Tabs[Math.Clamp(index, 0, Tabs.Count - 1)];
            await ActivateTabAsync(next).ConfigureAwait(true);
        }
        else
        {
            OnPropertyChanged(nameof(TotalBlocked));
            SaveSessionSoon();
        }
    }

    public async Task SelectRelativeTabAsync(int delta)
    {
        if (_activeTab is null || Tabs.Count < 2)
        {
            return;
        }

        var index = Tabs.IndexOf(_activeTab);
        var next = (index + delta + Tabs.Count) % Tabs.Count;
        await ActivateTabAsync(Tabs[next]).ConfigureAwait(true);
    }

    // ------------------------------------------------------------ navigation

    public string ResolveNavigation(string input)
    {
        var value = input.Trim();
        if (value.Length == 0)
        {
            return UrlPolicy.HomeUrl;
        }

        if (value.Equals("browser://home", StringComparison.OrdinalIgnoreCase))
        {
            return UrlPolicy.HomeUrl;
        }

        return UrlPolicy.LooksLikeUrl(value)
            ? UrlPolicy.NormalizeUrlInput(value)
            : UrlPolicy.SearchUrl(value, Settings.Engine);
    }

    public async Task NavigateAsync(BrowserTab tab, string input)
    {
        var target = ResolveNavigation(input);
        await LoadUrlAsync(tab, target).ConfigureAwait(true);
    }

    public async Task LoadUrlAsync(BrowserTab tab, string url)
    {
        if (UrlPolicy.IsHomeUrl(url))
        {
            ShowHome(tab);
            return;
        }

        if (tab.IsReader)
        {
            tab.IsReader = false;
        }

        tab.Url = url;
        await EnsureViewAsync(tab).ConfigureAwait(true);

        try
        {
            tab.Core?.Navigate(url);
        }
        catch (Exception ex)
        {
            Toast?.Invoke(this, "无法打开该地址：" + ex.Message);
        }

        UpdateVisibility();
        OnPropertyChanged(nameof(IsSiteAllowed));
        SaveSessionSoon();
    }

    public void ShowHome(BrowserTab tab)
    {
        tab.Url = UrlPolicy.HomeUrl;
        tab.Title = string.Empty;
        tab.IsReader = false;
        tab.CanGoBack = false;
        tab.CanGoForward = false;
        tab.IsBookmarked = false;
        UpdateVisibility();
        OnPropertyChanged(nameof(ActiveTab));
        SaveSessionSoon();
    }

    public void GoBack(BrowserTab tab)
    {
        if (tab.Core?.CanGoBack == true)
        {
            tab.Core.GoBack();
        }
        else if (tab.View is null && !tab.IsHome)
        {
            ShowHome(tab);
        }
    }

    public void GoForward(BrowserTab tab)
    {
        if (tab.Core?.CanGoForward == true)
        {
            tab.Core.GoForward();
        }
    }

    public void Reload(BrowserTab tab)
    {
        if (tab.IsHome)
        {
            return;
        }

        if (tab.Core is { } core)
        {
            core.Reload();
        }
        else
        {
            _ = LoadUrlAsync(tab, tab.Url);
        }
    }

    public void Stop(BrowserTab tab) => tab.Core?.Stop();

    // -------------------------------------------------------------- readers

    public async Task ToggleReaderAsync(BrowserTab tab)
    {
        if (tab.IsHome || tab.Core is not { } core)
        {
            Toast?.Invoke(this, "请先打开一篇文章");
            return;
        }

        try
        {
            if (tab.IsReader)
            {
                await core.ExecuteScriptAsync(Scripts.ReaderExit);
                tab.IsReader = false;
                Toast?.Invoke(this, "已退出阅读模式");
                return;
            }

            var raw = await core.ExecuteScriptAsync(Scripts.ReaderApply(Settings.Reader));
            var status = UnwrapScriptString(raw);
            if (ScriptBundle.IsReaderStatus(status))
            {
                tab.IsReader = true;
                Toast?.Invoke(this, "阅读模式");
            }
            else
            {
                Toast?.Invoke(this, "此页无法提取正文");
            }
        }
        catch (Exception)
        {
            Toast?.Invoke(this, "阅读模式不可用");
        }
    }

    /// <summary>Re-applies reader typography after a size/paper change without re-extracting.</summary>
    public async Task ApplyReaderSettingsAsync()
    {
        if (_activeTab is { IsReader: true, Core: { } core })
        {
            try
            {
                await core.ExecuteScriptAsync(Scripts.ReaderApply(Settings.Reader));
            }
            catch (Exception)
            {
                // The document may have navigated away; the next toggle re-extracts.
            }
        }

        OnPropertyChanged(nameof(ReaderLabel));
    }

    /// <summary>
    /// Reader settings are immutable values, so the mutator must return the new instance rather
    /// than editing in place. Returns false when the change was a no-op (e.g. already at max size).
    /// </summary>
    public bool UpdateReaderSettings(Func<ReaderSettings, ReaderSettings> mutate)
    {
        var updated = mutate(Settings.Reader);
        updated.Normalize();
        if (updated.FontSize == Settings.Reader.FontSize &&
            updated.LineHeightIndex == Settings.Reader.LineHeightIndex &&
            updated.Paper == Settings.Reader.Paper)
        {
            return false;
        }

        Settings.Reader = updated;
        SaveSettings();
        _ = ApplyReaderSettingsAsync();
        OnPropertyChanged(nameof(ReaderLabel));
        return true;
    }

    public async Task ToggleDesktopAsync(BrowserTab tab)
    {
        tab.IsDesktop = !tab.IsDesktop;
        if (tab.Core is { } core)
        {
            core.Settings.UserAgent = tab.IsDesktop ? ReaderScriptBuilder.DesktopUserAgent : string.Empty;
            await Task.CompletedTask;
            core.Reload();
        }

        Toast?.Invoke(this, tab.IsDesktop ? "已请求桌面版网站" : "已恢复默认版本");
        SaveSessionSoon();
    }

    // ------------------------------------------------------------- blocking

    public void ToggleSiteAllow(BrowserTab tab)
    {
        var host = UrlPolicy.RawHost(tab.Url);
        if (host.Length == 0)
        {
            return;
        }

        if (Settings.IsHostAllowed(host))
        {
            Settings.BlockHost(host);
            Toast?.Invoke(this, "已恢复此站的广告拦截");
        }
        else
        {
            Settings.AllowHost(host);
            Toast?.Invoke(this, "此站已加入白名单");
        }

        SaveSettings();
        OnPropertyChanged(nameof(IsSiteAllowed));
        tab.Core?.Reload();
    }

    public void SetAdsBlockEnabled(bool enabled)
    {
        AdsBlockEnabled = enabled;
        if (!enabled)
        {
            Toast?.Invoke(this, "广告拦截已关闭");
        }
    }

    // ------------------------------------------------------------ bookmarks

    public bool ToggleBookmark(BrowserTab tab)
    {
        if (tab.IsHome)
        {
            Toast?.Invoke(this, "请先打开网页");
            return false;
        }

        var added = Bookmarks.Toggle(tab.Url, tab.DisplayTitle);
        tab.IsBookmarked = added;
        Bookmarks.Save();
        OnPropertyChanged(nameof(Bookmarks));
        Toast?.Invoke(this, added ? "已加入书签" : "已移除书签");
        return added;
    }

    public void RemoveBookmark(Bookmark bookmark)
    {
        Bookmarks.Remove(bookmark.Url);
        Bookmarks.Save();
        foreach (var tab in Tabs.Where(tab => tab.Url.Equals(bookmark.Url, StringComparison.OrdinalIgnoreCase)))
        {
            tab.IsBookmarked = false;
        }

        OnPropertyChanged(nameof(Bookmarks));
    }

    public void ClearHistory()
    {
        History.Clear();
        History.Save();
        OnPropertyChanged(nameof(History));
        Toast?.Invoke(this, "浏览历史已清除");
    }

    // ------------------------------------------------------------ settings

    public void SetTheme(ThemeMode mode)
    {
        Settings.Theme = mode;
        SaveSettings();
        ThemeService.Apply(mode);
        _isDark = ThemeService.IsDark;
        OnPropertyChanged(nameof(IsDark));
        ApplyPreferredColorScheme();
    }

    public void SetSearchEngine(SearchEngine engine)
    {
        Settings.Engine = engine;
        SaveSettings();
        OnPropertyChanged(nameof(Settings));
        Toast?.Invoke(this, "默认搜索：" + UrlPolicy.Label(engine));
    }

    public void SetLiveTabBudget(int budget)
    {
        Settings.LiveTabBudget = Math.Clamp(budget, BrowserSettings.MinLiveTabBudget, BrowserSettings.MaxLiveTabBudget);
        SaveSettings();
        EnforceLiveBudget();
        OnPropertyChanged(nameof(Settings));
    }

    public IReadOnlyList<OmniSuggestion> Suggest(string input) =>
        OmniSuggestions.Build(input, History.Entries, Bookmarks.Entries, Settings.Engine);

    public void SaveSettings()
    {
        BrowserSettings.Normalize(Settings);
        JsonStore.Save(AppPaths.SettingsPath, Settings);
    }

    // ------------------------------------------------------------- find bar

    public bool FindSupported => _activeTab?.Core is not null;

    public void Find(string term, bool forward = true)
    {
        if (_activeTab?.Core is not { } core || string.IsNullOrEmpty(term))
        {
            return;
        }

        var find = core.Find;
        find.Stop();
        var options = core.Environment.CreateFindOptions();
        options.FindTerm = term;
        options.ShouldHighlightAllMatches = true;
        options.IsCaseSensitive = false;
        _ = find.StartAsync(options);
    }

    public void FindNext()
    {
        if (_activeTab?.Core is { } core)
        {
            core.Find.FindNext();
        }
    }

    public void FindPrevious()
    {
        if (_activeTab?.Core is { } core)
        {
            core.Find.FindPrevious();
        }
    }

    public void StopFind()
    {
        if (_activeTab?.Core is { } core)
        {
            core.Find.Stop();
        }
    }

    // --------------------------------------------------------------- webview

    private async Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        if (_environmentTask is not null)
        {
            try
            {
                return await _environmentTask.ConfigureAwait(true);
            }
            catch (Exception)
            {
                _environmentTask = null;
                throw;
            }
        }

        _environmentTask = CoreWebView2Environment.CreateAsync(null, AppPaths.UserDataFolder);
        return await _environmentTask.ConfigureAwait(true);
    }

    private async Task EnsureViewAsync(BrowserTab tab)
    {
        if (tab.View?.CoreWebView2 is not null)
        {
            return;
        }

        if (_contentHost is null)
        {
            throw new InvalidOperationException("ContentHost must be assigned before a tab can go live.");
        }

        var environment = await GetEnvironmentAsync().ConfigureAwait(true);
        var view = new WebView2
        {
            Visibility = Visibility.Hidden,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        _contentHost.Children.Add(view);

        try
        {
            if (tab.IsPrivate)
            {
                var options = environment.CreateCoreWebView2ControllerOptions();
                options.IsInPrivateModeEnabled = true;
                await view.EnsureCoreWebView2Async(environment, options).ConfigureAwait(true);
            }
            else
            {
                await view.EnsureCoreWebView2Async(environment).ConfigureAwait(true);
            }
        }
        catch (Exception)
        {
            _contentHost.Children.Remove(view);
            view.Dispose();
            throw;
        }

        tab.View = view;
        tab.IsHibernated = false;
        tab.IsCrashed = false;
        ConfigureCore(tab, view.CoreWebView2);
        UpdateVisibility();
        EnforceLiveBudget();
    }

    private void ConfigureCore(BrowserTab tab, CoreWebView2 core)
    {
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.IsZoomControlEnabled = true;
        core.Settings.IsBuiltInErrorPageEnabled = true;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = false;
        core.Settings.UserAgent = tab.IsDesktop ? ReaderScriptBuilder.DesktopUserAgent : string.Empty;
        ApplyPreferredColorScheme(core);

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);

        core.WebResourceRequested += (_, e) => OnWebResourceRequested(tab, core, e);
        core.NavigationStarting += (_, e) => OnNavigationStarting(tab, e);
        core.NavigationCompleted += (_, e) => OnNavigationCompleted(tab, core, e);
        core.SourceChanged += (_, _) => OnSourceChanged(tab, core);
        core.HistoryChanged += (_, _) => UpdateHistoryCapability(tab, core);
        core.DocumentTitleChanged += (_, _) => OnDocumentTitleChanged(tab, core);
        core.NewWindowRequested += (_, e) => OnNewWindowRequested(tab, e);
        core.DownloadStarting += (_, e) => OnDownloadStarting(tab, e);
        core.PermissionRequested += (_, e) => OnPermissionRequested(tab, e);
        core.ProcessFailed += (_, e) => OnProcessFailed(tab, e);
    }

    private void ApplyPreferredColorScheme()
    {
        foreach (var tab in Tabs)
        {
            if (tab.Core is { } core)
            {
                ApplyPreferredColorScheme(core);
            }
        }
    }

    private void ApplyPreferredColorScheme(CoreWebView2 core) =>
        core.Profile.PreferredColorScheme = _isDark
            ? CoreWebView2PreferredColorScheme.Dark
            : CoreWebView2PreferredColorScheme.Light;

    private void OnWebResourceRequested(BrowserTab tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!Settings.AdsBlockEnabled || Rules.RuleCount == 0)
        {
            return;
        }

        // Never block the document itself: a blocked top-level navigation would show a blank tab
        // instead of the page the user asked for.
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document)
        {
            return;
        }

        var uri = e.Request.Uri;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            return;
        }

        if (Settings.IsHostAllowed(parsed.Host.ToLowerInvariant()) || !Rules.IsBlocked(parsed))
        {
            return;
        }

        e.Response = core.Environment.CreateWebResourceResponse(
            new MemoryStream(Array.Empty<byte>()), 200, "OK", "Content-Type: text/plain");

        tab.BlockedCount++;
        OnPropertyChanged(nameof(TotalBlocked));
    }

    private void OnNavigationStarting(BrowserTab tab, CoreWebView2NavigationStartingEventArgs e)
    {
        if (UrlPolicy.IsHomeUrl(e.Uri))
        {
            e.Cancel = true;
            return;
        }

        tab.IsLoading = true;
        tab.IsCrashed = false;
    }

    private async void OnNavigationCompleted(
        BrowserTab tab, CoreWebView2 core, CoreWebView2NavigationCompletedEventArgs e)
    {
        tab.IsLoading = false;
        if (!e.IsSuccess)
        {
            if (e.WebErrorStatus is CoreWebView2WebErrorStatus.ConnectionAborted or
                CoreWebView2WebErrorStatus.OperationCanceled)
            {
                return;
            }

            tab.IsReader = false;
            return;
        }

        UpdateHistoryCapability(tab, core);

        if (!UrlPolicy.IsHomeUrl(tab.Url) && !tab.IsPrivate)
        {
            History.Record(tab.Url, tab.Title);
            History.Save();
        }

        try
        {
            if (!string.IsNullOrEmpty(Scripts.ContentCleanupStandard))
            {
                var raw = await core.ExecuteScriptAsync(Scripts.ContentCleanupStandard);
                tab.CleanupCount = ScriptBundle.ReadCount(UnwrapScriptString(raw), "cookieBanners");
            }

            if (tab.IsDesktop && !string.IsNullOrEmpty(Scripts.DesktopViewport))
            {
                await core.ExecuteScriptAsync(Scripts.DesktopViewport);
            }

            if (tab.IsReader)
            {
                var raw = await core.ExecuteScriptAsync(Scripts.ReaderApply(Settings.Reader));
                if (!ScriptBundle.IsReaderStatus(UnwrapScriptString(raw)))
                {
                    tab.IsReader = false;
                }
            }
        }
        catch (Exception)
        {
            // Injection is best-effort; a page can navigate away mid-script.
        }
    }

    private void OnSourceChanged(BrowserTab tab, CoreWebView2 core)
    {
        var source = core.Source;
        if (string.IsNullOrEmpty(source) || UrlPolicy.IsHomeUrl(source))
        {
            return;
        }

        if (!tab.Url.Equals(source, StringComparison.Ordinal))
        {
            tab.Url = source;
            tab.IsBookmarked = Bookmarks.Contains(source);
            OnPropertyChanged(nameof(IsSiteAllowed));
        }
    }

    private void OnDocumentTitleChanged(BrowserTab tab, CoreWebView2 core)
    {
        var title = core.DocumentTitle;
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        tab.Title = title;
        if (!tab.IsHome && !tab.IsPrivate)
        {
            History.UpdateTitle(tab.Url, title);
        }
    }

    private void OnNewWindowRequested(BrowserTab tab, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var uri = e.Uri;
        e.Handled = true;
        if (string.IsNullOrWhiteSpace(uri))
        {
            return;
        }

        _ = NewTabAsync(uri, isPrivate: tab.IsPrivate, activate: true);
    }

    private void OnProcessFailed(BrowserTab tab, CoreWebView2ProcessFailedEventArgs e)
    {
        tab.IsCrashed = true;
        tab.IsLoading = false;
        Toast?.Invoke(this, "页面进程已结束，按刷新重新加载");
    }

    public void ReloadTabForCrash(BrowserTab tab)
    {
        tab.IsCrashed = false;
        DisposeView(tab);
        _ = ActivateTabAsync(tab);
    }

    private void OnDownloadStarting(BrowserTab tab, CoreWebView2DownloadStartingEventArgs e)
    {
        var operation = e.DownloadOperation;
        var name = Path.GetFileName(e.ResultFilePath);
        if (string.IsNullOrWhiteSpace(name))
        {
            name = GuessFileName(operation.Uri);
        }

        var target = UniquePath(AppPaths.DownloadsFolder, name);
        e.ResultFilePath = target;
        e.Handled = true;

        var item = new DownloadItem(name, target);
        Downloads.Insert(0, item);

        operation.BytesReceivedChanged += (_, _) => UpdateDownloadProgress(item, operation);
        operation.StateChanged += (_, _) =>
        {
            UpdateDownloadProgress(item, operation);
            item.State = operation.State switch
            {
                CoreWebView2DownloadState.Completed => "已完成",
                CoreWebView2DownloadState.Interrupted => "已中断",
                _ => "正在下载",
            };
        };
        Toast?.Invoke(this, "开始下载：" + name);
    }

    private static void UpdateDownloadProgress(DownloadItem item, CoreWebView2DownloadOperation operation)
    {
        var total = operation.TotalBytesToReceive;
        item.Progress = total > 0 ? Math.Clamp(operation.BytesReceived / (double)total, 0, 1) : 0;
    }

    private void OnPermissionRequested(BrowserTab tab, CoreWebView2PermissionRequestedEventArgs e)
    {
        var origin = SitePermissionPolicy.OriginFromUrl(e.Uri);
        var kind = e.PermissionKind switch
        {
            CoreWebView2PermissionKind.Camera => SitePermissionKind.Camera,
            CoreWebView2PermissionKind.Microphone => SitePermissionKind.Microphone,
            CoreWebView2PermissionKind.Geolocation => SitePermissionKind.Location,
            _ => (SitePermissionKind?)null,
        };

        if (kind is null)
        {
            // Non-media permissions (notifications, clipboard) are not user-visible decisions in
            // this shell yet; allow notifications and deny the rest rather than stalling the page.
            e.State = e.PermissionKind == CoreWebView2PermissionKind.Notifications
                ? CoreWebView2PermissionState.Allow
                : CoreWebView2PermissionState.Deny;
            return;
        }

        if (!tab.IsPrivate && Settings.PermissionFor(origin, kind.Value) is { } remembered)
        {
            e.State = remembered ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
            return;
        }

        var handler = PermissionPrompt;
        if (handler is null)
        {
            e.State = CoreWebView2PermissionState.Deny;
            return;
        }

        var deferral = e.GetDeferral();
        try
        {
            var args = new PermissionPromptEventArgs
            {
                Origin = origin,
                Kind = kind.Value,
                IsPrivate = tab.IsPrivate,
            };
            args.Answer = (allowed, remember) =>
            {
                e.State = allowed ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                if (remember && !tab.IsPrivate)
                {
                    Settings.RememberPermission(origin, kind.Value, allowed);
                    SaveSettings();
                }

                deferral.Complete();
            };
            handler.Invoke(this, args);
        }
        catch (Exception)
        {
            e.State = CoreWebView2PermissionState.Deny;
            deferral.Complete();
        }
    }

    // -------------------------------------------------------------- session

    public void SaveSessionSoon()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveSessionNow()
    {
        _saveTimer.Stop();
        PersistSession();
    }

    private void PersistSession()
    {
        var snapshot = new SessionSnapshot
        {
            // Private tabs never reach disk, even though they live in the same tab collection.
            Tabs = Tabs.Where(tab => !tab.IsPrivate).Select(tab => new TabSnapshot
            {
                Url = tab.Url,
                Title = tab.Title,
                IsDesktop = tab.IsDesktop,
            }).ToList(),
            ActiveIndex = _activeTab is null ? 0 : Tabs.IndexOf(_activeTab),
            Window = WindowBounds,
        }.Sanitized();

        JsonStore.Save(AppPaths.SessionPath, snapshot);
    }

    // -------------------------------------------------------------- helpers

    private void OnTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not BrowserTab tab)
        {
            return;
        }

        if (e.PropertyName == nameof(BrowserTab.Url))
        {
            tab.IsBookmarked = !tab.IsHome && Bookmarks.Contains(tab.Url);
        }

        if (e.PropertyName == nameof(BrowserTab.BlockedCount))
        {
            OnPropertyChanged(nameof(TotalBlocked));
        }
    }

    private void NavigateCoreIfNeeded(BrowserTab tab)
    {
        if (tab.Core is not { } core || tab.IsHome)
        {
            return;
        }

        try
        {
            if (!core.Source.Equals(tab.Url, StringComparison.Ordinal))
            {
                core.Navigate(tab.Url);
            }
        }
        catch (Exception)
        {
            // A navigated-away tab can throw during teardown; the next activation retries.
        }
    }

    private void UpdateHistoryCapability(BrowserTab tab, CoreWebView2 core)
    {
        tab.CanGoBack = core.CanGoBack;
        tab.CanGoForward = core.CanGoForward;
    }

    private void UpdateVisibility()
    {
        foreach (var tab in Tabs)
        {
            if (tab.View is null)
            {
                continue;
            }

            // A home tab renders the native start page. The WebView2 is an HwndHost and would
            // always paint above WPF content, so it must be hidden rather than merely covered.
            tab.View.Visibility = tab == _activeTab && !tab.IsHome ? Visibility.Visible : Visibility.Hidden;
        }
    }

    private void EnforceLiveBudget()
    {
        var budget = Math.Max(BrowserSettings.MinLiveTabBudget, Settings.LiveTabBudget);
        while (Tabs.Count(tab => tab.View is not null) > budget)
        {
            var victim = Tabs
                .Where(tab => tab.View is not null && tab != _activeTab)
                .OrderBy(tab => tab.LastActiveTicks)
                .FirstOrDefault();
            if (victim is null)
            {
                break;
            }

            DisposeView(victim);
            victim.IsHibernated = true;
        }
    }

    public void DisposeView(BrowserTab tab)
    {
        var view = tab.View;
        tab.View = null;
        if (view is null)
        {
            return;
        }

        _contentHost?.Children.Remove(view);
        try
        {
            view.Dispose();
        }
        catch (Exception)
        {
            // Disposal races with WebView2 teardown; the COM object is gone either way.
        }
    }

    private static string UnwrapScriptString(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "null")
        {
            return string.Empty;
        }

        try
        {
            return JsonSerializer.Deserialize<string>(raw) ?? raw;
        }
        catch (JsonException)
        {
            return raw;
        }
    }

    private static string GuessFileName(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            var name = Path.GetFileName(parsed.LocalPath);
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }

        return "download-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
    }

    private static string UniquePath(string folder, string name)
    {
        var candidate = Path.Combine(folder, name);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var index = 1; index < 1000; index++)
        {
            candidate = Path.Combine(folder, $"{stem} ({index}){extension}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(folder, $"{stem}-{Guid.NewGuid():N}{extension}");
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
