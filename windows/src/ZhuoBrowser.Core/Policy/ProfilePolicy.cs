namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Profile display names are also WebView2 profile identifiers (the runtime creates a separate
/// cookie/cache store per name), so they are sanitized into a path-safe, bounded form and kept
/// unique case-insensitively.
/// </summary>
public static class ProfilePolicy
{
    public const int MaxProfiles = 8;
    public const int MaxNameLength = 24;
    public const string DefaultName = "默认";

    public static string Sanitize(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return DefaultName;
        }

        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsControl(ch) || ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                builder.Append('-');
                continue;
            }

            builder.Append(char.IsWhiteSpace(ch) ? ' ' : ch);
        }

        var cleaned = System.Text.RegularExpressions.Regex.Replace(builder.ToString(), @"\s+", " ").Trim();
        if (cleaned.Length == 0)
        {
            return DefaultName;
        }

        return cleaned.Length > MaxNameLength ? cleaned[..MaxNameLength].TrimEnd() : cleaned;
    }

    public static List<string> NormalizeList(IEnumerable<string>? names)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names ?? Enumerable.Empty<string>())
        {
            var clean = Sanitize(name);
            if (seen.Add(clean))
            {
                result.Add(clean);
            }

            if (result.Count >= MaxProfiles)
            {
                break;
            }
        }

        if (result.Count == 0)
        {
            result.Add(DefaultName);
        }

        return result;
    }

    public static string ResolveActive(string? active, IReadOnlyList<string> profiles)
    {
        var clean = Sanitize(active);
        return profiles.FirstOrDefault(name => name.Equals(clean, StringComparison.OrdinalIgnoreCase))
               ?? profiles.FirstOrDefault()
               ?? DefaultName;
    }

    /// <summary>True when a new profile with this display name may be added.</summary>
    public static bool CanCreate(string? name, IReadOnlyList<string> profiles)
    {
        if (profiles.Count >= MaxProfiles || string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var clean = Sanitize(name);
        return clean.Length > 0 &&
               !profiles.Any(existing => existing.Equals(clean, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// WebView2 profile names are restricted to an ASCII identifier and are also the on-disk
    /// partition key, while the UI keeps the user's display name. Map the display name to a stable
    /// hash so Chinese/emoji profile names work and a profile keeps its cookie jar across launches.
    /// The default profile is addressed with null.
    /// </summary>
    public static string? RuntimeProfileName(string? profileName, string? defaultName = null)
    {
        if (string.IsNullOrWhiteSpace(profileName) ||
            profileName.Equals(defaultName ?? DefaultName, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var display = Sanitize(profileName);
        unchecked
        {
            var hash = 2166136261u;
            foreach (var value in System.Text.Encoding.UTF8.GetBytes(display))
            {
                hash ^= value;
                hash *= 16777619u;
            }

            return "zhuo_" + hash.ToString("x8");
        }
    }

    public static string Initial(string name)
    {
        foreach (var ch in name ?? string.Empty)
        {
            if (!char.IsWhiteSpace(ch))
            {
                return char.ToUpperInvariant(ch).ToString();
            }
        }

        return "默";
    }
}
