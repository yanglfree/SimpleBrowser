using System.Text.Json;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Bookmark-scope sync document compatible with the macOS/Harmony v3 payload: folders, items and
/// tombstones. The merge is union-by-URL/ID with newest-wins timestamps, so local additions and
/// remote additions both survive and a deletion propagates through the tombstone list.
/// </summary>
public static class BookmarkSyncPolicy
{
    public static Dictionary<string, object?> BuildPayload(BookmarkStore store)
    {
        var folderOrder = store.Folders
            .Select((folder, index) => new { folder, index })
            .ToDictionary(item => item.folder.Id, item => item.index, StringComparer.Ordinal);

        return new Dictionary<string, object?>
        {
            ["version"] = 3,
            ["folders"] = store.Folders.Select(folder => (object)new Dictionary<string, object?>
            {
                ["id"] = folder.Id,
                ["name"] = folder.Name,
                ["iconName"] = "folder.fill",
                ["createdAt"] = folder.CreatedAtUnix * 1000,
                ["updatedAt"] = Math.Max(folder.CreatedAtUnix, folder.UpdatedAtUnix) * 1000,
                ["sortOrder"] = folderOrder.TryGetValue(folder.Id, out var order) ? order : 0,
                ["isPinnedToStartPage"] = true,
            }).ToList(),
            ["items"] = store.Entries.Select(bookmark => (object)new Dictionary<string, object?>
            {
                ["id"] = bookmark.Id,
                ["title"] = bookmark.Title,
                ["url"] = bookmark.Url,
                ["folderId"] = string.IsNullOrEmpty(bookmark.FolderId) ? null : bookmark.FolderId,
                ["createdAt"] = bookmark.AddedAtUnix * 1000,
                ["updatedAt"] = Math.Max(bookmark.AddedAtUnix, bookmark.UpdatedAtUnix) * 1000,
                ["isRead"] = true,
                ["tags"] = Array.Empty<string>(),
                ["isPinnedToStartPage"] = bookmark.IsFavorite,
                ["iconName"] = "bookmark.fill",
                ["iconLetter"] = Initial(bookmark.Title, bookmark.Url),
                ["colorHex"] = string.Empty,
                ["sortOrder"] = bookmark.FavoriteRank,
            }).ToList(),
            ["tombstones"] = store.Tombstones.Select(tombstone => (object)new Dictionary<string, object?>
            {
                ["id"] = tombstone.Id,
                ["url"] = string.IsNullOrEmpty(tombstone.Url) ? null : tombstone.Url,
                ["isFolder"] = tombstone.IsFolder,
                ["deletedAt"] = tombstone.DeletedAtUnix * 1000,
            }).ToList(),
        };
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
                        DeletedAtUnix = Seconds(Long(item, "deletedAt")),
                    };
                    if (tombstone.Id.Length == 0 && tombstone.Url.Length == 0)
                    {
                        continue;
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

                    var folder = new BookmarkFolder
                    {
                        Id = id,
                        Name = name,
                        CreatedAtUnix = Seconds(Long(item, "createdAt")),
                        UpdatedAtUnix = Seconds(Long(item, "updatedAt")),
                    };
                    var before = store.Folders.Count;
                    var imported = store.ImportFolder(folder);
                    changed |= before != store.Folders.Count ||
                               imported.UpdatedAtUnix == folder.UpdatedAtUnix &&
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
                        FolderId = folderId,
                        AddedAtUnix = Seconds(Long(item, "createdAt")),
                        UpdatedAtUnix = Seconds(Long(item, "updatedAt")),
                        IsFavorite = Bool(item, "isPinnedToStartPage"),
                        FavoriteRank = (int)Long(item, "sortOrder"),
                    };
                    var before = store.Entries.Count;
                    var imported = store.ImportBookmark(bookmark);
                    changed |= before != store.Entries.Count ||
                               imported.UpdatedAtUnix == bookmark.UpdatedAtUnix &&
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

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False &&
        value.GetBoolean();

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

    /// <summary>Timestamps are milliseconds in the v3 payload; tolerate legacy seconds.</summary>
    private static long Seconds(long value) =>
        value <= 0 ? 0 : value < 10_000_000_000 ? value : value / 1000;
}
