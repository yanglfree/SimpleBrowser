using System.Text.Json;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Bookmark-scope sync document compatible with the macOS/Harmony v3 payload: folders, items and
/// tombstones. The merge mirrors <c>core/src/sync-policy.mjs</c> — union by URL/ID, newest-wins
/// timestamps, tombstones that only win against data they are not older than — so a Windows edit
/// can never rewrite the shared document into a lossy shape.
/// </summary>
public static class BookmarkSyncPolicy
{
    /// <summary>Wire version understood by every client.</summary>
    public const int PayloadVersion = 3;

    public static Dictionary<string, object?> BuildPayload(BookmarkStore store, long? nowMs = null)
    {
        var folderOrder = store.Folders
            .Select((folder, index) => new { folder, index })
            .ToDictionary(item => item.folder.Id, item => item.index, StringComparer.Ordinal);

        return new Dictionary<string, object?>
        {
            ["version"] = PayloadVersion,
            ["folders"] = store.Folders.Select(folder => (object)new Dictionary<string, object?>
            {
                ["id"] = folder.Id,
                ["name"] = folder.Name,
                ["iconName"] = IconOrFallback(folder.IconName, "folder.fill"),
                ["createdAt"] = Positive(folder.CreatedAtMs),
                ["updatedAt"] = Math.Max(Positive(folder.CreatedAtMs), Positive(folder.UpdatedAtMs)),
                ["sortOrder"] = folder.SortOrder >= 0
                    ? folder.SortOrder
                    : folderOrder.TryGetValue(folder.Id, out var order) ? order : 0,
                ["isPinnedToStartPage"] = folder.IsPinnedToStartPage,
            }).ToList(),
            ["items"] = store.Entries.Select(bookmark => (object)BuildItem(bookmark)).ToList(),
            ["tombstones"] = store.Tombstones.Select(tombstone => (object)new Dictionary<string, object?>
            {
                ["id"] = tombstone.Id,
                ["url"] = string.IsNullOrEmpty(tombstone.Url) ? null : tombstone.Url,
                ["isFolder"] = tombstone.IsFolder,
                ["deletedAt"] = Math.Max(0, tombstone.DeletedAtMs),
            }).ToList(),
            ["updatedAt"] = nowMs ?? BookmarkStore.NowMs(),
        };
    }

    private static Dictionary<string, object?> BuildItem(Bookmark bookmark)
    {
        var item = new Dictionary<string, object?>
        {
            ["id"] = bookmark.Id,
            ["title"] = bookmark.Title,
            ["url"] = bookmark.Url,
            ["folderId"] = string.IsNullOrEmpty(bookmark.FolderId) ? null : bookmark.FolderId,
            ["createdAt"] = Positive(bookmark.AddedAtMs),
            ["updatedAt"] = Math.Max(Positive(bookmark.AddedAtMs), Positive(bookmark.UpdatedAtMs)),
            ["isRead"] = bookmark.IsRead,
            ["tags"] = (bookmark.Tags ?? new List<string>()).ToArray(),
            ["isPinnedToStartPage"] = bookmark.IsFavorite,
            ["iconName"] = IconOrFallback(bookmark.IconName, "bookmark.fill"),
            ["iconLetter"] = string.IsNullOrWhiteSpace(bookmark.IconLetter)
                ? Initial(bookmark.Title, bookmark.Url)
                : bookmark.IconLetter,
            ["colorHex"] = bookmark.ColorHex ?? string.Empty,
            ["sortOrder"] = bookmark.SortOrder >= 0
                ? bookmark.SortOrder
                : bookmark.IsFavorite ? bookmark.FavoriteRank : 0,
        };

        var shortTitle = (bookmark.ShortTitle ?? string.Empty).Trim();
        if (shortTitle.Length > 0)
        {
            item["shortTitle"] = shortTitle;
        }

        return item;
    }

    /// <summary>Merges a remote payload into the local store and returns whether anything changed.</summary>
    public static bool MergeRemote(BookmarkStore store, string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var changed = false;
            var now = BookmarkStore.NowMs();
            var cutoff = now - BookmarkStore.TombstoneRetentionMs;

            // Tombstones are collected before anything is imported so an item that was re-created
            // after the deletion is not silently dropped by the stale marker.
            var deletedFolderAt = new Dictionary<string, long>(StringComparer.Ordinal);
            var deletedItemByIdAt = new Dictionary<string, long>(StringComparer.Ordinal);
            var deletedItemByUrlAt = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            if (root.TryGetProperty("tombstones", out var tombstones) &&
                tombstones.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in tombstones.EnumerateArray())
                {
                    var tombstone = new BookmarkTombstone
                    {
                        Id = String(item, "id"),
                        Url = String(item, "url"),
                        IsFolder = Bool(item, "isFolder"),
                        DeletedAtMs = Timestamp(item, "deletedAt", now),
                    };
                    if (tombstone.Id.Length == 0 && tombstone.Url.Length == 0)
                    {
                        continue;
                    }

                    if (tombstone.DeletedAtMs < cutoff)
                    {
                        continue;
                    }

                    if (tombstone.IsFolder)
                    {
                        deletedFolderAt[tombstone.Id] =
                            Math.Max(deletedFolderAt.GetValueOrDefault(tombstone.Id, 0), tombstone.DeletedAtMs);
                    }
                    else
                    {
                        deletedItemByIdAt[tombstone.Id] =
                            Math.Max(deletedItemByIdAt.GetValueOrDefault(tombstone.Id, 0), tombstone.DeletedAtMs);
                        if (tombstone.Url.Length > 0)
                        {
                            deletedItemByUrlAt[tombstone.Url] =
                                Math.Max(deletedItemByUrlAt.GetValueOrDefault(tombstone.Url, 0), tombstone.DeletedAtMs);
                        }
                    }

                    changed |= store.ApplyTombstone(tombstone);
                }
            }

            if (root.TryGetProperty("folders", out var folders) &&
                folders.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in folders.EnumerateArray())
                {
                    var id = String(item, "id");
                    var name = String(item, "name").Trim();
                    if (id.Length == 0 || name.Length == 0)
                    {
                        continue;
                    }

                    var updatedAt = Timestamp(item, "updatedAt", now);
                    if (deletedFolderAt.TryGetValue(id, out var deletedAt) && deletedAt >= updatedAt)
                    {
                        continue;
                    }

                    var folder = new BookmarkFolder
                    {
                        Id = id,
                        Name = name,
                        IconName = IconOrFallback(String(item, "iconName"), "folder.fill"),
                        IsPinnedToStartPage = OptionalBool(item, "isPinnedToStartPage") ?? true,
                        SortOrder = (int)Math.Clamp(Long(item, "sortOrder"), 0, int.MaxValue),
                        CreatedAtMs = Timestamp(item, "createdAt", updatedAt),
                        UpdatedAtMs = updatedAt,
                    };
                    var before = store.Folders.Count;
                    var imported = store.ImportFolder(folder);
                    changed |= before != store.Folders.Count ||
                               imported.UpdatedAtMs == folder.UpdatedAtMs &&
                               imported.Name.Equals(folder.Name, StringComparison.Ordinal);
                }
            }

            var itemsElement = root.TryGetProperty("items", out var items)
                ? items
                : root.TryGetProperty("entries", out var entries)
                    ? entries
                    : root.TryGetProperty("bookmarks", out var bookmarks)
                        ? bookmarks
                        : default;
            if (itemsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in itemsElement.EnumerateArray())
                {
                    var url = String(item, "url").Trim();
                    if (url.Length == 0)
                    {
                        continue;
                    }

                    var id = String(item, "id");
                    var updatedAt = Timestamp(item, "updatedAt", now);
                    if (deletedItemByIdAt.TryGetValue(id, out var deletedById) && deletedById >= updatedAt)
                    {
                        continue;
                    }

                    if (deletedItemByUrlAt.TryGetValue(url, out var deletedByUrl) && deletedByUrl >= updatedAt)
                    {
                        continue;
                    }

                    var folderId = String(item, "folderId");
                    if (folderId.Length == 0)
                    {
                        folderId = String(item, "folderID");
                    }

                    var bookmark = new Bookmark
                    {
                        Id = id.Length == 0 ? Guid.NewGuid().ToString("N") : id,
                        Url = url,
                        Title = String(item, "title"),
                        ShortTitle = String(item, "shortTitle"),
                        FolderId = folderId,
                        AddedAtMs = Timestamp(item, "createdAt", updatedAt),
                        UpdatedAtMs = updatedAt,
                        IsRead = OptionalBool(item, "isRead") ?? true,
                        Tags = Strings(item, "tags"),
                        IsFavorite = Bool(item, "isPinnedToStartPage"),
                        FavoriteRank = (int)Math.Clamp(Long(item, "sortOrder"), 0, int.MaxValue),
                        SortOrder = (int)Math.Clamp(Long(item, "sortOrder"), 0, int.MaxValue),
                        IconName = String(item, "iconName"),
                        IconLetter = String(item, "iconLetter"),
                        ColorHex = String(item, "colorHex"),
                    };
                    var before = store.Entries.Count;
                    var imported = store.ImportBookmark(bookmark);
                    changed |= before != store.Entries.Count ||
                               imported.UpdatedAtMs == bookmark.UpdatedAtMs &&
                               imported.Title.Equals(bookmark.Title, StringComparison.Ordinal);
                }
            }

            return changed;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static long Positive(long value) => Math.Max(0, value);

    private static string IconOrFallback(string? value, string fallback)
    {
        var clean = (value ?? string.Empty).Trim();
        return clean.Length == 0 ? fallback : clean;
    }

    private static string Initial(string? title, string? url)
    {
        var source = string.IsNullOrWhiteSpace(title) ? url ?? string.Empty : title;
        foreach (var ch in source)
        {
            if (!char.IsWhiteSpace(ch) && ch is not ('.' or '/' or ':' or '-'))
            {
                return char.ToUpperInvariant(ch).ToString();
            }
        }

        return "?";
    }

    private static string String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool Bool(JsonElement element, string name) => OptionalBool(element, name) ?? false;

    private static bool? OptionalBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static List<string> Strings(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return new List<string>();
        }

        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => (item.GetString() ?? string.Empty).Trim())
            .Where(item => item.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static long Long(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), out var parsed) => parsed,
            _ => 0,
        };
    }

    /// <summary>
    /// Timestamps on the wire are UTC milliseconds; older payloads still carry seconds. Both are
    /// promoted to milliseconds here so comparisons and the next push keep full precision.
    /// </summary>
    private static long Timestamp(JsonElement element, string name, long fallbackMs) =>
        BookmarkStore.NormalizeTimestamp(Long(element, name), fallbackMs);
}
