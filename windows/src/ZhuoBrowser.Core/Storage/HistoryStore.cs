using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.Core.Storage;

public sealed class HistoryEntry
{
    public string Url { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    /// <summary>Unix seconds; every shell stores the same numeric field.</summary>
    public long VisitedAtUnix { get; set; }

    public int Visits { get; set; } = 1;
}

/// <summary>
/// Visit log with the same shape Android keeps: one row per URL, title and timestamp refreshed,
/// visit count incremented. Private tabs never call into this store.
/// </summary>
public sealed class HistoryStore
{
    public const int Capacity = 2000;

    private readonly string _path;
    private readonly List<HistoryEntry> _entries;

    public HistoryStore(string path, List<HistoryEntry>? entries = null)
    {
        _path = path;
        _entries = entries ?? new List<HistoryEntry>();
    }

    public static HistoryStore Load(string path) =>
        new(path, JsonStore.Load<List<HistoryEntry>>(path));

    public IReadOnlyList<HistoryEntry> Entries => _entries;

    public int Count => _entries.Count;

    public bool Record(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url) || !IsRecordable(url))
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var existing = _entries.FirstOrDefault(
            entry => entry.Url.Equals(url, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Title = string.IsNullOrWhiteSpace(title) ? existing.Title : title;
            existing.VisitedAtUnix = now;
            existing.Visits++;
            return true;
        }

        _entries.Add(new HistoryEntry
        {
            Url = url,
            Title = title ?? string.Empty,
            VisitedAtUnix = now,
            Visits = 1,
        });

        if (_entries.Count > Capacity)
        {
            // Evict the least valuable row: oldest by time, lowest by visits.
            var victim = _entries
                .OrderBy(entry => entry.Visits)
                .ThenBy(entry => entry.VisitedAtUnix)
                .First();
            _entries.Remove(victim);
        }

        return true;
    }

    public void UpdateTitle(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        var existing = _entries.FirstOrDefault(
            entry => entry.Url.Equals(url, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Title = title;
        }
    }

    public IReadOnlyList<HistoryEntry> Recent(int limit) =>
        _entries.OrderByDescending(entry => entry.VisitedAtUnix).Take(limit).ToList();

    /// <summary>Start-page shortcuts: the most-visited distinct hosts, newest first on ties.</summary>
    public IReadOnlyList<HistoryEntry> TopSites(int limit)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<HistoryEntry>();
        foreach (var entry in _entries
                     .Where(entry => entry.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(entry => entry.Visits)
                     .ThenByDescending(entry => entry.VisitedAtUnix))
        {
            var host = UrlPolicy.RawHost(entry.Url);
            if (host.Length == 0 || !seen.Add(host))
            {
                continue;
            }

            result.Add(entry);
            if (result.Count >= limit)
            {
                break;
            }
        }

        return result;
    }

    public IReadOnlyList<HistoryEntry> Search(string query, int limit)
    {
        var value = query.Trim();
        if (value.Length == 0)
        {
            return Array.Empty<HistoryEntry>();
        }

        return _entries
            .Where(entry =>
                entry.Url.Contains(value, StringComparison.OrdinalIgnoreCase) ||
                entry.Title.Contains(value, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(entry => entry.Visits)
            .ThenByDescending(entry => entry.VisitedAtUnix)
            .Take(limit)
            .ToList();
    }

    public void Clear() => _entries.Clear();

    public void Remove(string url) =>
        _entries.RemoveAll(entry => entry.Url.Equals(url, StringComparison.OrdinalIgnoreCase));

    public void Save() => JsonStore.Save(_path, _entries);

    private static bool IsRecordable(string url) =>
        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}
