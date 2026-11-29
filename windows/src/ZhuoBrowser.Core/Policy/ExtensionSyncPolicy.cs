using System.Text.Json;
using ZhuoBrowser.Core.Models;

namespace ZhuoBrowser.Core.Policy;

/// <summary>One extension record on the wire (see <c>core/spec/sync-models.ts</c>).</summary>
public sealed class ExtensionSyncRecord
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Version { get; set; } = "0";

    public ExtensionSourceKind Source { get; set; } = ExtensionSourceKind.Unpacked;

    public bool Enabled { get; set; } = true;

    public bool PinnedToToolbar { get; set; } = true;

    public bool AllowInPrivate { get; set; }

    public ExtensionHostAccess HostAccess { get; set; } = ExtensionHostAccess.AllSites;

    public List<string> AllowedHosts { get; set; } = new();

    public List<string> BlockedHosts { get; set; } = new();

    public string Fingerprint { get; set; } = string.Empty;

    public long InstalledAtMs { get; set; }

    public long UpdatedAtMs { get; set; }
}

public sealed class ExtensionSyncTombstone
{
    public string Id { get; set; } = string.Empty;

    public long DeletedAtMs { get; set; }
}

public sealed class ExtensionSyncPayload
{
    public List<ExtensionSyncRecord> Extensions { get; set; } = new();

    public List<ExtensionSyncTombstone> Tombstones { get; set; } = new();

    public long UpdatedAtMs { get; set; }
}

public sealed class ExtensionSyncApplyResult
{
    public bool Changed { get; init; }

    public int Applied { get; init; }

    public int Pending { get; init; }
}

/// <summary>
/// Cross-device extension preferences. Mirrors <c>mergeExtensionSync</c> in
/// <c>core/src/sync-policy.mjs</c> so macOS, Windows and the Worker agree on the payload and the
/// merge result; code and install folders never leave the device.
/// </summary>
public static class ExtensionSyncPolicy
{
    public const string ScopeName = "extensions";

    public const string SourceBuiltIn = "built_in";
    public const string SourceUnpacked = "unpacked";
    public const string SourcePackaged = "packaged";
    public const string SourceUserScript = "user_script";

    public const string HostAllSites = "on_all_sites";
    public const string HostSpecificSites = "on_specific_sites";
    public const string HostOnClick = "on_click";

    public static string WireSource(ExtensionSourceKind source) => source switch
    {
        ExtensionSourceKind.BuiltIn => SourceBuiltIn,
        ExtensionSourceKind.Packaged => SourcePackaged,
        ExtensionSourceKind.UserScript => SourceUserScript,
        _ => SourceUnpacked,
    };

    public static ExtensionSourceKind ParseSource(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        SourceBuiltIn => ExtensionSourceKind.BuiltIn,
        SourcePackaged => ExtensionSourceKind.Packaged,
        SourceUserScript => ExtensionSourceKind.UserScript,
        _ => ExtensionSourceKind.Unpacked,
    };

    public static string WireHostAccess(ExtensionHostAccess access) => access switch
    {
        ExtensionHostAccess.SpecificSites => HostSpecificSites,
        ExtensionHostAccess.OnClick => HostOnClick,
        _ => HostAllSites,
    };

    public static ExtensionHostAccess ParseHostAccess(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        HostSpecificSites => ExtensionHostAccess.SpecificSites,
        HostOnClick => ExtensionHostAccess.OnClick,
        _ => ExtensionHostAccess.AllSites,
    };

    /// <summary>Seconds in legacy payloads become milliseconds, like every other sync scope.</summary>
    public static long NormalizeTimestampMs(long raw, long fallback)
    {
        if (raw <= 0)
        {
            return fallback;
        }

        return raw < 10_000_000_000 ? raw * 1000 : raw;
    }

    public static ExtensionSyncRecord FromInstalled(InstalledExtension record) => new()
    {
        Id = record.Id,
        Name = record.Name,
        Version = record.Version,
        Source = record.Source,
        Enabled = record.Enabled,
        PinnedToToolbar = record.PinnedToToolbar,
        AllowInPrivate = record.AllowInPrivate,
        HostAccess = record.HostAccess,
        AllowedHosts = ExtensionPolicy.NormalizeHosts(record.AllowedHosts),
        BlockedHosts = ExtensionPolicy.NormalizeHosts(record.BlockedHosts),
        Fingerprint = string.IsNullOrWhiteSpace(record.Fingerprint)
            ? ExtensionPolicy.Fingerprint(record.Name, record.Version)
            : record.Fingerprint,
        InstalledAtMs = record.InstalledAtMs,
        UpdatedAtMs = record.UpdatedAtMs,
    };

    public static Dictionary<string, object?> BuildPayload(ExtensionStore store, long updatedAtMs)
    {
        // Pending records came from another device and cannot be installed here, but they must
        // travel back out: dropping them would erase the other device's install on the next push.
        var extensions = store.Entries
            .Where(record => !record.IsPending)
            .Concat(store.Pending.Where(record => record.IsPending))
            .Select(FromInstalled)
            .ToList();

        return EncodePayload(new ExtensionSyncPayload
        {
            Extensions = extensions,
            Tombstones = store.Tombstones
                .Select(item => new ExtensionSyncTombstone { Id = item.Id, DeletedAtMs = item.DeletedAtMs })
                .ToList(),
            UpdatedAtMs = updatedAtMs,
        });
    }

    /// <summary>Encodes a typed payload into the wire dictionary shape shared by all clients.</summary>
    public static Dictionary<string, object?> EncodePayload(ExtensionSyncPayload payload)
    {
        var extensions = payload.Extensions
            .Select(record => new Dictionary<string, object?>
            {
                ["id"] = record.Id,
                ["name"] = record.Name,
                ["version"] = record.Version,
                ["source"] = WireSource(record.Source),
                ["enabled"] = record.Enabled,
                ["pinnedToToolbar"] = record.PinnedToToolbar,
                ["allowInPrivate"] = record.AllowInPrivate,
                ["hostAccess"] = WireHostAccess(record.HostAccess),
                ["allowedHosts"] = record.AllowedHosts.ToArray(),
                ["blockedHosts"] = record.BlockedHosts.ToArray(),
                ["fingerprint"] = record.Fingerprint,
                ["installedAt"] = record.InstalledAtMs,
                ["updatedAt"] = record.UpdatedAtMs,
            })
            .ToList();

        var tombstones = payload.Tombstones
            .Select(item => new Dictionary<string, object?>
            {
                ["id"] = item.Id,
                ["deletedAt"] = item.DeletedAtMs,
            })
            .ToList();

        return new Dictionary<string, object?>
        {
            ["extensions"] = extensions,
            ["tombstones"] = tombstones,
            ["updatedAt"] = payload.UpdatedAtMs,
        };
    }

    public static ExtensionSyncPayload Parse(string? json, long nowMs)
    {
        var payload = new ExtensionSyncPayload { UpdatedAtMs = NormalizeTimestampMs(0, 0) };
        if (string.IsNullOrWhiteSpace(json))
        {
            return payload;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return payload;
            }

            payload.UpdatedAtMs = ReadLong(root, "updatedAt", 0);

            if (root.TryGetProperty("extensions", out var extensions) &&
                extensions.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in extensions.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var record = NormalizeRecord(element, nowMs);
                    if (record is not null)
                    {
                        payload.Extensions.Add(record);
                    }
                }
            }

            if (root.TryGetProperty("tombstones", out var tombstones) &&
                tombstones.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in tombstones.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var id = ReadString(element, "id");
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }

                    payload.Tombstones.Add(new ExtensionSyncTombstone
                    {
                        Id = id,
                        DeletedAtMs = NormalizeTimestampMs(ReadLong(element, "deletedAt", nowMs), nowMs),
                    });
                }
            }

            return payload;
        }
        catch (JsonException)
        {
            return payload;
        }
    }

    public static ExtensionSyncPayload Merge(
        ExtensionSyncPayload local,
        ExtensionSyncPayload remote,
        long nowMs)
    {
        var tombstoneMap = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var tombstone in local.Tombstones.Concat(remote.Tombstones))
        {
            if (tombstoneMap.TryGetValue(tombstone.Id, out var existing))
            {
                tombstoneMap[tombstone.Id] = Math.Max(existing, tombstone.DeletedAtMs);
            }
            else
            {
                tombstoneMap[tombstone.Id] = tombstone.DeletedAtMs;
            }
        }

        var cutoff = nowMs - ExtensionPolicy.TombstoneRetentionMs;
        var tombstones = tombstoneMap
            .Where(pair => pair.Value >= cutoff)
            .Select(pair => new ExtensionSyncTombstone { Id = pair.Key, DeletedAtMs = pair.Value })
            .OrderBy(item => item.Id, StringComparer.Ordinal)
            .ToList();

        var byId = new Dictionary<string, ExtensionSyncRecord>(StringComparer.Ordinal);
        foreach (var record in local.Extensions.Concat(remote.Extensions))
        {
            if (record.Id.Length == 0)
            {
                continue;
            }

            if (!byId.TryGetValue(record.Id, out var existing) || record.UpdatedAtMs > existing.UpdatedAtMs)
            {
                byId[record.Id] = record;
            }
        }

        var live = byId.Values
            .Where(record =>
                !tombstoneMap.TryGetValue(record.Id, out var deletedAt) || deletedAt < record.UpdatedAtMs)
            .ToList();

        var byFingerprint = new Dictionary<string, ExtensionSyncRecord>(StringComparer.Ordinal);
        foreach (var record in live)
        {
            var key = string.IsNullOrWhiteSpace(record.Fingerprint) ? record.Id : record.Fingerprint;
            if (!byFingerprint.TryGetValue(key, out var existing))
            {
                byFingerprint[key] = record;
                continue;
            }

            ExtensionSyncRecord winner;
            if (record.UpdatedAtMs != existing.UpdatedAtMs)
            {
                winner = record.UpdatedAtMs > existing.UpdatedAtMs ? record : existing;
            }
            else
            {
                winner = string.CompareOrdinal(record.Id, existing.Id) < 0 ? record : existing;
            }

            byFingerprint[key] = winner;
        }

        var extensions = byFingerprint.Values
            .OrderBy(record => record.InstalledAtMs)
            .ThenBy(record => record.Id, StringComparer.Ordinal)
            .ToList();

        var liveIds = new HashSet<string>(extensions.Select(record => record.Id), StringComparer.Ordinal);
        var updatedAt = new[] { local.UpdatedAtMs, remote.UpdatedAtMs, nowMs }
            .Concat(extensions.Select(record => record.UpdatedAtMs))
            .Concat(tombstones.Select(item => item.DeletedAtMs))
            .Max();

        return new ExtensionSyncPayload
        {
            Extensions = extensions,
            Tombstones = tombstones.Where(item => !liveIds.Contains(item.Id)).ToList(),
            UpdatedAtMs = updatedAt,
        };
    }

    /// <summary>
    /// Applies a merged payload: installed extensions adopt the synced choices, unknown ones become
    /// pending records the manager can show. Local installs are never deleted by a remote change.
    /// </summary>
    public static ExtensionSyncApplyResult Apply(
        ExtensionStore store,
        ExtensionSyncPayload payload,
        long nowMs)
    {
        var changed = false;
        var applied = 0;
        var pending = new List<InstalledExtension>();

        foreach (var record in payload.Extensions)
        {
            var local = store.FindById(record.Id) ?? store.FindByFingerprint(record.Fingerprint);
            if (local is null)
            {
                pending.Add(ToPending(record, nowMs));
                continue;
            }

            if (record.UpdatedAtMs <= local.UpdatedAtMs)
            {
                continue;
            }

            local.Enabled = record.Enabled;
            local.PinnedToToolbar = record.PinnedToToolbar;
            local.AllowInPrivate = record.AllowInPrivate;
            local.HostAccess = record.HostAccess;
            local.AllowedHosts = record.AllowedHosts.ToList();
            local.BlockedHosts = record.BlockedHosts.ToList();
            local.UpdatedAtMs = record.UpdatedAtMs;
            applied++;
            changed = true;
        }

        var before = string.Join(
            "|",
            store.Pending.Select(item => item.Id + ":" + item.UpdatedAtMs).OrderBy(value => value, StringComparer.Ordinal));
        store.ReplacePending(pending);
        var after = string.Join(
            "|",
            store.Pending.Select(item => item.Id + ":" + item.UpdatedAtMs).OrderBy(value => value, StringComparer.Ordinal));
        changed |= !before.Equals(after, StringComparison.Ordinal);

        var beforeTombstones = string.Join(
            "|",
            store.Tombstones
                .Select(item => item.Id + ":" + item.DeletedAtMs)
                .OrderBy(value => value, StringComparer.Ordinal));
        store.ReplaceTombstones(payload.Tombstones, nowMs);
        var afterTombstones = string.Join(
            "|",
            store.Tombstones
                .Select(item => item.Id + ":" + item.DeletedAtMs)
                .OrderBy(value => value, StringComparer.Ordinal));
        changed |= !beforeTombstones.Equals(afterTombstones, StringComparison.Ordinal);

        return new ExtensionSyncApplyResult
        {
            Changed = changed,
            Applied = applied,
            Pending = store.Pending.Count,
        };
    }

    private static InstalledExtension ToPending(ExtensionSyncRecord record, long nowMs) => new()
    {
        Id = record.Id,
        Name = record.Name,
        Version = record.Version,
        Source = record.Source,
        Enabled = record.Enabled,
        PinnedToToolbar = record.PinnedToToolbar,
        AllowInPrivate = record.AllowInPrivate,
        HostAccess = record.HostAccess,
        AllowedHosts = record.AllowedHosts.ToList(),
        BlockedHosts = record.BlockedHosts.ToList(),
        Fingerprint = string.IsNullOrWhiteSpace(record.Fingerprint)
            ? ExtensionPolicy.Fingerprint(record.Name, record.Version)
            : record.Fingerprint,
        InstalledAtMs = record.InstalledAtMs > 0 ? record.InstalledAtMs : nowMs,
        UpdatedAtMs = record.UpdatedAtMs > 0 ? record.UpdatedAtMs : nowMs,
        IsPending = true,
    };

    private static ExtensionSyncRecord? NormalizeRecord(JsonElement element, long nowMs)
    {
        var id = (ReadString(element, "id") ?? string.Empty).Trim();
        if (id.Length == 0)
        {
            return null;
        }

        var name = (ReadString(element, "name") ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            name = id;
        }

        var version = (ReadString(element, "version") ?? string.Empty).Trim();
        if (version.Length == 0)
        {
            version = "0";
        }

        var installedAt = NormalizeTimestampMs(ReadLong(element, "installedAt", nowMs), nowMs);
        var updatedAt = NormalizeTimestampMs(ReadLong(element, "updatedAt", installedAt), installedAt);
        var fingerprint = (ReadString(element, "fingerprint") ?? string.Empty).Trim();
        if (fingerprint.Length == 0)
        {
            fingerprint = ExtensionPolicy.Fingerprint(name, version);
        }

        return new ExtensionSyncRecord
        {
            Id = id,
            Name = name,
            Version = version,
            Source = ParseSource(ReadString(element, "source")),
            Enabled = ReadBool(element, "enabled") ?? true,
            PinnedToToolbar = ReadBool(element, "pinnedToToolbar") ?? true,
            AllowInPrivate = ReadBool(element, "allowInPrivate") ?? false,
            HostAccess = ParseHostAccess(ReadString(element, "hostAccess")),
            AllowedHosts = ExtensionPolicy.NormalizeHosts(ReadStringArray(element, "allowedHosts")),
            BlockedHosts = ExtensionPolicy.NormalizeHosts(ReadStringArray(element, "blockedHosts")),
            Fingerprint = fingerprint,
            InstalledAtMs = installedAt,
            UpdatedAtMs = updatedAt,
        };
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long ReadLong(JsonElement element, string name, long fallback)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out var parsed))
        {
            return parsed;
        }

        return fallback;
    }

    private static bool? ReadBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) &&
        value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static IEnumerable<string> ReadStringArray(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return Enumerable.Empty<string>();
        }

        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString() ?? string.Empty);
    }
}
