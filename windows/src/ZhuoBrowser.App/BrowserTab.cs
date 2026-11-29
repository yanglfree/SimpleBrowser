using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ZhuoBrowser.Core.Blocking;
using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.App;

/// <summary>
/// One tab's UI state. The WebView2 is attached while the tab is resident; a tab frozen by the
/// opt-in memory saver keeps its URL/title/scroll offset and rebuilds on activation.
/// </summary>
public sealed class BrowserTab : INotifyPropertyChanged
{
    private string _url = UrlPolicy.HomeUrl;
    private string _title = string.Empty;
    private bool _isLoading;
    private bool _isReader;
    private bool _isDesktop;
    private bool _canGoBack;
    private bool _canGoForward;
    private bool _isHibernated;
    private bool _isBookmarked;
    private bool _isCrashed;
    private bool _isActive;
    private bool _isPinned;
    private bool _isMuted;
    private bool _isStale;
    private int _paneIndex = -1;
    private readonly BlockedTally _blocked = new();
    private int _cleanupCount;
    private double _zoom = SiteZoomPolicy.DefaultZoom;
    private double _scrollY;
    private ImageSource? _favicon;

    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>
    /// Created because a page asked for a new window/tab. Used to close a tab that ended up as an
    /// aborted download instead of a page, without touching tabs the user opened themselves.
    /// </summary>
    public bool OpenedFromLink { get; set; }

    public bool IsPrivate { get; }

    /// <summary>WebView2 cookie/cache partition. Fixed when the tab is created.</summary>
    public string ProfileName { get; }

    public BrowserTab(bool isPrivate, string profileName = ProfilePolicy.DefaultName)
    {
        IsPrivate = isPrivate;
        ProfileName = ProfilePolicy.Sanitize(profileName);
    }

    public WebView2? View { get; set; }

    public CoreWebView2? Core => View?.CoreWebView2;

    public long LastActiveTicks { get; set; }

    /// <summary>When the tab was frozen, used to age the snapshot for the stale badge.</summary>
    public long HibernatedAtUnix { get; set; }

    public string Url
    {
        get => _url;
        set => Set(ref _url, value,
            nameof(Url), nameof(IsHome), nameof(DisplayTitle), nameof(AddressText),
            nameof(Host), nameof(Tooltip), nameof(IsSecure));
    }

    public string Title
    {
        get => _title;
        set => Set(ref _title, value,
            nameof(Title), nameof(DisplayTitle), nameof(Tooltip), nameof(Glyph));
    }

    public bool IsLoading
    {
        get => _isLoading;
        set => Set(ref _isLoading, value, nameof(IsLoading), nameof(LoadLabel));
    }

    public bool IsReader
    {
        get => _isReader;
        set => Set(ref _isReader, value, nameof(IsReader), nameof(ReaderMenuLabel));
    }

    public bool IsDesktop
    {
        get => _isDesktop;
        set => Set(ref _isDesktop, value);
    }

    public bool CanGoBack
    {
        get => _canGoBack;
        set => Set(ref _canGoBack, value);
    }

    public bool CanGoForward
    {
        get => _canGoForward;
        set => Set(ref _canGoForward, value);
    }

    public bool IsHibernated
    {
        get => _isHibernated;
        set => Set(ref _isHibernated, value, nameof(IsHibernated), nameof(ResidencyLabel));
    }

    public bool IsStale
    {
        get => _isStale;
        set => Set(ref _isStale, value, nameof(IsStale));
    }

    public bool IsBookmarked
    {
        get => _isBookmarked;
        set => Set(ref _isBookmarked, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => Set(ref _isActive, value);
    }

    /// <summary>-1 for a background tab, 0/1 for the tab currently shown in that split pane.</summary>
    public int PaneIndex
    {
        get => _paneIndex;
        set => Set(ref _paneIndex, value, nameof(PaneIndex), nameof(IsSecondaryPane), nameof(IsPaneTab));
    }

    public bool IsPaneTab => PaneIndex >= 0;

    public bool IsSecondaryPane => PaneIndex == 1;

    public bool IsCrashed
    {
        get => _isCrashed;
        set => Set(ref _isCrashed, value);
    }

    public bool IsPinned
    {
        get => _isPinned;
        set => Set(ref _isPinned, value, nameof(IsPinned), nameof(PinLabel));
    }

    public bool IsMuted
    {
        get => _isMuted;
        set => Set(ref _isMuted, value, nameof(IsMuted), nameof(MuteLabel));
    }

    public double Zoom
    {
        get => _zoom;
        set => Set(ref _zoom, SiteZoomPolicy.Clamp(value), nameof(Zoom), nameof(ZoomLabel));
    }

    public double ScrollY
    {
        get => _scrollY;
        set => Set(ref _scrollY, double.IsFinite(value) ? Math.Max(0, value) : 0, nameof(ScrollY));
    }

    public ImageSource? Favicon
    {
        get => _favicon;
        set => Set(ref _favicon, value, nameof(Favicon), nameof(Glyph));
    }

    /// <summary>Requests blocked on the page currently loaded in this tab.</summary>
    public int BlockedCount => _blocked.PageCount;

    /// <summary>Requests blocked in this tab since the app started (the toolbar tooltip).</summary>
    public int SessionBlockedCount => _blocked.SessionCount;

    public void RecordBlocked()
    {
        _blocked.RecordBlock();
        RaiseBlockedChanged();
    }

    /// <summary>A new top-level navigation owns a fresh per-page tally.</summary>
    public void BeginBlockedPage()
    {
        if (_blocked.PageCount == 0)
        {
            return;
        }

        _blocked.BeginPage();
        RaiseBlockedChanged();
    }

    private void RaiseBlockedChanged()
    {
        OnPropertyChanged(nameof(BlockedCount));
        OnPropertyChanged(nameof(SessionBlockedCount));
        OnPropertyChanged(nameof(HasBlocked));
        OnPropertyChanged(nameof(ShieldTooltip));
    }

    public int CleanupCount
    {
        get => _cleanupCount;
        set => Set(ref _cleanupCount, value, nameof(CleanupCount));
    }

    public bool HasBlocked => BlockedCount > 0;

    public string ShieldTooltip => BlockedCount > 0 ? $"已阻止 {BlockedCount} 项请求" : "广告拦截已开启";

    public bool IsHome => UrlPolicy.IsHomeUrl(Url);

    public bool IsSecure => !IsHome && UrlPolicy.IsSecureUrl(Url);

    public string Host => UrlPolicy.DisplayHost(Url);

    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title))
            {
                return Title.Trim();
            }

            var host = Host;
            return host.Length > 0 ? host : "新标签页";
        }
    }

    /// <summary>Address field text: home renders empty so the placeholder shows.</summary>
    public string AddressText => IsHome ? string.Empty : Url;

    public string Tooltip => FaviconPolicy.Describe(DisplayTitle, Host);

    public string LoadLabel => IsLoading ? "停止载入" : "重新载入";

    public string PinLabel => IsPinned ? "取消固定" : "固定标签页";

    public string MuteLabel => IsMuted ? "取消静音" : "静音标签页";

    public string ReaderMenuLabel => IsReader ? "退出阅读模式" : "进入阅读模式";

    public string ZoomLabel => SiteZoomPolicy.Label(Zoom);

    public string ResidencyLabel => IsHibernated ? "已休眠 · 切回时重建页面" : "常驻";

    /// <summary>Favicon when known, otherwise a stable monogram tile.</summary>
    public SiteGlyph Glyph => new()
    {
        Icon = Favicon,
        Letter = IsHome ? "卓" : FaviconPolicy.Monogram(Title, Host),
        TintIndex = IsHome ? 0 : FaviconPolicy.ColorIndex(Host),
        Host = Host,
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, params string[] also)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        OnPropertyChanged(null);
        foreach (var name in also)
        {
            OnPropertyChanged(name);
        }
    }

    public void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
