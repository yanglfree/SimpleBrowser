using System.Text.RegularExpressions;

namespace ZhuoBrowser.Core.Policy;

/// <summary>Tracking-prevention tiers, mapped to WebView2's profile setting by the Windows shell.</summary>
public enum TrackingPreventionLevel
{
    Off = 0,
    Basic = 1,
    Balanced = 2,
    Strict = 3,
}

/// <summary>
/// Why a secure navigation failed. The HTTPS-first setting may retry the original http:// address
/// for a refused/reset/broken connection, but never for a certificate problem: downgrading a
/// certificate failure to cleartext would hand the user to the interception the upgrade avoided.
/// </summary>
public enum SecureConnectionFault
{
    Unknown = 0,
    ConnectionRefused,
    ConnectionReset,
    Timeout,
    ServerUnreachable,
    InvalidServerResponse,
    ProtocolUnsupported,
    CertificateInvalid,
    Canceled,
}

/// <summary>Browsing data that "clear on exit" can remove, one flag per WebView2 data kind.</summary>
[Flags]
public enum BrowsingDataKinds
{
    None = 0,
    Cookies = 1,
    Cache = 2,
    History = 4,
    Downloads = 8,
    FormData = 16,
    SiteSettings = 32,
}

/// <summary>
/// Desktop security policy shared by the Windows (and testable independently of) WebView2 layer:
/// HTTPS-first navigation with a localhost exemption, Do-Not-Track, tracking-prevention mapping and
/// clear-on-exit selection. Safe Browsing itself is not exposed by WebView2, so this policy does not
/// pretend to toggle it.
/// </summary>
public static class SecurityPolicy
{
    private static readonly Regex HttpScheme = new("^http://", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Ipv4 = new(@"^\d{1,3}(\.\d{1,3}){3}$", RegexOptions.Compiled);
    private static readonly Regex PrivateIpv4 = new(
        @"^(10\.|127\.|169\.254\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)",
        RegexOptions.Compiled);

    /// <summary>
    /// Returns the HTTPS form of an <c>http://</c> URL, or null when the URL must be left alone:
    /// localhost, loopback/private IPs, intranet single-label hosts and non-default ports would
    /// simply fail, and an upgrade that cannot fall back is a worse experience than HTTP.
    /// </summary>
    public static string? UpgradeToHttps(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !HttpScheme.IsMatch(url))
        {
            return null;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Host.Length == 0)
        {
            return null;
        }

        var host = parsed.Host;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("127.0.0.1", StringComparison.Ordinal) ||
            host == "::1" ||
            host.StartsWith('[') ||
            Ipv4.IsMatch(host) && PrivateIpv4.IsMatch(host) ||
            !host.Contains('.') && !Ipv4.IsMatch(host))
        {
            return null;
        }

        // A non-default port usually means a dev server that has no TLS listener at all.
        if (!parsed.IsDefaultPort && parsed.Port != 80)
        {
            return null;
        }

        var builder = new UriBuilder(parsed) { Scheme = Uri.UriSchemeHttps, Port = -1 };
        return builder.Uri.AbsoluteUri;
    }

    /// <summary>
    /// True only for faults that mean "this host has no working TLS listener". A certificate
    /// failure, an authentication challenge or an unexpected renderer error must surface as itself.
    /// </summary>
    public static bool AllowsCleartextFallback(SecureConnectionFault fault) => fault switch
    {
        SecureConnectionFault.ConnectionRefused => true,
        SecureConnectionFault.ConnectionReset => true,
        SecureConnectionFault.Timeout => true,
        SecureConnectionFault.ServerUnreachable => true,
        SecureConnectionFault.InvalidServerResponse => true,
        SecureConnectionFault.ProtocolUnsupported => true,
        _ => false,
    };

    /// <summary>True when the upgrade should be remembered so a failed HTTPS attempt can retry HTTP.</summary>
    public static bool IsHttpsUpgrade(string original, string requested) =>
        HttpScheme.IsMatch(original) &&
        requested.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public static bool ShouldSendDoNotTrack(bool enabled) => enabled;

    /// <summary>Maps the persisted tier to the integer WebView2 expects (None=0..Strict=3).</summary>
    public static int WebViewTrackingLevel(TrackingPreventionLevel level) =>
        Math.Clamp((int)level, 0, 3);

    public static string TrackingLabel(TrackingPreventionLevel level) => level switch
    {
        TrackingPreventionLevel.Off => "关闭",
        TrackingPreventionLevel.Basic => "基本",
        TrackingPreventionLevel.Balanced => "平衡",
        TrackingPreventionLevel.Strict => "严格",
        _ => "平衡",
    };

    /// <summary>
    /// Clear-on-exit defaults to cookies + cache: history and downloads are user records, so they
    /// are only cleared when explicitly asked for.
    /// </summary>
    public static BrowsingDataKinds ClearOnExitKinds(bool enabled) =>
        enabled ? BrowsingDataKinds.Cookies | BrowsingDataKinds.Cache | BrowsingDataKinds.SiteSettings : BrowsingDataKinds.None;

    public static BrowsingDataKinds AllKinds() =>
        BrowsingDataKinds.Cookies | BrowsingDataKinds.Cache | BrowsingDataKinds.History |
        BrowsingDataKinds.Downloads | BrowsingDataKinds.FormData | BrowsingDataKinds.SiteSettings;

    /// <summary>Cache labels the settings UI uses; keeps the switch list in one place.</summary>
    public static IReadOnlyList<(BrowsingDataKinds Kind, string Label)> ClearKinds { get; } = new[]
    {
        (BrowsingDataKinds.Cookies, "Cookie 与站点登录态"),
        (BrowsingDataKinds.Cache, "网页缓存"),
        (BrowsingDataKinds.History, "浏览记录"),
        (BrowsingDataKinds.Downloads, "下载记录"),
        (BrowsingDataKinds.FormData, "自动填充表单"),
        (BrowsingDataKinds.SiteSettings, "站点权限与缩放"),
    };
}
