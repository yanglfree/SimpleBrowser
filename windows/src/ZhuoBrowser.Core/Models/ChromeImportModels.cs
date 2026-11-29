using System.Text.RegularExpressions;

namespace ZhuoBrowser.Core.Models;

/// <summary>One extension folder found in an installed Chromium browser profile.</summary>
public sealed class ChromeExtensionCandidate
{
    /// <summary>The Chromium store id (32 characters, <c>a</c>–<c>p</c>) used as the folder name.</summary>
    public string StoreId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Version { get; set; } = "0";

    public string FolderPath { get; set; } = string.Empty;

    public string Browser { get; set; } = "Chrome";

    public string Fingerprint => ExtensionPolicy.Fingerprint(Name, Version);

    public string Detail => Browser + " · v" + Version;
}

/// <summary>
/// Discovers extensions already installed in Chrome/Edge/Chromium so the user can bring them over
/// without hunting for unpacked folders. Read-only: nothing is copied until the shell installs the
/// chosen folders through the normal unpacked path.
/// </summary>
public static class ChromeExtensionImportPolicy
{
    /// <summary>Chromium keeps each extension under <c>&lt;user-data&gt;/&lt;profile&gt;/Extensions/&lt;id&gt;/&lt;version&gt;</c>.</summary>
    private static readonly Regex StoreIdPattern = new("^[a-p]{32}$", RegexOptions.Compiled);

    private static readonly Regex VersionedFolderPattern = new(@"^\d+(\.\d+){0,3}$", RegexOptions.Compiled);

    public const string UserDataRootVariable = "ZHUOBROWSER_CHROME_USER_DATA";

    /// <summary>
    /// An explicit <see cref="UserDataRootVariable"/> override replaces discovery entirely (used by
    /// the smoke run so it never touches the developer's real Chrome profile); otherwise the
    /// standard Chromium roots that exist on this machine are returned.
    /// </summary>
    public static IReadOnlyList<string> DefaultUserDataRoots()
    {
        var roots = new List<string>();
        var overrideValue = Environment.GetEnvironmentVariable(UserDataRootVariable);
        if (!string.IsNullOrWhiteSpace(overrideValue))
        {
            roots.AddRange(overrideValue
                .Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(value => value.Trim())
                .Where(value => value.Length > 0));
            return roots;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var candidate in new[]
                 {
                     Path.Combine(localAppData, "Google", "Chrome", "User Data"),
                     Path.Combine(localAppData, "Microsoft", "Edge", "User Data"),
                     Path.Combine(localAppData, "Chromium", "User Data"),
                     Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data"),
                 })
        {
            if (Directory.Exists(candidate))
            {
                roots.Add(candidate);
            }
        }

        return roots;
    }

    /// <summary>
    /// Returns the newest copy of every extension found under the given user-data roots, skipping
    /// ids whose fingerprint is already installed and duplicates across browsers.
    /// </summary>
    public static IReadOnlyList<ChromeExtensionCandidate> Discover(
        IEnumerable<string>? userDataRoots,
        IEnumerable<string>? excludeFingerprints = null,
        int limit = ExtensionPolicy.MaxExtensions)
    {
        var excluded = new HashSet<string>(
            excludeFingerprints ?? Enumerable.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        var best = new Dictionary<string, ChromeExtensionCandidate>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in userDataRoots ?? Enumerable.Empty<string>())
        {
            var userData = ExtensionPolicy.SafeFullPath(root);
            if (userData.Length == 0 || !Directory.Exists(userData))
            {
                continue;
            }

            var browser = DescribeBrowser(userData);
            foreach (var profile in EnumerateDirectories(userData))
            {
                var extensionsRoot = Path.Combine(profile, "Extensions");
                if (!Directory.Exists(extensionsRoot))
                {
                    continue;
                }

                foreach (var extensionDir in EnumerateDirectories(extensionsRoot))
                {
                    var storeId = Path.GetFileName(extensionDir);
                    if (!StoreIdPattern.IsMatch(storeId))
                    {
                        continue;
                    }

                    var newest = FindNewestVersion(extensionDir);
                    if (newest is null)
                    {
                        continue;
                    }

                    var manifest = ExtensionManifest.Load(newest);
                    if (manifest is null)
                    {
                        continue;
                    }

                    var candidate = new ChromeExtensionCandidate
                    {
                        StoreId = storeId,
                        Name = manifest.Name,
                        Version = manifest.Version,
                        FolderPath = ExtensionPolicy.SafeFullPath(newest),
                        Browser = browser,
                    };

                    // Chromium keeps the same store id across profiles and browsers, so the newest
                    // applied version wins; different extensions keep separate entries.
                    if (!best.TryGetValue(storeId, out var existing) ||
                        CompareVersions(candidate.Version, existing.Version) > 0)
                    {
                        best[storeId] = candidate;
                    }
                }
            }
        }

        return best.Values
            .Where(candidate => !excluded.Contains(candidate.Fingerprint))
            .OrderBy(candidate => candidate.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(Math.Clamp(limit, 1, ExtensionPolicy.MaxExtensions))
            .ToList();
    }

    private static IEnumerable<string> EnumerateDirectories(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path);
        }
        catch (Exception)
        {
            return Enumerable.Empty<string>();
        }
    }

    /// <summary>Chrome keeps every applied version beside the current one; take the highest.</summary>
    private static string? FindNewestVersion(string extensionDir)
    {
        var versions = EnumerateDirectories(extensionDir)
            .Where(dir => File.Exists(ExtensionPolicy.ManifestPath(dir)))
            .ToList();
        if (versions.Count == 0)
        {
            return null;
        }

        return versions
            .OrderByDescending(dir => Path.GetFileName(dir), Comparer<string>.Create(CompareVersions))
            .ThenBy(dir => dir, StringComparer.Ordinal)
            .First();
    }

    private static string DescribeBrowser(string userData)
    {
        var path = userData.ToLowerInvariant();
        if (path.Contains("edge"))
        {
            return "Edge";
        }

        if (path.Contains("brave"))
        {
            return "Brave";
        }

        if (path.Contains("chromium"))
        {
            return "Chromium";
        }

        return "Chrome";
    }

    /// <summary>Orders dotted versions numerically, falling back to ordinal for odd folder names.</summary>
    public static int CompareVersions(string? left, string? right)
    {
        var leftText = (left ?? string.Empty).Trim();
        var rightText = (right ?? string.Empty).Trim();
        if (VersionedFolderPattern.IsMatch(leftText) && VersionedFolderPattern.IsMatch(rightText) &&
            Version.TryParse(leftText, out var leftVersion) && Version.TryParse(rightText, out var rightVersion))
        {
            return leftVersion.CompareTo(rightVersion);
        }

        return string.CompareOrdinal(leftText, rightText);
    }
}
