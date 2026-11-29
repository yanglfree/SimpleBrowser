using System.IO.Compression;
using System.Text.Json;
using ZhuoBrowser.Core.Policy;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.Core.Models;

/// <summary>Sync tombstone: an extension the user removed, retained so other devices stop syncing it.</summary>
public sealed class ExtensionTombstone
{
    public string Id { get; set; } = string.Empty;

    public long DeletedAtMs { get; set; }
}

/// <summary>
/// One installed extension. Identity and user choices are device-independent; the folder, the
/// WebView2 runtime id and the display snapshot are refreshed from manifest.json on this machine.
/// </summary>
public sealed class InstalledExtension
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Version { get; set; } = "0";

    public string Description { get; set; } = string.Empty;

    public int ManifestVersion { get; set; } = 3;

    public ExtensionSourceKind Source { get; set; }

    /// <summary>Absolute install folder on this device. Never synced.</summary>
    public string DirectoryPath { get; set; } = string.Empty;

    /// <summary>Runtime id WebView2 assigned to the extension (derived from the folder).</summary>
    public string WebViewId { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public bool PinnedToToolbar { get; set; } = true;

    public bool AllowInPrivate { get; set; }

    public ExtensionHostAccess HostAccess { get; set; } = ExtensionHostAccess.AllSites;

    public List<string> AllowedHosts { get; set; } = new();

    public List<string> BlockedHosts { get; set; } = new();

    public List<string> Permissions { get; set; } = new();

    public List<string> HostPermissions { get; set; } = new();

    public string IconPath { get; set; } = string.Empty;

    public string ActionTitle { get; set; } = string.Empty;

    public string ActionPopup { get; set; } = string.Empty;

    public string OptionsPage { get; set; } = string.Empty;

    /// <summary>Portable identity for sync matching (see <see cref="ExtensionPolicy.Fingerprint"/>).</summary>
    public string Fingerprint { get; set; } = string.Empty;

    public long InstalledAtMs { get; set; }

    public long UpdatedAtMs { get; set; }

    public string LastError { get; set; } = string.Empty;

    /// <summary>True for a record learned from another device that is not installed here yet.</summary>
    public bool IsPending { get; set; }

    public string DisplayTitle =>
        string.IsNullOrWhiteSpace(ActionTitle) ? Name : ActionTitle.Trim();

    public string Initial
    {
        get
        {
            foreach (var ch in DisplayTitle)
            {
                if (!char.IsWhiteSpace(ch))
                {
                    return char.ToUpperInvariant(ch).ToString();
                }
            }

            return "扩";
        }
    }

    public string SourceLabel => Source switch
    {
        ExtensionSourceKind.BuiltIn => "内置精选",
        ExtensionSourceKind.Packaged => "扩展程序包",
        ExtensionSourceKind.UserScript => "用户脚本",
        _ => "开发者目录",
    };

    public string DetailLabel =>
        "v" + Version + " · " + SourceLabel +
        (Enabled ? string.Empty : " · 已停用") +
        (IsPending ? " · 尚未在本机安装" : string.Empty);

    public static InstalledExtension Create(
        ExtensionManifest manifest,
        ExtensionSourceKind source,
        string directoryPath,
        string id,
        long nowMs,
        string webViewId = "")
    {
        var record = new InstalledExtension
        {
            Id = id,
            Source = source,
            DirectoryPath = directoryPath,
            WebViewId = webViewId,
            InstalledAtMs = nowMs,
        };
        record.RefreshFrom(manifest, nowMs);
        return record;
    }

    /// <summary>Copies the display/permission snapshot out of a freshly parsed manifest.</summary>
    public void RefreshFrom(ExtensionManifest manifest, long updatedAtMs)
    {
        Name = manifest.Name;
        Version = manifest.Version;
        Description = manifest.Description;
        ManifestVersion = manifest.ManifestVersion;
        Permissions = manifest.Permissions.ToList();
        HostPermissions = manifest.AllHostPatterns.ToList();
        IconPath = manifest.PreferredIconPath;
        ActionTitle = manifest.ActionTitle;
        ActionPopup = manifest.ActionPopup;
        OptionsPage = manifest.OptionsPage;
        Fingerprint = ExtensionPolicy.Fingerprint(Name, Version);
        UpdatedAtMs = updatedAtMs;
        LastError = string.Empty;
    }

    /// <summary>Absolute icon path on this device, or empty when the manifest ships none.</summary>
    public string ResolveIconPath()
    {
        if (string.IsNullOrWhiteSpace(IconPath) || string.IsNullOrWhiteSpace(DirectoryPath))
        {
            return string.Empty;
        }

        try
        {
            var candidate = Path.Combine(DirectoryPath, IconPath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(candidate) ? candidate : string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    /// <summary>Chrome's per-extension site access gate (enabled, private tabs, host policy).</summary>
    public bool CanRunOn(string? url, bool isPrivateTab)
    {
        if (!Enabled || IsPending)
        {
            return false;
        }

        if (isPrivateTab && !AllowInPrivate)
        {
            return false;
        }

        var host = Policy.UrlPolicy.RawHost(url ?? string.Empty);
        if (host.Length > 0 && BlockedHosts.Any(blocked => ExtensionPolicy.HostMatches(host, blocked)))
        {
            return false;
        }

        return HostAccess switch
        {
            ExtensionHostAccess.AllSites => true,
            ExtensionHostAccess.SpecificSites => host.Length > 0 &&
                AllowedHosts.Any(allowed => ExtensionPolicy.HostMatches(host, allowed)),
            _ => false,
        };
    }
}

/// <summary>
/// Persisted extension registry: installed records, remote-only pending records and tombstones.
/// Loads the pre-parity bare array shape in place so existing installs survive the upgrade.
/// </summary>
public sealed class ExtensionStore
{
    public const int SchemaVersion = 2;

    private readonly string _path;
    private readonly List<InstalledExtension> _entries;
    private readonly List<InstalledExtension> _pending;
    private readonly List<ExtensionTombstone> _tombstones;

    public ExtensionStore(
        string path,
        List<InstalledExtension>? entries = null,
        List<InstalledExtension>? pending = null,
        List<ExtensionTombstone>? tombstones = null)
    {
        _path = path;
        _entries = entries ?? new List<InstalledExtension>();
        _pending = pending ?? new List<InstalledExtension>();
        _tombstones = tombstones ?? new List<ExtensionTombstone>();
    }

    public IReadOnlyList<InstalledExtension> Entries => _entries;

    public IReadOnlyList<InstalledExtension> Pending => _pending;

    public IReadOnlyList<ExtensionTombstone> Tombstones => _tombstones;

    /// <summary>Last extensions-scope version acknowledged by the sync server.</summary>
    public int SyncedVersion { get; set; }

    public static ExtensionStore Load(string path)
    {
        if (!File.Exists(path))
        {
            return new ExtensionStore(path);
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception)
        {
            return new ExtensionStore(path);
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                return new ExtensionStore(path, MigrateLegacy(root));
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                return new ExtensionStore(path);
            }

            var entries = root.TryGetProperty("extensions", out var extensions) &&
                          extensions.ValueKind == JsonValueKind.Array
                ? Deserialize<InstalledExtension>(extensions)
                : new List<InstalledExtension>();
            var pending = root.TryGetProperty("pending", out var pendingElement) &&
                          pendingElement.ValueKind == JsonValueKind.Array
                ? Deserialize<InstalledExtension>(pendingElement)
                : new List<InstalledExtension>();
            var tombstones = root.TryGetProperty("tombstones", out var tombstoneElement) &&
                             tombstoneElement.ValueKind == JsonValueKind.Array
                ? Deserialize<ExtensionTombstone>(tombstoneElement)
                : new List<ExtensionTombstone>();

            var store = new ExtensionStore(path, entries, pending, tombstones);
            store.SyncedVersion = root.TryGetProperty("syncedVersion", out var synced) &&
                                  synced.ValueKind == JsonValueKind.Number &&
                                  synced.TryGetInt32(out var syncedValue)
                ? Math.Max(0, syncedValue)
                : 0;
            return store;
        }
        catch (JsonException)
        {
            return new ExtensionStore(path);
        }
    }

    private static List<T> Deserialize<T>(JsonElement array) =>
        JsonSerializer.Deserialize<List<T>>(array.GetRawText(), JsonStore.Options) ?? new List<T>();

    /// <summary>
    /// Pre-parity registry: <c>[{folderPath,name,id,enabled,addedAtUnix}]</c> where <c>id</c> was the
    /// WebView2 runtime id. Rebuild the canonical identity and refresh display fields from disk.
    /// </summary>
    private static List<InstalledExtension> MigrateLegacy(JsonElement array)
    {
        var result = new List<InstalledExtension>();
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var folder = element.TryGetProperty("folderPath", out var pathValue) &&
                         pathValue.ValueKind == JsonValueKind.String
                ? ExtensionPolicy.SafeFullPath(pathValue.GetString())
                : string.Empty;
            if (folder.Length == 0)
            {
                continue;
            }

            var enabled = !element.TryGetProperty("enabled", out var enabledValue) ||
                          enabledValue.ValueKind != JsonValueKind.False;
            var webViewId = element.TryGetProperty("id", out var idValue) &&
                            idValue.ValueKind == JsonValueKind.String
                ? idValue.GetString() ?? string.Empty
                : string.Empty;
            var addedAt = element.TryGetProperty("addedAtUnix", out var addedValue) &&
                          addedValue.ValueKind == JsonValueKind.Number &&
                          addedValue.TryGetInt64(out var seconds)
                ? seconds
                : 0;
            var nowMs = addedAt > 0
                ? (addedAt < 10_000_000_000 ? addedAt * 1000 : addedAt)
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var manifest = ExtensionManifest.Load(folder);
            if (manifest is null)
            {
                var legacyName = element.TryGetProperty("name", out var nameValue) &&
                                 nameValue.ValueKind == JsonValueKind.String
                    ? nameValue.GetString() ?? string.Empty
                    : string.Empty;
                result.Add(new InstalledExtension
                {
                    Id = ExtensionPolicy.IdForUnpacked(folder),
                    Name = string.IsNullOrWhiteSpace(legacyName) ? folder : legacyName,
                    Source = ExtensionSourceKind.Unpacked,
                    DirectoryPath = folder,
                    WebViewId = webViewId,
                    Enabled = enabled,
                    InstalledAtMs = nowMs,
                    UpdatedAtMs = nowMs,
                    LastError = "扩展目录缺少有效的 manifest.json",
                });
                continue;
            }

            var record = InstalledExtension.Create(
                manifest,
                ExtensionSourceKind.Unpacked,
                folder,
                ExtensionPolicy.IdForUnpacked(folder),
                nowMs,
                webViewId);
            record.Enabled = enabled;
            result.Add(record);
        }

        return result;
    }

    public InstalledExtension? FindById(string id) =>
        _entries.FirstOrDefault(entry => entry.Id.Equals(id ?? string.Empty, StringComparison.Ordinal));

    public InstalledExtension? FindByPath(string folderPath)
    {
        var full = ExtensionPolicy.SafeFullPath(folderPath);
        return _entries.FirstOrDefault(entry =>
            entry.DirectoryPath.Equals(full, StringComparison.OrdinalIgnoreCase));
    }

    public InstalledExtension? FindByFingerprint(string fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return null;
        }

        return _entries.FirstOrDefault(entry =>
            entry.Fingerprint.Equals(fingerprint, StringComparison.Ordinal));
    }

    /// <summary>Local install: replaces the record with the same id, or adopts a pending remote one.</summary>
    public InstalledExtension AddOrReplace(InstalledExtension record)
    {
        var existing = FindById(record.Id);
        if (existing is not null)
        {
            record.InstalledAtMs = existing.InstalledAtMs > 0 ? existing.InstalledAtMs : record.InstalledAtMs;
            _entries[_entries.IndexOf(existing)] = record;
            return record;
        }

        var pending = _pending.FirstOrDefault(item =>
            item.Id.Equals(record.Id, StringComparison.Ordinal) ||
            (!string.IsNullOrEmpty(item.Fingerprint) && item.Fingerprint.Equals(record.Fingerprint, StringComparison.Ordinal)));
        if (pending is not null)
        {
            // A record synced from another device keeps its user choices on first local install.
            record.Enabled = pending.Enabled;
            record.PinnedToToolbar = pending.PinnedToToolbar;
            record.AllowInPrivate = pending.AllowInPrivate;
            record.HostAccess = pending.HostAccess;
            record.AllowedHosts = pending.AllowedHosts.ToList();
            record.BlockedHosts = pending.BlockedHosts.ToList();
            _pending.Remove(pending);
        }

        _entries.Add(record);
        if (_entries.Count > ExtensionPolicy.MaxExtensions)
        {
            _entries.RemoveRange(
                ExtensionPolicy.MaxExtensions,
                _entries.Count - ExtensionPolicy.MaxExtensions);
        }

        return record;
    }

    public bool Remove(string id, long nowMs)
    {
        var record = FindById(id);
        if (record is null)
        {
            return false;
        }

        _entries.Remove(record);
        NoteTombstone(record.Id, nowMs);
        return true;
    }

    public void NoteTombstone(string id, long nowMs)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        _tombstones.RemoveAll(item => item.Id.Equals(id, StringComparison.Ordinal));
        _tombstones.Add(new ExtensionTombstone { Id = id, DeletedAtMs = nowMs });
        PruneTombstones(nowMs);
    }

    public void PruneTombstones(long nowMs)
    {
        var cutoff = nowMs - ExtensionPolicy.TombstoneRetentionMs;
        _tombstones.RemoveAll(item => item.DeletedAtMs < cutoff);
    }

    /// <summary>
    /// Adopts the merged tombstone set (local removals + ones synced from other devices) so a
    /// removal keeps propagating through this device instead of being dropped on the next push.
    /// </summary>
    public void ReplaceTombstones(IEnumerable<ExtensionSyncTombstone> tombstones, long nowMs)
    {
        _tombstones.Clear();
        foreach (var item in tombstones)
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                continue;
            }

            _tombstones.Add(new ExtensionTombstone { Id = item.Id, DeletedAtMs = item.DeletedAtMs });
        }

        PruneTombstones(nowMs);
    }

    /// <summary>Replaces the remote-only records learned from the last sync.</summary>
    public void ReplacePending(IEnumerable<InstalledExtension> pending)
    {
        _pending.Clear();
        foreach (var item in pending)
        {
            item.IsPending = true;
            item.DirectoryPath = string.Empty;
            item.WebViewId = string.Empty;
            _pending.Add(item);
        }

        NormalizePending();
    }

    private void NormalizePending()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<InstalledExtension>();
        foreach (var item in _pending)
        {
            if (string.IsNullOrWhiteSpace(item.Id) ||
                FindById(item.Id) is not null ||
                (!string.IsNullOrEmpty(item.Fingerprint) && FindByFingerprint(item.Fingerprint) is not null))
            {
                continue;
            }

            if (seen.Add(item.Id))
            {
                normalized.Add(item);
            }
        }

        _pending.Clear();
        _pending.AddRange(normalized.Take(ExtensionPolicy.MaxExtensions));
    }

    public void Normalize()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<InstalledExtension>();
        foreach (var entry in _entries)
        {
            entry.Id = (entry.Id ?? string.Empty).Trim();
            if (entry.Id.Length == 0)
            {
                continue;
            }

            entry.Name = (entry.Name ?? string.Empty).Trim();
            entry.Version = string.IsNullOrWhiteSpace(entry.Version) ? "0" : entry.Version.Trim();
            entry.Description = (entry.Description ?? string.Empty).Trim();
            entry.AllowedHosts = ExtensionPolicy.NormalizeHosts(entry.AllowedHosts);
            entry.BlockedHosts = ExtensionPolicy.NormalizeHosts(entry.BlockedHosts);
            entry.Permissions = entry.Permissions
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            entry.HostPermissions = entry.HostPermissions
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            entry.Fingerprint = ExtensionPolicy.Fingerprint(entry.Name, entry.Version);
            if (entry.DirectoryPath.Length > 0)
            {
                entry.DirectoryPath = ExtensionPolicy.SafeFullPath(entry.DirectoryPath);
            }

            entry.IsPending = false;
            if (seen.Add(entry.Id))
            {
                normalized.Add(entry);
            }
        }

        _entries.Clear();
        _entries.AddRange(normalized.Take(ExtensionPolicy.MaxExtensions));
        NormalizePending();
        PruneTombstones(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public void Save()
    {
        Normalize();
        JsonStore.Save(_path, new Document
        {
            Version = SchemaVersion,
            Extensions = _entries,
            Pending = _pending,
            Tombstones = _tombstones,
            SyncedVersion = Math.Max(0, SyncedVersion),
        });
    }

    private sealed class Document
    {
        public int Version { get; set; } = SchemaVersion;

        public List<InstalledExtension> Extensions { get; set; } = new();

        public List<InstalledExtension> Pending { get; set; } = new();

        public List<ExtensionTombstone> Tombstones { get; set; } = new();

        public int SyncedVersion { get; set; }
    }
}

/// <summary>
/// Extracts a Chrome extension package (`.zip` or `.crx`) into a managed folder and locates the
/// directory that holds <c>manifest.json</c>. No code from the package runs here.
/// </summary>
public static class ExtensionPackage
{
    public const long MaxPackageBytes = 64L * 1024 * 1024;

    public static bool IsPackageFile(string? path)
    {
        var extension = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
        return extension is ".zip" or ".crx";
    }

    public sealed class Result
    {
        public required string FolderPath { get; init; }

        public required ExtensionManifest Manifest { get; init; }
    }

    /// <summary>Extracts into <c>destinationRoot/&lt;canonical-id&gt;</c> and returns the extension root.</summary>
    public static Result? Install(string packagePath, string destinationRoot, out string error)
    {
        error = string.Empty;
        var source = ExtensionPolicy.SafeFullPath(packagePath);
        if (!File.Exists(source))
        {
            error = "找不到扩展程序包";
            return null;
        }

        var info = new FileInfo(source);
        if (info.Length == 0 || info.Length > MaxPackageBytes)
        {
            error = "扩展程序包大小无效（上限 64 MB）";
            return null;
        }

        var staging = Path.Combine(destinationRoot, "staging-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            var archivePath = PrepareArchive(source, staging, out var archiveError);
            if (archivePath is null)
            {
                error = archiveError;
                return null;
            }

            var extractRoot = Path.Combine(staging, "unpacked");
            Directory.CreateDirectory(extractRoot);
            ExtractArchive(archivePath, extractRoot);

            var root = LocateRoot(extractRoot);
            if (root is null)
            {
                error = "程序包里没有 manifest.json";
                return null;
            }

            var manifest = ExtensionManifest.Load(root);
            if (manifest is null)
            {
                error = "程序包里的 manifest.json 无效";
                return null;
            }

            var id = ExtensionPolicy.IdForPackage(manifest.Name, Path.GetFileName(source));
            var target = Path.Combine(destinationRoot, id);
            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            Directory.Move(root, target);
            return new Result { FolderPath = target, Manifest = manifest };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            error = "解压扩展程序包失败：" + ex.Message;
            return null;
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
            catch (Exception)
            {
                // A leftover staging folder is cleaned up by the next install attempt.
            }
        }
    }

    /// <summary>Returns a plain zip path: `.zip` as-is, `.crx` copied from its embedded zip offset.</summary>
    private static string? PrepareArchive(string source, string staging, out string error)
    {
        error = string.Empty;
        var bytes = File.ReadAllBytes(source);
        if (bytes.Length < 4)
        {
            error = "扩展程序包为空";
            return null;
        }

        var isCrx = bytes[0] == 'C' && bytes[1] == 'r' && bytes[2] == '2' && bytes[3] == '4';
        if (!isCrx)
        {
            return source;
        }

        // CRX = magic + version + header lengths + zip payload. Locate the local file header
        // instead of trusting the length fields, which differ between CRX2 and CRX3.
        var offset = -1;
        for (var index = 0; index + 3 < bytes.Length && index < 1024 * 1024; index++)
        {
            if (bytes[index] == 0x50 && bytes[index + 1] == 0x4B &&
                bytes[index + 2] == 0x03 && bytes[index + 3] == 0x04)
            {
                offset = index;
                break;
            }
        }

        if (offset < 0)
        {
            error = "CRX 程序包里没有找到压缩数据";
            return null;
        }

        var zipPath = Path.Combine(staging, "package.zip");
        using (var stream = File.Create(zipPath))
        {
            stream.Write(bytes, offset, bytes.Length - offset);
        }

        return zipPath;
    }

    private static void ExtractArchive(string archivePath, string destination)
    {
        var root = ExtensionPolicy.SafeFullPath(destination);
        using var archive = ZipFile.OpenRead(archivePath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                // Directory entry.
                continue;
            }

            var target = ExtensionPolicy.SafeFullPath(
                Path.Combine(root, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("扩展程序包包含越界路径");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    /// <summary>Finds the directory that actually holds manifest.json (packages often nest one level).</summary>
    public static string? LocateRoot(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        if (File.Exists(ExtensionPolicy.ManifestPath(folder)))
        {
            return folder;
        }

        for (var depth = 1; depth <= 2; depth++)
        {
            var found = FindManifestRoots(folder, depth).ToList();
            if (found.Count == 1)
            {
                return found[0];
            }

            if (found.Count > 1)
            {
                return null;
            }
        }

        return null;
    }

    private static IEnumerable<string> FindManifestRoots(string folder, int depth)
    {
        IEnumerable<string> current = new[] { folder };
        for (var level = 0; level < depth; level++)
        {
            current = current.SelectMany(parent =>
            {
                try
                {
                    return Directory.EnumerateDirectories(parent);
                }
                catch (Exception)
                {
                    return Enumerable.Empty<string>();
                }
            }).ToList();
        }

        return current.Where(dir => File.Exists(ExtensionPolicy.ManifestPath(dir)));
    }
}
