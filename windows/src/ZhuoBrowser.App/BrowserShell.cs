using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    private readonly DispatcherTimer _downloadSaveTimer;
    private readonly List<ClosedTabSnapshot> _closedTabs = new();
    private readonly Dictionary<Guid, string> _httpsFallbacks = new();
    private readonly HashSet<Guid> _suppressHistoryFor = new();
    private readonly HashSet<Guid> _refreshAfterRestore = new();
    private readonly HashSet<Guid> _httpsRetried = new();
    private readonly HashSet<Guid> _pendingScroll = new();
    private readonly Dictionary<string, CoreWebView2Profile> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _extensionsApplied = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Profile key for the shared InPrivate partition (WebView2 exposes no profile name).</summary>
    private const string InPrivateProfileKey = "__inprivate__";
    private BrowserTab? _activeTab;
    private Panel? _contentHost;
    private Panel? _secondaryContentHost;
    private readonly BrowserTab?[] _paneTabs = new BrowserTab?[2];
    private int _activePane;
    private Task<CoreWebView2Environment>? _environmentTask;
    private bool _isDark;
    private bool _suppressZoomPersist;
    private bool _enforcingResidency;
    private CoreWebView2Profile? _profile;
    private readonly SettingsSyncBaseDocument _settingsSyncBase;

    public BrowserShell()
    {
        _settingsSyncBase = SettingsSyncBaseDocument.Load(AppPaths.SettingsSyncBasePath);
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(700),
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            PersistSession();
        };

        _downloadSaveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(700),
        };
        _downloadSaveTimer.Tick += (_, _) =>
        {
            _downloadSaveTimer.Stop();
            DownloadsStore.Save();
        };
    }

    public ObservableCollection<BrowserTab> Tabs { get; } = new();

    public ObservableCollection<DownloadRow> Downloads { get; } = new();

    public ObservableCollection<BookmarkFolder> BookmarkFolders { get; } = new();

    public HistoryStore History { get; private set; } = new(Path.Combine(Path.GetTempPath(), "zhuo-unused.json"));

    public BookmarkStore Bookmarks { get; private set; } = new(Path.Combine(Path.GetTempPath(), "zhuo-unused.json"));

    public DownloadStore DownloadsStore { get; private set; } = new(Path.Combine(Path.GetTempPath(), "zhuo-unused.json"));

    public ReadingListStore ReadingList { get; private set; } = new(Path.Combine(Path.GetTempPath(), "zhuo-unused.json"));

    public BingWallpaperStore BingWallpapers { get; private set; } = new(Path.Combine(Path.GetTempPath(), "zhuo-unused.json"));

    public ExtensionStore Extensions { get; private set; } = new(Path.Combine(Path.GetTempPath(), "zhuo-unused.json"));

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

    public Panel? SecondaryContentHost
    {
        get => _secondaryContentHost;
        set => _secondaryContentHost = value;
    }

    public bool SplitEnabled { get; private set; }

    /// <summary>Visible new-tab quick-access tiles: user shortcuts first, then shipped defaults.</summary>
    public IReadOnlyList<QuickSite> QuickSites =>
        QuickSitePolicy.Resolve(Settings.QuickSites, Settings.HiddenQuickHosts, QuickSitePolicy.DefaultSlots);

    public int ActivePane => _activePane;

    public BrowserTab? PaneTab(int pane) =>
        pane is 0 or 1 ? _paneTabs[pane] : null;

    /// <summary>Requests blocked since launch across every tab (the toolbar tooltip).</summary>
    public int TotalBlocked => Tabs.Sum(tab => tab.SessionBlockedCount);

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

    public string ActiveProfile => Settings.ActiveProfile;

    public string ProfileInitial => ProfilePolicy.Initial(Settings.ActiveProfile);

    public bool CanReopenClosed => _closedTabs.Count > 0;

    public int LiveTabCount => Tabs.Count(tab => tab.View is not null);

    public string MemoryStateLabel => Settings.TabHibernationEnabled
        ? $"内存节省模式 · {LiveTabCount}/{Settings.LiveTabBudget} 个页面常驻"
        : $"全部标签常驻 · {LiveTabCount} 个页面 · {MemoryPressureMonitor.Describe()}";

    public string ActiveZoomLabel => SiteZoomPolicy.Label(_activeTab?.Zoom ?? Settings.DefaultZoom);

    public string ActiveHost => _activeTab is null ? string.Empty : UrlPolicy.DisplayHost(_activeTab.Url);

    public bool ActiveIsSecure => _activeTab?.IsSecure == true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler<BrowserTab?>? ActiveTabChanged;

    public event EventHandler<string>? Toast;

    public event EventHandler<PermissionPromptEventArgs>? PermissionPrompt;

    /// <summary>Raised after bookmarks/folders change so panels and the new-tab page can refresh.</summary>
    /// <summary>Raised when the user asked to edit the active page's bookmark (star popover).</summary>
    public event EventHandler<BrowserTab>? EditBookmarkRequested;

    public event EventHandler? LibraryChanged;

    /// <summary>Raised when split state, pane ownership or pane titles change.</summary>
    public event EventHandler? PaneLayoutChanged;

    /// <summary>
    /// Raised after a local extension change (install, toggle, reload, remove) so the window can
    /// schedule a debounced cloud sync. Remote application never raises it.
    /// </summary>
    public event EventHandler? ExtensionStateChanged;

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
        Bookmarks.Normalize();
        DownloadsStore = DownloadStore.Load(AppPaths.DownloadsPath);
        ReadingList = ReadingListStore.Load(AppPaths.ReadingListPath);
        BingWallpapers = BingWallpaperStore.Load(AppPaths.BingWallpapersPath);
        Extensions = ExtensionStore.Load(AppPaths.ExtensionsPath);
        Extensions.Normalize();
        Settings = BrowserSettings.Normalize(JsonStore.Load<BrowserSettings>(AppPaths.SettingsPath));
        Scripts = ScriptBundle.Load(Path.Combine(AppPaths.AssetsFolder, "js"));
        Rules = await NetworkBlockRules.LoadAsync(
            Path.Combine(AppPaths.AssetsFolder, "rules", "android-network.json")).ConfigureAwait(true);

        RebuildFolderList();
        RestoreDownloads();

        ThemeService.Apply(Settings.Theme);
        _isDark = ThemeService.IsDark;
        OnPropertyChanged(nameof(IsDark));

        if (!restoreSession || !Settings.RestoreSessionOnLaunch)
        {
            await ActivateTabAsync(AddTab()).ConfigureAwait(true);
            return;
        }

        var session = (JsonStore.Load<SessionSnapshot>(AppPaths.SessionPath) ?? new SessionSnapshot()).Sanitized();
        WindowBounds = session.Window;
        _closedTabs.AddRange(session.ClosedTabs.Take(SessionSnapshot.MaxClosedTabs));

        var restored = new List<BrowserTab>();
        foreach (var snapshot in session.Tabs)
        {
            var tab = AddTab(
                snapshot.Url,
                snapshot.Title,
                isPrivate: false,
                isDesktop: snapshot.IsDesktop,
                pinned: snapshot.IsPinned,
                muted: snapshot.IsMuted,
                zoom: snapshot.Zoom,
                scrollY: snapshot.ScrollY,
                isReader: snapshot.IsReader,
                profileName: snapshot.ProfileName);
            if (snapshot.ScrollY > 0 && !tab.IsHome)
            {
                _pendingScroll.Add(tab.Id);
            }

            restored.Add(tab);
        }

        if (restored.Count == 0)
        {
            restored.Add(AddTab());
        }

        for (var index = 0; index < restored.Count && index < session.Tabs.Count; index++)
        {
            restored[index].PaneIndex = session.Tabs[index].Pane;
        }

        if (session.SplitEnabled)
        {
            var left = restored.FirstOrDefault(tab => tab.PaneIndex == 0);
            var right = restored.FirstOrDefault(tab => tab.PaneIndex == 1);
            if (left is not null && right is not null)
            {
                SplitEnabled = true;
                _paneTabs[0] = left;
                _paneTabs[1] = right;
                _activePane = session.ActivePane is 0 or 1 ? session.ActivePane : 0;
            }
            else
            {
                foreach (var tab in restored)
                {
                    tab.PaneIndex = -1;
                }
            }
        }

        var active = SplitEnabled
            ? _paneTabs[_activePane] ?? restored[0]
            : restored[Math.Clamp(session.ActiveIndex, 0, restored.Count - 1)];
        await ActivateTabAsync(active, SplitEnabled ? _activePane : 0).ConfigureAwait(true);

        if (SplitEnabled && _paneTabs[1 - _activePane] is { } otherPane && !otherPane.IsHome)
        {
            await EnsureViewAsync(otherPane).ConfigureAwait(true);
            NavigateCoreIfNeeded(otherPane);
            UpdateVisibility();
            await EnforceResidencyAsync().ConfigureAwait(true);
        }
    }

    // ---------------------------------------------------------------- tabs

    public BrowserTab AddTab(
        string? url = null,
        string title = "",
        bool isPrivate = false,
        bool isDesktop = false,
        bool pinned = false,
        bool muted = false,
        double? zoom = null,
        double scrollY = 0,
        bool isReader = false,
        string? profileName = null)
    {
        var tab = new BrowserTab(
            isPrivate,
            ProfilePolicy.Sanitize(profileName ?? Settings.ActiveProfile))
        {
            Url = string.IsNullOrWhiteSpace(url) ? UrlPolicy.HomeUrl : url,
            Title = title,
            IsDesktop = isDesktop,
            IsPinned = pinned,
            IsMuted = muted,
            ScrollY = scrollY,
            IsReader = isReader,
        };
        tab.Zoom = zoom ?? Settings.ZoomFor(tab.Url);
        tab.IsBookmarked = !tab.IsHome && Bookmarks.Contains(tab.Url);
        tab.PropertyChanged += OnTabPropertyChanged;
        Tabs.Insert(pinned ? PinnedInsertIndex() : Tabs.Count, tab);
        OnPropertyChanged(nameof(TotalBlocked));
        OnPropertyChanged(nameof(LiveTabCount));
        SaveSessionSoon();
        return tab;
    }

    private int PinnedInsertIndex()
    {
        var index = 0;
        while (index < Tabs.Count && Tabs[index].IsPinned)
        {
            index++;
        }

        return index;
    }

    public async Task<BrowserTab> NewTabAsync(
        string? url = null,
        bool isPrivate = false,
        bool activate = true,
        bool openedFromLink = false)
    {
        var tab = AddTab(url, isPrivate: isPrivate);
        tab.OpenedFromLink = openedFromLink;
        if (activate)
        {
            await ActivateTabAsync(tab).ConfigureAwait(true);
        }

        return tab;
    }

    public async Task<BrowserTab> DuplicateTabAsync(BrowserTab source)
    {
        var copy = AddTab(
            source.Url,
            source.Title,
            source.IsPrivate,
            source.IsDesktop,
            pinned: false,
            muted: source.IsMuted,
            zoom: source.Zoom,
            scrollY: source.ScrollY,
            isReader: source.IsReader);
        await ActivateTabAsync(copy).ConfigureAwait(true);
        return copy;
    }

    /// <summary>Seconds since the tab was frozen, or 0 when it is (or was never) hibernated.</summary>
    private static int HibernatedAgeSeconds(BrowserTab tab) =>
        tab.HibernatedAtUnix <= 0
            ? 0
            : (int)Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - tab.HibernatedAtUnix);

    public async Task ActivateTabAsync(BrowserTab tab, int? targetPane = null)
    {
        if (!Tabs.Contains(tab))
        {
            return;
        }

        var pane = SplitEnabled ? Math.Clamp(targetPane ?? _activePane, 0, 1) : 0;
        AssignTabToPane(tab, pane);
        _activePane = pane;
        _activeTab = tab;
        tab.LastActiveTicks = Stopwatch.GetTimestamp();
        foreach (var other in Tabs)
        {
            other.IsActive = other == tab;
        }

        if (!tab.IsHome)
        {
            var hasLiveView = tab.View?.CoreWebView2 is not null;
            var wasHibernated = tab.IsHibernated || !hasLiveView;
            var ageSeconds = HibernatedAgeSeconds(tab);
            var decision = TabRestorePolicy.Evaluate(hasLiveView, hasSnapshot: wasHibernated || tab.ScrollY > 0, ageSeconds);

            try
            {
                await EnsureViewAsync(tab).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                // Activating a tab is reachable from many async void handlers; a runtime failure
                // has to stay inside the shell.
                Toast?.Invoke(this, "无法创建页面视图：" + ex.Message);
                RuntimeFailure?.Invoke(this, ex);
                return;
            }

            NavigateCoreIfNeeded(tab);

            // The restore contract: a recent snapshot is trusted, an older one keeps its scroll but
            // is badged, and a very old one is refreshed once the page comes back.
            tab.IsStale = decision.ShowsStaleBadge;
            if (decision.RestoresFromSnapshot)
            {
                // A snapshot restore is not a new visit; counting it would inflate frecency and
                // rewrite history every time the user wakes a frozen tab.
                _suppressHistoryFor.Add(tab.Id);
                if (tab.ScrollY > 0)
                {
                    _pendingScroll.Add(tab.Id);
                }
            }

            if (decision.RefreshesAfterRestore)
            {
                _refreshAfterRestore.Add(tab.Id);
            }
        }

        UpdateVisibility();
        await EnforceResidencyAsync().ConfigureAwait(true);
        ActiveTabChanged?.Invoke(this, tab);
        PaneLayoutChanged?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(ActiveTab));
        OnPropertyChanged(nameof(IsSiteAllowed));
        OnPropertyChanged(nameof(ActiveZoomLabel));
        OnPropertyChanged(nameof(ActiveHost));
        OnPropertyChanged(nameof(ActiveIsSecure));
        SaveSessionSoon();
    }

    public async Task SetActivePaneAsync(int pane)
    {
        if (!SplitEnabled || pane is not (0 or 1) || pane == _activePane)
        {
            return;
        }

        var tab = _paneTabs[pane];
        if (tab is null)
        {
            return;
        }

        _activePane = pane;
        _activeTab = tab;
        tab.LastActiveTicks = Stopwatch.GetTimestamp();
        foreach (var other in Tabs)
        {
            other.IsActive = other == tab;
        }

        UpdateVisibility();
        await EnforceResidencyAsync().ConfigureAwait(true);
        ActiveTabChanged?.Invoke(this, tab);
        PaneLayoutChanged?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(ActiveTab));
        OnPropertyChanged(nameof(IsSiteAllowed));
        OnPropertyChanged(nameof(ActiveZoomLabel));
        OnPropertyChanged(nameof(ActiveHost));
        OnPropertyChanged(nameof(ActiveIsSecure));
        SaveSessionSoon();
    }

    public async Task ToggleSplitAsync()
    {
        if (SplitEnabled)
        {
            var focus = _paneTabs[_activePane] ?? _paneTabs[0] ?? _activeTab ?? Tabs.FirstOrDefault();
            SplitEnabled = false;
            _paneTabs[1] = null;
            _activePane = 0;
            foreach (var tab in Tabs)
            {
                tab.PaneIndex = -1;
            }

            if (focus is not null)
            {
                await ActivateTabAsync(focus, 0).ConfigureAwait(true);
            }

            Toast?.Invoke(this, "已退出分屏");
            return;
        }

        if (Tabs.Count == 0)
        {
            AddTab();
        }

        var left = _activeTab ?? Tabs[0];
        var right = Tabs.FirstOrDefault(tab => tab != left);
        if (right is null)
        {
            right = AddTab();
        }

        SplitEnabled = true;
        _paneTabs[0] = left;
        _paneTabs[1] = right;
        foreach (var tab in Tabs)
        {
            tab.PaneIndex = tab == left ? 0 : tab == right ? 1 : -1;
        }

        _activePane = 0;
        _activeTab = left;
        left.IsActive = true;
        right.IsActive = false;
        left.LastActiveTicks = Stopwatch.GetTimestamp();

        MoveViewToHost(left, 0);
        MoveViewToHost(right, 1);
        if (!left.IsHome)
        {
            await EnsureViewAsync(left).ConfigureAwait(true);
            NavigateCoreIfNeeded(left);
        }

        if (!right.IsHome)
        {
            await EnsureViewAsync(right).ConfigureAwait(true);
            NavigateCoreIfNeeded(right);
        }

        UpdateVisibility();
        await EnforceResidencyAsync().ConfigureAwait(true);
        ActiveTabChanged?.Invoke(this, left);
        PaneLayoutChanged?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(ActiveTab));
        SaveSessionSoon();
        Toast?.Invoke(this, "已开启分屏：右侧可独立浏览");
    }

    private void AssignTabToPane(BrowserTab tab, int pane)
    {
        if (!SplitEnabled)
        {
            pane = 0;
        }

        var current = _paneTabs[pane];
        if (current == tab && tab.PaneIndex == pane)
        {
            return;
        }

        var oldPane = tab.PaneIndex;
        if (SplitEnabled && oldPane >= 0 && oldPane != pane && _paneTabs[oldPane] == tab)
        {
            // Selecting a tab that already lives in the other pane swaps the two panes instead of
            // leaving one of them empty.
            if (current is not null)
            {
                _paneTabs[oldPane] = current;
                current.PaneIndex = oldPane;
                MoveViewToHost(current, oldPane);
            }
            else
            {
                _paneTabs[oldPane] = null;
            }
        }
        else if (current is not null && current != tab)
        {
            current.PaneIndex = -1;
        }

        _paneTabs[pane] = tab;
        tab.PaneIndex = pane;
        MoveViewToHost(tab, pane);
    }

    private Panel? HostForPane(int pane) =>
        pane == 1 ? _secondaryContentHost ?? _contentHost : _contentHost;

    private void MoveViewToHost(BrowserTab tab, int pane)
    {
        if (tab.View is not { } view || HostForPane(pane) is not { } host)
        {
            return;
        }

        if (view.Parent is Panel parent && parent != host)
        {
            parent.Children.Remove(view);
        }

        if (!host.Children.Contains(view))
        {
            host.Children.Add(view);
        }
    }

    private async Task<bool> FillPaneAsync(int pane)
    {
        if (!SplitEnabled || _paneTabs[pane] is not null)
        {
            return _paneTabs[pane] is not null;
        }

        var other = _paneTabs[1 - pane];
        var candidate = Tabs.FirstOrDefault(tab => tab != other && tab.PaneIndex < 0);
        if (candidate is null)
        {
            return false;
        }

        _paneTabs[pane] = candidate;
        candidate.PaneIndex = pane;
        MoveViewToHost(candidate, pane);
        if (!candidate.IsHome)
        {
            await EnsureViewAsync(candidate).ConfigureAwait(true);
            NavigateCoreIfNeeded(candidate);
        }

        return true;
    }

    public async Task CloseTabAsync(BrowserTab tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        var closedPane = tab.PaneIndex;
        if (closedPane >= 0 && _paneTabs[closedPane] == tab)
        {
            _paneTabs[closedPane] = null;
        }

        RememberClosed(tab);
        tab.PropertyChanged -= OnTabPropertyChanged;
        DisposeView(tab);
        Tabs.Remove(tab);

        if (Tabs.Count == 0)
        {
            SplitEnabled = false;
            _activePane = 0;
            _paneTabs[0] = null;
            _paneTabs[1] = null;
            var replacement = AddTab();
            await ActivateTabAsync(replacement, 0).ConfigureAwait(true);
            return;
        }

        if (SplitEnabled)
        {
            if (Tabs.Count < 2)
            {
                DisableSplitWithoutActivating();
            }
            else
            {
                if (_paneTabs[0] is null)
                {
                    await FillPaneAsync(0).ConfigureAwait(true);
                }

                if (_paneTabs[1] is null)
                {
                    await FillPaneAsync(1).ConfigureAwait(true);
                }

                if (_paneTabs[0] is null || _paneTabs[1] is null)
                {
                    DisableSplitWithoutActivating();
                }
            }
        }
        else
        {
            _activePane = 0;
        }

        var next = SplitEnabled
            ? _paneTabs[_activePane] ?? _paneTabs[0]!
            : Tabs[Math.Clamp(index, 0, Tabs.Count - 1)];
        await ActivateTabAsync(next, SplitEnabled ? _activePane : 0).ConfigureAwait(true);
    }

    private void DisableSplitWithoutActivating()
    {
        SplitEnabled = false;
        _activePane = 0;
        _paneTabs[1] = null;
        foreach (var tab in Tabs)
        {
            tab.PaneIndex = -1;
        }
    }

    public async Task CloseOtherTabsAsync(BrowserTab keep)
    {
        foreach (var other in Tabs.Where(tab => tab != keep).ToList())
        {
            await CloseTabAsync(other).ConfigureAwait(true);
        }

        await ActivateTabAsync(keep).ConfigureAwait(true);
    }

    public async Task CloseTabsToRightAsync(BrowserTab from)
    {
        var index = Tabs.IndexOf(from);
        if (index < 0)
        {
            return;
        }

        foreach (var other in Tabs.Skip(index + 1).ToList())
        {
            await CloseTabAsync(other).ConfigureAwait(true);
        }

        await ActivateTabAsync(from).ConfigureAwait(true);
    }

    public async Task ReopenClosedTabAsync()
    {
        var snapshot = _closedTabs.FirstOrDefault();
        if (snapshot is null)
        {
            Toast?.Invoke(this, "没有可恢复的标签页");
            return;
        }

        _closedTabs.Remove(snapshot);
        OnPropertyChanged(nameof(CanReopenClosed));
        var tab = AddTab(snapshot.Url, snapshot.Title);
        await ActivateTabAsync(tab).ConfigureAwait(true);
        SaveSessionSoon();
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

    public async Task SelectTabAtAsync(int oneBasedIndex)
    {
        if (oneBasedIndex < 1 || oneBasedIndex > Tabs.Count)
        {
            return;
        }

        await ActivateTabAsync(Tabs[oneBasedIndex - 1]).ConfigureAwait(true);
    }

    /// <summary>
    /// Drag reorder. Pinned tabs stay in the leading group and unpinned tabs cannot move ahead of
    /// them, which keeps "pinned first" true no matter how the strip was rearranged.
    /// </summary>
    public void MoveTab(BrowserTab tab, int targetIndex)
    {
        var source = Tabs.IndexOf(tab);
        if (source < 0)
        {
            return;
        }

        var pinnedCount = Tabs.Count(item => item.IsPinned);
        var lower = tab.IsPinned ? 0 : pinnedCount;
        var upper = tab.IsPinned ? Math.Max(0, pinnedCount - 1) : Tabs.Count - 1;
        var target = Math.Clamp(targetIndex, lower, upper);
        if (source == target)
        {
            return;
        }

        Tabs.Move(source, target);
        SaveSessionSoon();
    }

    public void TogglePin(BrowserTab tab)
    {
        tab.IsPinned = !tab.IsPinned;
        var index = Tabs.IndexOf(tab);
        if (index >= 0)
        {
            Tabs.Move(index, tab.IsPinned ? PinnedInsertIndex() : Tabs.Count(item => item.IsPinned));
        }

        Toast?.Invoke(this, tab.IsPinned ? "已固定标签页" : "已取消固定");
        SaveSessionSoon();
    }

    public void ToggleMute(BrowserTab tab)
    {
        tab.IsMuted = !tab.IsMuted;
        if (tab.Core is { } core)
        {
            core.IsMuted = tab.IsMuted;
        }

        Toast?.Invoke(this, tab.IsMuted ? "标签页已静音" : "已取消静音");
        SaveSessionSoon();
    }

    private void RememberClosed(BrowserTab tab)
    {
        if (tab.IsPrivate || tab.IsHome)
        {
            return;
        }

        _closedTabs.Insert(0, new ClosedTabSnapshot
        {
            Url = tab.Url,
            Title = tab.Title,
            ClosedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
        if (_closedTabs.Count > SessionSnapshot.MaxClosedTabs)
        {
            _closedTabs.RemoveRange(SessionSnapshot.MaxClosedTabs, _closedTabs.Count - SessionSnapshot.MaxClosedTabs);
        }

        OnPropertyChanged(nameof(CanReopenClosed));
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

        var target = url;
        _httpsFallbacks.Remove(tab.Id);
        _httpsRetried.Remove(tab.Id);
        if (Settings.AlwaysUseSecureConnections && SecurityPolicy.UpgradeToHttps(url) is { } secure)
        {
            _httpsFallbacks[tab.Id] = url;
            target = secure;
        }

        tab.Url = target;
        try
        {
            await EnsureViewAsync(tab).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // A missing/blocked WebView2 runtime throws here; crashing the window is not an option.
            tab.IsLoading = false;
            Toast?.Invoke(this, "无法创建页面视图：" + ex.Message);
            RuntimeFailure?.Invoke(this, ex);
            return;
        }

        try
        {
            tab.Core?.Navigate(target);
        }
        catch (Exception ex)
        {
            Toast?.Invoke(this, "无法打开该地址：" + ex.Message);
        }

        UpdateVisibility();
        OnPropertyChanged(nameof(IsSiteAllowed));
        OnPropertyChanged(nameof(ActiveHost));
        OnPropertyChanged(nameof(ActiveIsSecure));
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
        tab.ScrollY = 0;
        UpdateVisibility();
        OnPropertyChanged(nameof(ActiveTab));
        OnPropertyChanged(nameof(ActiveHost));
        OnPropertyChanged(nameof(ActiveIsSecure));
        SaveSessionSoon();
    }

    public void GoBack(BrowserTab tab)
    {
        if (tab.Core?.CanGoBack == true)
        {
            tab.Core.GoBack();
            return;
        }

        if (tab.View is null && !tab.IsHome)
        {
            // The back stack lives in the (frozen) renderer, so waking the tab is what "back"
            // means here; dropping to the start page would lose the page the user was reading.
            _ = ActivateTabAsync(tab);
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

        _httpsFallbacks.Remove(tab.Id);
        _httpsRetried.Remove(tab.Id);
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

    public void ToggleReaderForActive() =>
        _ = _activeTab is null ? Task.CompletedTask : ToggleReaderAsync(_activeTab);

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

    // --------------------------------------------------------------- zoom

    public void ZoomIn(BrowserTab? tab = null)
    {
        var target = tab ?? _activeTab;
        if (target is null)
        {
            return;
        }

        ApplyZoom(target, SiteZoomPolicy.StepUp(target.Zoom), remember: true);
    }

    public void ZoomOut(BrowserTab? tab = null)
    {
        var target = tab ?? _activeTab;
        if (target is null)
        {
            return;
        }

        ApplyZoom(target, SiteZoomPolicy.StepDown(target.Zoom), remember: true);
    }

    public void ResetZoom(BrowserTab? tab = null)
    {
        var target = tab ?? _activeTab;
        if (target is null)
        {
            return;
        }

        ApplyZoom(target, SiteZoomPolicy.Clamp(Settings.DefaultZoom), remember: true);
        Toast?.Invoke(this, "本站缩放已重置");
    }

    private void ApplyZoom(BrowserTab tab, double zoom, bool remember)
    {
        var clamped = SiteZoomPolicy.Clamp(zoom);
        tab.Zoom = clamped;
        _suppressZoomPersist = true;
        try
        {
            if (tab.View is { } view)
            {
                view.ZoomFactor = clamped;
            }
        }
        catch (Exception)
        {
            // A disposing WebView2 cannot take a zoom change; the tab keeps the value for next time.
        }
        finally
        {
            _suppressZoomPersist = false;
        }

        if (remember)
        {
            Settings.RememberZoom(tab.Url, clamped);
            SaveSettings();
        }

        OnPropertyChanged(nameof(ActiveZoomLabel));
    }

    /// <summary>Applies the host's remembered zoom after a cross-site navigation.</summary>
    private void SyncZoomToHost(BrowserTab tab)
    {
        if (tab.View is not { } view)
        {
            return;
        }

        var desired = Settings.ZoomFor(tab.Url);
        if (Math.Abs(desired - tab.Zoom) < 0.001)
        {
            return;
        }

        tab.Zoom = desired;
        _suppressZoomPersist = true;
        try
        {
            view.ZoomFactor = desired;
        }
        catch (Exception)
        {
            // Ignore teardown races.
        }
        finally
        {
            _suppressZoomPersist = false;
        }

        OnPropertyChanged(nameof(ActiveZoomLabel));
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

    public void SetCosmeticCleanup(bool enabled)
    {
        Settings.CosmeticCleanupEnabled = enabled;
        SaveSettings();
        if (!enabled && _activeTab?.Core is { } core)
        {
            _ = core.ExecuteScriptAsync(Scripts.Get("restore-hidden.js") ?? "0");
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
        RebuildFolderList();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, added ? "已加入收藏" : "已移除收藏");
        return added;
    }

    /// <summary>
    /// Saves a URL the user typed instead of the active page (start-page "添加收藏", imported
    /// lists). Returns null when the URL is already saved or empty.
    /// </summary>
    public Bookmark? AddManualBookmark(string url, string? title, string folderId = "", bool favorite = false)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var label = string.IsNullOrWhiteSpace(title) ? UrlPolicy.DisplayHost(url) : title!;
        var bookmark = Bookmarks.Add(url, label, folderId, favorite);
        if (bookmark is null)
        {
            Toast?.Invoke(this, "该网址已在收藏中");
            return null;
        }

        Bookmarks.Save();
        RebuildFolderList();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, "已加入收藏");
        return bookmark;
    }

    /// <summary>Lets a hosted page raise the same transient message the shell shows.</summary>
    public void ToastMessage(string message) => Toast?.Invoke(this, message);

    public void AddBookmark(BrowserTab tab, string? title = null, string folderId = "", bool favorite = false)
    {
        if (tab.IsHome)
        {
            Toast?.Invoke(this, "请先打开网页");
            return;
        }

        var bookmark = Bookmarks.Add(tab.Url, title ?? tab.DisplayTitle, folderId, favorite);
        if (bookmark is null)
        {
            Bookmarks.Update(tab.Url, title, folderId);
            var existing = Bookmarks.Find(tab.Url);
            if (existing is not null && existing.IsFavorite != favorite)
            {
                Bookmarks.SetFavorite(existing.Url, favorite);
            }
        }

        Bookmarks.Save();
        tab.IsBookmarked = true;
        RebuildFolderList();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, "已保存收藏");
    }

    public void UpdateBookmark(string url, string title, string folderId, bool favorite)
    {
        Bookmarks.Update(url, title, folderId);
        Bookmarks.SetFavorite(url, favorite);
        Bookmarks.Save();
        RebuildFolderList();
        foreach (var tab in Tabs.Where(item => item.Url.Equals(url, StringComparison.OrdinalIgnoreCase)))
        {
            tab.IsBookmarked = true;
        }

        LibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveBookmark(Bookmark bookmark)
    {
        Bookmarks.Remove(bookmark.Url);
        Bookmarks.Save();
        foreach (var tab in Tabs.Where(tab => tab.Url.Equals(bookmark.Url, StringComparison.OrdinalIgnoreCase)))
        {
            tab.IsBookmarked = false;
        }

        RebuildFolderList();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleFavorite(string url)
    {
        var bookmark = Bookmarks.Find(url);
        if (bookmark is null)
        {
            return;
        }

        Bookmarks.SetFavorite(url, !bookmark.IsFavorite);
        Bookmarks.Save();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, bookmark.IsFavorite ? "已从主页移除" : "已固定到主页");
    }

    public void MoveFavorite(string url, int delta)
    {
        if (Bookmarks.ReorderFavorite(url, delta))
        {
            Bookmarks.Save();
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ---------------------------------------------------------- quick access

    /// <summary>
    /// Adds an explicit new-tab shortcut. Returns false when the address is not navigable or the
    /// host already has a tile (shipped default or user shortcut).
    /// </summary>
    public bool AddQuickSite(string title, string url)
    {
        var normalized = QuickSitePolicy.NormalizeUrl(url);
        var host = QuickSitePolicy.HostOf(normalized);
        if (normalized.Length == 0 || host.Length == 0)
        {
            Toast?.Invoke(this, "请输入有效的网址");
            return false;
        }

        if (QuickSites.Any(site => QuickSitePolicy.HostOf(site.Url).Equals(host, StringComparison.OrdinalIgnoreCase)))
        {
            Toast?.Invoke(this, "快捷访问里已有这个网站");
            return false;
        }

        Settings.QuickSites.RemoveAll(site =>
            QuickSitePolicy.HostOf(site.Url).Equals(host, StringComparison.OrdinalIgnoreCase));
        Settings.QuickSites.Add(new QuickSite
        {
            Title = QuickSitePolicy.ResolveTitle(title, normalized),
            Url = normalized,
        });
        Settings.HiddenQuickHosts.RemoveAll(hidden => hidden.Equals(host, StringComparison.OrdinalIgnoreCase));
        SaveSettings();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, "已加入快捷访问");
        return true;
    }

    public bool UpdateQuickSite(string originalUrl, string title, string url)
    {
        var normalized = QuickSitePolicy.NormalizeUrl(url);
        var host = QuickSitePolicy.HostOf(normalized);
        if (normalized.Length == 0 || host.Length == 0)
        {
            Toast?.Invoke(this, "请输入有效的网址");
            return false;
        }

        // The grid is custom-then-defaults, so editing materialises the visible order: editing a
        // shipped default has to keep its slot, and a changed URL must not leave the old tile behind.
        var originalHost = QuickSitePolicy.HostOf(originalUrl);
        var edited = new QuickSite
        {
            Title = QuickSitePolicy.ResolveTitle(title, normalized),
            Url = normalized,
        };

        var visible = QuickSites.Select(site => site.Clone()).ToList();
        var index = visible.FindIndex(site =>
            QuickSitePolicy.HostOf(site.Url).Equals(originalHost, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            visible[index] = edited;
        }
        else
        {
            visible.Add(edited);
        }

        visible.RemoveAll(site =>
            !ReferenceEquals(site, edited) &&
            QuickSitePolicy.HostOf(site.Url).Equals(host, StringComparison.OrdinalIgnoreCase));

        Settings.QuickSites = visible;
        Settings.HiddenQuickHosts.RemoveAll(hidden =>
            hidden.Equals(host, StringComparison.OrdinalIgnoreCase) ||
            hidden.Equals(originalHost, StringComparison.OrdinalIgnoreCase));
        SaveSettings();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, "已更新快捷访问");
        return true;
    }

    /// <summary>Removes a tile; removing a shipped default hides its host so it stays gone.</summary>
    public void RemoveQuickSite(string url)
    {
        var host = QuickSitePolicy.HostOf(url);
        if (host.Length == 0)
        {
            return;
        }

        Settings.QuickSites.RemoveAll(site =>
            QuickSitePolicy.HostOf(site.Url).Equals(host, StringComparison.OrdinalIgnoreCase));
        if (!Settings.HiddenQuickHosts.Contains(host, StringComparer.OrdinalIgnoreCase))
        {
            Settings.HiddenQuickHosts.Add(host.ToLowerInvariant());
        }

        SaveSettings();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, "已从快捷访问移除");
    }

    public void MoveQuickSite(string url, int delta)
    {
        var host = QuickSitePolicy.HostOf(url);
        var visible = QuickSites.ToList();
        var index = visible.FindIndex(site =>
            QuickSitePolicy.HostOf(site.Url).Equals(host, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index + delta < 0 || index + delta >= visible.Count)
        {
            return;
        }

        // The grid is custom-then-defaults, so a move materialises the visible order as explicit
        // shortcuts; otherwise dragging a shipped default would be a no-op. Hidden hosts stay
        // hidden because none of them can be part of the visible order.
        var movable = visible.Select(site => site.Clone()).ToList();
        if (!QuickSitePolicy.Move(movable, url, delta))
        {
            return;
        }

        Settings.QuickSites = movable;
        SaveSettings();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Drops every custom shortcut and un-hides the shipped defaults.</summary>
    public void ResetQuickSites()
    {
        Settings.QuickSites.Clear();
        Settings.HiddenQuickHosts.Clear();
        SaveSettings();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, "已恢复默认快捷访问");
    }

    public BookmarkFolder? CreateBookmarkFolder(string name)
    {
        var folder = Bookmarks.CreateFolder(name);
        if (folder is null)
        {
            Toast?.Invoke(this, "文件夹名称为空或已存在");
            return null;
        }

        Bookmarks.Save();
        RebuildFolderList();
        return folder;
    }

    public void DeleteBookmarkFolder(BookmarkFolder folder)
    {
        Bookmarks.DeleteFolder(folder.Id);
        Bookmarks.Save();
        RebuildFolderList();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RenameBookmarkFolder(BookmarkFolder folder, string name)
    {
        if (Bookmarks.RenameFolder(folder.Id, name))
        {
            Bookmarks.Save();
            RebuildFolderList();
        }
    }

    public void RebuildFolderList()
    {
        BookmarkFolders.Clear();
        foreach (var folder in Bookmarks.Folders)
        {
            BookmarkFolders.Add(folder);
        }

        OnPropertyChanged(nameof(BookmarkFolders));
    }

    public void ClearHistory()
    {
        History.Clear();
        History.Save();
        OnPropertyChanged(nameof(History));
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, "浏览历史已清除");
    }

    // -------------------------------------------------------- bookmark sync

    public object BuildBookmarksSyncPayload() => BookmarkSyncPolicy.BuildPayload(Bookmarks);

    public bool MergeRemoteBookmarks(string payloadJson)
    {
        var changed = BookmarkSyncPolicy.MergeRemote(Bookmarks, payloadJson);
        if (changed)
        {
            Bookmarks.Save();
            RebuildFolderList();
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    /// <summary>True when local bookmark edits have not been acknowledged by a scope push.</summary>
    public bool BookmarksDirty => Bookmarks.IsDirty;

    public void MarkBookmarksSynced(int version)
    {
        Bookmarks.SyncedVersion = Math.Max(0, version);
        Bookmarks.MarkSynced();
        Bookmarks.Save();
    }

    // ---------------------------------------------------------- extensions

    public int ExtensionCount => Extensions.Entries.Count;

    public int PendingExtensionCount => Extensions.Pending.Count;

    /// <summary>Manager rows for installed extensions followed by records synced from other devices.</summary>
    public ObservableCollection<ExtensionRow> InstalledExtensions { get; } = new();

    public string ExtensionsSummary
    {
        get
        {
            var installed = Extensions.Entries.Count;
            var pending = Extensions.Pending.Count;
            var text = installed == 0 ? "尚未安装扩展" : $"已安装 {installed} 个扩展";
            return pending == 0 ? text : text + $" · {pending} 个来自其他设备";
        }
    }

    /// <summary>
    /// Registers every enabled extension in a WebView2 profile the first time it is used. InPrivate
    /// shares one WebView2 profile, and only extensions that opted into private browsing may load
    /// there — otherwise a normal tab would poison the private partition by registering them.
    /// </summary>
    private async Task ApplyRegisteredExtensionsAsync(BrowserTab tab, CoreWebView2Profile profile)
    {
        var profileKey = tab.IsPrivate ? InPrivateProfileKey : tab.ProfileName;
        _profiles[profileKey] = profile;
        if (!_extensionsApplied.Add(profileKey))
        {
            return;
        }

        var changed = false;
        foreach (var record in Extensions.Entries.ToList())
        {
            if (tab.IsPrivate && !record.AllowInPrivate)
            {
                continue;
            }

            if (!record.Enabled || record.IsPending)
            {
                continue;
            }

            if (await AddToProfileAsync(record, profile).ConfigureAwait(true))
            {
                changed = true;
            }
        }

        if (changed)
        {
            Extensions.Save();
        }
    }

    /// <summary>Adds one extension to a profile and keeps the WebView2 id on the record.</summary>
    private static async Task<bool> AddToProfileAsync(InstalledExtension record, CoreWebView2Profile profile)
    {
        if (!ExtensionPolicy.IsValidFolder(record.DirectoryPath))
        {
            record.LastError = "扩展目录或 manifest.json 不可用";
            return false;
        }

        try
        {
            var extension = await profile.AddBrowserExtensionAsync(record.DirectoryPath).ConfigureAwait(true);
            var changed = !record.WebViewId.Equals(extension.Id, StringComparison.Ordinal);
            record.WebViewId = extension.Id;
            record.LastError = string.Empty;
            if (!record.Enabled && extension.IsEnabled)
            {
                await extension.EnableAsync(false).ConfigureAwait(true);
            }
            else if (record.Enabled && !extension.IsEnabled)
            {
                await extension.EnableAsync(true).ConfigureAwait(true);
            }

            return changed;
        }
        catch (Exception ex)
        {
            // A moved/invalid folder only costs that extension; the browser still starts.
            record.LastError = "加载失败：" + ex.Message;
            return false;
        }
    }

    private InstalledExtension? RegisterExtension(
        ExtensionManifest manifest,
        ExtensionSourceKind source,
        string folder,
        string id,
        string? webViewId = null)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var existing = Extensions.FindById(id) ?? Extensions.FindByFingerprint(
            ExtensionPolicy.Fingerprint(manifest.Name, manifest.Version));
        var record = existing ?? new InstalledExtension();
        var installedAt = existing?.InstalledAtMs > 0 ? existing.InstalledAtMs : now;

        record.Id = id;
        record.Source = source;
        record.DirectoryPath = ExtensionPolicy.SafeFullPath(folder);
        record.RefreshFrom(manifest, now);
        record.InstalledAtMs = installedAt;
        if (!string.IsNullOrWhiteSpace(webViewId))
        {
            record.WebViewId = webViewId!;
        }

        Extensions.AddOrReplace(record);
        Extensions.Save();
        return record;
    }

    /// <summary>Loads an unpacked extension folder (Chrome's developer-mode install).</summary>
    public async Task<string?> AddExtensionAsync(string folderPath)
    {
        var full = ExtensionPolicy.SafeFullPath(folderPath);
        if (!ExtensionPolicy.IsValidFolder(full))
        {
            Toast?.Invoke(this, "所选文件夹缺少有效的 manifest.json");
            return null;
        }

        var manifest = ExtensionManifest.Load(full);
        if (manifest is null)
        {
            Toast?.Invoke(this, "manifest.json 无法解析");
            return null;
        }

        var record = RegisterExtension(
            manifest,
            ExtensionSourceKind.Unpacked,
            full,
            ExtensionPolicy.IdForUnpacked(full))!;
        await InstallIntoProfilesAsync(record).ConfigureAwait(true);
        await AfterExtensionChangeAsync().ConfigureAwait(true);
        Toast?.Invoke(this, "已加载扩展：" + manifest.Name);
        return record.Id;
    }

    /// <summary>Installs a `.zip`/`.crx` package into the managed extension folder and loads it.</summary>
    public async Task<string?> InstallExtensionPackageAsync(string packagePath)
    {
        if (!ExtensionPackage.IsPackageFile(packagePath))
        {
            Toast?.Invoke(this, "请选择 .zip 或 .crx 扩展程序包");
            return null;
        }

        var result = ExtensionPackage.Install(packagePath, AppPaths.ExtensionPackagesFolder, out var error);
        if (result is null)
        {
            Toast?.Invoke(this, error);
            return null;
        }

        var record = RegisterExtension(
            result.Manifest,
            ExtensionSourceKind.Packaged,
            result.FolderPath,
            ExtensionPolicy.IdForPackage(result.Manifest.Name, Path.GetFileName(packagePath)))!;
        await InstallIntoProfilesAsync(record).ConfigureAwait(true);
        await AfterExtensionChangeAsync().ConfigureAwait(true);
        Toast?.Invoke(this, "已安装扩展：" + result.Manifest.Name);
        return record.Id;
    }

    /// <summary>
    /// Extensions already installed in Chrome/Edge/Chromium that this browser does not have yet.
    /// Read-only discovery; the user confirms before anything is installed.
    /// </summary>
    public IReadOnlyList<ChromeExtensionCandidate> DiscoverChromeExtensions()
    {
        var installed = Extensions.Entries
            .Select(record => record.Fingerprint)
            .Where(fingerprint => !string.IsNullOrWhiteSpace(fingerprint))
            .ToList();
        return ChromeExtensionImportPolicy.Discover(
            ChromeExtensionImportPolicy.DefaultUserDataRoots(),
            installed,
            ExtensionPolicy.MaxExtensions);
    }

    /// <summary>Registers the chosen Chromium extension folders and loads them into every profile.</summary>
    public async Task<(int Imported, int Failed)> ImportChromeExtensionsAsync(
        IEnumerable<ChromeExtensionCandidate> candidates)
    {
        var imported = 0;
        var failed = 0;
        foreach (var candidate in candidates)
        {
            var manifest = ExtensionManifest.Load(candidate.FolderPath);
            if (manifest is null ||
                Extensions.FindByFingerprint(ExtensionPolicy.Fingerprint(manifest.Name, manifest.Version)) is not null)
            {
                failed++;
                continue;
            }

            var record = RegisterExtension(
                manifest,
                ExtensionSourceKind.Unpacked,
                candidate.FolderPath,
                ExtensionPolicy.IdForUnpacked(candidate.FolderPath));
            if (record is null)
            {
                failed++;
                continue;
            }

            await InstallIntoProfilesAsync(record).ConfigureAwait(true);
            imported++;
        }

        if (imported > 0)
        {
            await AfterExtensionChangeAsync().ConfigureAwait(true);
        }

        return (imported, failed);
    }

    /// <summary>
    /// Imports a Tampermonkey/Greasemonkey <c>.user.js</c> as a first-class extension, matching
    /// macOS: the metadata block becomes a MV3 manifest and the script a content script.
    /// </summary>
    public async Task<string?> InstallUserScriptAsync(string scriptPath)
    {
        var full = ExtensionPolicy.SafeFullPath(scriptPath);
        if (!File.Exists(full))
        {
            Toast?.Invoke(this, "找不到用户脚本文件");
            return null;
        }

        string content;
        try
        {
            content = File.ReadAllText(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Toast?.Invoke(this, "读取用户脚本失败：" + ex.Message);
            return null;
        }

        var fallback = Path.GetFileNameWithoutExtension(full);
        if (fallback.EndsWith(".user", StringComparison.OrdinalIgnoreCase))
        {
            fallback = Path.GetFileNameWithoutExtension(fallback);
        }

        var result = UserScriptParser.Install(
            content, fallback, AppPaths.ExtensionPackagesFolder, out var error);
        if (result is null)
        {
            Toast?.Invoke(this, error);
            return null;
        }

        // UserScriptParser.Install names the folder with the canonical id.
        var id = Path.GetFileName(result.FolderPath);
        var record = RegisterExtension(
            result.Manifest, ExtensionSourceKind.UserScript, result.FolderPath, id)!;
        await InstallIntoProfilesAsync(record).ConfigureAwait(true);
        await AfterExtensionChangeAsync().ConfigureAwait(true);
        Toast?.Invoke(this, "已导入用户脚本：" + result.Manifest.Name);
        return record.Id;
    }

    private async Task InstallIntoProfilesAsync(InstalledExtension record)
    {
        foreach (var profile in _profiles.Values.Distinct())
        {
            try
            {
                await AddToProfileAsync(record, profile).ConfigureAwait(true);
            }
            catch (Exception)
            {
                // Another profile may be in a transient state; the next activation retries.
            }
        }

        Extensions.Save();
    }

    /// <summary>Re-reads manifest.json and re-registers the extension so edits take effect.</summary>
    public async Task ReloadExtensionAsync(string id)
    {
        var record = Extensions.FindById(id);
        if (record is null)
        {
            return;
        }

        var manifest = ExtensionManifest.Load(record.DirectoryPath);
        if (manifest is null)
        {
            record.LastError = "manifest.json 无法解析";
            Extensions.Save();
            await RefreshExtensionsAsync().ConfigureAwait(true);
            Toast?.Invoke(this, record.LastError);
            return;
        }

        record.RefreshFrom(manifest, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        foreach (var profile in _profiles.Values.Distinct())
        {
            try
            {
                var extensions = await profile.GetBrowserExtensionsAsync().ConfigureAwait(true);
                var runtime = extensions.FirstOrDefault(item =>
                    item.Id.Equals(record.WebViewId, StringComparison.Ordinal));
                if (runtime is not null)
                {
                    await runtime.RemoveAsync().ConfigureAwait(true);
                }

                await AddToProfileAsync(record, profile).ConfigureAwait(true);
            }
            catch (Exception)
            {
                // Reload is best effort; a failure is reported through lastError.
            }
        }

        Extensions.Save();
        await AfterExtensionChangeAsync().ConfigureAwait(true);
        Toast?.Invoke(this, "已重新加载扩展");
    }

    public async Task RefreshExtensionsAsync()
    {
        InstalledExtensions.Clear();
        var profiles = _profiles.Values.Distinct().ToList();
        var runtimeState = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var profile in profiles)
        {
            try
            {
                foreach (var extension in await profile.GetBrowserExtensionsAsync().ConfigureAwait(true))
                {
                    runtimeState[extension.Id] = extension.IsEnabled;
                }
            }
            catch (Exception)
            {
                // Extensions are optional; an unsupported runtime simply shows manifest metadata.
            }
        }

        foreach (var record in Extensions.Entries)
        {
            // Prefer the live runtime state; a record that has not been registered yet keeps its
            // persisted choice so the toggle does not flip on the next refresh.
            var runtimeEnabled = record.Enabled;
            if (record.WebViewId.Length > 0 &&
                runtimeState.TryGetValue(record.WebViewId, out var liveEnabled))
            {
                runtimeEnabled = liveEnabled;
            }

            InstalledExtensions.Add(BuildRow(record, runtimeEnabled));
        }

        foreach (var record in Extensions.Pending)
        {
            InstalledExtensions.Add(BuildRow(record, record.Enabled));
        }

        OnPropertyChanged(nameof(ExtensionCount));
        OnPropertyChanged(nameof(PendingExtensionCount));
        OnPropertyChanged(nameof(ExtensionsSummary));
    }

    private static ExtensionRow BuildRow(InstalledExtension record, bool runtimeEnabled) => new()
    {
        Id = record.Id,
        Name = record.Name,
        Version = record.Version,
        Description = record.Description,
        Detail = record.DetailLabel,
        Source = record.SourceLabel,
        Initial = record.Initial,
        Icon = ExtensionIconCache.Load(record.ResolveIconPath()),
        IsEnabled = runtimeEnabled,
        IsPending = record.IsPending,
        FolderPath = record.DirectoryPath,
        PermissionsText = string.Join("\n", DescribePermissions(record)),
        SiteAccessText = DescribeSiteAccess(record),
        WebViewId = record.WebViewId,
        LastError = record.LastError,
        CanRemove = !record.IsPending,
    };

    private static IEnumerable<string> DescribePermissions(InstalledExtension record)
    {
        var hosts = record.HostPermissions;
        if (hosts.Any(pattern =>
                pattern.Equals("<all_urls>", StringComparison.OrdinalIgnoreCase) ||
                pattern.Equals("*://*/*", StringComparison.OrdinalIgnoreCase)))
        {
            yield return "读取和更改您在所有网站上的数据";
        }
        else if (hosts.Count > 0)
        {
            yield return "读取和更改您在指定网站上的数据（" + string.Join("、", hosts.Take(3)) + "）";
        }

        foreach (var permission in record.Permissions)
        {
            var text = permission switch
            {
                "storage" => "在本地存储扩展配置与偏好数据",
                "tabs" => "访问浏览器标签页的标题与网址状态",
                "activeTab" => "在您点击扩展时临时访问当前活跃标签页",
                "scripting" => "向当前页面动态注入脚本或自定义样式",
                "contextMenus" => "在网页右键上下文菜单中添加快捷操作",
                "notifications" => "显示桌面通知提示",
                "declarativeNetRequest" or "declarativeNetRequestWithHostAccess" or "webRequest" =>
                    "拦截或优化网页网络请求规则",
                "clipboardWrite" or "clipboardRead" => "读写系统剪贴板文本内容",
                "cookies" => "读取或修改网站 Cookie",
                _ => string.Empty,
            };
            if (text.Length > 0)
            {
                yield return text;
            }
        }

        if (hosts.Count == 0 && record.Permissions.Count == 0)
        {
            yield return "无需特殊系统权限（仅在您调用时运行）";
        }
    }

    private static string DescribeSiteAccess(InstalledExtension record)
    {
        if (record.IsPending)
        {
            return "尚未在本机安装";
        }

        var hosts = record.HostPermissions;
        if (hosts.Count == 0)
        {
            return "仅在点击扩展时访问当前页面";
        }

        if (hosts.Any(pattern =>
                pattern.Equals("<all_urls>", StringComparison.OrdinalIgnoreCase) ||
                pattern.Equals("*://*/*", StringComparison.OrdinalIgnoreCase)))
        {
            return "在所有网站上读取和更改数据";
        }

        var sample = string.Join("、", hosts.Take(3));
        return hosts.Count > 3 ? $"在指定网站上读取和更改数据（{sample} 等）" : $"在指定网站上读取和更改数据（{sample}）";
    }

    /// <summary>Mirrors the runtime enable state onto the registry so it survives a restart.</summary>
    public async Task SetExtensionEnabledAsync(string id, bool enabled)
    {
        var record = Extensions.FindById(id);
        if (record is null)
        {
            return;
        }

        record.Enabled = enabled;
        record.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var profile in _profiles.Values.Distinct())
        {
            try
            {
                var extensions = await profile.GetBrowserExtensionsAsync().ConfigureAwait(true);
                var runtime = extensions.FirstOrDefault(item =>
                    item.Id.Equals(record.WebViewId, StringComparison.Ordinal));
                if (runtime is not null)
                {
                    await runtime.EnableAsync(enabled).ConfigureAwait(true);
                }
            }
            catch (Exception)
            {
                // Ignore profiles that are being torn down.
            }
        }

        Extensions.Save();
        await RefreshExtensionsAsync().ConfigureAwait(true);
        ExtensionStateChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, enabled ? "扩展已启用" : "扩展已停用");
    }

    public async Task RemoveExtensionAsync(string id)
    {
        var record = Extensions.FindById(id);
        if (record is null)
        {
            return;
        }

        foreach (var profile in _profiles.Values.Distinct())
        {
            try
            {
                var extensions = await profile.GetBrowserExtensionsAsync().ConfigureAwait(true);
                foreach (var runtime in extensions.Where(item =>
                             item.Id.Equals(record.WebViewId, StringComparison.Ordinal) ||
                             item.Name.Equals(record.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    await runtime.RemoveAsync().ConfigureAwait(true);
                }
            }
            catch (Exception)
            {
                // Removing from a dead profile is a no-op.
            }
        }

        Extensions.Remove(id, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Extensions.Save();

        // Only packages we unpacked ourselves are ours to delete; never touch a developer folder.
        if (record.Source == ExtensionSourceKind.Packaged &&
            record.DirectoryPath.StartsWith(
                Path.GetFullPath(AppPaths.ExtensionPackagesFolder) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.Delete(record.DirectoryPath, recursive: true);
            }
            catch (Exception)
            {
                // A locked file is cleaned up by the next install.
            }
        }

        // Removing an extension does not reload the page: Chrome waits for the next navigation,
        // and a reload here would interrupt a page the user is reading right now.
        await RefreshExtensionsAsync().ConfigureAwait(true);
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        ExtensionStateChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, "已移除扩展");
    }

    private async Task AfterExtensionChangeAsync()
    {
        await RefreshExtensionsAsync().ConfigureAwait(true);
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        ExtensionStateChanged?.Invoke(this, EventArgs.Empty);
        if (_activeTab is { IsHome: false } active)
        {
            active.Core?.Reload();
        }
    }

    // ---------------------------------------------------- extension sync

    public object BuildExtensionsSyncPayload() =>
        ExtensionSyncPolicy.BuildPayload(Extensions, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    private string BuildExtensionsSyncPayloadJson() =>
        System.Text.Json.JsonSerializer.Serialize(
            BuildExtensionsSyncPayload(), ZhuoBrowser.Core.Storage.JsonStore.Options);

    /// <summary>Merges the remote extensions scope, applies synced choices and tracks pending ones.</summary>
    public bool MergeRemoteExtensions(string payloadJson)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var local = ExtensionSyncPolicy.Parse(BuildExtensionsSyncPayloadJson(), now);
        var remote = ExtensionSyncPolicy.Parse(payloadJson, now);
        var merged = ExtensionSyncPolicy.Merge(local, remote, now);
        var result = ExtensionSyncPolicy.Apply(Extensions, merged, now);
        if (result.Changed)
        {
            Extensions.Save();
            _ = ApplySyncedExtensionStateAsync();
        }

        return result.Changed;
    }

    /// <summary>Pushes synced enabled/disabled choices into the live WebView2 profiles.</summary>
    private async Task ApplySyncedExtensionStateAsync()
    {
        foreach (var record in Extensions.Entries.ToList())
        {
            foreach (var profile in _profiles.Values.Distinct())
            {
                try
                {
                    var extensions = await profile.GetBrowserExtensionsAsync().ConfigureAwait(true);
                    var runtime = extensions.FirstOrDefault(item =>
                        item.Id.Equals(record.WebViewId, StringComparison.Ordinal));
                    if (runtime is not null && runtime.IsEnabled != record.Enabled)
                    {
                        await runtime.EnableAsync(record.Enabled).ConfigureAwait(true);
                    }
                }
                catch (Exception)
                {
                    // The next profile activation re-applies the registry.
                }
            }
        }

        await RefreshExtensionsAsync().ConfigureAwait(true);
    }

    public void MarkExtensionsSynced(int version)
    {
        Extensions.SyncedVersion = Math.Max(0, version);
        Extensions.Save();
    }

    // ---------------------------------------------------------- reading list

    public int ReadingCount => ReadingList.Count;

    public int UnreadReadingCount => ReadingList.UnreadCount;

    /// <summary>Runs the shared capture script, stores the article and writes its offline page.</summary>
    public async Task<ReadingArticle?> CaptureReadingAsync(BrowserTab tab)
    {
        if (tab.IsHome || tab.Core is not { } core)
        {
            Toast?.Invoke(this, "请先打开一篇文章");
            return null;
        }

        if (string.IsNullOrEmpty(Scripts.ArticleCapture))
        {
            Toast?.Invoke(this, "文章捕获脚本缺失");
            return null;
        }

        try
        {
            var raw = await core.ExecuteScriptAsync(Scripts.ArticleCapture);
            var payload = ReadingArticlePolicy.Parse(UnwrapScriptString(raw));
            if (payload is null || !payload.HasContent)
            {
                Toast?.Invoke(this, "此页无法提取正文");
                return null;
            }

            var article = ReadingArticlePolicy.CreateArticle(
                payload, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var replaced = ReadingList.Find(article.SourceUrl) is not null ||
                           ReadingList.Find(article.CanonicalUrl) is not null;
            ReadingList.AddOrReplace(article);
            ReadingList.Save();
            WriteOfflineArticle(article);
            LibraryChanged?.Invoke(this, EventArgs.Empty);
            Toast?.Invoke(this, replaced ? "已更新稍后阅读" : "已保存到稍后阅读");
            OnPropertyChanged(nameof(ReadingCount));
            OnPropertyChanged(nameof(UnreadReadingCount));
            return article;
        }
        catch (Exception)
        {
            Toast?.Invoke(this, "保存文章失败");
            return null;
        }
    }

    public string ArticlePath(ReadingArticle article) =>
        Path.Combine(AppPaths.ArticlesFolder, ReadingArticlePolicy.FileNameFor(article));

    private void WriteOfflineArticle(ReadingArticle article)
    {
        Directory.CreateDirectory(AppPaths.ArticlesFolder);
        File.WriteAllText(
            ArticlePath(article),
            ReadingArticlePolicy.BuildOfflineHtml(article, ReadingSettings.From(Settings.Reader)));
    }

    public async Task OpenReadingArticleAsync(ReadingArticle article)
    {
        var path = ArticlePath(article);
        if (!File.Exists(path))
        {
            // The JSON survived but the HTML did not (manual cleanup). Rebuild it from the store.
            try
            {
                WriteOfflineArticle(article);
            }
            catch (Exception)
            {
                Toast?.Invoke(this, "离线文章文件已丢失");
                return;
            }
        }

        if (article.ReadAtUnix == 0)
        {
            ReadingList.MarkRead(article.Id);
            ReadingList.Save();
            OnPropertyChanged(nameof(UnreadReadingCount));
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }

        await NewTabAsync(new Uri(path).AbsoluteUri).ConfigureAwait(true);
    }

    public void RemoveReadingArticle(ReadingArticle article)
    {
        ReadingList.Remove(article.Id);
        ReadingList.Save();
        try
        {
            File.Delete(ArticlePath(article));
        }
        catch (IOException)
        {
            // A locked file only costs disk space; the row is already gone.
        }

        OnPropertyChanged(nameof(ReadingCount));
        OnPropertyChanged(nameof(UnreadReadingCount));
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void MarkReadingRead(ReadingArticle article, bool read)
    {
        ReadingList.MarkRead(article.Id, read);
        ReadingList.Save();
        OnPropertyChanged(nameof(UnreadReadingCount));
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void MarkAllReadingRead()
    {
        var count = ReadingList.MarkAllRead();
        ReadingList.Save();
        OnPropertyChanged(nameof(UnreadReadingCount));
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, count == 0 ? "没有未读文章" : $"已标记 {count} 篇为已读");
    }

    public void ClearReadingList()
    {
        foreach (var article in ReadingList.Entries.ToList())
        {
            try
            {
                File.Delete(ArticlePath(article));
            }
            catch (IOException)
            {
                // Best effort; clearing the list is the user-visible contract.
            }
        }

        ReadingList.Clear();
        ReadingList.Save();
        OnPropertyChanged(nameof(ReadingCount));
        OnPropertyChanged(nameof(UnreadReadingCount));
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, "已清空稍后阅读");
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

    /// <summary>Profiles partition cookies/cache/login state. Switching only affects new tabs; an
    /// already-open page keeps the partition it was created with.</summary>
    public bool SetActiveProfile(string name)
    {
        var clean = ProfilePolicy.Sanitize(name);
        var match = Settings.Profiles.FirstOrDefault(item =>
            item.Equals(clean, StringComparison.OrdinalIgnoreCase));
        if (match is null || match == Settings.ActiveProfile)
        {
            return false;
        }

        Settings.ActiveProfile = match;
        SaveSettings();
        OnPropertyChanged(nameof(ActiveProfile));
        OnPropertyChanged(nameof(ProfileInitial));
        OnPropertyChanged(nameof(Settings));
        Toast?.Invoke(this, $"新标签页将使用「{match}」个人资料");
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool CreateProfile(string name)
    {
        if (!ProfilePolicy.CanCreate(name, Settings.Profiles))
        {
            Toast?.Invoke(this, "资料名称为空、重复或数量已达上限");
            return false;
        }

        var clean = ProfilePolicy.Sanitize(name);
        Settings.Profiles.Add(clean);
        Settings.ActiveProfile = clean;
        SaveSettings();
        OnPropertyChanged(nameof(ActiveProfile));
        OnPropertyChanged(nameof(ProfileInitial));
        OnPropertyChanged(nameof(Settings));
        Toast?.Invoke(this, $"已创建个人资料「{clean}」");
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Removes a profile, its open tabs and its WebView2 data directory. Leaving the partition on
    /// disk would let a re-created profile name inherit the old cookies and logins.
    /// </summary>
    public async Task<bool> RemoveProfileAsync(string name)
    {
        var match = Settings.Profiles.FirstOrDefault(item =>
            item.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (match is null || match == ProfilePolicy.DefaultName || Settings.Profiles.Count <= 1)
        {
            Toast?.Invoke(this, "默认资料不能删除");
            return false;
        }

        // Switch the active profile before closing anything: closing the last tab creates a
        // replacement tab, and that tab must not be born into the profile being deleted.
        Settings.Profiles.Remove(match);
        Settings.ActiveProfile = ProfilePolicy.ResolveActive(Settings.ActiveProfile, Settings.Profiles);
        if (Settings.ActiveProfile.Equals(match, StringComparison.OrdinalIgnoreCase))
        {
            Settings.ActiveProfile = Settings.Profiles[0];
        }

        SaveSettings();

        foreach (var tab in Tabs.Where(tab =>
                     !tab.IsPrivate && tab.ProfileName.Equals(match, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            await CloseTabAsync(tab).ConfigureAwait(true);
        }

        var runtimeName = ProfilePolicy.RuntimeProfileName(match, ProfilePolicy.DefaultName) ?? match;
        if (_profiles.Remove(runtimeName, out var profile))
        {
            try
            {
                profile.Delete();
            }
            catch (Exception)
            {
                // The profile can already be gone (crash recovery); the settings edit still stands.
            }
        }

        _profiles.Remove(match);
        _extensionsApplied.Remove(match);
        _extensionsApplied.Remove(runtimeName);

        OnPropertyChanged(nameof(ActiveProfile));
        OnPropertyChanged(nameof(ProfileInitial));
        OnPropertyChanged(nameof(Settings));
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        Toast?.Invoke(this, $"已移除个人资料「{match}」，新标签页改用「{Settings.ActiveProfile}」");
        return true;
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
        _ = EnforceResidencyAsync();
        OnPropertyChanged(nameof(Settings));
        OnPropertyChanged(nameof(MemoryStateLabel));
    }

    public void SetMemorySaver(bool enabled)
    {
        Settings.TabHibernationEnabled = enabled;
        SaveSettings();
        if (enabled)
        {
            _ = EnforceResidencyAsync();
        }
        else
        {
            // Turning the opt-in mode off restores the resident contract: wake what it froze.
            _ = WakeAllHibernatedAsync();
        }

        OnPropertyChanged(nameof(Settings));
        OnPropertyChanged(nameof(MemoryStateLabel));
        Toast?.Invoke(this, enabled ? "已开启内存节省模式，后台标签会冻结" : "已关闭内存节省模式，所有标签常驻");
    }

    private async Task WakeAllHibernatedAsync()
    {
        foreach (var tab in Tabs.Where(item => item.IsHibernated && !item.IsHome).ToList())
        {
            try
            {
                await EnsureViewAsync(tab).ConfigureAwait(true);
                NavigateCoreIfNeeded(tab);
                tab.IsHibernated = false;
                tab.IsStale = false;
            }
            catch (Exception)
            {
                // A tab with no host may fail to rebuild; the next activation retries.
            }
        }

        UpdateVisibility();
        OnPropertyChanged(nameof(LiveTabCount));
        OnPropertyChanged(nameof(MemoryStateLabel));
    }

    public void SetTrackingPrevention(TrackingPreventionLevel level)
    {
        Settings.TrackingPrevention = level;
        SaveSettings();
        foreach (var tab in Tabs)
        {
            if (tab.Core is { } core)
            {
                core.Profile.PreferredTrackingPreventionLevel =
                    (CoreWebView2TrackingPreventionLevel)SecurityPolicy.WebViewTrackingLevel(level);
            }
        }

        OnPropertyChanged(nameof(Settings));
    }

    public void SetSecureConnections(bool enabled)
    {
        Settings.AlwaysUseSecureConnections = enabled;
        SaveSettings();
        Toast?.Invoke(this, enabled ? "已启用 HTTPS 优先" : "已关闭 HTTPS 优先");
    }

    public void SetDoNotTrack(bool enabled)
    {
        Settings.SendDoNotTrack = enabled;
        SaveSettings();
    }

    public void SetAutofill(bool enabled)
    {
        Settings.AutofillEnabled = enabled;
        SaveSettings();
        foreach (var tab in Tabs)
        {
            if (tab.Core is { } core)
            {
                core.Profile.IsGeneralAutofillEnabled = enabled;
                core.Profile.IsPasswordAutosaveEnabled = enabled;
            }
        }
    }

    public void SetClearOnExit(bool enabled)
    {
        Settings.ClearOnExit = enabled;
        SaveSettings();
    }

    public void SetRestoreSession(bool enabled)
    {
        Settings.RestoreSessionOnLaunch = enabled;
        SaveSettings();
    }

    public void SetShowQuickSites(bool enabled)
    {
        Settings.ShowQuickSites = enabled;
        SaveSettings();
    }

    public void SetAddressSuggestions(bool enabled)
    {
        Settings.AddressSuggestionsEnabled = enabled;
        SaveSettings();
    }

    public void SetWallpaper(WallpaperMode mode, string path, string? bingDate = null, bool pinned = false)
    {
        Settings.WallpaperMode = mode;
        Settings.WallpaperPath = path ?? string.Empty;
        Settings.BingWallpaperPinned = mode == WallpaperMode.Bing && pinned;
        if (bingDate is not null)
        {
            Settings.BingWallpaperDate = bingDate;
        }

        SaveSettings();
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stores the downloaded archive metadata and makes it the active start-page image.</summary>
    public void ApplyBingWallpaper(BingWallpaper wallpaper, string filePath, bool pinned = false)
    {
        var record = BingWallpapers.AddOrReplace(new BingWallpaperRecord
        {
            Date = wallpaper.Date,
            Title = wallpaper.Title,
            Copyright = wallpaper.Copyright,
            ImageUrl = wallpaper.ImageUrl,
            FilePath = filePath,
            DownloadedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
        BingWallpapers.Save();
        SetWallpaper(WallpaperMode.Bing, record.FilePath, record.Date, pinned);
        Toast?.Invoke(this, "已应用必应壁纸：" + BingWallpaperPolicy.DisplayDate(record.Date));
    }

    public void RememberBingArchive(IEnumerable<BingWallpaper> wallpapers)
    {
        foreach (var wallpaper in wallpapers)
        {
            var existing = BingWallpapers.Find(wallpaper.Date);
            BingWallpapers.AddOrReplace(new BingWallpaperRecord
            {
                Date = wallpaper.Date,
                Title = wallpaper.Title,
                Copyright = wallpaper.Copyright,
                ImageUrl = wallpaper.ImageUrl,
                FilePath = existing?.FilePath ?? string.Empty,
                DownloadedAtUnix = existing?.DownloadedAtUnix ?? 0,
            });
        }

        BingWallpapers.Save();
        OnPropertyChanged(nameof(BingWallpapers));
    }

    public IReadOnlyList<OmniSuggestion> Suggest(string input) =>
        Settings.AddressSuggestionsEnabled
            ? OmniSuggestions.Build(input, History.Entries, Bookmarks.Entries, Settings.Engine)
            : new List<OmniSuggestion>();

    public void SaveSettings()
    {
        Settings.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        BrowserSettings.Normalize(Settings);
        JsonStore.Save(AppPaths.SettingsPath, Settings);
    }

    /// <summary>Applies a cloud settings document without marking it as a new local edit.</summary>
    /// <summary>
    /// The scope document the user's other devices last published. A push replaces that document
    /// wholesale, so the snapshot is how a Windows push keeps macOS-only fields (Safe Browsing,
    /// DoH, web dark mode, …) instead of wiping them.
    /// </summary>
    public void RememberRemoteSettingsPayload(string payloadJson, long updatedAtMs, int version)
    {
        _settingsSyncBase.Remember(payloadJson, updatedAtMs, version);
        _settingsSyncBase.Save(AppPaths.SettingsSyncBasePath);
    }

    public bool ApplyRemoteSettingsPayload(string payloadJson)
    {
        var (changed, _) = SettingsSyncPolicy.ApplyRemote(Settings, payloadJson);
        if (!changed)
        {
            return false;
        }

        BrowserSettings.Normalize(Settings);
        JsonStore.Save(AppPaths.SettingsPath, Settings);

        // A merged document has to reach the live chrome and webviews immediately; otherwise the
        // window keeps showing the previous theme until the next restart.
        ApplyRuntimeSettings(persist: false);
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public object BuildSettingsSyncPayload() =>
        SettingsSyncPolicy.BuildPayload(
            Settings,
            Settings.UpdatedAtMs > 0
                ? Settings.UpdatedAtMs
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            _settingsSyncBase.PayloadJson);

    public void MarkSettingsSynced(int version)
    {
        Settings.SyncedSettingsVersion = Math.Max(0, version);
        BrowserSettings.Normalize(Settings);
        JsonStore.Save(AppPaths.SettingsPath, Settings);
    }

    public void ApplyRuntimeSettings(bool persist = true)
    {
        if (persist)
        {
            SaveSettings();
        }
        else
        {
            BrowserSettings.Normalize(Settings);
        }

        ThemeService.Apply(Settings.Theme);
        _isDark = ThemeService.IsDark;
        OnPropertyChanged(nameof(IsDark));
        foreach (var tab in Tabs)
        {
            if (tab.Core is { } core)
            {
                core.Profile.PreferredTrackingPreventionLevel =
                    (CoreWebView2TrackingPreventionLevel)SecurityPolicy.WebViewTrackingLevel(Settings.TrackingPrevention);
            }
        }

        ApplyPreferredColorScheme();
        OnPropertyChanged(nameof(Settings));
        OnPropertyChanged(nameof(MemoryStateLabel));
    }

    // ------------------------------------------------------------- find bar

    public bool FindSupported => _activeTab?.Core is not null;

    public bool FindCaseSensitive { get; private set; }

    public void SetFindCaseSensitive(bool value)
    {
        FindCaseSensitive = value;
        if (_activeTab?.Core is { } core && core.Find.MatchCount > 0)
        {
            StopFind();
        }
    }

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
        options.IsCaseSensitive = FindCaseSensitive;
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

    // --------------------------------------------------------------- print

    public void PrintActive()
    {
        if (_activeTab?.Core is { } core)
        {
            core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
        }
        else
        {
            Toast?.Invoke(this, "请先打开网页");
        }
    }

    public void SavePageActive()
    {
        if (_activeTab?.Core is { } core)
        {
            _ = core.ShowSaveAsUIAsync();
        }
        else
        {
            Toast?.Invoke(this, "请先打开网页");
        }
    }

    // ------------------------------------------------------------- downloads

    private void RestoreDownloads()
    {
        Downloads.Clear();
        foreach (var record in DownloadsStore.Entries)
        {
            if (record.State is DownloadState.Downloading or DownloadState.Paused)
            {
                // WebView2 downloads cannot be resumed in a new process.
                record.State = DownloadState.Failed;
                record.ErrorMessage = "上次退出时下载未完成";
            }

            Downloads.Add(new DownloadRow(record));
        }

        OnPropertyChanged(nameof(DownloadCount));
        OnPropertyChanged(nameof(ActiveDownloadCount));
    }

    public int DownloadCount => Downloads.Count;

    public int ActiveDownloadCount => Downloads.Count(row => row.CanPause || row.CanResume);

    public void PauseDownload(DownloadRow row)
    {
        try
        {
            row.Operation?.Pause();
            row.Record.State = DownloadState.Paused;
            row.Record.IsUserPaused = true;
            row.Refresh();
            SaveDownloadsSoon();
        }
        catch (Exception)
        {
            Toast?.Invoke(this, "无法暂停下载");
        }
    }

    public void ResumeDownload(DownloadRow row)
    {
        try
        {
            row.Operation?.Resume();
            row.Record.State = DownloadState.Downloading;
            row.Record.IsUserPaused = false;
            row.Refresh();
            SaveDownloadsSoon();
        }
        catch (Exception)
        {
            Toast?.Invoke(this, "无法继续下载");
        }
    }

    public void CancelDownload(DownloadRow row)
    {
        try
        {
            row.Operation?.Cancel();
            row.Record.State = DownloadState.Cancelled;
            row.Record.IsUserPaused = false;
            row.Record.CompletedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            row.Refresh();
            SaveDownloadsSoon();
        }
        catch (Exception)
        {
            Toast?.Invoke(this, "无法取消下载");
        }
    }

    public void RemoveDownload(DownloadRow row)
    {
        // Dropping the row without cancelling would leave the transfer writing to a file the user
        // just removed from the list.
        if (row.Operation is { } active && row.CanCancel)
        {
            try
            {
                active.Cancel();
            }
            catch (Exception)
            {
                // The operation may already be finished; removing the record still works.
            }
        }

        DownloadsStore.Remove(row.Id);
        Downloads.Remove(row);
        DownloadsStore.Save();
        OnPropertyChanged(nameof(DownloadCount));
        OnPropertyChanged(nameof(ActiveDownloadCount));
    }

    public void ClearFinishedDownloads()
    {
        var removed = Downloads.Where(row => !row.CanPause && !row.CanResume).ToList();
        if (removed.Count == 0)
        {
            Toast?.Invoke(this, "没有可清除的下载记录");
            return;
        }

        foreach (var row in removed)
        {
            DownloadsStore.Remove(row.Id);
            Downloads.Remove(row);
        }

        DownloadsStore.Save();
        OnPropertyChanged(nameof(DownloadCount));
        OnPropertyChanged(nameof(ActiveDownloadCount));
        Toast?.Invoke(this, "已清除下载记录");
    }

    public void OpenDownload(DownloadRow row)
    {
        try
        {
            if (!File.Exists(row.Record.FilePath))
            {
                Toast?.Invoke(this, "文件已被移动或删除");
                return;
            }

            Process.Start(new ProcessStartInfo { FileName = row.Record.FilePath, UseShellExecute = true });
        }
        catch (Exception)
        {
            Toast?.Invoke(this, "无法打开文件");
        }
    }

    public void ShowDownloadInFolder(DownloadRow row)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "/select,\"" + row.Record.FilePath + "\"",
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
            Toast?.Invoke(this, "无法打开下载文件夹");
        }
    }

    public void SaveDownloadsSoon()
    {
        _downloadSaveTimer.Stop();
        _downloadSaveTimer.Start();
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

        _environmentTask = CoreWebView2Environment.CreateAsync(
            null,
            AppPaths.UserDataFolder,
            new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true });
        return await _environmentTask.ConfigureAwait(true);
    }

    private async Task EnsureViewAsync(BrowserTab tab)
    {
        if (tab.View?.CoreWebView2 is not null)
        {
            return;
        }

        if (HostForPane(tab.PaneIndex >= 0 ? tab.PaneIndex : _activePane) is not { } host)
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
        host.Children.Add(view);

        try
        {
            var options = environment.CreateCoreWebView2ControllerOptions();
            if (tab.IsPrivate)
            {
                options.IsInPrivateModeEnabled = true;
            }
            else if (ProfilePolicy.RuntimeProfileName(tab.ProfileName, ProfilePolicy.DefaultName) is { } runtimeProfile)
            {
                options.ProfileName = runtimeProfile;
            }

            await view.EnsureCoreWebView2Async(environment, options).ConfigureAwait(true);
        }
        catch (Exception)
        {
            host.Children.Remove(view);
            view.Dispose();
            throw;
        }

        tab.View = view;
        tab.IsHibernated = false;
        tab.IsStale = false;
        tab.IsCrashed = false;
        if (tab.Favicon is null)
        {
            tab.Favicon = FaviconCache.Load(tab.Url);
        }

        ConfigureCore(tab, view.CoreWebView2);
        if (tab.Core is { } core)
        {
            core.IsMuted = tab.IsMuted;
            await ApplyRegisteredExtensionsAsync(tab, core.Profile).ConfigureAwait(true);
        }

        try
        {
            view.ZoomFactor = SiteZoomPolicy.Clamp(tab.Zoom);
        }
        catch (Exception)
        {
            // Old WebView2 runtimes can reject a zoom before the first navigation; retry on load.
        }

        UpdateVisibility();
        OnPropertyChanged(nameof(LiveTabCount));
        OnPropertyChanged(nameof(MemoryStateLabel));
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
        core.Profile.IsGeneralAutofillEnabled = Settings.AutofillEnabled;
        core.Profile.IsPasswordAutosaveEnabled = Settings.AutofillEnabled;
        core.Profile.PreferredTrackingPreventionLevel =
            (CoreWebView2TrackingPreventionLevel)SecurityPolicy.WebViewTrackingLevel(Settings.TrackingPrevention);
        _profile = core.Profile;
        ApplyPreferredColorScheme(core);

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);

        core.WebResourceRequested += (_, e) => OnWebResourceRequested(tab, core, e);
        core.NavigationStarting += (_, e) => OnNavigationStarting(tab, core, e);
        core.NavigationCompleted += (_, e) => OnNavigationCompleted(tab, core, e);
        core.SourceChanged += (_, _) => OnSourceChanged(tab, core);
        core.HistoryChanged += (_, _) => UpdateHistoryCapability(tab, core);
        core.DocumentTitleChanged += (_, _) => OnDocumentTitleChanged(tab, core);
        core.NewWindowRequested += (_, e) => OnNewWindowRequested(tab, e);
        core.DownloadStarting += (_, e) => HandleDownloadStarting(tab, tab.IsPrivate, e);
        core.PermissionRequested += (_, e) => OnPermissionRequested(tab, e);
        core.ProcessFailed += (_, e) => OnProcessFailed(tab, e);
        core.FaviconChanged += (_, _) => _ = OnFaviconChangedAsync(tab, core);
        core.ContextMenuRequested += (_, e) => OnContextMenuRequested(tab, core, e);
        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            if (tab == _activeTab)
            {
                FullScreenElementChanged?.Invoke(this, core.ContainsFullScreenElement);
            }
        };

        if (tab.View is { } view)
        {
            // The WPF WebView2 wrapper forwards Ctrl/Alt/F-key accelerators it catches from the
            // focused page as a routed PreviewKeyDown raised on the element itself. Keys typed
            // while a page has focus never reach the window's OnPreviewKeyDown, so this is the
            // only place the shell can hand them back to the shortcut table.
            view.PreviewKeyDown += OnViewPreviewKeyDown;
            view.ZoomFactorChanged += (_, _) =>
            {
                if (_suppressZoomPersist)
                {
                    return;
                }

                tab.Zoom = SiteZoomPolicy.Clamp(view.ZoomFactor);
                OnPropertyChanged(nameof(ActiveZoomLabel));
            };
        }
    }

    /// <summary>Raised when the WebView2 runtime is missing or refused to create a controller.</summary>
    public event EventHandler<Exception>? RuntimeFailure;

    /// <summary>Version of the installed Evergreen runtime, or null when it is not usable.</summary>
    public static string? RuntimeVersion
    {
        get
        {
            try
            {
                var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
                return string.IsNullOrWhiteSpace(version) ? null : version;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>An accelerator key forwarded from a focused page; the window decides what it means.</summary>
    public event EventHandler<KeyEventArgs>? ShortcutRequested;

    private void OnViewPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        ShortcutRequested?.Invoke(this, e);
    }

    public event EventHandler<bool>? FullScreenElementChanged;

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

    private void OnWebResourceRequested(BrowserTab tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e) =>
        ApplyRequestPolicy(core, e, tab);

    /// <summary>DNT + the shared network rule table. A popup passes no tab, so its hits are not
    /// attributed to a tab counter.</summary>
    private void ApplyRequestPolicy(
        CoreWebView2 core,
        CoreWebView2WebResourceRequestedEventArgs e,
        BrowserTab? tab)
    {
        // Do-Not-Track is a request header, not a setting WebView2 exposes.
        if (SecurityPolicy.ShouldSendDoNotTrack(Settings.SendDoNotTrack))
        {
            try
            {
                e.Request.Headers.SetHeader("DNT", "1");
                e.Request.Headers.SetHeader("Sec-GPC", "1");
            }
            catch (Exception)
            {
                // Headers are immutable for some internal requests; sending DNT is best-effort.
            }
        }

        if (!Settings.AdsBlockEnabled || Rules.RuleCount == 0)
        {
            return;
        }

        var uri = e.Request.Uri;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            return;
        }

        var resourceContext = e.ResourceContext;
        var isDocument = resourceContext == CoreWebView2WebResourceContext.Document;
        var pageHost = PageHostFor(tab, core);
        var blocked = BlockingPolicy.ShouldBlock(
            Settings.AdsBlockEnabled,
            Rules.RuleCount,
            isDocument,
            FetchDestination(e),
            pageHost.Length > 0 && Settings.IsHostAllowed(pageHost),
            Rules.IsBlocked(parsed));
        if (!blocked)
        {
            return;
        }

        e.Response = core.Environment.CreateWebResourceResponse(
            new MemoryStream(Array.Empty<byte>()),
            BlockingPolicy.BlockedStatusCode,
            BlockingPolicy.BlockedReasonPhrase,
            "Content-Type: " + BlockingPolicy.BlockedContentType);

        if (tab is not null)
        {
            tab.RecordBlocked();
            OnPropertyChanged(nameof(TotalBlocked));
        }
    }

    /// <summary>
    /// The per-site allowlist is about the page the user is reading, so it is keyed on the tab's
    /// top-level host. A popup has no tab, so its own document URL is the page.
    /// </summary>
    private static string PageHostFor(BrowserTab? tab, CoreWebView2 core)
    {
        if (tab is not null)
        {
            return tab.IsHome ? string.Empty : UrlPolicy.RawHost(tab.Url);
        }

        return UrlPolicy.RawHost(core.Source ?? string.Empty);
    }

    /// <summary><c>Sec-Fetch-Dest</c> separates a main-frame document from an ad iframe.</summary>
    private static string FetchDestination(CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            return e.Request.Headers.GetHeader("Sec-Fetch-Dest");
        }
        catch (Exception)
        {
            // The header is absent on some internal requests; treat those as non-documents.
            return string.Empty;
        }
    }

    private void OnNavigationStarting(BrowserTab tab, CoreWebView2 core, CoreWebView2NavigationStartingEventArgs e)
    {
        if (UrlPolicy.IsHomeUrl(e.Uri))
        {
            e.Cancel = true;
            return;
        }

        // In-page clicks to http:// get the same HTTPS-first treatment as typed addresses. The
        // retry guard prevents a loop when the secure attempt is the one that fails.
        if (Settings.AlwaysUseSecureConnections &&
            SecurityPolicy.UpgradeToHttps(e.Uri) is { } secure &&
            !_httpsRetried.Contains(tab.Id))
        {
            e.Cancel = true;
            _httpsFallbacks[tab.Id] = e.Uri;
            _httpsRetried.Add(tab.Id);
            core.Navigate(secure);
            return;
        }

        tab.IsLoading = true;
        tab.IsCrashed = false;
        // A new main-frame document gets its own per-page tallies; the session totals keep counting.
        tab.BeginBlockedPage();
        tab.CleanupCount = 0;
        OnPropertyChanged(nameof(ActiveHost));
        OnPropertyChanged(nameof(ActiveIsSecure));
    }

    private async void OnNavigationCompleted(
        BrowserTab tab, CoreWebView2 core, CoreWebView2NavigationCompletedEventArgs e)
    {
        tab.IsLoading = false;
        if (!e.IsSuccess)
        {
            // A failed restore must not leave the "restored from snapshot" bookkeeping behind,
            // otherwise the next real visit is silently left out of history.
            _suppressHistoryFor.Remove(tab.Id);
            _refreshAfterRestore.Remove(tab.Id);
            if (e.WebErrorStatus is CoreWebView2WebErrorStatus.ConnectionAborted or
                CoreWebView2WebErrorStatus.OperationCanceled)
            {
                return;
            }

            // HTTPS-first fallback: the secure host refused, so retry the original HTTP address
            // once. This is what makes the setting safe to leave on — but only for a connection
            // problem, never for a certificate failure (that would defeat the upgrade entirely).
            if (_httpsFallbacks.Remove(tab.Id, out var original))
            {
                if (!SecurityPolicy.AllowsCleartextFallback(ClassifySecureConnectionFault(e.WebErrorStatus)))
                {
                    _httpsRetried.Add(tab.Id);
                    tab.IsReader = false;
                    Toast?.Invoke(this, "安全连接证书无效，已阻止改用 HTTP 打开");
                    return;
                }

                _httpsRetried.Add(tab.Id);
                Toast?.Invoke(this, "安全连接不可用，已改用 HTTP 打开");
                core.Navigate(original);
                return;
            }

            tab.IsReader = false;
            return;
        }

        _httpsFallbacks.Remove(tab.Id);
        _httpsRetried.Remove(tab.Id);
        UpdateHistoryCapability(tab, core);
        SyncZoomToHost(tab);

        if (!tab.IsPrivate && !tab.IsHome && !_suppressHistoryFor.Remove(tab.Id))
        {
            History.Record(tab.Url, tab.Title);
            History.Save();
        }

        if (_refreshAfterRestore.Remove(tab.Id))
        {
            try
            {
                core.Reload();
            }
            catch (Exception)
            {
                // A page that navigated away mid-restore simply keeps the newer content.
            }
        }

        try
        {
            if (Settings.CosmeticCleanupEnabled &&
                !Settings.IsHostAllowed(UrlPolicy.RawHost(tab.Url)) &&
                !string.IsNullOrEmpty(Scripts.ContentCleanupStandard))
            {
                var raw = await core.ExecuteScriptAsync(Scripts.ContentCleanupStandard);
                tab.CleanupCount = ScriptBundle.ReadCount(UnwrapScriptString(raw), "cookieBanners");
            }

            if (tab.IsDesktop && !string.IsNullOrEmpty(Scripts.DesktopViewport))
            {
                await core.ExecuteScriptAsync(Scripts.DesktopViewport);
            }

            if (_pendingScroll.Remove(tab.Id) && tab.ScrollY > 0)
            {
                var offset = tab.ScrollY.ToString("0", CultureInfo.InvariantCulture);
                await core.ExecuteScriptAsync("window.scrollTo(0," + offset + ");");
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

        SaveSessionSoon();
    }

    /// <summary>Groups WebView2's error codes into the decision <see cref="SecurityPolicy"/> makes.</summary>
    private static SecureConnectionFault ClassifySecureConnectionFault(CoreWebView2WebErrorStatus status) =>
        status switch
        {
            CoreWebView2WebErrorStatus.CannotConnect => SecureConnectionFault.ConnectionRefused,
            CoreWebView2WebErrorStatus.ConnectionAborted => SecureConnectionFault.ConnectionReset,
            CoreWebView2WebErrorStatus.ConnectionReset => SecureConnectionFault.ConnectionReset,
            CoreWebView2WebErrorStatus.Disconnected => SecureConnectionFault.ConnectionReset,
            CoreWebView2WebErrorStatus.Timeout => SecureConnectionFault.Timeout,
            CoreWebView2WebErrorStatus.ServerUnreachable => SecureConnectionFault.ServerUnreachable,
            CoreWebView2WebErrorStatus.ErrorHttpInvalidServerResponse => SecureConnectionFault.InvalidServerResponse,
            CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect => SecureConnectionFault.CertificateInvalid,
            CoreWebView2WebErrorStatus.CertificateExpired => SecureConnectionFault.CertificateInvalid,
            CoreWebView2WebErrorStatus.CertificateIsInvalid => SecureConnectionFault.CertificateInvalid,
            CoreWebView2WebErrorStatus.CertificateRevoked => SecureConnectionFault.CertificateInvalid,
            CoreWebView2WebErrorStatus.ClientCertificateContainsErrors => SecureConnectionFault.CertificateInvalid,
            CoreWebView2WebErrorStatus.OperationCanceled => SecureConnectionFault.Canceled,
            _ => SecureConnectionFault.Unknown,
        };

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
            tab.Favicon = FaviconCache.Load(source);
            OnPropertyChanged(nameof(IsSiteAllowed));
            OnPropertyChanged(nameof(ActiveHost));
            OnPropertyChanged(nameof(ActiveIsSecure));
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

    private async Task OnFaviconChangedAsync(BrowserTab tab, CoreWebView2 core)
    {
        try
        {
            var source = core.Source;
            if (string.IsNullOrEmpty(source) || UrlPolicy.IsHomeUrl(source))
            {
                return;
            }

            var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (stream is null)
            {
                return;
            }

            await using (stream)
            {
                var image = await FaviconCache.SaveAsync(source, stream);
                if (image is not null && tab.Url.Equals(source, StringComparison.Ordinal))
                {
                    tab.Favicon = image;
                }
            }
        }
        catch (Exception)
        {
            // A missing favicon is cosmetic; the monogram tile covers it.
        }
    }

    private void OnContextMenuRequested(BrowserTab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var environment = core.Environment;
        var target = e.ContextMenuTarget;
        var items = e.MenuItems;

        CoreWebView2ContextMenuItem Item(string label, PageCommand command)
        {
            var item = environment.CreateContextMenuItem(
                label, null, CoreWebView2ContextMenuItemKind.Command);
            item.CustomItemSelected += (_, _) => RunPageCommand(tab, target, command);
            return item;
        }

        items.Add(environment.CreateContextMenuItem(
            string.Empty, null, CoreWebView2ContextMenuItemKind.Separator));

        if (target.HasLinkUri)
        {
            items.Add(Item("在新标签页中打开链接", PageCommand.OpenInNewTab));
            items.Add(Item("在隐私标签页中打开链接", PageCommand.OpenInPrivateTab));
            items.Add(Item("复制链接地址", PageCommand.CopyLink));
        }

        if (target.HasSelection)
        {
            items.Add(Item("搜索所选内容", PageCommand.SearchSelection));
            items.Add(Item("复制所选内容", PageCommand.CopySelection));
        }

        items.Add(Item(tab.IsBookmarked ? "编辑此页收藏…" : "收藏此页", PageCommand.AddToFavorites));
        items.Add(Item("保存到稍后阅读", PageCommand.SaveToReading));
        if (!tab.IsHome)
        {
            items.Add(Item(tab.IsReader ? "退出阅读模式" : "进入阅读模式", PageCommand.ReaderMode));
            var allowed = Settings.IsHostAllowed(UrlPolicy.RawHost(tab.Url));
            items.Add(Item(allowed ? "恢复此站的广告拦截" : "在此站点暂停拦截", PageCommand.ToggleSiteBlocking));
        }
    }

    private void RunPageCommand(BrowserTab tab, CoreWebView2ContextMenuTarget target, PageCommand command)
    {
        switch (command)
        {
            case PageCommand.OpenInNewTab:
                if (target.HasLinkUri)
                {
                    _ = NewTabAsync(target.LinkUri);
                }

                break;
            case PageCommand.OpenInPrivateTab:
                if (target.HasLinkUri)
                {
                    _ = NewTabAsync(target.LinkUri, isPrivate: true);
                }

                break;
            case PageCommand.CopyLink:
                if (target.HasLinkUri)
                {
                    SafeSetClipboard(target.LinkUri);
                }

                break;
            case PageCommand.CopySelection:
                if (target.HasSelection)
                {
                    SafeSetClipboard(target.SelectionText);
                }

                break;
            case PageCommand.SearchSelection:
                if (target.HasSelection)
                {
                    _ = NavigateAsync(tab, target.SelectionText);
                }

                break;
            case PageCommand.AddToFavorites:
                if (tab.IsHome)
                {
                    Toast?.Invoke(this, "请先打开网页");
                    break;
                }

                // The context-menu entry used to only announce a library change, so "收藏此页"
                // did nothing at all. Save the page, then let the window open its star popover.
                if (!Bookmarks.Contains(tab.Url))
                {
                    AddBookmark(tab);
                }

                LibraryChanged?.Invoke(this, EventArgs.Empty);
                EditBookmarkRequested?.Invoke(this, tab);
                break;
            case PageCommand.SaveToReading:
                _ = CaptureReadingAsync(tab);
                break;
            case PageCommand.ReaderMode:
                _ = ToggleReaderAsync(tab);
                break;
            case PageCommand.ToggleSiteBlocking:
                ToggleSiteAllow(tab);
                break;
        }
    }

    private static void SafeSetClipboard(string value)
    {
        try
        {
            Clipboard.SetText(value ?? string.Empty);
        }
        catch (Exception)
        {
            // The clipboard can be locked by another process; nothing useful to do.
        }
    }

    private void OnNewWindowRequested(BrowserTab tab, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var uri = e.Uri ?? string.Empty;
        var features = e.WindowFeatures;

        // window.open() with no URL is how pages create a window and navigate it afterwards
        // (payment forms, OAuth bridges). Returning null made that call fail; hand the page a real
        // popup and let it navigate however it likes.
        if (OAuthPolicy.IsBlankTarget(uri))
        {
            _ = OpenWebPopupAsync(tab, e, uri, features, isBlankTarget: true);
            return;
        }

        if (OAuthPolicy.ShouldHandOffToSystem(uri))
        {
            e.Handled = true;
            LaunchExternalScheme(uri);
            return;
        }

        // A window.open with geometry, a chrome hint or an authentication destination is a real
        // popup (OAuth, payment, share); a plain target=_blank is a tab, which is what desktop
        // browsers do. Authentication URLs without explicit dimensions used to become tabs, which
        // broke every sign-in that posts its result back to window.opener.
        var wantsPopup = OAuthPolicy.ShouldOpenAsPopup(
            features?.HasSize == true,
            features?.HasPosition == true,
            features?.ShouldDisplayMenuBar == false,
            features?.ShouldDisplayToolbar == false,
            features?.ShouldDisplayStatus == false,
            uri);
        if (wantsPopup)
        {
            _ = OpenWebPopupAsync(tab, e, uri, features, isBlankTarget: false);
            return;
        }

        e.Handled = true;
        _ = NewTabAsync(uri, isPrivate: tab.IsPrivate, activate: true, openedFromLink: true);
    }

    private static void LaunchExternalScheme(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
        }
        catch (Exception)
        {
            // No handler registered for mailto:/tel:/… — nothing else this shell can do.
        }
    }

    private async Task OpenWebPopupAsync(
        BrowserTab parent,
        CoreWebView2NewWindowRequestedEventArgs e,
        string uri,
        CoreWebView2WindowFeatures? features,
        bool isBlankTarget)
    {
        var deferral = e.GetDeferral();
        try
        {
            var environment = await GetEnvironmentAsync().ConfigureAwait(true);
            var popup = new WebPopupWindow(environment, parent.IsPrivate, features, parent.ProfileName)
            {
                Owner = Application.Current.MainWindow,
            };
            popup.PopupRequested = nested => OpenNestedPopupAsync(popup, nested);
            // Show before EnsureCoreWebView2Async: a WebView2 created for a never-shown HWND can
            // stall while the parent is inside a script evaluation (the window.open caller).
            popup.Show();
            var core = await popup.InitializeAsync().ConfigureAwait(true);
            ConfigurePopupCore(core, parent.IsPrivate);
            e.NewWindow = core;
            e.Handled = true;
            popup.Activate();

            if (!isBlankTarget && uri.Length > 0)
            {
                // The core is only handed over after the controller exists; navigating here keeps
                // the popup's own history (the page's later window.location calls append to it).
                core.Navigate(uri);
            }
        }
        catch (Exception)
        {
            // Falling back to a tab keeps the link usable when the popup cannot be hosted.
            e.Handled = true;
            _ = NewTabAsync(
                uri.Length > 0 ? uri : UrlPolicy.HomeUrl,
                isPrivate: parent.IsPrivate,
                activate: true);
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>
    /// Opens a popup requested by another popup. OAuth flows routinely open a second window (the
    /// account chooser, then the consent page), so collapsing those into the first window lost the
    /// opener relationship the flow depends on.
    /// </summary>
    private async Task OpenNestedPopupAsync(WebPopupWindow owner, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var uri = e.Uri ?? string.Empty;
            var environment = await GetEnvironmentAsync().ConfigureAwait(true);
            var popup = new WebPopupWindow(environment, owner.IsPrivate, e.WindowFeatures, owner.ProfileName)
            {
                Owner = owner,
            };
            popup.PopupRequested = nested => OpenNestedPopupAsync(popup, nested);
            popup.Show();
            var core = await popup.InitializeAsync().ConfigureAwait(true);
            ConfigurePopupCore(core, owner.IsPrivate);
            e.NewWindow = core;
            e.Handled = true;
            popup.Activate();
            if (!OAuthPolicy.IsBlankTarget(uri))
            {
                core.Navigate(uri);
            }
        }
        catch (Exception)
        {
            e.Handled = true;
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>Settings and request policy for a popup window, which has no tab counter.</summary>
    public void ConfigurePopupCore(CoreWebView2 core, bool isPrivate)
    {
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.IsSwipeNavigationEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Profile.IsGeneralAutofillEnabled = Settings.AutofillEnabled;
        core.Profile.IsPasswordAutosaveEnabled = Settings.AutofillEnabled;
        core.Profile.PreferredTrackingPreventionLevel =
            (CoreWebView2TrackingPreventionLevel)SecurityPolicy.WebViewTrackingLevel(Settings.TrackingPrevention);
        _profile = core.Profile;
        ApplyPreferredColorScheme(core);

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, args) => ApplyRequestPolicy(core, args, null);
        core.DownloadStarting += (_, args) => HandleDownloadStarting(null, isPrivate, args);
        // A popup is a first-class browsing context: camera/mic/location prompts must reach the
        // same per-site decision store as a tab, otherwise every sign-in/share flow is denied.
        core.PermissionRequested += (_, args) => OnPopupPermissionRequested(isPrivate, args);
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

    private void HandleDownloadStarting(BrowserTab? origin, bool isPrivate, CoreWebView2DownloadStartingEventArgs e)
    {
        var operation = e.DownloadOperation;
        var name = DownloadPolicy.SanitizeFileName(
            string.IsNullOrWhiteSpace(e.ResultFilePath) ? null : Path.GetFileName(e.ResultFilePath),
            DownloadPolicy.GuessFileName(operation.Uri));

        var target = Path.Combine(AppPaths.DownloadsFolder, name);
        target = Path.Combine(
            AppPaths.DownloadsFolder,
            DownloadPolicy.UniqueName(
                name,
                candidate => File.Exists(Path.Combine(AppPaths.DownloadsFolder, candidate)) ||
                             Downloads.Any(row => row.Path.Equals(
                                 Path.Combine(AppPaths.DownloadsFolder, candidate),
                                 StringComparison.OrdinalIgnoreCase))));

        var record = new DownloadRecord
        {
            SourceUrl = operation.Uri,
            FileName = Path.GetFileName(target),
            FilePath = target,
            State = DownloadState.Downloading,
            TotalBytes = (long)(operation.TotalBytesToReceive ?? 0),
            ReceivedBytes = operation.BytesReceived,
        };

        // A private-tab download must not be remembered once the window closes (README promises
        // it); WebView2 has already announced the file, so cancelling would lose the user's click.
        // The row stays in memory for the session and never reaches downloads.json.
        if (!isPrivate && DownloadPolicy.IsPotentiallyDangerous(record.FileName))
        {
            var confirm = ConfirmDangerousDownload;
            if (confirm is not null && !confirm(record))
            {
                e.Cancel = true;
                e.Handled = true;
                return;
            }
        }

        e.ResultFilePath = target;
        e.Handled = true;

        if (!isPrivate)
        {
            DownloadsStore.Add(record);
            DownloadsStore.Save();
        }

        var row = new DownloadRow(record) { Operation = operation, IsPrivate = isPrivate };
        Downloads.Insert(0, row);
        OnPropertyChanged(nameof(DownloadCount));
        OnPropertyChanged(nameof(ActiveDownloadCount));

        operation.BytesReceivedChanged += (_, _) => UpdateDownloadProgress(row, operation);
        operation.StateChanged += (_, _) =>
        {
            var state = operation.State switch
            {
                CoreWebView2DownloadState.Completed => DownloadState.Completed,
                CoreWebView2DownloadState.Interrupted => DownloadState.Failed,
                _ => DownloadState.Downloading,
            };
            if (record.IsUserPaused && state == DownloadState.Downloading)
            {
                state = DownloadState.Paused;
            }

            record.State = DownloadPolicy.Apply(record.State, state);
            if (state == DownloadState.Completed)
            {
                record.CompletedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }

            UpdateDownloadProgress(row, operation);
            row.Refresh();
            OnPropertyChanged(nameof(ActiveDownloadCount));
            if (!isPrivate)
            {
                DownloadsStore.Save();
            }
        };

        // A `target=_blank` link that turns out to be a download leaves an empty tab behind:
        // nothing ever committed, so there is no page and no history to preserve.
        if (origin is { OpenedFromLink: true, IsPinned: false } && origin.IsHome &&
            string.IsNullOrWhiteSpace(origin.Title))
        {
            var transient = origin;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
            {
                if (Tabs.Contains(transient))
                {
                    _ = CloseTabAsync(transient);
                }
            }));
        }

        Toast?.Invoke(this, "开始下载：" + record.FileName);
    }

    /// <summary>Raised when a `zhuo://` destination needs chrome the shell does not own.</summary>
    public event EventHandler<InternalRoute>? InternalRouteRequested;

    /// <summary>
    /// Handles an in-app pseudo-URL instead of navigating to it. Returns false for anything the
    /// shell does not recognise so the caller can navigate normally.
    /// </summary>
    public bool TryHandleInternalRoute(string url)
    {
        var route = InternalRoutePolicy.Parse(url);
        switch (route)
        {
            case InternalRoute.Home:
                if (_activeTab is { } active)
                {
                    ShowHome(active);
                }

                return true;
            case InternalRoute.None:
                return false;
            default:
                InternalRouteRequested?.Invoke(this, route);
                return true;
        }
    }

    /// <summary>
    /// Leaves an HTML5 fullscreen element without also leaving window fullscreen. Esc used to call
    /// <see cref="ToggleFullScreen"/> directly, restoring the chrome while the page stayed fullscreen.
    /// </summary>
    public bool ExitHtmlFullScreen()
    {
        if (_activeTab?.Core is not { ContainsFullScreenElement: true } core)
        {
            return false;
        }

        try
        {
            _ = core.ExecuteScriptAsync(
                "document.fullscreenElement && document.exitFullscreen ? document.exitFullscreen() : 0;");
        }
        catch (Exception)
        {
            // The page may already be tearing the element down; the fullscreen-element event will
            // follow either way.
        }

        return true;
    }

    /// <summary>Asked before a dangerous file type is written; returning false cancels the download.</summary>
    public Func<DownloadRecord, bool>? ConfirmDangerousDownload { get; set; }

    private static void UpdateDownloadProgress(DownloadRow row, CoreWebView2DownloadOperation operation)
    {
        row.Record.TotalBytes = Math.Max(row.Record.TotalBytes, (long)(operation.TotalBytesToReceive ?? 0));
        row.Record.ReceivedBytes = Math.Max(0, operation.BytesReceived);
        row.Refresh();
    }

    /// <summary>Same decisions as a tab, but without tab-local "remember" bookkeeping for private.</summary>
    private void OnPopupPermissionRequested(bool isPrivate, CoreWebView2PermissionRequestedEventArgs e)
    {
        var origin = SitePermissionPolicy.OriginFromUrl(e.Uri);
        var kind = e.PermissionKind switch
        {
            CoreWebView2PermissionKind.Camera => SitePermissionKind.Camera,
            CoreWebView2PermissionKind.Microphone => SitePermissionKind.Microphone,
            CoreWebView2PermissionKind.Geolocation => SitePermissionKind.Location,
            CoreWebView2PermissionKind.Notifications => SitePermissionKind.Notifications,
            CoreWebView2PermissionKind.ClipboardRead => SitePermissionKind.Clipboard,
            _ => (SitePermissionKind?)null,
        };

        if (kind is null)
        {
            e.State = CoreWebView2PermissionState.Deny;
            return;
        }

        if (!isPrivate && Settings.PermissionFor(origin, kind.Value) is { } remembered)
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
                IsPrivate = isPrivate,
            };
            args.Answer = (allowed, remember) =>
            {
                e.State = allowed ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                if (remember && !isPrivate)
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

    private void OnPermissionRequested(BrowserTab tab, CoreWebView2PermissionRequestedEventArgs e)
    {
        var origin = SitePermissionPolicy.OriginFromUrl(e.Uri);
        var kind = e.PermissionKind switch
        {
            CoreWebView2PermissionKind.Camera => SitePermissionKind.Camera,
            CoreWebView2PermissionKind.Microphone => SitePermissionKind.Microphone,
            CoreWebView2PermissionKind.Geolocation => SitePermissionKind.Location,
            CoreWebView2PermissionKind.Notifications => SitePermissionKind.Notifications,
            CoreWebView2PermissionKind.ClipboardRead => SitePermissionKind.Clipboard,
            _ => (SitePermissionKind?)null,
        };

        if (kind is null)
        {
            // Sensors and automatic multi-downloads are not user-visible decisions in this shell;
            // deny them rather than stalling the page on an invisible prompt.
            e.State = CoreWebView2PermissionState.Deny;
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
        var persistentTabs = Tabs.Where(tab => !tab.IsPrivate).ToList();
        var activeIndex = _activeTab is not null && !_activeTab.IsPrivate
            ? Math.Max(0, persistentTabs.IndexOf(_activeTab))
            : 0;
        var snapshot = new SessionSnapshot
        {
            // Private tabs never reach disk, even though they live in the same tab collection.
            Tabs = persistentTabs.Select(tab => new TabSnapshot
            {
                Url = tab.Url,
                Title = tab.Title,
                IsDesktop = tab.IsDesktop,
                IsPinned = tab.IsPinned,
                IsMuted = tab.IsMuted,
                IsReader = tab.IsReader,
                Zoom = tab.Zoom,
                ScrollY = tab.ScrollY,
                ProfileName = tab.ProfileName,
                Pane = tab.PaneIndex,
            }).ToList(),
            ActiveIndex = activeIndex,
            SplitEnabled = SplitEnabled,
            ActivePane = _activePane,
            Window = WindowBounds,
            ClosedTabs = _closedTabs.ToList(),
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
            var visible = !tab.IsHome &&
                          (tab == _paneTabs[0] || (SplitEnabled && tab == _paneTabs[1]));
            tab.View.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
        }
    }

    /// <summary>
    /// Applies the residency plan. In the default (resident) mode nothing is frozen; the opt-in
    /// memory saver freezes the least-recently-used background tabs, and critical system pressure
    /// is the only automatic exception.
    /// </summary>
    public Task RefreshResidencyAsync() => EnforceResidencyAsync();

    private async Task EnforceResidencyAsync()
    {
        if (_enforcingResidency)
        {
            return;
        }

        _enforcingResidency = true;
        try
        {
            var pressure = MemoryPressureMonitor.Sample();
            var candidates = Tabs
                .Select(tab => new TabResidencyCandidate(tab.Id.ToString(), tab.IsHome, tab.LastActiveTicks))
                .ToList();
            var plan = TabResidencyPolicy.Evaluate(
                candidates,
                _activeTab?.Id.ToString(),
                Settings.LiveTabBudget,
                pressure,
                Settings.TabHibernationEnabled);

            var protectedIds = _paneTabs
                .Where(tab => tab is not null)
                .Select(tab => tab!.Id.ToString())
                .ToHashSet(StringComparer.Ordinal);
            foreach (var id in plan.Hibernate)
            {
                var victim = Tabs.FirstOrDefault(tab => tab.Id.ToString() == id);
                if (victim is null || victim.View is null || protectedIds.Contains(id))
                {
                    continue;
                }

                await CaptureScrollAsync(victim).ConfigureAwait(true);
                DisposeView(victim);
                victim.IsHibernated = true;
                victim.HibernatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }
        }
        finally
        {
            _enforcingResidency = false;
        }

        OnPropertyChanged(nameof(LiveTabCount));
        OnPropertyChanged(nameof(MemoryStateLabel));
    }

    private async Task CaptureScrollAsync(BrowserTab tab)
    {
        if (tab.Core is not { } core)
        {
            return;
        }

        try
        {
            var raw = await core.ExecuteScriptAsync("String(Math.max(0, Math.round(window.scrollY || 0)))")
                .ConfigureAwait(true);
            var text = UnwrapScriptString(raw);
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var offset))
            {
                tab.ScrollY = offset;
            }
        }
        catch (Exception)
        {
            // A crashed renderer cannot report its offset; keep the previous value.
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

        // A split-view pane 2 tab lives in the secondary host, so removing only from the primary
        // one left a disposed WebView2 parented to the other pane.
        if (view.Parent is Panel parent)
        {
            parent.Children.Remove(view);
        }

        _contentHost?.Children.Remove(view);
        _secondaryContentHost?.Children.Remove(view);
        try
        {
            view.Dispose();
        }
        catch (Exception)
        {
            // Disposal races with WebView2 teardown; the COM object is gone either way.
        }
    }

    // ------------------------------------------------------------- data wiping

    public async Task ClearBrowsingDataAsync(BrowsingDataKinds kinds)
    {
        if (kinds == BrowsingDataKinds.None)
        {
            return;
        }

        var profiles = KnownProfiles();
        WebView2? temporary = null;
        try
        {
            if (profiles.Count == 0)
            {
                // All tabs can be frozen on the native start page, which leaves no controller and
                // therefore no profile to clear. A throwaway controller gives the environment one.
                temporary = await CreateTemporaryViewAsync().ConfigureAwait(true);
                if (temporary?.CoreWebView2?.Profile is { } fallback)
                {
                    profiles.Add(fallback);
                }
            }

            if (profiles.Count == 0)
            {
                Toast?.Invoke(this, "没有可清除的浏览数据");
                return;
            }

            var cleared = 0;
            foreach (var profile in profiles)
            {
                try
                {
                    await profile.ClearBrowsingDataAsync(ToWebKinds(kinds)).ConfigureAwait(true);
                    cleared++;
                }
                catch (Exception)
                {
                    // One broken partition must not stop the rest; the toast reports the shortfall.
                }
            }

            if (cleared == 0)
            {
                Toast?.Invoke(this, "清除浏览数据失败");
                return;
            }

            if (kinds.HasFlag(BrowsingDataKinds.History))
            {
                History.Clear();
                History.Save();
            }

            if (kinds.HasFlag(BrowsingDataKinds.Downloads))
            {
                DownloadsStore.ClearAll();
                Downloads.Clear();
                DownloadsStore.Save();
            }

            if (kinds.HasFlag(BrowsingDataKinds.SiteSettings))
            {
                Settings.PermissionGrants.Clear();
                Settings.SiteZoomLevels.Clear();
                SaveSettings();
            }

            if (kinds.HasFlag(BrowsingDataKinds.Cookies))
            {
                FaviconCache.Clear();
            }

            LibraryChanged?.Invoke(this, EventArgs.Empty);
            OnPropertyChanged(nameof(DownloadCount));
            OnPropertyChanged(nameof(ActiveDownloadCount));
            Toast?.Invoke(
                this,
                cleared < profiles.Count
                    ? "部分个人资料未能清除"
                    : profiles.Count > 1 ? $"已清除所选浏览数据（{profiles.Count} 个资料）" : "已清除所选浏览数据");
        }
        finally
        {
            if (temporary is not null)
            {
                if (temporary.Parent is Panel owner)
                {
                    owner.Children.Remove(temporary);
                }
                else
                {
                    _contentHost?.Children.Remove(temporary);
                }

                try
                {
                    temporary.Dispose();
                }
                catch (Exception)
                {
                    // WebView2 teardown races with the clear; the COM object is gone either way.
                }
            }
        }
    }

    /// <summary>Every WebView2 profile this session has touched, deduplicated by identity.</summary>
    private List<CoreWebView2Profile> KnownProfiles()
    {
        var profiles = new List<CoreWebView2Profile>();
        void Include(CoreWebView2Profile? profile)
        {
            if (profile is not null && !profiles.Any(existing => ReferenceEquals(existing, profile)))
            {
                profiles.Add(profile);
            }
        }

        foreach (var tab in Tabs)
        {
            Include(tab.Core?.Profile);
        }

        Include(_profile);
        foreach (var candidate in _profiles.Values)
        {
            Include(candidate);
        }

        return profiles;
    }

    /// <summary>Hosts a hidden WebView2 just long enough to expose the environment's profile.</summary>
    private async Task<WebView2?> CreateTemporaryViewAsync()
    {
        var host = _contentHost ?? _secondaryContentHost;
        if (host is null)
        {
            return null;
        }

        var view = new WebView2 { Visibility = Visibility.Hidden };
        try
        {
            var environment = await GetEnvironmentAsync().ConfigureAwait(true);
            host.Children.Add(view);
            var options = environment.CreateCoreWebView2ControllerOptions();
            if (ProfilePolicy.RuntimeProfileName(Settings.ActiveProfile, ProfilePolicy.DefaultName) is { } runtimeName)
            {
                options.ProfileName = runtimeName;
            }

            await view.EnsureCoreWebView2Async(environment, options).ConfigureAwait(true);
            return view;
        }
        catch (Exception)
        {
            host.Children.Remove(view);
            view.Dispose();
            return null;
        }
    }

    private static CoreWebView2BrowsingDataKinds ToWebKinds(BrowsingDataKinds kinds)
    {
        var result = (CoreWebView2BrowsingDataKinds)0;
        if (kinds.HasFlag(BrowsingDataKinds.Cookies))
        {
            // Local/session storage, IndexedDB, service workers and the cache storage API are part
            // of "site login state" for a user; leaving them behind signs the user back in.
            result |= CoreWebView2BrowsingDataKinds.Cookies |
                      CoreWebView2BrowsingDataKinds.AllDomStorage |
                      CoreWebView2BrowsingDataKinds.IndexedDb |
                      CoreWebView2BrowsingDataKinds.ServiceWorkers |
                      CoreWebView2BrowsingDataKinds.CacheStorage;
        }

        if (kinds.HasFlag(BrowsingDataKinds.Cache))
        {
            result |= CoreWebView2BrowsingDataKinds.DiskCache;
        }

        if (kinds.HasFlag(BrowsingDataKinds.History))
        {
            result |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
        }

        if (kinds.HasFlag(BrowsingDataKinds.Downloads))
        {
            result |= CoreWebView2BrowsingDataKinds.DownloadHistory;
        }

        if (kinds.HasFlag(BrowsingDataKinds.FormData))
        {
            result |= CoreWebView2BrowsingDataKinds.GeneralAutofill | CoreWebView2BrowsingDataKinds.PasswordAutosave;
        }

        if (kinds.HasFlag(BrowsingDataKinds.SiteSettings))
        {
            result |= CoreWebView2BrowsingDataKinds.Settings;
        }

        return result;
    }

    /// <summary>Runs when the last window closes and clear-on-exit is enabled.</summary>
    public async Task ApplyClearOnExitAsync()
    {
        if (!Settings.ClearOnExit)
        {
            return;
        }

        await ClearBrowsingDataAsync(SecurityPolicy.ClearOnExitKinds(true)).ConfigureAwait(true);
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

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
