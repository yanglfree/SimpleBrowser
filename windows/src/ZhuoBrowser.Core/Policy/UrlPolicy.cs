using System.Text.RegularExpressions;

namespace ZhuoBrowser.Core.Policy;

/// <summary>Search engines, in the wire order the other shells already use.</summary>
public enum SearchEngine
{
    Bing = 0,
    Baidu = 1,
    Google = 2,
    DuckDuckGo = 3,
}

/// <summary>
/// Address-bar parsing ported from the Android/Harmony policy so the three shells agree on
/// what counts as a URL, what the home pseudo-URL is, and which search host answers a query.
/// </summary>
public static class UrlPolicy
{
    public const string HomeUrl = "browser://home";

    private static readonly string[] SearchEndpoints =
    {
        "https://www.bing.com/search?q=",
        "https://www.baidu.com/s?wd=",
        "https://www.google.com/search?q=",
        "https://duckduckgo.com/?q=",
    };

    private static readonly Regex WhitespacePattern = new(@"\s", RegexOptions.Compiled);
    private static readonly Regex SchemePattern = new("^[a-z][a-z0-9+.-]*://", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex AuthorityBoundary = new("[/?#]", RegexOptions.Compiled);
    private static readonly Regex Ipv4Pattern = new(@"^\d{1,3}(\.\d{1,3}){3}$", RegexOptions.Compiled);
    private static readonly Regex LabelPattern = new(@"^[^\s/:?#.]+$", RegexOptions.Compiled);
    private static readonly Regex HostPattern = new("^[a-z][a-z0-9+.-]*://([^/?#]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static bool IsHomeUrl(string? url) => string.IsNullOrEmpty(url) || url == HomeUrl;

    public static string Label(SearchEngine engine) => engine switch
    {
        SearchEngine.Baidu => "百度",
        SearchEngine.Google => "Google",
        SearchEngine.DuckDuckGo => "DuckDuckGo",
        _ => "Bing",
    };

    public static SearchEngine EngineFromRaw(int raw) =>
        Enum.IsDefined(typeof(SearchEngine), raw) ? (SearchEngine)raw : SearchEngine.Bing;

    public static bool LooksLikeUrl(string input)
    {
        var value = input.Trim();
        if (value.Length == 0 || WhitespacePattern.IsMatch(value))
        {
            return false;
        }

        if (HasExplicitScheme(value))
        {
            return true;
        }

        return IsAddressHost(AddressHost(value));
    }

    public static string NormalizeAddress(string input, SearchEngine engine = SearchEngine.Bing)
    {
        var value = input.Trim();
        if (value.Length == 0)
        {
            return HomeUrl;
        }

        var normalized = NormalizeUrlInput(value);
        return normalized.Length > 0 ? normalized : SearchUrl(value, engine);
    }

    /// <summary>Returns the navigable URL for an address-bar entry, or "" when it is a search term.</summary>
    public static string NormalizeUrlInput(string input)
    {
        var value = input.Trim();
        if (!LooksLikeUrl(value))
        {
            return string.Empty;
        }

        if (HasExplicitScheme(value))
        {
            return value;
        }

        var host = AddressHost(value).ToLowerInvariant();
        var localOrIp = host == "localhost" || host.StartsWith('[') || IsIpv4(host);
        return (localOrIp ? "http://" : "https://") + value;
    }

    public static string SearchUrl(string query, SearchEngine engine)
    {
        var value = query.Trim();
        var parts = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var resolved = engine;
        var terms = value;
        if (parts.Length > 1)
        {
            switch (parts[0].ToLowerInvariant())
            {
                case "g":
                    resolved = SearchEngine.Google;
                    terms = value[parts[0].Length..].Trim();
                    break;
                case "b":
                    resolved = SearchEngine.Baidu;
                    terms = value[parts[0].Length..].Trim();
                    break;
                case "ddg":
                    resolved = SearchEngine.DuckDuckGo;
                    terms = value[parts[0].Length..].Trim();
                    break;
                case "bing":
                    resolved = SearchEngine.Bing;
                    terms = value[parts[0].Length..].Trim();
                    break;
            }
        }

        var index = Math.Clamp((int)resolved, 0, SearchEndpoints.Length - 1);
        return SearchEndpoints[index] + Uri.EscapeDataString(terms);
    }

    /// <summary>Host shown in the address bar: scheme, port, and a leading www./m. are dropped.</summary>
    public static string DisplayHost(string url)
    {
        if (IsHomeUrl(url))
        {
            return string.Empty;
        }

        if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return "本地文件";
        }

        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return "数据页面";
        }

        var host = HostOf(url) ?? url;
        var withoutPort = host.Split(':')[0];
        if (withoutPort.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            return withoutPort[4..];
        }

        if (withoutPort.StartsWith("m.", StringComparison.OrdinalIgnoreCase))
        {
            return withoutPort[2..];
        }

        return withoutPort;
    }

    public static string RawHost(string url)
    {
        var host = HostOf(url);
        return host is null ? string.Empty : host.Split(':')[0].ToLowerInvariant();
    }

    /// <summary>Drops the path/query for the compact "site" label used by allow-list rows.</summary>
    public static string SiteOf(string url) => RawHost(url);

    public static string HostOf(string url)
    {
        var match = HostPattern.Match(url);
        return match.Success ? match.Groups[1].Value : null!;
    }

    public static bool IsSecureUrl(string url) =>
        url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("browser://", StringComparison.OrdinalIgnoreCase);

    // HarmonyOS rewrites its mobile Weibo host when desktop mode is on; the Windows shell
    // inherits the same rule so users see the desktop site they asked for.
    public static string DesktopUrl(string url)
    {
        var match = Regex.Match(url, "^(https?)://([^/?#]+)(.*)$", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return url;
        }

        var host = match.Groups[2].Value.Split(':')[0].ToLowerInvariant();
        return host == "m.weibo.cn" ? "https://weibo.com" + match.Groups[3].Value : url;
    }

    private static bool HasExplicitScheme(string value) => SchemePattern.IsMatch(value);

    private static bool IsValidPort(string value) =>
        int.TryParse(value, out var port) && port is > 0 and <= 65535;

    private static bool IsIpv4(string host)
    {
        if (!Ipv4Pattern.IsMatch(host))
        {
            return false;
        }

        return host.Split('.').All(part => int.TryParse(part, out var octet) && octet is >= 0 and <= 255);
    }

    private static bool IsValidDomain(string host)
    {
        if (host.Length > 253 || host.StartsWith('.') || host.EndsWith('.'))
        {
            return false;
        }

        var labels = host.Split('.');
        if (labels.Length < 2)
        {
            return false;
        }

        return labels.All(label =>
            label.Length is > 0 and <= 63 &&
            !label.StartsWith('-') &&
            !label.EndsWith('-') &&
            LabelPattern.IsMatch(label));
    }

    private static string AddressHost(string value)
    {
        var boundary = AuthorityBoundary.Match(value);
        var authority = boundary.Success ? value[..boundary.Index] : value;

        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']');
            if (close <= 1)
            {
                return string.Empty;
            }

            var suffix = authority[(close + 1)..];
            return suffix.Length == 0 || (suffix.StartsWith(':') && IsValidPort(suffix[1..]))
                ? authority[..(close + 1)]
                : string.Empty;
        }

        var first = authority.IndexOf(':');
        var last = authority.LastIndexOf(':');
        if (first < 0)
        {
            return authority;
        }

        // A bare IPv6 address is not a valid address-bar target unless bracketed.
        return first == last && IsValidPort(authority[(last + 1)..])
            ? authority[..last]
            : string.Empty;
    }

    private static bool IsAddressHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (host.StartsWith('[') && host.EndsWith(']'))
        {
            return host[1..^1].Contains(':');
        }

        return Ipv4Pattern.IsMatch(host) ? IsIpv4(host) : IsValidDomain(host);
    }
}
