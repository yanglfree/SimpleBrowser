namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Permission prompts are remembered per origin, not per tab: the same host must not ask twice
/// for the camera, and a private tab must never write the answer to disk.
/// </summary>
public static class SitePermissionPolicy
{
    public static string Origin(string scheme, string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return string.Empty;
        }

        var normalizedScheme = string.IsNullOrWhiteSpace(scheme) ? "https" : scheme.ToLowerInvariant();
        var normalizedHost = host.ToLowerInvariant();
        var isDefaultPort =
            (normalizedScheme == "https" && (port <= 0 || port == 443)) ||
            (normalizedScheme == "http" && (port <= 0 || port == 80));

        return isDefaultPort
            ? normalizedScheme + "://" + normalizedHost
            : normalizedScheme + "://" + normalizedHost + ":" + port;
    }

    public static string OriginFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return string.Empty;
        }

        return uri.IsDefaultPort
            ? uri.Scheme.ToLowerInvariant() + "://" + uri.Host.ToLowerInvariant()
            : uri.Scheme.ToLowerInvariant() + "://" + uri.Host.ToLowerInvariant() + ":" + uri.Port;
    }

    public static string HostFromUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : string.Empty;

    public static bool IsLocalFile(string? url) =>
        url is not null && url.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
}
