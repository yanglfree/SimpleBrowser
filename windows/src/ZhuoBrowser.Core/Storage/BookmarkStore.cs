using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZhuoBrowser.Core.Storage;

/// <summary>A bookmark folder (one level; Chrome's tree is deliberately not modelled).</summary>
public sealed class BookmarkFolder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    /// <summary>SF Symbol-style icon name shared with macOS/Harmony; kept even when unused here.</summary>
    public string IconName { get; set; } = "folder.fill";

    /// <summary>Whether the folder is shown on the start page grid (macOS default is true).</summary>
    public bool IsPinnedToStartPage { get; set; } = true;

    /// <summary>Manual order shared with the other clients.</summary>
    public int SortOrder { get; set; }

    /// <summary>UTC milliseconds. The v3 sync contract uses milliseconds end to end.</summary>
    public long CreatedAtMs { get; set; }

    public long UpdatedAtMs { get; set; }
}

/// <summary>
/// A saved page. <see cref="FolderId"/> is empty for the root list; <see cref="IsFavorite"/>
/// marks the pages shown on the new-tab grid (macOS has a separate favorites surface; Windows
/// keeps both in one file so the star popover can do either).
/// <para>
/// The fields the Windows UI does not render still round-trip through cloud sync: dropping them
/// would rewrite the shared document and silently destroy read-later state, tags and custom icons
/// on the user's iPhone/Harmony device.
/// </para>
/// </summary>
public sealed class Bookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Url { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    /// <summary>Compact label used by the macOS/Harmony tile grid.</summary>
    public string ShortTitle { get; set; } = string.Empty;

    /// <summary>Read-Later flag owned by the other clients; Windows keeps the value but has no UI.</summary>
    public bool IsRead { get; set; } = true;

    public List<string> Tags { get; set; } = new();

    public string IconName { get; set; } = "bookmark.fill";

    public string IconLetter { get; set; } = string.Empty;

    public string ColorHex { get; set; } = string.Empty;

    /// <summary>UTC milliseconds.</summary>
    public long AddedAtMs { get; set; }

    public long UpdatedAtMs { get; set; }

    public string FolderId { get; set; } = string.Empty;

    public bool IsFavorite { get; set; }

    /// <summary>Order on the new-tab grid; only meaningful while <see cref="IsFavorite"/> is true.</summary>
    public int FavoriteRank { get; set; }

    /// <summary>
    /// Order shared with the other clients. Kept in step with <see cref="FavoriteRank"/> while the
    /// entry is pinned, and otherwise preserved exactly as the remote device sent it.
    /// </summary>
    public int SortOrder { get; set; }
}

/// <summary>Deletion marker, exchanged with the other clients so a remove propagates.</summary>
public sealed class BookmarkTombstone
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Url { get; set; } = string.Empty;

    public bool IsFolder { get; set; }

    /// <summary>UTC milliseconds.</summary>
    public long DeletedAtMs { get; set; }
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

    /// <summary>Local edits exist that the server has not acknowledged yet. Persisted so a push
    /// still happens after the app is closed before its first sync.</summary>
    public bool Dirty { get; set; }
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

    /// <summary>Tombstones older than this are dropped (matches the shared 60-day retention).</summary>
    public const long TombstoneRetentionMs = 60L * 24 * 60 * 60 * 1000;

    /// <summary>Values below this are legacy second-precision timestamps, not milliseconds.</summary>
    private const long MillisecondThreshold = 10_000_000_000;

    private static readonly (string Legacy, string Current)[] LegacyTimestamps =
    {
        ("addedAtUnix", "addedAtMs"),
        ("updatedAtUnix", "updatedAtMs"),
        ("createdAtUnix", "createdAtMs"),
        ("deletedAtUnix", "deletedAtMs"),
    };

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
            var node = JsonNode.Parse(text);
            var root = node switch
            {
                JsonArray legacyArray => new JsonObject { ["entries"] = legacyArray.DeepClone() },
                JsonObject objectRoot => objectRoot,
                _ => null,
            };
            if (root is null)
            {
                return new BookmarkStore(path);
            }

            MigrateLegacyTimestamps(root["folders"]);
            MigrateLegacyTimestamps(root["entries"]);
            MigrateLegacyTimestamps(root["tombstones"]);

            var decoded = root.Deserialize<BookmarkDocument>(JsonStore.Options) ?? new BookmarkDocument();
            return new BookmarkStore(path, decoded.Entries, decoded.Folders, decoded.Tombstones)
            {
                SyncedVersion = decoded.SyncedVersion,
                IsDirty = decoded.Dirty,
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

    /// <summary>
    /// Earlier builds wrote second-precision keys (<c>addedAtUnix</c>). Rewriting them in place
    /// keeps real timestamps instead of letting the JSON binder default them to 0 and then
    /// "repairing" the entry with the current time.
    /// </summary>
    private static void MigrateLegacyTimestamps(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return;
        }

        foreach (var element in array)
        {
            if (element is not JsonObject entry)
            {
                continue;
            }

            foreach (var (legacy, current) in LegacyTimestamps)
            {
                if (!entry.TryGetPropertyValue(legacy, out var legacyValue))
                {
                    continue;
                }

                entry.Remove(legacy);
                if (entry.ContainsKey(current) || legacyValue is null)
                {
                    continue;
                }

                if (legacyValue is JsonValue scalar &&
                    scalar.TryGetValue(out long seconds) &&
                    seconds > 0)
                {
                    entry[current] = seconds < MillisecondThreshold ? seconds * 1000 : seconds;
                }
            }
        }
    }

    public IReadOnlyList<Bookmark> Entries => _entries;

    public IReadOnlyList<BookmarkFolder> Folders => _folders;

    public IReadOnlyList<BookmarkTombstone> Tombstones => _tombstones;

    public int SyncedVersion { get; set; }

    /// <summary>True when local edits have not been acknowledged by a scope push yet.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>New-tab grid order: explicit rank, then most recently added.</summary>
    public IReadOnlyList<Bookmark> Favorites =>
        _entries.Where(entry => entry.IsFavorite)
            .OrderBy(entry => entry.FavoriteRank)
            .ThenByDescending(entry => entry.AddedAtMs)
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

        var now = NowMs();
        var bookmark = new Bookmark
        {
            Url = url.Trim(),
            Title = string.IsNullOrWhiteSpace(title) ? url.Trim() : title.Trim(),
            AddedAtMs = now,
            UpdatedAtMs = now,
            FolderId = FindFolder(folderId ?? string.Empty) is null ? string.Empty : folderId!,
            IsFavorite = favorite,
            FavoriteRank = favorite ? NextFavoriteRank() : 0,
        };
        bookmark.SortOrder = bookmark.FavoriteRank;

        _entries.Insert(0, bookmark);
        if (_entries.Count > MaxEntries)
        {
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        }

        MarkDirty();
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
            DeletedAtMs = NowMs(),
        });
        CompactFavoriteRanks();
        MarkDirty();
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

        existing.UpdatedAtMs = NowMs();
        MarkDirty();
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
        existing.SortOrder = existing.FavoriteRank;
        existing.UpdatedAtMs = NowMs();
        CompactFavoriteRanks();
        MarkDirty();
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
        var now = NowMs();
        for (var position = 0; position < favorites.Count; position++)
        {
            favorites[position].FavoriteRank = position;
            favorites[position].SortOrder = position;
            favorites[position].UpdatedAtMs = now;
        }

        MarkDirty();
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

        var now = NowMs();
        var folder = new BookmarkFolder
        {
            Name = clean,
            CreatedAtMs = now,
            UpdatedAtMs = now,
            SortOrder = _folders.Count,
        };
        _folders.Add(folder);
        MarkDirty();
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
        folder.UpdatedAtMs = NowMs();
        MarkDirty();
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

        var now = NowMs();
        foreach (var bookmark in _entries.Where(entry => entry.FolderId == id))
        {
            bookmark.FolderId = string.Empty;
            bookmark.UpdatedAtMs = now;
        }

        _folders.Remove(folder);
        AddTombstone(new BookmarkTombstone
        {
            Id = folder.Id,
            IsFolder = true,
            DeletedAtMs = now,
        });
        MarkDirty();
        return true;
    }

    /// <summary>Marks the scope push as acknowledged.</summary>
    public void MarkSynced()
    {
        IsDirty = false;
    }

    private void MarkDirty() => IsDirty = true;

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
                Dirty = IsDirty,
            },
            JsonStore.Options);

        var now = NowMs();
        var seenFolderIds = new HashSet<string>(StringComparer.Ordinal);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _folders.RemoveAll(folder =>
        {
            folder.Id = string.IsNullOrWhiteSpace(folder.Id) ? Guid.NewGuid().ToString("N") : folder.Id;
            folder.Name = (folder.Name ?? string.Empty).Trim();
            folder.IconName = NormalizeIconName(folder.IconName, "folder.fill");
            folder.CreatedAtMs = NormalizeTimestamp(folder.CreatedAtMs, now);
            folder.UpdatedAtMs = NormalizeTimestamp(folder.UpdatedAtMs, folder.CreatedAtMs);
            folder.SortOrder = Math.Max(0, folder.SortOrder);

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
            bookmark.ShortTitle = (bookmark.ShortTitle ?? string.Empty).Trim();
            bookmark.IconName = NormalizeIconName(bookmark.IconName, "bookmark.fill");
            bookmark.IconLetter = (bookmark.IconLetter ?? string.Empty).Trim();
            bookmark.ColorHex = (bookmark.ColorHex ?? string.Empty).Trim();
            bookmark.Tags = (bookmark.Tags ?? new List<string>())
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .Select(tag => tag.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            bookmark.AddedAtMs = NormalizeTimestamp(bookmark.AddedAtMs, now);
            bookmark.UpdatedAtMs = NormalizeTimestamp(bookmark.UpdatedAtMs, bookmark.AddedAtMs);

            if (!string.IsNullOrEmpty(bookmark.FolderId) && !folderIds.Contains(bookmark.FolderId))
            {
                bookmark.FolderId = string.Empty;
            }

            if (bookmark.FavoriteRank < 0)
            {
                bookmark.FavoriteRank = 0;
            }

            if (bookmark.SortOrder < 0)
            {
                bookmark.SortOrder = 0;
            }

            return false;
        });
        if (_entries.Count > MaxEntries)
        {
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        }

        var seenTombstones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cutoff = now - TombstoneRetentionMs;
        _tombstones.RemoveAll(tombstone =>
        {
            tombstone.Id = (tombstone.Id ?? string.Empty).Trim();
            tombstone.Url = (tombstone.Url ?? string.Empty).Trim();
            tombstone.DeletedAtMs = NormalizeTimestamp(tombstone.DeletedAtMs, now);

            var key = tombstone.IsFolder ? "f:" + tombstone.Id : "u:" + tombstone.Url;
            return tombstone.DeletedAtMs < cutoff ||
                   (tombstone.Id.Length == 0 && tombstone.Url.Length == 0) ||
                   !seenTombstones.Add(key);
        });
        if (_tombstones.Count > 1000)
        {
            _tombstones.RemoveRange(1000, _tombstones.Count - 1000);
        }

        var favorites = _entries.Where(entry => entry.IsFavorite)
            .OrderBy(entry => entry.FavoriteRank)
            .ThenByDescending(entry => entry.AddedAtMs)
            .ToList();
        for (var index = 0; index < favorites.Count; index++)
        {
            favorites[index].FavoriteRank = index;
            if (index >= MaxFavorites)
            {
                favorites[index].IsFavorite = false;
                favorites[index].FavoriteRank = 0;
            }
            else
            {
                favorites[index].SortOrder = index;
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
                Dirty = IsDirty,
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
            Dirty = IsDirty,
        });
    }

    // ------------------------------------------------------------- sync import

    public void AddTombstone(BookmarkTombstone tombstone)
    {
        if (string.IsNullOrWhiteSpace(tombstone.Id) && string.IsNullOrWhiteSpace(tombstone.Url))
        {
            return;
        }

        tombstone.DeletedAtMs = NormalizeTimestamp(tombstone.DeletedAtMs, NowMs());

        _tombstones.RemoveAll(existing =>
            existing.IsFolder == tombstone.IsFolder &&
            (existing.Id.Equals(tombstone.Id, StringComparison.Ordinal) ||
             (!tombstone.IsFolder &&
              existing.Url.Equals(tombstone.Url, StringComparison.OrdinalIgnoreCase))));
        _tombstones.Add(tombstone);
    }

    /// <summary>
    /// Applies a remote deletion and records the marker so it propagates onward. A tombstone only
    /// wins against data that is not newer than it, otherwise a re-created bookmark would be
    /// deleted again by the stale marker.
    /// </summary>
    public bool ApplyTombstone(BookmarkTombstone tombstone)
    {
        var changed = false;
        if (tombstone.IsFolder)
        {
            var folder = FindFolder(tombstone.Id);
            if (folder is not null && tombstone.DeletedAtMs >= folder.UpdatedAtMs)
            {
                var now = NowMs();
                foreach (var bookmark in _entries.Where(entry => entry.FolderId == folder.Id))
                {
                    bookmark.FolderId = string.Empty;
                    bookmark.UpdatedAtMs = now;
                }

                _folders.Remove(folder);
                changed = true;
            }
        }
        else
        {
            var removed = _entries.RemoveAll(entry =>
                tombstone.DeletedAtMs >= entry.UpdatedAtMs &&
                (entry.Id.Equals(tombstone.Id, StringComparison.Ordinal) ||
                 (!string.IsNullOrEmpty(tombstone.Url) &&
                  entry.Url.Equals(tombstone.Url, StringComparison.OrdinalIgnoreCase))));
            changed = removed > 0;
        }

        AddTombstone(tombstone);
        if (changed)
        {
            MarkDirty();
        }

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
            MarkDirty();
            return remote;
        }

        if (remote.UpdatedAtMs > existing.UpdatedAtMs)
        {
            existing.Name = string.IsNullOrWhiteSpace(remote.Name) ? existing.Name : remote.Name.Trim();
            existing.IconName = NormalizeIconName(remote.IconName, existing.IconName);
            existing.IsPinnedToStartPage = remote.IsPinnedToStartPage;
            existing.SortOrder = Math.Max(0, remote.SortOrder);
            existing.UpdatedAtMs = remote.UpdatedAtMs;
            existing.CreatedAtMs = remote.CreatedAtMs > 0 ? remote.CreatedAtMs : existing.CreatedAtMs;
            MarkDirty();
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
            remote.UpdatedAtMs = NormalizeTimestamp(remote.UpdatedAtMs, NowMs());
            remote.AddedAtMs = NormalizeTimestamp(remote.AddedAtMs, remote.UpdatedAtMs);
            _entries.Insert(0, remote);
            MarkDirty();
            return remote;
        }

        if (remote.UpdatedAtMs > existing.UpdatedAtMs)
        {
            // Newest wins for the whole record: copying only some fields is what made a device
            // with an older view of the document resurrect stale titles/folder placement.
            existing.Url = remote.Url.Trim();
            existing.Title = string.IsNullOrWhiteSpace(remote.Title) ? existing.Url : remote.Title.Trim();
            existing.ShortTitle = (remote.ShortTitle ?? string.Empty).Trim();
            existing.FolderId = FindFolder(remote.FolderId) is null ? string.Empty : remote.FolderId;
            existing.IsRead = remote.IsRead;
            existing.Tags = (remote.Tags ?? new List<string>()).ToList();
            existing.IconName = NormalizeIconName(remote.IconName, existing.IconName);
            existing.IconLetter = string.IsNullOrWhiteSpace(remote.IconLetter)
                ? existing.IconLetter
                : remote.IconLetter.Trim();
            existing.ColorHex = (remote.ColorHex ?? string.Empty).Trim();
            existing.IsFavorite = remote.IsFavorite;
            existing.FavoriteRank = remote.IsFavorite ? Math.Max(0, remote.SortOrder) : 0;
            existing.SortOrder = Math.Max(0, remote.SortOrder);
            existing.AddedAtMs = remote.AddedAtMs > 0 ? remote.AddedAtMs : existing.AddedAtMs;
            existing.UpdatedAtMs = remote.UpdatedAtMs;
            MarkDirty();
        }

        return existing;
    }

    /// <summary>UTC milliseconds, with legacy second values promoted on the way in.</summary>
    public static long NormalizeTimestamp(long value, long fallbackMs) =>
        value <= 0 ? fallbackMs : value < MillisecondThreshold ? value * 1000 : value;

    public static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static string NormalizeIconName(string? value, string fallback)
    {
        var clean = (value ?? string.Empty).Trim();
        return clean.Length == 0 ? fallback : clean;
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
