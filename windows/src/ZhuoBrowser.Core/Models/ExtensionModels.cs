using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZhuoBrowser.Core.Models;

/// <summary>Origin of an installed extension; mirrors macOS's <c>ExtensionSourceKind</c>.</summary>
public enum ExtensionSourceKind
{
    BuiltIn = 0,
    Unpacked = 1,
    Packaged = 2,
    UserScript = 3,
}

/// <summary>Chrome-style host access policy; mirrors macOS's <c>ExtensionHostAccessMode</c>.</summary>
public enum ExtensionHostAccess
{
    AllSites = 0,
    SpecificSites = 1,
    OnClick = 2,
}

/// <summary>One <c>content_scripts</c> entry from manifest.json.</summary>
public sealed class ExtensionContentScript
{
    public List<string> Matches { get; set; } = new();

    public List<string> ExcludeMatches { get; set; } = new();

    public List<string> IncludeGlobs { get; set; } = new();

    public List<string> ExcludeGlobs { get; set; } = new();

    public List<string> Js { get; set; } = new();

    public List<string> Css { get; set; } = new();

    public string RunAt { get; set; } = "document_idle";

    public bool AllFrames { get; set; }

    public bool MatchAboutBlank { get; set; }

    /// <summary>Whether this script entry targets <paramref name="url"/> (main frame by default).</summary>
    public bool MatchesUrl(string? url, bool isMainFrame = true)
    {
        if (!isMainFrame && !AllFrames)
        {
            return false;
        }

        if (Matches.Count == 0 || string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Matches.Any(pattern => ExtensionMatchPattern.Matches(pattern, url)))
        {
            return false;
        }

        if (ExcludeMatches.Any(pattern => ExtensionMatchPattern.Matches(pattern, url)))
        {
            return false;
        }

        if (IncludeGlobs.Count > 0 &&
            !IncludeGlobs.Any(glob => ExtensionMatchPattern.WildcardMatch(glob, url)))
        {
            return false;
        }

        return !ExcludeGlobs.Any(glob => ExtensionMatchPattern.WildcardMatch(glob, url));
    }
}

/// <summary>
/// Parsed Chrome extension manifest (MV2 and MV3). Only the fields the shell needs for loading,
/// listing and permission disclosure are kept; unknown keys are ignored on purpose.
/// </summary>
public sealed class ExtensionManifest
{
    public int ManifestVersion { get; set; } = 3;

    public string Name { get; set; } = string.Empty;

    public string Version { get; set; } = "0";

    public string Description { get; set; } = string.Empty;

    public string Author { get; set; } = string.Empty;

    public string HomePageUrl { get; set; } = string.Empty;

    public string DefaultLocale { get; set; } = string.Empty;

    public Dictionary<string, string> Icons { get; set; } = new(StringComparer.Ordinal);

    /// <summary>API permissions (<c>storage</c>, <c>scripting</c>, …) without host patterns.</summary>
    public List<string> Permissions { get; set; } = new();

    /// <summary>Host patterns from <c>host_permissions</c> plus pattern-shaped <c>permissions</c>.</summary>
    public List<string> HostPermissions { get; set; } = new();

    public List<string> OptionalPermissions { get; set; } = new();

    public string ActionTitle { get; set; } = string.Empty;

    public string ActionPopup { get; set; } = string.Empty;

    public string OptionsPage { get; set; } = string.Empty;

    public bool OptionsOpenInTab { get; set; } = true;

    public List<ExtensionContentScript> ContentScripts { get; set; } = new();

    public string BackgroundServiceWorker { get; set; } = string.Empty;

    public List<string> BackgroundScripts { get; set; } = new();

    public List<string> WebAccessibleResources { get; set; } = new();

    /// <summary>Best relative icon path for the manager UI, largest first.</summary>
    public string PreferredIconPath
    {
        get
        {
            var table = Icons.Count > 0 ? Icons : new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var size in new[] { "128", "64", "48", "32", "24", "16" })
            {
                if (table.TryGetValue(size, out var path) && !string.IsNullOrWhiteSpace(path))
                {
                    return path;
                }
            }

            return table.Values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
        }
    }

    /// <summary>Every host pattern the extension can reach (declared hosts + content scripts).</summary>
    public IEnumerable<string> AllHostPatterns =>
        HostPermissions
            .Concat(ContentScripts.SelectMany(script => script.Matches))
            .Where(pattern => !string.IsNullOrWhiteSpace(pattern))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Human-readable permission disclosure, mirroring the macOS security inspector copy.</summary>
    public IReadOnlyList<string> HumanReadablePermissions
    {
        get
        {
            var descriptions = new List<string>();
            var hosts = AllHostPatterns.ToList();
            if (hosts.Any(pattern =>
                    pattern.Equals("<all_urls>", StringComparison.OrdinalIgnoreCase) ||
                    pattern.Equals("*://*/*", StringComparison.OrdinalIgnoreCase)))
            {
                descriptions.Add("读取和更改您在所有网站上的数据");
            }
            else if (hosts.Count > 0)
            {
                descriptions.Add("读取和更改您在指定网站上的数据（" +
                    string.Join("、", hosts.Take(3)) + "）");
            }

            foreach (var permission in Permissions)
            {
                var text = permission switch
                {
                    "storage" => "在本地存储扩展配置与偏好数据",
                    "tabs" => "访问浏览器标签页的标题与网址状态",
                    "activeTab" => "在您点击扩展时临时访问当前活跃标签页",
                    "scripting" => "向当前页面动态注入脚本或自定义样式",
                    "contextMenus" => "在网页右键上下文菜单中添加快捷操作",
                    "notifications" => "显示桌面通知提示",
                    "declarativeNetRequest" or "declarativeNetRequestWithHostAccess" or "webRequest" =>
                        "拦截或优化网页网络请求规则",
                    "clipboardWrite" or "clipboardRead" => "读写系统剪贴板文本内容",
                    "cookies" => "读取或修改网站 Cookie",
                    "history" => "读取浏览记录",
                    "bookmarks" => "读取或修改书签",
                    _ => string.Empty,
                };
                if (text.Length > 0 && !descriptions.Contains(text))
                {
                    descriptions.Add(text);
                }
            }

            if (descriptions.Count == 0)
            {
                descriptions.Add("无需特殊系统权限（仅在您调用时运行）");
            }

            return descriptions;
        }
    }

    public static ExtensionManifest? Load(string folder)
    {
        var path = Path.Combine(folder ?? string.Empty, "manifest.json");
        if (!File.Exists(path))
        {
            return null;
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception)
        {
            return null;
        }

        var manifest = Parse(json);
        if (manifest is null)
        {
            return null;
        }

        var catalog = ExtensionI18nCatalog.Load(folder!, manifest.DefaultLocale);
        return catalog.Apply(manifest);
    }

    public static ExtensionManifest? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var manifest = new ExtensionManifest
            {
                ManifestVersion = ReadInt(root, "manifest_version") ?? 3,
                Name = ReadString(root, "name") ?? "未命名扩展",
                Version = ReadString(root, "version") ?? "0",
                Description = ReadString(root, "description") ?? string.Empty,
                Author = ReadAuthor(root),
                HomePageUrl = ReadString(root, "homepage_url") ?? string.Empty,
                DefaultLocale = ReadString(root, "default_locale") ?? string.Empty,
                Icons = ReadIcons(root),
            };

            foreach (var permission in ReadStringArray(root, "permissions"))
            {
                if (permission == "<all_urls>" || permission.Contains("://", StringComparison.Ordinal))
                {
                    if (!manifest.HostPermissions.Contains(permission, StringComparer.Ordinal))
                    {
                        manifest.HostPermissions.Add(permission);
                    }
                }
                else
                {
                    manifest.Permissions.Add(permission);
                }
            }

            foreach (var permission in ReadStringArray(root, "host_permissions"))
            {
                if (!manifest.HostPermissions.Contains(permission, StringComparer.Ordinal))
                {
                    manifest.HostPermissions.Add(permission);
                }
            }

            manifest.OptionalPermissions = ReadStringArray(root, "optional_permissions");

            if (root.TryGetProperty("action", out var action) && action.ValueKind == JsonValueKind.Object)
            {
                ReadAction(action, manifest);
            }
            else if (root.TryGetProperty("browser_action", out var browserAction) &&
                     browserAction.ValueKind == JsonValueKind.Object)
            {
                ReadAction(browserAction, manifest);
            }
            else if (root.TryGetProperty("page_action", out var pageAction) &&
                     pageAction.ValueKind == JsonValueKind.Object)
            {
                ReadAction(pageAction, manifest);
            }

            if (root.TryGetProperty("content_scripts", out var scripts) &&
                scripts.ValueKind == JsonValueKind.Array)
            {
                foreach (var script in scripts.EnumerateArray())
                {
                    if (script.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    manifest.ContentScripts.Add(new ExtensionContentScript
                    {
                        Matches = ReadStringArray(script, "matches"),
                        ExcludeMatches = ReadStringArray(script, "exclude_matches"),
                        IncludeGlobs = ReadStringArray(script, "include_globs"),
                        ExcludeGlobs = ReadStringArray(script, "exclude_globs"),
                        Js = ReadStringArray(script, "js"),
                        Css = ReadStringArray(script, "css"),
                        RunAt = ReadString(script, "run_at") ?? "document_idle",
                        AllFrames = ReadBool(script, "all_frames") ?? false,
                        MatchAboutBlank = ReadBool(script, "match_about_blank") ?? false,
                    });
                }
            }

            if (root.TryGetProperty("background", out var background) &&
                background.ValueKind == JsonValueKind.Object)
            {
                manifest.BackgroundServiceWorker = ReadString(background, "service_worker") ?? string.Empty;
                manifest.BackgroundScripts = ReadStringArray(background, "scripts");
            }

            if (root.TryGetProperty("options_ui", out var optionsUi) && optionsUi.ValueKind == JsonValueKind.Object)
            {
                manifest.OptionsPage = ReadString(optionsUi, "page") ?? string.Empty;
                manifest.OptionsOpenInTab = ReadBool(optionsUi, "open_in_tab") ?? true;
            }
            else if (ReadString(root, "options_page") is { Length: > 0 } optionsPage)
            {
                manifest.OptionsPage = optionsPage;
                manifest.OptionsOpenInTab = true;
            }

            if (root.TryGetProperty("web_accessible_resources", out var resources) &&
                resources.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in resources.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.String)
                    {
                        var value = entry.GetString();
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            manifest.WebAccessibleResources.Add(value);
                        }
                    }
                    else if (entry.ValueKind == JsonValueKind.Object)
                    {
                        manifest.WebAccessibleResources.AddRange(ReadStringArray(entry, "resources"));
                    }
                }
            }

            return manifest;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void ReadAction(JsonElement action, ExtensionManifest manifest)
    {
        manifest.ActionTitle = ReadString(action, "default_title") ?? string.Empty;
        manifest.ActionPopup = ReadString(action, "default_popup") ?? string.Empty;
        if (action.TryGetProperty("default_icon", out var icon))
        {
            if (icon.ValueKind == JsonValueKind.String)
            {
                var path = icon.GetString();
                if (!string.IsNullOrWhiteSpace(path))
                {
                    manifest.Icons.TryAdd("32", path);
                    manifest.Icons.TryAdd("128", path);
                }
            }
            else if (icon.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in icon.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String &&
                        property.Value.GetString() is { Length: > 0 } value)
                    {
                        manifest.Icons.TryAdd(property.Name, value);
                    }
                }
            }
        }
    }

    private static Dictionary<string, string> ReadIcons(JsonElement root)
    {
        var icons = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("icons", out var element) && element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String &&
                    property.Value.GetString() is { Length: > 0 } value)
                {
                    icons[property.Name] = value;
                }
            }
        }

        return icons;
    }

    private static string ReadAuthor(JsonElement root)
    {
        if (!root.TryGetProperty("author", out var author))
        {
            return string.Empty;
        }

        if (author.ValueKind == JsonValueKind.String)
        {
            return author.GetString() ?? string.Empty;
        }

        if (author.ValueKind == JsonValueKind.Object)
        {
            var name = ReadString(author, "name");
            return string.IsNullOrWhiteSpace(name) ? ReadString(author, "email") ?? string.Empty : name;
        }

        return string.Empty;
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var parsed)
            ? parsed
            : null;

    private static bool? ReadBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) &&
        value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static List<string> ReadStringArray(JsonElement element, string name)
    {
        var result = new List<string>();
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String &&
                item.GetString() is { Length: > 0 } text &&
                !string.IsNullOrWhiteSpace(text))
            {
                result.Add(text.Trim());
            }
        }

        return result;
    }
}

/// <summary>Chrome match patterns and glob wildcards, ported from the macOS policy.</summary>
public static class ExtensionMatchPattern
{
    private static readonly string[] AllUrlSchemes = { "http", "https", "file", "ws", "wss" };

    public static bool IsValid(string? pattern)
    {
        var trimmed = (pattern ?? string.Empty).Trim();
        if (trimmed is "<all_urls>" or "*://*/*")
        {
            return true;
        }

        var separator = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (separator <= 0)
        {
            return false;
        }

        var scheme = trimmed[..separator].ToLowerInvariant();
        if (scheme is not ("*" or "http" or "https" or "file" or "ws" or "wss" or "chrome-extension" or "zhuo-extension"))
        {
            return false;
        }

        var rest = trimmed[(separator + 3)..];
        var slash = rest.IndexOf('/');
        if (slash < 0)
        {
            return false;
        }

        var host = rest[..slash];
        if (scheme != "file" && host.Length == 0)
        {
            return false;
        }

        if (host.Contains('*'))
        {
            // Chrome allows a bare "*" or a single "*." prefix; anything else is malformed.
            if (host != "*" &&
                (!host.StartsWith("*.", StringComparison.Ordinal) || host[2..].Contains('*')))
            {
                return false;
            }
        }

        return true;
    }

    public static bool Matches(string? pattern, string? url)
    {
        var trimmed = (pattern ?? string.Empty).Trim();
        if (trimmed.Length == 0 || string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        var urlScheme = parsed.Scheme.ToLowerInvariant();
        if (trimmed == "<all_urls>")
        {
            return AllUrlSchemes.Contains(urlScheme);
        }

        var separator = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (separator <= 0)
        {
            return false;
        }

        var patternScheme = trimmed[..separator].ToLowerInvariant();
        var rest = trimmed[(separator + 3)..];
        var slash = rest.IndexOf('/');
        if (slash < 0)
        {
            return false;
        }

        var patternHost = rest[..slash].ToLowerInvariant();
        var patternPath = rest[slash..];

        if (patternScheme == "*")
        {
            if (urlScheme is not ("http" or "https"))
            {
                return false;
            }
        }
        else if (!patternScheme.Equals(urlScheme, StringComparison.Ordinal))
        {
            return false;
        }

        if (!patternScheme.Equals("file", StringComparison.Ordinal))
        {
            var urlHost = (parsed.Host ?? string.Empty).ToLowerInvariant();
            if (urlHost.Length == 0)
            {
                return false;
            }

            if (patternHost == "*")
            {
                // Any non-empty host matches.
            }
            else if (patternHost.StartsWith("*.", StringComparison.Ordinal))
            {
                var baseDomain = patternHost[2..];
                if (!urlHost.Equals(baseDomain, StringComparison.Ordinal) &&
                    !urlHost.EndsWith("." + baseDomain, StringComparison.Ordinal))
                {
                    return false;
                }
            }
            else
            {
                var cleanPatternHost = patternHost.Split(':')[0];
                if (!urlHost.Equals(cleanPatternHost, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        if (patternPath is "/*" or "*")
        {
            return true;
        }

        var rawPath = string.IsNullOrEmpty(parsed.AbsolutePath) ? "/" : parsed.AbsolutePath;
        var fullPath = string.IsNullOrEmpty(parsed.Query) ? rawPath : rawPath + parsed.Query;
        return WildcardMatch(patternPath, fullPath) || WildcardMatch(patternPath, rawPath);
    }

    /// <summary>Fast non-backtracking <c>*</c>/<c>?</c> matcher (same algorithm as macOS).</summary>
    public static bool WildcardMatch(string? pattern, string? text)
    {
        var p = pattern ?? string.Empty;
        var t = text ?? string.Empty;
        int pIndex = 0, tIndex = 0, starIndex = -1, matchIndex = 0;

        while (tIndex < t.Length)
        {
            if (pIndex < p.Length && (p[pIndex] == '?' || p[pIndex] == t[tIndex]))
            {
                pIndex++;
                tIndex++;
            }
            else if (pIndex < p.Length && p[pIndex] == '*')
            {
                starIndex = pIndex;
                matchIndex = tIndex;
                pIndex++;
            }
            else if (starIndex != -1)
            {
                pIndex = starIndex + 1;
                matchIndex++;
                tIndex = matchIndex;
            }
            else
            {
                return false;
            }
        }

        while (pIndex < p.Length && p[pIndex] == '*')
        {
            pIndex++;
        }

        return pIndex == p.Length;
    }
}

/// <summary>Reads <c>_locales/&lt;locale&gt;/messages.json</c> and resolves <c>__MSG_key__</c>.</summary>
public sealed class ExtensionI18nCatalog
{
    private static readonly Regex PlaceholderPattern = new("__MSG_([A-Za-z0-9_@]+)__", RegexOptions.Compiled);

    private readonly Dictionary<string, string> _messages;

    private ExtensionI18nCatalog(Dictionary<string, string> messages) => _messages = messages;

    public bool IsEmpty => _messages.Count == 0;

    public static ExtensionI18nCatalog Load(string folder, string defaultLocale)
    {
        var root = Path.Combine(folder ?? string.Empty, "_locales");
        if (!Directory.Exists(root))
        {
            return new ExtensionI18nCatalog(new Dictionary<string, string>(StringComparer.Ordinal));
        }

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(defaultLocale))
        {
            candidates.Add(defaultLocale.Trim());
        }

        candidates.AddRange(new[] { "zh_CN", "zh", "en_US", "en" });

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var locale in candidates)
        {
            var path = Path.Combine(root, locale, "messages.json");
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (merged.ContainsKey(property.Name))
                    {
                        continue;
                    }

                    if (property.Value.ValueKind == JsonValueKind.Object &&
                        property.Value.TryGetProperty("message", out var message) &&
                        message.ValueKind == JsonValueKind.String &&
                        message.GetString() is { } text)
                    {
                        merged[property.Name] = text;
                    }
                }
            }
            catch (Exception)
            {
                // A malformed locale file only costs that locale.
            }
        }

        return new ExtensionI18nCatalog(merged);
    }

    public string Resolve(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("__MSG_", StringComparison.Ordinal))
        {
            return text ?? string.Empty;
        }

        return PlaceholderPattern.Replace(text, match =>
        {
            var key = match.Groups[1].Value;
            return _messages.TryGetValue(key, out var value) ? value : match.Value;
        });
    }

    public ExtensionManifest Apply(ExtensionManifest manifest)
    {
        if (IsEmpty)
        {
            return manifest;
        }

        manifest.Name = Resolve(manifest.Name);
        manifest.Description = Resolve(manifest.Description);
        manifest.ActionTitle = Resolve(manifest.ActionTitle);
        manifest.Author = Resolve(manifest.Author);
        return manifest;
    }
}

/// <summary>Identity, validation and fingerprint rules shared by the shell and the sync layer.</summary>
public static class ExtensionPolicy
{
    public const int MaxExtensions = 32;

    /// <summary>Matches <c>TOMBSTONE_RETENTION_MS</c> in the shared sync policy (60 days).</summary>
    public const long TombstoneRetentionMs = 60L * 24 * 60 * 60 * 1000;

    /// <summary>Chrome derives an unpacked extension id from its absolute path; so do we.</summary>
    public static string IdForUnpacked(string folder)
    {
        var full = SafeFullPath(folder);
        return MakeChromeId("unpacked:" + full);
    }

    /// <summary>Packaged installs hash the manifest name and the package file name (macOS parity).</summary>
    public static string IdForPackage(string name, string fileName) =>
        MakeChromeId("pkg:" + (name ?? string.Empty) + ":" + (fileName ?? string.Empty));

    public static string IdForUserScript(string? namespaceName, string name) =>
        MakeChromeId("userscript:" + (namespaceName ?? string.Empty) + ":" + (name ?? string.Empty));

    /// <summary>32 characters from <c>a</c> to <c>p</c>, exactly like a Chrome extension id.</summary>
    public static string MakeChromeId(string seed)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(seed ?? string.Empty));
        var builder = new StringBuilder(32);
        for (var index = 0; index < 16; index++)
        {
            var value = digest[index];
            builder.Append((char)('a' + ((value >> 4) & 0x0F)));
            builder.Append((char)('a' + (value & 0x0F)));
        }

        return builder.ToString();
    }

    /// <summary>
    /// Stable cross-device identity derived from name + version. Must stay byte-compatible with
    /// <c>extensionFingerprint</c> in <c>core/src/sync-policy.mjs</c>.
    /// </summary>
    public static string Fingerprint(string? name, string? version)
    {
        var canonicalName = Regex.Replace((name ?? string.Empty).Trim().ToLowerInvariant(), @"\s+", " ");
        var canonicalVersion = (version ?? string.Empty).Trim().ToLowerInvariant();
        if (canonicalVersion.Length == 0)
        {
            canonicalVersion = "0";
        }

        var bytes = SHA256.HashData(
            Encoding.UTF8.GetBytes(canonicalName + "\u0000" + canonicalVersion));
        return Convert.ToHexString(bytes).ToLowerInvariant()[..16];
    }

    public static string ManifestPath(string folder) =>
        Path.Combine(folder ?? string.Empty, "manifest.json");

    public static bool IsValidFolder(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && File.Exists(ManifestPath(folder));

    /// <summary>Host names/patterns are compared case-insensitively and stored lower-case.</summary>
    public static List<string> NormalizeHosts(IEnumerable<string?>? hosts)
    {
        var result = new List<string>();
        foreach (var raw in hosts ?? Enumerable.Empty<string?>())
        {
            var host = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (host.Length > 0 && !result.Contains(host, StringComparer.Ordinal))
            {
                result.Add(host);
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>Host suffix match used by the per-extension site access policy.</summary>
    public static bool HostMatches(string host, string pattern)
    {
        var normalizedHost = (host ?? string.Empty).Trim().ToLowerInvariant();
        var normalizedPattern = (pattern ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedHost.Length == 0 || normalizedPattern.Length == 0)
        {
            return false;
        }

        return normalizedHost.Equals(normalizedPattern, StringComparison.Ordinal) ||
               normalizedHost.EndsWith("." + normalizedPattern, StringComparison.Ordinal);
    }

    public static string SafeFullPath(string? path)
    {
        try
        {
            return Path.GetFullPath((path ?? string.Empty).Trim().Trim('"'));
        }
        catch (Exception)
        {
            return (path ?? string.Empty).Trim();
        }
    }
}
