using System.Text.Json;

namespace ZhuoBrowser.Core.Storage;

/// <summary>A bookmark folder (one level; Chrome's tree is deliberately not modelled).</summary>
public sealed class BookmarkFolder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public long CreatedAtUnix { get; set; }

    public long UpdatedAtUnix { get; set; }
}

/// <summary>
/// A saved page. <see cref="FolderId"/> is empty for the root list; <see cref="IsFavorite"/>
/// marks the pages shown on the new-tab grid (macOS has a separate favorites surface; Windows
/// keeps both in one file so the star popover can do either).
/// </summary>
public sealed class Bookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Url { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public long AddedAtUnix { get; set; }

    public long UpdatedAtUnix { get; set; }

    public string FolderId { get; set; } = string.Empty;

    public bool IsFavorite { get; set; }

    /// <summary>Order on the new-tab grid; only meaningful while <see cref="IsFavorite"/> is true.</summary>
    public int FavoriteRank { get; set; }
}

/// <summary>Deletion marker, exchanged with the other clients so a remove propagates.</summary>
public sealed class BookmarkTombstone
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Url { get; set; } = string.Empty;

    public bool IsFolder { get; set; }

    public long DeletedAtUnix { get; set; }
}

/// <summary>On-disk shape, versioned so a future folder tree can migrate without guessing.</summary>
public sealed class BookmarkDocument
{
    public int Version { get; set; } = 3;

    public List<BookmarkFolder> Folders { get; set; } = new();

    public List<Bookmark> Entries { get; set; } = new();

    public List<BookmarkTombstone> Tombstones { get; set; } = new();

    /// <summary>Last bookmarks-scope version acknowledged by the sync server.</summary>
    public int SyncedVersion { get; set; }
}

/// <summary>
/// Bookmarks with one level of folders, favorites for the new-tab page, and a legacy reader for
/// the flat array earlier preview builds wrote. Private tabs never call into this store.
/// </summary>
public sealed class BookmarkStore
{
    public const int MaxFolders = 50;
    public const int MaxFavorites = 24;
    public const int MaxEntries = 5000;

    private readonly string _path;
    private readonly List<Bookmark> _entries;
    private readonly List<BookmarkFolder> _folders;
    private readonly List<BookmarkTombstone> _tombstones;

    public BookmarkStore(
        string path,
        List<Bookmark>? entries = null,
        List<BookmarkFolder>? folders = null,
        List<BookmarkTombstone>? tombstones = null)
    {
        _path = path;
        _entries = entries ?? new List<Bookmark>();
        _folders = folders ?? new List<BookmarkFolder>();
        _tombstones = tombstones ?? new List<BookmarkTombstone>();
    }

    public static BookmarkStore Load(string path)
    {
        if (!File.Exists(path))
        {
            return new BookmarkStore(path);
        }

        try
        {
            var text = File.ReadAllText(path);
            var trimmed = text.TrimStart();
            if (trimmed.StartsWith('['))
            {
                // Legacy: a bare array of bookmarks, written by the first preview shell.
                var legacy = JsonSerializer.Deserialize<List<Bookmark>>(text, JsonStore.Options) ?? new List<Bookmark>();
                return new BookmarkStore(path, legacy);
            }

            var document = JsonSerializer.Deserialize<BookmarkDocument>(text, JsonStore.Options) ?? new BookmarkDocument();
            return new BookmarkStore(path, document.Entries, document.Folders, document.Tombstones)
            {
                SyncedVersion = document.SyncedVersion,
            };
        }
        catch (JsonException)
        {
            return new BookmarkStore(path);
        }
        catch (IOException)
        {
            return new BookmarkStore(path);
        }
    }

    public IReadOnlyList<Bookmark> Entries => _entries;

    public IReadOnlyList<BookmarkFolder> Folders => _folders;

    public IReadOnlyList<BookmarkTombstone> Tombstones => _tombstones;

    public int SyncedVersion { get; set; }

    /// <summary>New-tab grid order: explicit rank, then most recently added.</summary>
    public IReadOnlyList<Bookmark> Favorites =>
        _entries.Where(entry => entry.IsFavorite)
            .OrderBy(entry => entry.FavoriteRank)
            .ThenByDescending(entry => entry.AddedAtUnix)
            .Take(MaxFavorites)
            .ToList();

    public bool Contains(string url) =>
        _entries.Any(entry => entry.Url.Equals(url, StringComparison.OrdinalIgnoreCase));

    public Bookmark? Find(string url) =>
        _entries.FirstOrDefault(entry => entry.Url.Equals(url, StringComparison.OrdinalIgnoreCase));

    public BookmarkFolder? FindFolder(string id) =>
        _folders.FirstOrDefault(folder => folder.Id.Equals(id, StringComparison.Ordinal));

    public string FolderName(string folderId)
    {
        if (string.IsNullOrEmpty(folderId))
        {
            return "书签栏";
        }

        return FindFolder(folderId)?.Name ?? "书签栏";
    }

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

    public Bookmark? Add(string url, string title, string folderId = "", bool favorite = false)
    {
        if (string.IsNullOrWhiteSpace(url) || Contains(url))
        {
            return null;
        }

        if (favorite)
        {
            var current = Favorites.ToList();
            if (current.Count >= MaxFavorites)
            {
                var oldest = current[^1];
                oldest.IsFavorite = false;
                oldest.FavoriteRank = 0;
            }
        }

        var bookmark = new Bookmark
        {
            Url = url.Trim(),
            Title = string.IsNullOrWhiteSpace(title) ? url.Trim() : title.Trim(),
            AddedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            FolderId = FindFolder(folderId ?? string.Empty) is null ? string.Empty : folderId!,
            IsFavorite = favorite,
            FavoriteRank = favorite ? NextFavoriteRank() : 0,
        };

        _entries.Insert(0, bookmark);
        if (_entries.Count > MaxEntries)
        {
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        }

        return bookmark;
    }

    public void Remove(string url)
    {
        var existing = Find(url);
        if (existing is null)
        {
            return;
        }

        _entries.Remove(existing);
        AddTombstone(new BookmarkTombstone
        {
            Id = existing.Id,
            Url = existing.Url,
            IsFolder = false,
            DeletedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
        CompactFavoriteRanks();
    }

    public void Update(string url, string? title = null, string? folderId = null)
    {
        var existing = Find(url);
        if (existing is null)
        {
            return;
        }

        if (title is not null)
        {
            existing.Title = string.IsNullOrWhiteSpace(title) ? existing.Url : title.Trim();
        }

        if (folderId is not null)
        {
            existing.FolderId = FindFolder(folderId) is null ? string.Empty : folderId;
        }

        existing.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    public void Move(string url, string folderId) => Update(url, folderId: folderId);

    public void SetFavorite(string url, bool favorite)
    {
        var existing = Find(url);
        if (existing is null || existing.IsFavorite == favorite)
        {
            return;
        }

        if (favorite)
        {
            // The grid is bounded: make room before assigning a rank, otherwise the new favorite
            // would sit past the cap and never be shown.
            var current = Favorites.ToList();
            if (current.Count >= MaxFavorites)
            {
                var oldest = current[^1];
                oldest.IsFavorite = false;
                oldest.FavoriteRank = 0;
            }
        }

        existing.IsFavorite = favorite;
        existing.FavoriteRank = favorite ? NextFavoriteRank() : 0;
        existing.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        CompactFavoriteRanks();
    }

    /// <summary>Moves a favorite earlier or later in the new-tab grid by one slot.</summary>
    public bool ReorderFavorite(string url, int delta)
    {
        var favorites = Favorites.ToList();
        var index = favorites.FindIndex(entry => entry.Url.Equals(url, StringComparison.OrdinalIgnoreCase));
        var target = index + delta;
        if (index < 0 || target < 0 || target >= favorites.Count)
        {
            return false;
        }

        (favorites[index], favorites[target]) = (favorites[target], favorites[index]);
        for (var position = 0; position < favorites.Count; position++)
        {
            favorites[position].FavoriteRank = position;
            favorites[position].UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        return true;
    }

    public BookmarkFolder? CreateFolder(string name)
    {
        var clean = (name ?? string.Empty).Trim();
        if (clean.Length == 0 || _folders.Count >= MaxFolders)
        {
            return null;
        }

        if (_folders.Any(folder => folder.Name.Equals(clean, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var folder = new BookmarkFolder
        {
            Name = clean,
            CreatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };
        _folders.Add(folder);
        return folder;
    }

    public bool RenameFolder(string id, string name)
    {
        var folder = FindFolder(id);
        var clean = (name ?? string.Empty).Trim();
        if (folder is null || clean.Length == 0)
        {
            return false;
        }

        if (_folders.Any(other =>
                other.Id != id && other.Name.Equals(clean, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        folder.Name = clean;
        folder.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return true;
    }

    /// <summary>Deleting a folder keeps its bookmarks; they fall back to the root list.</summary>
    public bool DeleteFolder(string id)
    {
        var folder = FindFolder(id);
        if (folder is null)
        {
            return false;
        }

        foreach (var bookmark in _entries.Where(entry => entry.FolderId == id))
        {
            bookmark.FolderId = string.Empty;
            bookmark.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        _folders.Remove(folder);
        AddTombstone(new BookmarkTombstone
        {
            Id = folder.Id,
            IsFolder = true,
            DeletedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
        return true;
    }

    /// <summary>Clamps whatever survived the file into a usable shape and returns true when it changed.</summary>
    public bool Normalize()
    {
        var before = JsonSerializer.Serialize(
            new BookmarkDocument
            {
                Folders = _folders,
                Entries = _entries,
                Tombstones = _tombstones,
                SyncedVersion = SyncedVersion,
            },
            JsonStore.Options);

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var seenFolderIds = new HashSet<string>(StringComparer.Ordinal);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _folders.RemoveAll(folder =>
        {
            folder.Id = string.IsNullOrWhiteSpace(folder.Id) ? Guid.NewGuid().ToString("N") : folder.Id;
            folder.Name = (folder.Name ?? string.Empty).Trim();
            if (folder.CreatedAtUnix <= 0)
            {
                folder.CreatedAtUnix = now;
            }

            if (folder.UpdatedAtUnix <= 0)
            {
                folder.UpdatedAtUnix = folder.CreatedAtUnix;
            }

            return folder.Name.Length == 0 ||
                   !seenFolderIds.Add(folder.Id) ||
                   !seenNames.Add(folder.Name);
        });
        if (_folders.Count > MaxFolders)
        {
            _folders.RemoveRange(MaxFolders, _folders.Count - MaxFolders);
        }

        var folderIds = _folders.Select(folder => folder.Id).ToHashSet(StringComparer.Ordinal);
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _entries.RemoveAll(bookmark =>
        {
            bookmark.Id = string.IsNullOrWhiteSpace(bookmark.Id) ? Guid.NewGuid().ToString("N") : bookmark.Id;
            bookmark.Url = (bookmark.Url ?? string.Empty).Trim();
            if (bookmark.Url.Length == 0 || !seenUrls.Add(bookmark.Url))
            {
                return true;
            }

            bookmark.Title = string.IsNullOrWhiteSpace(bookmark.Title) ? bookmark.Url : bookmark.Title.Trim();
            if (bookmark.AddedAtUnix <= 0)
            {
                bookmark.AddedAtUnix = now;
            }

            if (bookmark.UpdatedAtUnix <= 0)
            {
                bookmark.UpdatedAtUnix = bookmark.AddedAtUnix;
            }

            if (!string.IsNullOrEmpty(bookmark.FolderId) && !folderIds.Contains(bookmark.FolderId))
            {
                bookmark.FolderId = string.Empty;
            }

            if (bookmark.FavoriteRank < 0)
            {
                bookmark.FavoriteRank = 0;
            }

            return false;
        });
        if (_entries.Count > MaxEntries)
        {
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        }

        var seenTombstones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cutoff = now - (30 * 24 * 60 * 60);
        _tombstones.RemoveAll(tombstone =>
        {
            tombstone.Id = (tombstone.Id ?? string.Empty).Trim();
            tombstone.Url = (tombstone.Url ?? string.Empty).Trim();
            if (tombstone.DeletedAtUnix <= 0)
            {
                tombstone.DeletedAtUnix = now;
            }

            var key = tombstone.IsFolder ? "f:" + tombstone.Id : "u:" + tombstone.Url;
            return tombstone.DeletedAtUnix < cutoff ||
                   (tombstone.Id.Length == 0 && tombstone.Url.Length == 0) ||
                   !seenTombstones.Add(key);
        });
        if (_tombstones.Count > 1000)
        {
            _tombstones.RemoveRange(1000, _tombstones.Count - 1000);
        }

        var favorites = _entries.Where(entry => entry.IsFavorite)
            .OrderBy(entry => entry.FavoriteRank)
            .ThenByDescending(entry => entry.AddedAtUnix)
            .ToList();
        for (var index = 0; index < favorites.Count; index++)
        {
            favorites[index].FavoriteRank = index;
            if (index >= MaxFavorites)
            {
                favorites[index].IsFavorite = false;
                favorites[index].FavoriteRank = 0;
            }
        }

        if (SyncedVersion < 0)
        {
            SyncedVersion = 0;
        }

        var after = JsonSerializer.Serialize(
            new BookmarkDocument
            {
                Folders = _folders,
                Entries = _entries,
                Tombstones = _tombstones,
                SyncedVersion = SyncedVersion,
            },
            JsonStore.Options);
        return !string.Equals(before, after, StringComparison.Ordinal);
    }

    public void Save()
    {
        Normalize();
        JsonStore.Save(_path, new BookmarkDocument
        {
            Folders = _folders,
            Entries = _entries,
            Tombstones = _tombstones,
            SyncedVersion = SyncedVersion,
        });
    }

    // ------------------------------------------------------------- sync import

    public void AddTombstone(BookmarkTombstone tombstone)
    {
        if (string.IsNullOrWhiteSpace(tombstone.Id) && string.IsNullOrWhiteSpace(tombstone.Url))
        {
            return;
        }

        if (tombstone.DeletedAtUnix <= 0)
        {
            tombstone.DeletedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        _tombstones.RemoveAll(existing =>
            existing.IsFolder == tombstone.IsFolder &&
            (existing.Id.Equals(tombstone.Id, StringComparison.Ordinal) ||
             (!tombstone.IsFolder &&
              existing.Url.Equals(tombstone.Url, StringComparison.OrdinalIgnoreCase))));
        _tombstones.Add(tombstone);
    }

    /// <summary>Applies a remote deletion and records the marker so it propagates onward.</summary>
    public bool ApplyTombstone(BookmarkTombstone tombstone)
    {
        var changed = false;
        if (tombstone.IsFolder)
        {
            var folder = FindFolder(tombstone.Id);
            if (folder is not null)
            {
                foreach (var bookmark in _entries.Where(entry => entry.FolderId == folder.Id))
                {
                    bookmark.FolderId = string.Empty;
                    bookmark.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                }

                _folders.Remove(folder);
                changed = true;
            }
        }
        else
        {
            var removed = _entries.RemoveAll(entry =>
                entry.Id.Equals(tombstone.Id, StringComparison.Ordinal) ||
                (!string.IsNullOrEmpty(tombstone.Url) &&
                 entry.Url.Equals(tombstone.Url, StringComparison.OrdinalIgnoreCase)));
            changed = removed > 0;
        }

        AddTombstone(tombstone);
        return changed;
    }

    public BookmarkFolder ImportFolder(BookmarkFolder remote)
    {
        var existing = FindFolder(remote.Id) ??
                       _folders.FirstOrDefault(folder =>
                           folder.Name.Equals(remote.Name, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            remote.Name = (remote.Name ?? string.Empty).Trim();
            if (remote.Name.Length == 0)
            {
                return remote;
            }

            _folders.Add(remote);
            return remote;
        }

        if (remote.UpdatedAtUnix > existing.UpdatedAtUnix &&
            !string.IsNullOrWhiteSpace(remote.Name))
        {
            existing.Name = remote.Name.Trim();
            existing.UpdatedAtUnix = remote.UpdatedAtUnix;
        }

        return existing;
    }

    public Bookmark ImportBookmark(Bookmark remote)
    {
        var existing = _entries.FirstOrDefault(entry => entry.Id.Equals(remote.Id, StringComparison.Ordinal)) ??
                       Find(remote.Url);
        if (existing is null)
        {
            remote.Url = (remote.Url ?? string.Empty).Trim();
            if (remote.Url.Length == 0)
            {
                return remote;
            }

            remote.Title = string.IsNullOrWhiteSpace(remote.Title) ? remote.Url : remote.Title.Trim();
            remote.UpdatedAtUnix = remote.UpdatedAtUnix > 0
                ? remote.UpdatedAtUnix
                : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            remote.AddedAtUnix = remote.AddedAtUnix > 0 ? remote.AddedAtUnix : remote.UpdatedAtUnix;
            _entries.Insert(0, remote);
            return remote;
        }

        if (remote.UpdatedAtUnix > existing.UpdatedAtUnix)
        {
            existing.Title = string.IsNullOrWhiteSpace(remote.Title) ? existing.Url : remote.Title.Trim();
            existing.FolderId = FindFolder(remote.FolderId) is null ? string.Empty : remote.FolderId;
            existing.IsFavorite = existing.IsFavorite || remote.IsFavorite;
            existing.UpdatedAtUnix = remote.UpdatedAtUnix;
            if (remote.IsFavorite)
            {
                existing.FavoriteRank = remote.FavoriteRank;
            }
        }

        return existing;
    }

    private int NextFavoriteRank() =>
        _entries.Count == 0 ? 0 : _entries.Max(entry => entry.FavoriteRank) + 1;

    private void CompactFavoriteRanks()
    {
        var favorites = Favorites.ToList();
        for (var index = 0; index < favorites.Count; index++)
        {
            favorites[index].FavoriteRank = index;
        }
    }
}
