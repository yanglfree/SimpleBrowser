using System.Text.Json;
using ZhuoBrowser.Core.Models;

namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Cross-client settings sync payload. Field names match the macOS/Harmony sync scope so a Windows
/// client can round-trip the same settings document: booleans plus the search-engine name.
/// Device-local fields (memory budget, profiles, wallpaper) are deliberately not synced.
/// </summary>
public static class SettingsSyncPolicy
{
    public static Dictionary<string, object?> BuildPayload(BrowserSettings settings, long updatedAtMs) => new()
    {
        ["adBlockEnabled"] = settings.AdsBlockEnabled,
        ["blockAds"] = settings.AdsBlockEnabled,
        ["cosmeticCleanupEnabled"] = settings.CosmeticCleanupEnabled,
        ["blockTrackers"] = settings.CosmeticCleanupEnabled,
        ["adBlockAllowlistedHosts"] = settings.BlockAllowHosts.ToArray(),
        ["quickSitesEnabled"] = settings.ShowQuickSites,
        ["searchEngine"] = settings.Engine.ToString(),
        ["alwaysUseSecureConnections"] = settings.AlwaysUseSecureConnections,
        ["updatedAt"] = updatedAtMs,
    };

    /// <summary>Returns the remote timestamp and whether anything changed. Older payloads are ignored.</summary>
    public static (bool Changed, long UpdatedAtMs) ApplyRemote(BrowserSettings settings, string payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return (false, 0);
        }

        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (false, 0);
            }

            var updatedAt = ReadTimestamp(root);
            if (updatedAt > 0 && updatedAt <= settings.UpdatedAtMs)
            {
                return (false, updatedAt);
            }

            var changed = false;
            var adBlock = ReadBool(root, "adBlockEnabled") ?? ReadBool(root, "blockAds");
            if (adBlock is { } adBlockValue)
            {
                settings.AdsBlockEnabled = adBlockValue;
                changed = true;
            }

            var cosmetic = ReadBool(root, "cosmeticCleanupEnabled") ?? ReadBool(root, "blockTrackers");
            if (cosmetic is { } cosmeticValue)
            {
                settings.CosmeticCleanupEnabled = cosmeticValue;
                changed = true;
            }

            if (root.TryGetProperty("adBlockAllowlistedHosts", out var hosts) &&
                hosts.ValueKind == JsonValueKind.Array)
            {
                var values = hosts.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => (item.GetString() ?? string.Empty).Trim().ToLowerInvariant())
                    .Where(host => host.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                settings.BlockAllowHosts = values;
                changed = true;
            }

            if (ReadBool(root, "quickSitesEnabled") is { } quickSites)
            {
                settings.ShowQuickSites = quickSites;
                changed = true;
            }

            if (ReadEngine(root) is { } engine)
            {
                settings.Engine = engine;
                changed = true;
            }

            if (ReadBool(root, "alwaysUseSecureConnections") is { } secure)
            {
                settings.AlwaysUseSecureConnections = secure;
                changed = true;
            }

            if (updatedAt > 0)
            {
                settings.UpdatedAtMs = updatedAt;
            }

            return (changed, updatedAt);
        }
        catch (JsonException)
        {
            return (false, 0);
        }
    }

    public static long ReadTimestamp(JsonElement root)
    {
        if (!root.TryGetProperty("updatedAt", out var value))
        {
            return 0;
        }

        long raw = value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), out var parsed) => parsed,
            _ => 0,
        };

        // Harmony/macOS send seconds in some legacy paths and milliseconds in others.
        return raw > 0 && raw < 10_000_000_000 ? raw * 1000 : raw;
    }

    private static bool? ReadBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) &&
        value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static SearchEngine? ReadEngine(JsonElement root)
    {
        if (!root.TryGetProperty("searchEngine", out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var numeric))
        {
            return UrlPolicy.EngineFromRaw(numeric);
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var raw = (value.GetString() ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            return null;
        }

        return raw.ToLowerInvariant() switch
        {
            "baidu" or "百度" => SearchEngine.Baidu,
            "google" => SearchEngine.Google,
            "duckduckgo" or "duck duck go" => SearchEngine.DuckDuckGo,
            "bing" => SearchEngine.Bing,
            _ => null,
        };
    }
}
