namespace ZhuoBrowser.Core.Policy;

/// <summary>A destination the shell owns instead of the network.</summary>
public enum InternalRoute
{
    None = 0,
    Home,
    Settings,
    Extensions,
    Downloads,
    Library,
}

/// <summary>
/// Resolves the in-app pseudo-URLs (`zhuo://…`, `chrome://…`) that the address bar, the CLI and a
/// `zhuo://` protocol hand-off can carry. macOS routes these the same way; without this the Windows
/// shell would hand `zhuo://extensions` to WebView2 and open an error page.
/// </summary>
public static class InternalRoutePolicy
{
    public const string Scheme = "zhuo://";

    public static bool LooksInternal(string? input) =>
        !string.IsNullOrWhiteSpace(input) &&
        (input.TrimStart().StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) ||
         input.TrimStart().StartsWith("chrome://", StringComparison.OrdinalIgnoreCase));

    public static InternalRoute Parse(string? input)
    {
        var value = (input ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return InternalRoute.None;
        }

        string path;
        if (value.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            path = value[Scheme.Length..];
        }
        else if (value.StartsWith("chrome://", StringComparison.OrdinalIgnoreCase))
        {
            path = value["chrome://".Length..];
        }
        else
        {
            return InternalRoute.None;
        }

        // Tolerate `zhuo://extensions/` and `zhuo://settings?tab=reader`.
        var cut = path.IndexOfAny(new[] { '/', '?', '#' });
        if (cut >= 0)
        {
            path = path[..cut];
        }

        return path.Trim().ToLowerInvariant() switch
        {
            "" or "home" or "newtab" or "start" => InternalRoute.Home,
            "settings" or "preferences" => InternalRoute.Settings,
            "extensions" => InternalRoute.Extensions,
            "downloads" => InternalRoute.Downloads,
            "bookmarks" or "library" or "history" => InternalRoute.Library,
            _ => InternalRoute.None,
        };
    }

    /// <summary>Converts a `file:///C:/…` or plain path argument into a navigable URL, or null.</summary>
    public static string? FromArgument(string? argument)
    {
        var value = (argument ?? string.Empty).Trim().Trim('"');
        if (value.Length == 0)
        {
            return null;
        }

        if (LooksInternal(value))
        {
            return value;
        }

        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        try
        {
            return File.Exists(value) ? new Uri(Path.GetFullPath(value)).AbsoluteUri : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
