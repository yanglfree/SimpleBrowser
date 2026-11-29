using ZhuoBrowser.Core.Policy;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.Core.Suggestions;

public enum SuggestionKind
{
    Url,
    History,
    Bookmark,
    Search,
}

public sealed record OmniSuggestion(
    string Title,
    string Url,
    SuggestionKind Kind,
    string Detail)
{
    /// <summary>
    /// Text the address bar can append as ghost completion (the part of the URL the user has not
    /// typed). Empty when the typed prefix does not line up with this row.
    /// </summary>
    public string Completion { get; init; } = string.Empty;
}

/// <summary>
/// Address-bar completion. Order is deliberate: an exact URL the user typed wins, then bookmarks
/// and history ranked by match quality plus frecency, and only then the search fallback — the same
/// "most relevant first, against the field" rule the address sheet follows on phones.
/// </summary>
public static class OmniSuggestions
{
    public const int DefaultLimit = 8;

    public static List<OmniSuggestion> Build(
        string input,
        IReadOnlyList<HistoryEntry> history,
        IReadOnlyList<Bookmark> bookmarks,
        SearchEngine engine,
        int limit = DefaultLimit)
    {
        var value = input.Trim();
        var results = new List<OmniSuggestion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (value.Length == 0)
        {
            return results;
        }

        if (UrlPolicy.LooksLikeUrl(value))
        {
            var url = UrlPolicy.NormalizeUrlInput(value);
            if (url.Length > 0 && seen.Add(url))
            {
                results.Add(new OmniSuggestion(url, url, SuggestionKind.Url, "打开")
                {
                    Completion = InlineRemainder(value, url),
                });
            }
        }

        var ranked = new List<(OmniSuggestion Suggestion, int Score)>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var bookmark in bookmarks)
        {
            var score = Score(value, bookmark.Title, bookmark.Url);
            if (score > 0)
            {
                // A bookmark is an explicit user decision, so it outranks an equally matching
                // history row even when the history row has many visits.
                var weighted = (score * 10) + 30 + (bookmark.IsFavorite ? 5 : 0);
                ranked.Add((new OmniSuggestion(
                    string.IsNullOrWhiteSpace(bookmark.Title) ? bookmark.Url : bookmark.Title,
                    bookmark.Url,
                    SuggestionKind.Bookmark,
                    UrlPolicy.RawHost(bookmark.Url)), weighted));
            }
        }

        foreach (var entry in history)
        {
            var score = Score(value, entry.Title, entry.Url);
            if (score > 0)
            {
                var weighted = (score * 10) + Frecency(entry, now);
                ranked.Add((new OmniSuggestion(
                    string.IsNullOrWhiteSpace(entry.Title) ? entry.Url : entry.Title,
                    entry.Url,
                    SuggestionKind.History,
                    UrlPolicy.RawHost(entry.Url)), weighted));
            }
        }

        foreach (var item in ranked
                     .OrderByDescending(item => item.Score)
                     .ThenBy(item => item.Suggestion.Title.Length)
                     .Take(limit))
        {
            if (seen.Add(item.Suggestion.Url))
            {
                results.Add(item.Suggestion with { Completion = InlineRemainder(value, item.Suggestion.Url) });
            }
        }

        if (results.Count == 0 || !UrlPolicy.LooksLikeUrl(value))
        {
            var url = UrlPolicy.SearchUrl(value, engine);
            if (seen.Add(url))
            {
                results.Add(new OmniSuggestion(
                    value,
                    url,
                    SuggestionKind.Search,
                    "使用 " + UrlPolicy.Label(engine) + " 搜索"));
            }
        }

        return results.Count > limit ? results.GetRange(0, limit) : results;
    }

    /// <summary>
    /// Visits plus recency, capped so one old bookmark folder cannot dominate every query. The
    /// recency bonus is small on purpose: match quality stays the primary signal.
    /// </summary>
    public static int Frecency(HistoryEntry entry, long nowUnix)
    {
        var visits = Math.Clamp(entry.Visits, 0, 15);
        var age = Math.Max(0, nowUnix - entry.VisitedAtUnix);
        var recency = age switch
        {
            <= 24 * 60 * 60 => 6,
            <= 7 * 24 * 60 * 60 => 3,
            <= 30 * 24 * 60 * 60 => 1,
            _ => 0,
        };

        return visits + recency;
    }

    /// <summary>The visible URL remainder for ghost completion, or "" when there is nothing to add.</summary>
    public static string InlineRemainder(string typed, string url)
    {
        var input = (typed ?? string.Empty).Trim();
        if (input.Length == 0 || string.IsNullOrEmpty(url))
        {
            return string.Empty;
        }

        var candidate = url;
        if (!UrlPolicy.LooksLikeUrl(input))
        {
            candidate = StripScheme(url);
        }

        return candidate.StartsWith(input, StringComparison.OrdinalIgnoreCase) && candidate.Length > input.Length
            ? candidate[input.Length..]
            : string.Empty;
    }

    private static string StripScheme(string url)
    {
        var marker = url.IndexOf("://", StringComparison.Ordinal);
        if (marker < 0)
        {
            return url;
        }

        var rest = url[(marker + 3)..];
        return rest.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? rest[4..] : rest;
    }

    private static int Score(string input, string title, string url)
    {
        var value = input.Trim();
        if (value.Length == 0)
        {
            return 0;
        }

        if (url.Equals(value, StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (title.StartsWith(value, StringComparison.OrdinalIgnoreCase))
        {
            return 50;
        }

        if (url.StartsWith(value, StringComparison.OrdinalIgnoreCase))
        {
            return 40;
        }

        var host = UrlPolicy.RawHost(url);
        if (host.StartsWith(value, StringComparison.OrdinalIgnoreCase))
        {
            return 30;
        }

        if (title.Contains(value, StringComparison.OrdinalIgnoreCase))
        {
            return 20;
        }

        if (host.Contains(value, StringComparison.OrdinalIgnoreCase))
        {
            return 15;
        }

        return url.Contains(value, StringComparison.OrdinalIgnoreCase) ? 10 : 0;
    }
}
