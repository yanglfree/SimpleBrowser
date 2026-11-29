using ZhuoBrowser.Core.Models;

namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// New-tab quick-access tiles. Mirrors <c>BrowserViewModel.getQuickSites</c> on Harmony: explicit
/// shortcuts first, then the shipped defaults, minus hosts the user removed. A fresh install shows
/// the defaults instead of an empty grid, which is why the list is policy and not UI state.
/// </summary>
public static class QuickSitePolicy
{
    /// <summary>Harmony's <c>QUICK_SITE_LIMIT_MAX</c>.</summary>
    public const int MaxSlots = 8;

    /// <summary>Harmony's <c>QUICK_SITE_LIMIT_DEFAULT</c>.</summary>
    public const int DefaultSlots = 6;

    /// <summary><c>DEFAULT_QUICK_SITES</c> from Harmony's AppConstants.ets.</summary>
    public static IReadOnlyList<QuickSite> Defaults { get; } = new List<QuickSite>
    {
        new() { Title = "知乎", Url = "https://www.zhihu.com" },
        new() { Title = "哔哩哔哩", Url = "https://www.bilibili.com" },
        new() { Title = "少数派", Url = "https://sspai.com" },
        new() { Title = "微博", Url = "https://weibo.com" },
        new() { Title = "豆瓣", Url = "https://www.douban.com" },
        new() { Title = "36氪", Url = "https://36kr.com" },
    };

    /// <summary>Navigable URL for a typed shortcut, or "" when the text is not an address.</summary>
    public static string NormalizeUrl(string? raw) => UrlPolicy.NormalizeUrlInput(raw ?? string.Empty);

    public static string HostOf(string url) => UrlPolicy.RawHost(url);

    /// <summary>Trims, drops invalid/duplicate URLs (first one wins) and caps the list.</summary>
    public static List<QuickSite> NormalizeCustom(IEnumerable<QuickSite?>? sites)
    {
        var result = new List<QuickSite>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var site in sites ?? Enumerable.Empty<QuickSite?>())
        {
            if (site is null)
            {
                continue;
            }

            var url = NormalizeUrl(site.Url);
            var host = HostOf(url);
            if (url.Length == 0 || host.Length == 0 || !seen.Add(host))
            {
                continue;
            }

            result.Add(new QuickSite { Title = ResolveTitle(site.Title, url), Url = url });
            if (result.Count >= MaxSlots)
            {
                break;
            }
        }

        return result;
    }

    public static List<string> NormalizeHidden(IEnumerable<string?>? hosts)
    {
        var result = new List<string>();
        foreach (var raw in hosts ?? Enumerable.Empty<string?>())
        {
            var host = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (host.Length > 0 && !result.Contains(host, StringComparer.Ordinal))
            {
                result.Add(host);
            }
        }

        return result;
    }

    /// <summary>Visible tiles: custom entries in user order, then defaults the user has not removed.</summary>
    public static IReadOnlyList<QuickSite> Resolve(
        IEnumerable<QuickSite?>? custom,
        IEnumerable<string>? hiddenHosts,
        int slots = DefaultSlots)
    {
        var limit = Math.Clamp(slots, 1, MaxSlots);
        var hidden = NormalizeHidden(hiddenHosts);
        var result = new List<QuickSite>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Consider(QuickSite site)
        {
            var host = HostOf(site.Url);
            if (result.Count >= limit || host.Length == 0 || hidden.Contains(host, StringComparer.Ordinal) || !seen.Add(host))
            {
                return;
            }

            result.Add(site);
        }

        foreach (var site in NormalizeCustom(custom))
        {
            Consider(site);
        }

        foreach (var site in Defaults)
        {
            Consider(site.Clone());
        }

        return result;
    }

    /// <summary>Reorders one tile inside the user's custom list; returns false when it cannot move.</summary>
    public static bool Move(IList<QuickSite>? sites, string url, int delta)
    {
        if (sites is null || delta == 0)
        {
            return false;
        }

        var host = HostOf(url);
        var index = -1;
        for (var position = 0; position < sites.Count; position++)
        {
            if (HostOf(sites[position].Url).Equals(host, StringComparison.OrdinalIgnoreCase))
            {
                index = position;
                break;
            }
        }

        var target = index + delta;
        if (index < 0 || target < 0 || target >= sites.Count)
        {
            return false;
        }

        var item = sites[index];
        sites.RemoveAt(index);
        sites.Insert(target, item);
        return true;
    }

    public static string ResolveTitle(string? title, string url)
    {
        var trimmed = (title ?? string.Empty).Trim();
        if (trimmed.Length > 0)
        {
            return trimmed;
        }

        var host = UrlPolicy.DisplayHost(url);
        return host.Length > 0 ? host : url;
    }

    /// <summary>Stable per-tile tint index so a site keeps its colour between launches.</summary>
    public static int ColorIndex(string url) => FaviconPolicy.ColorIndex(HostOf(url));
}
