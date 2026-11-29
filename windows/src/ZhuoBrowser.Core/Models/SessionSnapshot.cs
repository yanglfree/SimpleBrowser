using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.Core.Models;

public sealed class TabSnapshot
{
    public string Url { get; set; } = UrlPolicy.HomeUrl;

    public string Title { get; set; } = string.Empty;

    public bool IsDesktop { get; set; }

    /// <summary>Private tabs never reach disk; the field exists so a saved file can be validated.</summary>
    public bool IsPrivate { get; set; }

    public bool IsPinned { get; set; }

    public bool IsMuted { get; set; }

    public bool IsReader { get; set; }

    /// <summary>WebView2 profile (cookie jar) this tab belongs to.</summary>
    public string ProfileName { get; set; } = string.Empty;

    /// <summary>-1 background, 0/1 pane in a split session.</summary>
    public int Pane { get; set; } = -1;

    /// <summary>Per-tab zoom; 1.0 when the tab followed the default.</summary>
    public double Zoom { get; set; } = 1.0;

    /// <summary>Scroll offset to restore when a frozen tab is rebuilt.</summary>
    public double ScrollY { get; set; }
}

/// <summary>Recently closed tab, so "reopen closed tab" survives a relaunch like macOS.</summary>
public sealed class ClosedTabSnapshot
{
    public string Url { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public bool IsPrivate { get; set; }

    public long ClosedAtUnix { get; set; }
}

public sealed class WindowSnapshot
{
    // Nullable: JSON cannot carry NaN, and "no saved position" must stay distinguishable.
    public double? Left { get; set; }

    public double? Top { get; set; }

    public double Width { get; set; } = 1200;

    public double Height { get; set; } = 820;

    public bool Maximized { get; set; }
}

public sealed class SessionSnapshot
{
    public const int MaxTabs = 30;
    public const int MaxClosedTabs = 12;

    public List<TabSnapshot> Tabs { get; set; } = new();

    public int ActiveIndex { get; set; }

    public bool SplitEnabled { get; set; }

    public int ActivePane { get; set; }

    public WindowSnapshot Window { get; set; } = new();

    public List<ClosedTabSnapshot> ClosedTabs { get; set; } = new();

    /// <summary>Drops private tabs and keeps only resumable web URLs.</summary>
    public SessionSnapshot Sanitized()
    {
        var tabs = (Tabs ?? new List<TabSnapshot>())
            .Where(tab => !tab.IsPrivate)
            .Where(tab => !string.IsNullOrWhiteSpace(tab.Url))
            .Take(MaxTabs)
            .Select(tab =>
            {
                tab.Url = tab.Url.Trim();
                tab.Title = (tab.Title ?? string.Empty).Trim();
                tab.Zoom = double.IsFinite(tab.Zoom) ? Math.Clamp(tab.Zoom, SiteZoomPolicy.MinZoom, SiteZoomPolicy.MaxZoom) : 1.0;
                tab.ScrollY = double.IsFinite(tab.ScrollY) ? Math.Max(0, tab.ScrollY) : 0;
                tab.ProfileName = ProfilePolicy.Sanitize(tab.ProfileName);
                tab.Pane = tab.Pane is 0 or 1 ? tab.Pane : -1;
                return tab;
            })
            .ToList();

        if (tabs.Count == 0)
        {
            tabs.Add(new TabSnapshot());
        }

        var closed = (ClosedTabs ?? new List<ClosedTabSnapshot>())
            .Where(tab => !tab.IsPrivate)
            .Where(tab => !string.IsNullOrWhiteSpace(tab.Url))
            .OrderByDescending(tab => tab.ClosedAtUnix)
            .Take(MaxClosedTabs)
            .ToList();

        return new SessionSnapshot
        {
            Tabs = tabs,
            ActiveIndex = Math.Clamp(ActiveIndex, 0, tabs.Count - 1),
            SplitEnabled = SplitEnabled && tabs.Count(tab => tab.Pane == 1) > 0,
            ActivePane = ActivePane is 0 or 1 ? ActivePane : 0,
            Window = Window ?? new WindowSnapshot(),
            ClosedTabs = closed,
        };
    }
}
