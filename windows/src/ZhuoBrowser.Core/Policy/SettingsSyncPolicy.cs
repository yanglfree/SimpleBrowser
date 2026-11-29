using System.Text.Json;
using System.Text.Json.Nodes;
using ZhuoBrowser.Core.Models;

namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Cross-client settings sync payload. Field names match the macOS/Harmony sync scope so a Windows
/// client round-trips the same settings document.
/// <para>
/// A push replaces the whole scope document on the server, so every key this shell does not model
/// (Safe Browsing level, DoH provider, web dark mode, …) is carried over from the last pulled
/// document. Device-local fields (memory budget, profiles, wallpaper) are deliberately not synced.
/// </para>
/// </summary>
public static class SettingsSyncPolicy
{
    /// <summary>Keys this shell writes; anything else in the document is preserved verbatim.</summary>
    private static readonly HashSet<string> OwnedKeys = new(StringComparer.Ordinal)
    {
        "adBlockEnabled",
        "blockAds",
        "cosmeticCleanupEnabled",
        "blockTrackers",
        "adBlockAllowlistedHosts",
        "quickSitesEnabled",
        "searchEngine",
        "searchSuggestionsEnabled",
        "appearance",
        "readerFontSize",
        "readerLineHeight",
        "readerPaper",
        "alwaysUseSecureConnections",
        "updatedAt",
    };

    public static Dictionary<string, object?> BuildPayload(
        BrowserSettings settings,
        long updatedAtMs,
        string? basePayloadJson = null)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal);

        // 1. Keep every field owned by another client (or a future one) exactly as pulled.
        if (ParseDocument(basePayloadJson) is { } document)
        {
            foreach (var pair in document)
            {
                if (!OwnedKeys.Contains(pair.Key))
                {
                    payload[pair.Key] = ToPlainObject(pair.Value);
                }
            }
        }

        // 2. Overlay the values this shell owns. Both spellings are written because macOS reads
        //    the legacy names and Harmony reads the canonical ones.
        payload["adBlockEnabled"] = settings.AdsBlockEnabled;
        payload["blockAds"] = settings.AdsBlockEnabled;
        payload["cosmeticCleanupEnabled"] = settings.CosmeticCleanupEnabled;
        payload["blockTrackers"] = settings.CosmeticCleanupEnabled;
        payload["adBlockAllowlistedHosts"] = settings.BlockAllowHosts.ToArray();
        payload["quickSitesEnabled"] = settings.ShowQuickSites;
        payload["searchEngine"] = settings.Engine.ToString();
        payload["searchSuggestionsEnabled"] = settings.AddressSuggestionsEnabled;
        payload["appearance"] = ToWireAppearance(settings.Theme);
        payload["readerFontSize"] = settings.Reader.FontSize;
        payload["readerLineHeight"] = WireLineHeight(settings.Reader.LineHeightIndex);
        payload["readerPaper"] = (int)settings.Reader.Paper;
        payload["alwaysUseSecureConnections"] = settings.AlwaysUseSecureConnections;
        payload["updatedAt"] = updatedAtMs;
        return payload;
    }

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
            if ((ReadBool(root, "adBlockEnabled") ?? ReadBool(root, "blockAds")) is { } adBlockValue)
            {
                settings.AdsBlockEnabled = adBlockValue;
                changed = true;
            }

            if ((ReadBool(root, "cosmeticCleanupEnabled") ?? ReadBool(root, "blockTrackers")) is { } cosmeticValue)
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

            if (ReadBool(root, "searchSuggestionsEnabled") is { } suggestions)
            {
                settings.AddressSuggestionsEnabled = suggestions;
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

            // appearance: 0 = system, 1 = light, 2 = dark (shared wire order).
            if (ReadInt(root, "appearance") is { } appearance)
            {
                settings.Theme = FromWireAppearance(appearance);
                changed = true;
            }

            if (ReadInt(root, "readerFontSize") is { } fontSize)
            {
                settings.Reader.FontSize = (int)Math.Clamp(fontSize, ReaderSettings.FontMin, ReaderSettings.FontMax);
                changed = true;
            }

            if (ReadInt(root, "readerLineHeight") is { } lineHeight)
            {
                settings.Reader.LineHeightIndex = LineHeightIndex(lineHeight);
                changed = true;
            }

            if (ReadInt(root, "readerPaper") is { } paper && Enum.IsDefined(typeof(ReaderPaper), (int)paper))
            {
                settings.Reader.Paper = (ReaderPaper)paper;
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

    /// <summary>Windows stores Light/Dark/System in a different order than the shared protocol.</summary>
    public static int ToWireAppearance(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => 1,
        ThemeMode.Dark => 2,
        _ => 0,
    };

    public static ThemeMode FromWireAppearance(long value) => value switch
    {
        1 => ThemeMode.Light,
        2 => ThemeMode.Dark,
        _ => ThemeMode.System,
    };

    public static int WireLineHeight(int index) =>
        ReaderSettings.LineHeights[Math.Clamp(index, 0, ReaderSettings.LineHeights.Length - 1)];

    /// <summary>Maps the shared hundredths value (170/205/240) onto the nearest reader step.</summary>
    public static int LineHeightIndex(long wireValue)
    {
        var best = 0;
        var bestDistance = long.MaxValue;
        for (var index = 0; index < ReaderSettings.LineHeights.Length; index++)
        {
            var distance = Math.Abs(ReaderSettings.LineHeights[index] - wireValue);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = index;
            }
        }

        return best;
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

    /// <summary>
    /// Nested <see cref="JsonNode"/>s are unwrapped into plain objects so the push payload is one
    /// ordinary object graph (and stays easy to assert on in tests).
    /// </summary>
    private static object? ToPlainObject(JsonNode? node) => node switch
    {
        null => null,
        JsonObject map => map.ToDictionary(pair => pair.Key, pair => ToPlainObject(pair.Value)),
        JsonArray list => list.Select(ToPlainObject).ToList(),
        JsonValue scalar => scalar.GetValueKind() switch
        {
            JsonValueKind.String => scalar.GetValue<string>(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => WholeOrDouble(scalar),
            _ => null,
        },
        _ => null,
    };

    /// <summary>Integral JSON numbers stay integers so a round-tripped payload is byte-identical.</summary>
    private static object WholeOrDouble(JsonValue scalar)
    {
        var number = scalar.GetValue<double>();
        if (Math.Floor(number) == number && Math.Abs(number) < 9e15)
        {
            return (long)number;
        }

        return number;
    }

    private static JsonObject? ParseDocument(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(payloadJson) as JsonObject;
        }
        catch (JsonException)
        {
            // A corrupt cached document must not stop the push; it only loses unknown keys once.
            return null;
        }
    }

    private static bool? ReadBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) &&
        value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static long? ReadInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }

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
