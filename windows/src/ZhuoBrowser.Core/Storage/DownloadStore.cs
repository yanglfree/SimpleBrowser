using ZhuoBrowser.Core.Models;

namespace ZhuoBrowser.Core.Storage;

/// <summary>
/// Persisted download list. Records are capped (LRU by creation time) so the state file cannot
/// grow without bound, and completed records stay visible until the user clears them.
/// </summary>
public sealed class DownloadStore
{
    public const int Capacity = 200;

    private readonly string _path;
    private readonly List<DownloadRecord> _entries;

    public DownloadStore(string path, List<DownloadRecord>? entries = null)
    {
        _path = path;
        _entries = entries ?? new List<DownloadRecord>();
    }

    public static DownloadStore Load(string path) =>
        new(path, JsonStore.Load<List<DownloadRecord>>(path));

    public IReadOnlyList<DownloadRecord> Entries => _entries;

    public int Count => _entries.Count;

    public bool HasActive => _entries.Any(entry =>
        entry.State is DownloadState.Downloading or DownloadState.Paused);

    public DownloadRecord Add(DownloadRecord record)
    {
        record.CreatedAtUnix = record.CreatedAtUnix > 0
            ? record.CreatedAtUnix
            : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _entries.Insert(0, record);
        Prune();
        return record;
    }

    public DownloadRecord? Find(string id) =>
        _entries.FirstOrDefault(entry => entry.Id.Equals(id, StringComparison.Ordinal));

    public bool Remove(string id) => _entries.RemoveAll(entry => entry.Id.Equals(id, StringComparison.Ordinal)) > 0;

    /// <summary>Removes finished rows only; an active download stays until it is cancelled.</summary>
    public int ClearCompleted()
    {
        var removed = _entries.RemoveAll(entry =>
            entry.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Failed);
        return removed;
    }

    public void ClearAll() => _entries.Clear();

    public void Save() => JsonStore.Save(_path, _entries);

    private void Prune()
    {
        if (_entries.Count <= Capacity)
        {
            return;
        }

        _entries.Sort((left, right) => right.CreatedAtUnix.CompareTo(left.CreatedAtUnix));
        _entries.RemoveRange(Capacity, _entries.Count - Capacity);
    }
}
