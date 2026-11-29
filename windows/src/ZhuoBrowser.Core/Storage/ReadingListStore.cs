using ZhuoBrowser.Core.Models;

namespace ZhuoBrowser.Core.Storage;

/// <summary>
/// Offline article library ("稍后阅读"). Newest first, bounded, and keyed by canonical/source URL
/// so saving the same page twice refreshes the copy instead of duplicating the row.
/// </summary>
public sealed class ReadingListStore
{
    private readonly string _path;
    private readonly List<ReadingArticle> _entries;

    public ReadingListStore(string path, List<ReadingArticle>? entries = null)
    {
        _path = path;
        _entries = entries ?? new List<ReadingArticle>();
    }

    public static ReadingListStore Load(string path) =>
        new(path, JsonStore.Load<List<ReadingArticle>>(path));

    public IReadOnlyList<ReadingArticle> Entries => _entries;

    public int Count => _entries.Count;

    public int UnreadCount => _entries.Count(entry => !entry.IsRead);

    public bool Contains(string url) => Find(url) is not null;

    public ReadingArticle? Find(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        return _entries.FirstOrDefault(entry =>
            entry.SourceUrl.Equals(url, StringComparison.OrdinalIgnoreCase) ||
            entry.CanonicalUrl.Equals(url, StringComparison.OrdinalIgnoreCase));
    }

    public ReadingArticle AddOrReplace(ReadingArticle article)
    {
        var existing = Find(article.SourceUrl) ?? Find(article.CanonicalUrl);
        if (existing is not null)
        {
            article.Id = existing.Id;
            article.ReadAtUnix = existing.ReadAtUnix;
            article.CreatedAtUnix = existing.CreatedAtUnix > 0
                ? existing.CreatedAtUnix
                : article.CreatedAtUnix;
            _entries.Remove(existing);
        }

        if (article.CreatedAtUnix <= 0)
        {
            article.CreatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        _entries.Insert(0, article);
        if (_entries.Count > ReadingArticlePolicy.MaxArticles)
        {
            _entries.RemoveRange(ReadingArticlePolicy.MaxArticles, _entries.Count - ReadingArticlePolicy.MaxArticles);
        }

        return article;
    }

    public bool Remove(string id) => _entries.RemoveAll(entry => entry.Id == id) > 0;

    public void MarkRead(string id, bool read = true)
    {
        var article = _entries.FirstOrDefault(entry => entry.Id == id);
        if (article is not null)
        {
            article.ReadAtUnix = read ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0;
        }
    }

    public int MarkAllRead()
    {
        var count = 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var article in _entries.Where(entry => entry.ReadAtUnix == 0))
        {
            article.ReadAtUnix = now;
            count++;
        }

        return count;
    }

    public void Clear() => _entries.Clear();

    public IReadOnlyList<ReadingArticle> Search(string query, int limit = 200)
    {
        var value = (query ?? string.Empty).Trim();
        var filtered = value.Length == 0
            ? _entries
            : _entries.Where(entry =>
                entry.Title.Contains(value, StringComparison.OrdinalIgnoreCase) ||
                entry.Author.Contains(value, StringComparison.OrdinalIgnoreCase) ||
                entry.SourceUrl.Contains(value, StringComparison.OrdinalIgnoreCase) ||
                entry.Text.Contains(value, StringComparison.OrdinalIgnoreCase)).ToList();

        return filtered.OrderByDescending(entry => entry.CreatedAtUnix).Take(limit).ToList();
    }

    public void Save() => JsonStore.Save(_path, _entries);
}
