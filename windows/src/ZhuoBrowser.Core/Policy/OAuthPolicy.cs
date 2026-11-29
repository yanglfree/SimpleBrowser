using System.Text.RegularExpressions;

namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Popup decision contract ported from the macOS <c>OAuthPolicy</c>. A <c>window.open</c> that looks
/// like an authentication flow must keep its opener relationship even when it asks for no explicit
/// size, otherwise third-party sign-in (which posts back through <c>window.opener</c>) cannot finish.
/// </summary>
public static class OAuthPolicy
{
    /// <summary>Hosts whose login/authorize paths are authentication endpoints.</summary>
    private static readonly string[] KnownOAuthHosts =
    {
        "accounts.google.com",
        "appleid.apple.com",
        "github.com",
        "gitlab.com",
        "login.microsoftonline.com",
        "login.live.com",
        "api.twitter.com",
        "twitter.com",
        "x.com",
        "facebook.com",
        "www.facebook.com",
        "auth.atlassian.com",
        "accounts.spotify.com",
        "discord.com",
        "slack.com",
    };

    /// <summary>True when a URL is a third-party OAuth/OIDC or login endpoint.</summary>
    public static bool IsOAuthOrLoginUrl(string? url)
    {
        if (!Uri.TryCreate((url ?? string.Empty).Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        var host = parsed.Host.ToLowerInvariant();
        if (host.Length == 0)
        {
            return false;
        }

        if (host == "accounts.google.com" || host.EndsWith(".accounts.google.com", StringComparison.Ordinal))
        {
            return true;
        }

        if (host is "appleid.apple.com" or "login.microsoftonline.com" or "login.live.com")
        {
            return true;
        }

        var path = parsed.AbsolutePath.ToLowerInvariant();
        if (path.Contains("/gsi/", StringComparison.Ordinal))
        {
            return true;
        }

        if (KnownOAuthHosts.Contains(host) &&
            (path.Contains("oauth", StringComparison.Ordinal) ||
             path.Contains("signin", StringComparison.Ordinal) ||
             path.Contains("login", StringComparison.Ordinal) ||
             path.Contains("authorize", StringComparison.Ordinal) ||
             path.Contains("single_sign_on", StringComparison.Ordinal) ||
             path.Contains("sso", StringComparison.Ordinal)))
        {
            return true;
        }

        if (path.EndsWith("/authorize", StringComparison.Ordinal) ||
            path.Contains("/oauth2/", StringComparison.Ordinal) ||
            path.Contains("/oauth/", StringComparison.Ordinal) ||
            path.Contains("/auth/v1/authorize", StringComparison.Ordinal))
        {
            return true;
        }

        var query = parsed.Query.ToLowerInvariant();
        if (query.Contains("ux_mode=popup", StringComparison.Ordinal) ||
            query.Contains("display=popup", StringComparison.Ordinal))
        {
            return true;
        }

        var hasResponseType = query.Contains("response_type=", StringComparison.Ordinal);
        var hasClientId = query.Contains("client_id=", StringComparison.Ordinal);
        var hasRedirectUri = query.Contains("redirect_uri=", StringComparison.Ordinal);
        return hasResponseType && (hasClientId || hasRedirectUri);
    }

    /// <summary>
    /// Decides whether a new-window request is a real popup (opener relationship matters) rather
    /// than a plain new tab. Mirrors the macOS rule set: explicit geometry, browser-chrome hints,
    /// an explicit popup hint in the URL, or an authentication destination.
    /// </summary>
    public static bool ShouldOpenAsPopup(
        bool hasSize,
        bool hasPosition,
        bool hidesMenuBar,
        bool hidesToolBar,
        bool hidesStatusBar,
        string? url)
    {
        if (hasSize || hasPosition || hidesMenuBar || hidesToolBar || hidesStatusBar)
        {
            return true;
        }

        if (IsOAuthOrLoginUrl(url))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// True when the URL should be opened by the system instead of in an embedded popup: only
    /// non-web schemes that Windows knows how to hand off (mailto:, tel:, ms-settings:, …).
    /// </summary>
    public static bool ShouldHandOffToSystem(string? url)
    {
        if (!Uri.TryCreate((url ?? string.Empty).Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (parsed.Scheme is "http" or "https" or "about" or "file" or "data" or "blob")
        {
            return false;
        }

        return parsed.Scheme.Length > 2 && !parsed.Scheme.StartsWith("zhuo", StringComparison.Ordinal);
    }

    /// <summary>True for <c>window.open()</c> requests with no URL yet (the page navigates later).</summary>
    public static bool IsBlankTarget(string? url) =>
        string.IsNullOrWhiteSpace(url) ||
        url.Trim().Equals("about:blank", StringComparison.OrdinalIgnoreCase);
}
