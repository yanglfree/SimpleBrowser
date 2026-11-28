namespace ZhuoBrowser.Core.Storage;

public sealed class Bookmark
{
    public string Url { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public long AddedAtUnix { get; set; }
}

public sealed class BookmarkStore
{
    private readonly string _path;
    private readonly List<Bookmark> _entries;

    public BookmarkStore(string path, List<Bookmark>? entries = null)
    {
        _path = path;
        _entries = entries ?? new List<Bookmark>();
    }

    public static BookmarkStore Load(string path) =>
        new(path, JsonStore.Load<List<Bookmark>>(path));

    public IReadOnlyList<Bookmark> Entries => _entries;

    public bool Contains(string url) =>
        _entries.Any(entry => entry.Url.Equals(url, StringComparison.OrdinalIgnoreCase));

    /// <summary>Star semantics: toggling an already-saved URL removes it.</summary>
    public bool Toggle(string url, string title)
    {
        if (Contains(url))
        {
            Remove(url);
            return false;
        }

        Add(url, title);
        return true;
    }

    public void Add(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url) || Contains(url))
        {
            return;
        }

        _entries.Insert(0, new Bookmark
        {
            Url = url,
            Title = string.IsNullOrWhiteSpace(title) ? url : title,
            AddedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
    }

    public void Remove(string url) =>
        _entries.RemoveAll(entry => entry.Url.Equals(url, StringComparison.OrdinalIgnoreCase));

    public void Save() => JsonStore.Save(_path, _entries);
}
