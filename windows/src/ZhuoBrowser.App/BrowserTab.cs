using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.App;

/// <summary>
/// One tab's UI state. The WebView2 is attached only while the tab is live; hibernated tabs keep
/// their URL/title and rebuild on activation, which is the Windows equivalent of the phone
/// shells' live-tab budget.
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
    private int _blockedCount;
    private int _cleanupCount;

    public Guid Id { get; } = Guid.NewGuid();

    public bool IsPrivate { get; }

    public BrowserTab(bool isPrivate)
    {
        IsPrivate = isPrivate;
    }

    public WebView2? View { get; set; }

    public CoreWebView2? Core => View?.CoreWebView2;

    public long LastActiveTicks { get; set; }

    public string Url
    {
        get => _url;
        set => Set(ref _url, value, nameof(Url), nameof(IsHome), nameof(DisplayTitle), nameof(AddressText));
    }

    public string Title
    {
        get => _title;
        set => Set(ref _title, value, nameof(Title), nameof(DisplayTitle));
    }

    public bool IsLoading
    {
        get => _isLoading;
        set => Set(ref _isLoading, value);
    }

    public bool IsReader
    {
        get => _isReader;
        set => Set(ref _isReader, value);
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
        set => Set(ref _isHibernated, value);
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

    public bool IsCrashed
    {
        get => _isCrashed;
        set => Set(ref _isCrashed, value);
    }

    public int BlockedCount
    {
        get => _blockedCount;
        set => Set(ref _blockedCount, value, nameof(BlockedCount), nameof(HasBlocked), nameof(ShieldTooltip));
    }

    public int CleanupCount
    {
        get => _cleanupCount;
        set => Set(ref _cleanupCount, value, nameof(CleanupCount));
    }

    public bool HasBlocked => BlockedCount > 0;

    public string ShieldTooltip => BlockedCount > 0 ? $"已阻止 {BlockedCount} 项请求" : "广告拦截已开启";

    public bool IsHome => UrlPolicy.IsHomeUrl(Url);

    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title))
            {
                return Title.Trim();
            }

            var host = UrlPolicy.DisplayHost(Url);
            return host.Length > 0 ? host : "新标签页";
        }
    }

    /// <summary>Address field text: home renders empty so the placeholder shows.</summary>
    public string AddressText => IsHome ? string.Empty : Url;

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

public sealed class DownloadItem : INotifyPropertyChanged
{
    private string _state = "正在下载";
    private double _progress;

    public DownloadItem(string name, string path)
    {
        Name = name;
        Path = path;
    }

    public string Name { get; }

    public string Path { get; }

    public string State
    {
        get => _state;
        set
        {
            _state = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State)));
        }
    }

    public double Progress
    {
        get => _progress;
        set
        {
            _progress = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Progress)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
