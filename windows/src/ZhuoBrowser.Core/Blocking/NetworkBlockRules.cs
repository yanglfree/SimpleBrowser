using System.Text.Json;

namespace ZhuoBrowser.Core.Blocking;

/// <summary>
/// Host/path rule set compiled from the same <c>android-network.json</c> the Android shell uses,
/// so the two shells block the same requests. Lookup walks the host suffixes (a rule for
/// <c>ads.example.com</c> also covers its subdomains) and then matches the path fragment.
/// </summary>
public sealed class NetworkBlockRules
{
    private readonly Dictionary<string, string[]> _byHost;

    private NetworkBlockRules(Dictionary<string, string[]> byHost, int ruleCount)
    {
        _byHost = byHost;
        RuleCount = ruleCount;
    }

    public static NetworkBlockRules Empty { get; } = new(new Dictionary<string, string[]>(StringComparer.Ordinal), 0);

    public int RuleCount { get; }

    public int HostCount => _byHost.Count;

    public static NetworkBlockRules Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return Empty;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return Empty;
            }

            var byHost = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var ruleCount = 0;

            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var host = item.TryGetProperty("host", out var hostValue) && hostValue.ValueKind == JsonValueKind.String
                    ? hostValue.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(host))
                {
                    continue;
                }

                var path = item.TryGetProperty("path", out var pathValue) && pathValue.ValueKind == JsonValueKind.String
                    ? pathValue.GetString() ?? string.Empty
                    : string.Empty;

                if (!byHost.TryGetValue(host, out var paths))
                {
                    paths = new List<string>();
                    byHost[host] = paths;
                }

                paths.Add(path);
                ruleCount++;
            }

            var compiled = new Dictionary<string, string[]>(byHost.Count, StringComparer.Ordinal);
            foreach (var pair in byHost)
            {
                compiled[pair.Key] = pair.Value.ToArray();
            }

            return new NetworkBlockRules(compiled, ruleCount);
        }
    }
    public static async Task<NetworkBlockRules> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return Empty;
        }

        var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        return Parse(json);
    }

    public bool IsBlocked(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsBlocked(uri);

    public bool IsBlocked(Uri uri)
    {
        if (_byHost.Count == 0 || !uri.IsAbsoluteUri)
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host.Length == 0)
        {
            return false;
        }

        var path = uri.AbsolutePath.Length == 0 ? "/" : uri.AbsolutePath;
        var candidate = host;
        while (candidate.Length > 0)
        {
            if (_byHost.TryGetValue(candidate, out var patterns))
            {
                foreach (var pattern in patterns)
                {
                    if (PathMatches(path, pattern))
                    {
                        return true;
                    }
                }
            }

            var dot = candidate.IndexOf('.');
            if (dot <= 0)
            {
                break;
            }

            candidate = candidate[(dot + 1)..];
        }

        return false;
    }

    /// <summary>EasyList-style fragment matching: every literal piece must appear in order.</summary>
    internal static bool PathMatches(string path, string pattern)
    {
        if (pattern.Length == 0)
        {
            return true;
        }

        var cursor = 0;
        foreach (var piece in pattern.Split('*'))
        {
            if (piece.Length == 0)
            {
                continue;
            }

            var found = path.IndexOf(piece, cursor, StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            cursor = found + piece.Length;
        }

        return true;
    }
}


