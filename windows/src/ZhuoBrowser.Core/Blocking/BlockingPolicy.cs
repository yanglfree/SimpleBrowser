namespace ZhuoBrowser.Core.Blocking;

/// <summary>
/// Request-level blocking decisions, kept out of the WebView2 event handler so the parity rules
/// are testable on every host:
/// <list type="bullet">
///   <item>only a main-frame document navigation is exempt — a third-party ad iframe is a real
///   subresource and must still be blocked;</item>
///   <item>the per-site allowlist is keyed on the page host, not on the ad/CDN host, otherwise
///   allowlisting <c>example.com</c> would not unblock its third-party resources;</item>
///   <item>a blocked request gets <c>403 Forbidden</c>, never a <c>200</c> with an empty body,
///   because a 200 makes scripts report success (<c>onload</c>, resolved <c>fetch</c>).</item>
/// </list>
/// </summary>
public static class BlockingPolicy
{
    public const int BlockedStatusCode = 403;

    public const string BlockedReasonPhrase = "Forbidden";

    public const string BlockedContentType = "text/plain; charset=utf-8";

    /// <summary><c>Sec-Fetch-Dest</c> values that describe a nested browsing context, not the page.</summary>
    private static readonly string[] FrameDestinations =
    {
        "iframe",
        "frame",
        "embed",
        "object",
        "fencedframe",
    };

    /// <summary>True when the document request belongs to a subframe rather than the top-level page.</summary>
    public static bool IsFrameDocument(string? secFetchDestination)
    {
        var destination = (secFetchDestination ?? string.Empty).Trim();
        if (destination.Length == 0)
        {
            return false;
        }

        return FrameDestinations.Any(value => value.Equals(destination, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A top-level document navigation is never blocked (a blocked tab would just show an error or a
    /// blank page), but a document request from an iframe is a normal subresource.
    /// </summary>
    public static bool ShouldExemptDocument(bool isDocumentContext, string? secFetchDestination) =>
        isDocumentContext && !IsFrameDocument(secFetchDestination);

    /// <summary>
    /// The single decision the interceptor makes. <paramref name="pageHostAllowlisted"/> is derived
    /// from the tab's top-level URL, and <paramref name="ruleMatches"/> from the shared rule table.
    /// </summary>
    public static bool ShouldBlock(
        bool adsBlockEnabled,
        int ruleCount,
        bool isDocumentContext,
        string? secFetchDestination,
        bool pageHostAllowlisted,
        bool ruleMatches)
    {
        if (!adsBlockEnabled || ruleCount <= 0)
        {
            return false;
        }

        if (pageHostAllowlisted)
        {
            return false;
        }

        if (ShouldExemptDocument(isDocumentContext, secFetchDestination))
        {
            return false;
        }

        return ruleMatches;
    }
}

/// <summary>
/// Per-page and per-session blocked-request tallies. The shield popover shows the current page,
/// the toolbar tooltip the session, and a new main-frame navigation starts a fresh page count.
/// </summary>
public sealed class BlockedTally
{
    public int PageCount { get; private set; }

    public int SessionCount { get; private set; }

    public void RecordBlock()
    {
        PageCount++;
        SessionCount++;
    }

    public void BeginPage() => PageCount = 0;
}
