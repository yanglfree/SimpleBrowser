namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Favicon resolution and fallback monograms. WebView2 hands us the icon bytes for the active
/// page; this policy owns the cache key and the deterministic letter/tint used before an icon
/// arrives (and for sites that ship none), so tabs and the new-tab grid look stable.
/// </summary>
public static class FaviconPolicy
{
    private const int PaletteSize = 8;

    /// <summary>Cache file for a host, safe on NTFS (host names cannot contain path separators).</summary>
    public static string CacheFileName(string rawHost)
    {
        var host = (rawHost ?? string.Empty).Trim().ToLowerInvariant();
        if (host.Length == 0)
        {
            return "unknown.png";
        }

        var safe = new System.Text.StringBuilder(host.Length);
        foreach (var ch in host)
        {
            safe.Append(ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' ? ch : '_');
        }

        return safe + ".png";
    }

    /// <summary>
    /// The fallback icon URL for a page: the site's conventional <c>/favicon.ico</c>. Kept for
    /// pre-warming the cache with an HTTP fetch when WebView2 has not reported an icon yet.
    /// </summary>
    public static string? ConventionalIconUrl(string pageUrl)
    {
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        return new UriBuilder(parsed.Scheme, parsed.Host, parsed.IsDefaultPort ? -1 : parsed.Port, "/favicon.ico").Uri.AbsoluteUri;
    }

    /// <summary>One character for the fallback tile: the first letter or CJK glyph, uppercased.</summary>
    public static string Monogram(string title, string rawHost)
    {
        var source = string.IsNullOrWhiteSpace(title) ? (rawHost ?? string.Empty) : title.Trim();
        foreach (var ch in source)
        {
            if (char.IsWhiteSpace(ch) || ch is '.' or '-' or '/' or ':')
            {
                continue;
            }

            return char.ToUpperInvariant(ch).ToString();
        }

        return "?";
    }

    /// <summary>Stable palette index per host, so a site keeps the same tint between launches.</summary>
    public static int ColorIndex(string rawHost)
    {
        var host = (rawHost ?? string.Empty).Trim().ToLowerInvariant();
        if (host.Length == 0)
        {
            return 0;
        }

        unchecked
        {
            var hash = 17;
            foreach (var ch in host)
            {
                hash = (hash * 31) + ch;
            }

            return Math.Abs(hash % PaletteSize);
        }
    }

    public static int PaletteCount => PaletteSize;

    /// <summary>Tab tooltip/accessibility text: "host (title)" without duplicating the host.</summary>
    public static string Describe(string title, string rawHost)
    {
        var host = rawHost ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title))
        {
            return host;
        }

        return title.Trim().Equals(host, StringComparison.OrdinalIgnoreCase) ? host : $"{title.Trim()} — {host}";
    }
}
