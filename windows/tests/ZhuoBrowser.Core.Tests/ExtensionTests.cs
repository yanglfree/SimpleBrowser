using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;
using ZhuoBrowser.Core.Storage;
using Xunit;
using static ZhuoBrowser.Core.Tests.TestFiles;

namespace ZhuoBrowser.Core.Tests;

/// <summary>Shared scratch-directory helpers for the extension tests.</summary>
internal static class TestFiles
{
    public static string TempFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static string TempFile(string name) => Path.Combine(TempFolder(), name);
}

public class ExtensionManifestTests
{
    private const string Mv3Manifest = """
        {
          "manifest_version": 3,
          "name": "Dark Reader",
          "version": "4.9.1",
          "description": "深色阅读",
          "author": { "name": "Dark Reader Ltd" },
          "homepage_url": "https://darkreader.org",
          "icons": { "16": "icons/16.png", "128": "icons/128.png" },
          "permissions": ["storage", "scripting", "https://*/*"],
          "host_permissions": ["https://example.com/*"],
          "action": { "default_title": "切换深色", "default_popup": "popup.html" },
          "background": { "service_worker": "worker.js" },
          "options_ui": { "page": "options.html", "open_in_tab": false },
          "content_scripts": [
            {
              "matches": ["<all_urls>"],
              "exclude_matches": ["*://*.bank.test/*"],
              "js": ["inject.js"],
              "css": ["inject.css"],
              "run_at": "document_start",
              "all_frames": true
            }
          ],
          "web_accessible_resources": [{ "resources": ["style.css"], "matches": ["<all_urls>"] }]
        }
        """;

    [Fact]
    public void Parses_mv3_action_permissions_and_content_scripts()
    {
        var manifest = ExtensionManifest.Parse(Mv3Manifest)!;

        Assert.Equal(3, manifest.ManifestVersion);
        Assert.Equal("Dark Reader", manifest.Name);
        Assert.Equal("4.9.1", manifest.Version);
        Assert.Equal("Dark Reader Ltd", manifest.Author);
        Assert.Equal("切换深色", manifest.ActionTitle);
        Assert.Equal("popup.html", manifest.ActionPopup);
        Assert.Equal("worker.js", manifest.BackgroundServiceWorker);
        Assert.Equal("options.html", manifest.OptionsPage);
        Assert.False(manifest.OptionsOpenInTab);
        Assert.Equal("icons/128.png", manifest.PreferredIconPath);

        // Host-shaped entries move out of API permissions.
        Assert.Equal(new[] { "storage", "scripting" }, manifest.Permissions);
        Assert.Contains("https://*/*", manifest.HostPermissions);
        Assert.Contains("https://example.com/*", manifest.HostPermissions);

        var script = Assert.Single(manifest.ContentScripts);
        Assert.True(script.AllFrames);
        Assert.Equal("document_start", script.RunAt);
        Assert.True(script.MatchesUrl("https://news.test/a"));
        Assert.False(script.MatchesUrl("https://my.bank.test/login"));
        // all_frames: true means sub-frame documents are eligible too.
        Assert.True(script.MatchesUrl("https://news.test/a", isMainFrame: false));
        Assert.Equal(new[] { "style.css" }, manifest.WebAccessibleResources);
    }

    [Fact]
    public void Parses_mv2_browser_action_and_background_scripts()
    {
        var manifest = ExtensionManifest.Parse("""
            {
              "manifest_version": 2,
              "name": "Legacy",
              "version": "1.0",
              "browser_action": { "default_title": "Legacy", "default_icon": "icon.png" },
              "permissions": ["<all_urls>", "tabs", "webRequest"],
              "background": { "scripts": ["a.js", "b.js"], "persistent": false }
            }
            """)!;

        Assert.Equal(2, manifest.ManifestVersion);
        Assert.Equal("Legacy", manifest.ActionTitle);
        Assert.Equal("icon.png", manifest.PreferredIconPath);
        Assert.Contains("<all_urls>", manifest.HostPermissions);
        Assert.Contains("tabs", manifest.Permissions);
        Assert.Equal(new[] { "a.js", "b.js" }, manifest.BackgroundScripts);
    }

    [Fact]
    public void Resolves_locale_placeholders_from_disk()
    {
        var folder = TempFolder();
        Directory.CreateDirectory(Path.Combine(folder, "_locales", "zh_CN"));
        File.WriteAllText(
            Path.Combine(folder, "_locales", "zh_CN", "messages.json"),
            """{"appName":{"message":"沉浸翻译"},"appDesc":{"message":"双语对照"}}""");
        File.WriteAllText(
            Path.Combine(folder, "manifest.json"),
            """{"manifest_version":3,"name":"__MSG_appName__","version":"1.0","description":"__MSG_appDesc__"}""");

        var manifest = ExtensionManifest.Load(folder)!;
        Assert.Equal("沉浸翻译", manifest.Name);
        Assert.Equal("双语对照", manifest.Description);
    }

    [Theory]
    [InlineData("<all_urls>", "https://a.test/", true)]
    [InlineData("*://*/*", "http://a.test/x", true)]
    [InlineData("*://*/*", "file:///C:/a.html", false)]
    [InlineData("https://*.example.com/*", "https://api.example.com/x", true)]
    [InlineData("https://*.example.com/*", "https://example.com/x", true)]
    [InlineData("https://*.example.com/*", "https://example.org/x", false)]
    [InlineData("https://example.com/admin/*", "https://example.com/admin/users", true)]
    [InlineData("https://example.com/admin/*", "https://example.com/public", false)]
    [InlineData("file:///*", "file:///C:/a.html", true)]
    public void Match_patterns_follow_chrome_semantics(string pattern, string url, bool expected) =>
        Assert.Equal(expected, ExtensionMatchPattern.Matches(pattern, url));

    [Theory]
    [InlineData("<all_urls>", true)]
    [InlineData("*://*.example.com/*", true)]
    [InlineData("https://example.com/path", true)]
    [InlineData("https://*.*.com/*", false)]
    [InlineData("not-a-pattern", false)]
    public void Pattern_validation_rejects_malformed_patterns(string pattern, bool expected) =>
        Assert.Equal(expected, ExtensionMatchPattern.IsValid(pattern));

    [Fact]
    public void Wildcards_match_without_backtracking_surprises()
    {
        Assert.True(ExtensionMatchPattern.WildcardMatch("/admin/*", "/admin/users"));
        Assert.False(ExtensionMatchPattern.WildcardMatch("/admin/*", "/public"));
        Assert.True(ExtensionMatchPattern.WildcardMatch("*example*", "https://example.com"));
        Assert.True(ExtensionMatchPattern.WildcardMatch("?x", "ax"));
    }

    [Fact]
    public void Permission_summary_is_human_readable()
    {
        var allSites = ExtensionManifest.Parse(Mv3Manifest)!;
        Assert.Contains(allSites.HumanReadablePermissions, line => line.Contains("所有网站"));

        var narrow = ExtensionManifest.Parse("""
            {"manifest_version":3,"name":"Narrow","version":"1.0",
             "host_permissions":["https://a.test/*"],"permissions":["storage"]}
            """)!;
        Assert.Contains(narrow.HumanReadablePermissions, line => line.Contains("指定网站"));
        Assert.Contains(narrow.HumanReadablePermissions, line => line.Contains("本地存储"));

        var plain = ExtensionManifest.Parse("""{"manifest_version":3,"name":"Plain","version":"1.0"}""")!;
        Assert.Contains(plain.HumanReadablePermissions, line => line.Contains("无需特殊系统权限"));
    }
}

public class ExtensionIdentityTests
{
    [Fact]
    public void Chrome_ids_are_32_letters_a_through_p_and_deterministic()
    {
        var id = ExtensionPolicy.IdForUnpacked(@"C:\Extensions\dark-reader");
        Assert.Equal(32, id.Length);
        Assert.All(id, ch => Assert.InRange(ch, 'a', 'p'));
        Assert.Equal(id, ExtensionPolicy.IdForUnpacked(@"C:\Extensions\dark-reader"));
        Assert.NotEqual(id, ExtensionPolicy.IdForUnpacked(@"C:\Extensions\other"));
        Assert.Equal(
            ExtensionPolicy.IdForPackage("Dark Reader", "dark-reader.zip"),
            ExtensionPolicy.IdForPackage("Dark Reader", "dark-reader.zip"));
    }

    [Theory]
    [InlineData("Dark Reader", "4.9.1", "6de57237a53d1341")]
    [InlineData("  dark   reader ", " 4.9.1 ", "6de57237a53d1341")]
    [InlineData("沉浸翻译", "1.2.0", "e05e1b0b85de8c20")]
    [InlineData("", "", "db3426e878068d28")]
    public void Fingerprints_match_the_shared_policy(string name, string version, string expected) =>
        Assert.Equal(expected, ExtensionPolicy.Fingerprint(name, version));

    [Fact]
    public void Host_matching_accepts_subdomains_only()
    {
        Assert.True(ExtensionPolicy.HostMatches("api.example.com", "example.com"));
        Assert.True(ExtensionPolicy.HostMatches("example.com", "example.com"));
        Assert.False(ExtensionPolicy.HostMatches("badexample.com", "example.com"));
        Assert.False(ExtensionPolicy.HostMatches("", "example.com"));
    }

    [Fact]
    public void Site_access_gate_honours_enabled_private_and_host_lists()
    {
        var record = InstalledExtension.Create(
            ExtensionManifest.Parse("""{"manifest_version":3,"name":"Gate","version":"1.0"}""")!,
            ExtensionSourceKind.Unpacked,
            @"C:\ext\gate",
            ExtensionPolicy.IdForUnpacked(@"C:\ext\gate"),
            1);

        Assert.True(record.CanRunOn("https://any.test/", isPrivateTab: false));
        Assert.False(record.CanRunOn("https://any.test/", isPrivateTab: true));

        record.AllowInPrivate = true;
        Assert.True(record.CanRunOn("https://any.test/", isPrivateTab: true));

        record.HostAccess = ExtensionHostAccess.SpecificSites;
        record.AllowedHosts = new List<string> { "example.com" };
        Assert.True(record.CanRunOn("https://api.example.com/x", isPrivateTab: false));
        Assert.False(record.CanRunOn("https://other.test/", isPrivateTab: false));

        record.HostAccess = ExtensionHostAccess.OnClick;
        Assert.False(record.CanRunOn("https://example.com/", isPrivateTab: false));

        record.Enabled = false;
        Assert.False(record.CanRunOn("https://example.com/", isPrivateTab: false));
    }
}

public class UserScriptTests
{
    private const string Script = """
        // ==UserScript==
        // @name        Enhanced Reader
        // @name:zh-CN  增强阅读
        // @namespace   https://example.test/scripts
        // @version     2.1.0
        // @description English description
        // @description:zh-CN 中文描述
        // @author      Me
        // @match       https://example.com/*
        // @include     https://*.example.org/*
        // @include     *glob*
        // @exclude     https://example.com/private/*
        // @run-at      document-idle
        // @noframes
        // @grant       GM_setValue
        // ==/UserScript==
        document.body.dataset.enhanced = '1';
        """;

    [Fact]
    public void Parses_metadata_and_localized_overrides()
    {
        var parsed = UserScriptParser.Parse(Script);

        Assert.Equal("增强阅读", parsed.Name);
        Assert.Equal("https://example.test/scripts", parsed.Namespace);
        Assert.Equal("2.1.0", parsed.Version);
        Assert.Equal("中文描述", parsed.Description);
        Assert.Equal("Me", parsed.Author);
        Assert.Equal(
            new[] { "https://example.com/*", "https://*.example.org/*" },
            parsed.Matches);
        Assert.Equal(new[] { "*glob*" }, parsed.IncludeGlobs);
        Assert.Equal(new[] { "https://example.com/private/*" }, parsed.ExcludeMatches);
        Assert.Equal("document_idle", parsed.RunAt);
        Assert.False(parsed.AllFrames);
        Assert.Equal(new[] { "GM_setValue" }, parsed.Grants);
        Assert.Contains("dataset.enhanced", parsed.SourceCode);
    }

    [Fact]
    public void Minimal_header_defaults_to_all_urls_and_document_end()
    {
        var parsed = UserScriptParser.Parse("""
            // ==UserScript==
            // @name Tiny
            // ==/UserScript==
            alert(1);
            """, "fallback");

        Assert.Equal("Tiny", parsed.Name);
        Assert.Equal(new[] { "<all_urls>" }, parsed.Matches);
        Assert.Equal("document_end", parsed.RunAt);
        Assert.True(parsed.AllFrames);
        Assert.Equal("1.0.0", parsed.Version);
    }

    [Fact]
    public void Installs_a_managed_folder_with_an_mv3_manifest()
    {
        var destination = TempFolder();
        var result = UserScriptParser.Install(Script, "fallback", destination, out var error);

        Assert.NotNull(result);
        Assert.Equal(string.Empty, error);
        Assert.Equal("增强阅读", result!.Manifest.Name);
        Assert.Equal("2.1.0", result.Manifest.Version);
        Assert.True(File.Exists(Path.Combine(result.FolderPath, "userscript.js")));
        Assert.True(File.Exists(Path.Combine(result.FolderPath, "manifest.json")));

        // Canonical id is the folder name (and is deterministic across clients).
        Assert.Equal(
            ExtensionPolicy.IdForUserScript("https://example.test/scripts", "增强阅读"),
            Path.GetFileName(result.FolderPath));

        var script = Assert.Single(result.Manifest.ContentScripts);
        Assert.Equal(new[] { "userscript.js" }, script.Js);
        Assert.Equal("document_idle", script.RunAt);
        Assert.False(script.AllFrames);
        Assert.Equal(new[] { "*glob*" }, script.IncludeGlobs);
        Assert.Equal(
            new[] { "https://example.com/*", "https://*.example.org/*" },
            result.Manifest.HostPermissions);
    }

    [Fact]
    public void Rejects_a_script_that_cannot_be_written()
    {
        var destination = Path.Combine(TempFolder(), "readonly");
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, "keep.txt"), "x");

        // A file where the folder should be makes the write fail instead of pretending success.
        var broken = Path.Combine(destination, ExtensionPolicy.IdForUserScript(null, "Tiny"));
        File.WriteAllText(broken, "not a folder");

        var result = UserScriptParser.Install(
            "// ==UserScript==\n// @name Tiny\n// ==/UserScript==\n", "fallback", destination, out var error);

        Assert.Null(result);
        Assert.Contains("写入用户脚本失败", error);
    }
}

public class ChromeImportTests
{
    private static string NewStoreId(char letter) => new string(letter, 32);

    [Fact]
    public void Picks_the_newest_installed_version_and_skips_invalid_entries()
    {
        var root = TempFolder();
        WriteExtension(root, "Default", NewStoreId('a'), "1.0.0", "Chrome Fixture");
        WriteExtension(root, "Default", NewStoreId('a'), "2.0.0", "Chrome Fixture");
        // A non-Chrome-looking folder id and a version folder without a manifest must be ignored.
        WriteExtension(root, "Default", "not-a-store-id", "1.0.0", "Bogus");
        Directory.CreateDirectory(Path.Combine(root, "Default", "Extensions", NewStoreId('c'), "9.9.9"));

        var found = ChromeExtensionImportPolicy.Discover(new[] { root });

        var candidate = Assert.Single(found);
        Assert.Equal("Chrome Fixture", candidate.Name);
        Assert.Equal("2.0.0", candidate.Version);
        Assert.EndsWith(Path.Combine("2.0.0"), candidate.FolderPath, StringComparison.Ordinal);
        Assert.Equal("Chrome", candidate.Browser);
        Assert.Equal(ExtensionPolicy.Fingerprint("Chrome Fixture", "2.0.0"), candidate.Fingerprint);
    }

    [Fact]
    public void Dedupes_the_same_extension_across_profiles_by_store_id()
    {
        var root = TempFolder();
        var storeId = NewStoreId('a');
        WriteExtension(root, "Default", storeId, "1.0.0", "Shared");
        WriteExtension(root, "Profile 1", storeId, "1.0.0", "Shared");
        WriteExtension(root, "Profile 2", storeId, "1.1.0", "Shared");

        var found = ChromeExtensionImportPolicy.Discover(new[] { root });

        var candidate = Assert.Single(found);
        Assert.Equal("1.1.0", candidate.Version);
    }

    [Fact]
    public void Excludes_installed_fingerprints_and_honours_the_limit()
    {
        var root = TempFolder();
        WriteExtension(root, "Default", NewStoreId('a'), "1.0.0", "Keep");
        WriteExtension(root, "Default", NewStoreId('b'), "1.0.0", "Skip");

        var excluded = new[] { ExtensionPolicy.Fingerprint("Skip", "1.0.0") };
        var found = ChromeExtensionImportPolicy.Discover(new[] { root }, excluded);
        Assert.Equal("Keep", Assert.Single(found).Name);

        var limited = ChromeExtensionImportPolicy.Discover(new[] { root, root }, null, 1);
        Assert.Single(limited);
    }

    [Fact]
    public void Version_comparison_is_numeric_not_lexicographic()
    {
        Assert.True(ChromeExtensionImportPolicy.CompareVersions("1.10.0", "1.9.0") > 0);
        Assert.True(ChromeExtensionImportPolicy.CompareVersions("2.0.0", "1.99.99") > 0);
        Assert.Equal(0, ChromeExtensionImportPolicy.CompareVersions("1.0.0", "1.0.0"));
        Assert.True(ChromeExtensionImportPolicy.CompareVersions("weird", "1.0.0") != 0);
    }

    [Fact]
    public void Environment_override_replaces_standard_roots()
    {
        var root = TempFolder();
        var previous = Environment.GetEnvironmentVariable(ChromeExtensionImportPolicy.UserDataRootVariable);
        try
        {
            Environment.SetEnvironmentVariable(
                ChromeExtensionImportPolicy.UserDataRootVariable,
                root + ";" + Path.Combine(root, "second"));
            var roots = ChromeExtensionImportPolicy.DefaultUserDataRoots();
            Assert.Equal(2, roots.Count);
            Assert.Contains(root, roots, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(Path.Combine(root, "second"), roots, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ChromeExtensionImportPolicy.UserDataRootVariable, previous);
        }
    }

    private static void WriteExtension(
        string userDataRoot,
        string profile,
        string storeId,
        string version,
        string name)
    {
        var folder = Path.Combine(userDataRoot, profile, "Extensions", storeId, version);
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            Path.Combine(folder, "manifest.json"),
            $$"""
            {"manifest_version":3,"name":"{{name}}","version":"{{version}}"}
            """);
    }
}

public class ExtensionStoreTests
{
    private static InstalledExtension Record(string name, string version, string folder) =>
        InstalledExtension.Create(
            ExtensionManifest.Parse($$"""{"manifest_version":3,"name":"{{name}}","version":"{{version}}"}""")!,
            ExtensionSourceKind.Unpacked,
            folder,
            ExtensionPolicy.IdForUnpacked(folder),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    [Fact]
    public void Round_trips_installed_pending_and_tombstones()
    {
        var path = TempFile("extensions.json");
        var store = new ExtensionStore(path);
        var record = Record("Reader", "1.0.0", @"C:\ext\reader");
        record.Enabled = false;
        record.HostAccess = ExtensionHostAccess.SpecificSites;
        record.AllowedHosts = new List<string> { "Example.com", "example.com" };
        store.AddOrReplace(record);
        store.NoteTombstone("deadbeef", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        store.Save();

        var loaded = ExtensionStore.Load(path);
        var entry = Assert.Single(loaded.Entries);
        Assert.Equal(record.Id, entry.Id);
        Assert.False(entry.Enabled);
        Assert.Equal(ExtensionHostAccess.SpecificSites, entry.HostAccess);
        Assert.Equal(new[] { "example.com" }, entry.AllowedHosts);
        Assert.Equal(ExtensionPolicy.Fingerprint("Reader", "1.0.0"), entry.Fingerprint);
        Assert.Single(loaded.Tombstones);
    }

    [Fact]
    public void Migrates_the_legacy_bare_array_registry()
    {
        var folder = TempFolder();
        File.WriteAllText(
            Path.Combine(folder, "manifest.json"),
            """{"manifest_version":3,"name":"Legacy Reader","version":"2.1.0","description":"旧版"}""");
        var path = TempFile("extensions.json");
        File.WriteAllText(
            path,
            JsonSerializer.Serialize(new[]
            {
                new { folderPath = folder, name = "Legacy Reader", id = "webview-id-1", enabled = false, addedAtUnix = 1_760_000_000 },
            }));

        var store = ExtensionStore.Load(path);
        var entry = Assert.Single(store.Entries);
        Assert.Equal("Legacy Reader", entry.Name);
        Assert.Equal("2.1.0", entry.Version);
        Assert.Equal("webview-id-1", entry.WebViewId);
        Assert.False(entry.Enabled);
        Assert.Equal(1_760_000_000_000, entry.InstalledAtMs);
        Assert.Equal(ExtensionPolicy.IdForUnpacked(folder), entry.Id);
    }

    [Fact]
    public void Legacy_record_with_missing_folder_keeps_a_diagnostic_entry()
    {
        var path = TempFile("extensions.json");
        File.WriteAllText(
            path,
            """[{"folderPath":"C:\\gone\\ext","name":"Gone","id":"x","enabled":true,"addedAtUnix":1}]""");

        var store = ExtensionStore.Load(path);
        var entry = Assert.Single(store.Entries);
        Assert.Equal("Gone", entry.Name);
        Assert.Contains("manifest", entry.LastError);
    }

    [Fact]
    public void Removing_records_a_tombstone_and_prunes_expired_ones()
    {
        var path = TempFile("extensions.json");
        var store = new ExtensionStore(path);
        var recorded = Record("Reader", "1.0.0", @"C:\ext\reader");
        store.AddOrReplace(recorded);

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.True(store.Remove(recorded.Id, now));
        Assert.Empty(store.Entries);
        Assert.Single(store.Tombstones);

        store.PruneTombstones(now + ExtensionPolicy.TombstoneRetentionMs + 1);
        Assert.Empty(store.Tombstones);
    }

    [Fact]
    public void Pending_records_disappear_once_the_extension_is_installed()
    {
        var path = TempFile("extensions.json");
        var store = new ExtensionStore(path);
        var remote = new InstalledExtension
        {
            Id = "a".PadRight(32, 'a'),
            Name = "Reader",
            Version = "1.0.0",
            Fingerprint = ExtensionPolicy.Fingerprint("Reader", "1.0.0"),
            Source = ExtensionSourceKind.Packaged,
            Enabled = false,
            InstalledAtMs = 100,
            UpdatedAtMs = 100,
        };
        store.ReplacePending(new[] { remote });
        Assert.Single(store.Pending);

        var local = Record("Reader", "1.0.0", @"C:\ext\reader");
        store.AddOrReplace(local);
        Assert.Empty(store.Pending);
        Assert.False(local.Enabled);
    }
}

public class ExtensionPackageTests
{
    [Fact]
    public void Installs_a_zip_with_a_nested_root_folder()
    {
        var package = TempFile("reader.zip");
        using (var archive = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "reader-1.0/manifest.json",
                """{"manifest_version":3,"name":"Reader","version":"1.0"}""");
            WriteEntry(archive, "reader-1.0/inject.js", "console.log('hi');");
        }

        var destination = TempFolder();
        var result = ExtensionPackage.Install(package, destination, out var error);

        Assert.NotNull(result);
        Assert.Equal(string.Empty, error);
        Assert.Equal("Reader", result!.Manifest.Name);
        Assert.True(File.Exists(Path.Combine(result.FolderPath, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(result.FolderPath, "inject.js")));
        Assert.Equal(ExtensionPolicy.IdForPackage("Reader", "reader.zip"), Path.GetFileName(result.FolderPath));
    }

    [Fact]
    public void Strips_the_crx_header_before_extracting()
    {
        var zipBytes = BuildZip(("manifest.json", """{"manifest_version":3,"name":"Packed","version":"2.0"}"""));
        var crx = TempFile("packed.crx");
        using (var stream = File.Create(crx))
        {
            stream.Write(Encoding.ASCII.GetBytes("Cr24"));
            stream.Write(new byte[] { 3, 0, 0, 0, 40, 0, 0, 0 });
            stream.Write(new byte[36]);
            stream.Write(zipBytes);
        }

        var destination = TempFolder();
        var result = ExtensionPackage.Install(crx, destination, out var error);

        Assert.NotNull(result);
        Assert.Equal(string.Empty, error);
        Assert.Equal("Packed", result!.Manifest.Name);
    }

    [Fact]
    public void Rejects_a_package_without_a_manifest()
    {
        var package = TempFile("empty.zip");
        using (var archive = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "readme.txt", "nothing here");
        }

        var result = ExtensionPackage.Install(package, TempFolder(), out var error);
        Assert.Null(result);
        Assert.Contains("manifest.json", error);
    }

    [Fact]
    public void Rejects_parent_directory_entries()
    {
        var package = TempFile("evil.zip");
        using (var archive = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "../escape.txt", "x");
            WriteEntry(archive, "manifest.json", """{"manifest_version":3,"name":"Evil","version":"1.0"}""");
        }

        var destination = TempFolder();
        var result = ExtensionPackage.Install(package, destination, out var error);
        Assert.Null(result);
        Assert.Contains("越界", error);
        Assert.False(File.Exists(Path.Combine(destination, "..", "escape.txt")));
    }

    private static byte[] BuildZip(params (string Name, string Content)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                WriteEntry(archive, name, content);
            }
        }

        return buffer.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}

public class ExtensionSyncTests
{
    private static readonly string MacID = new string('a', 32);
    private static readonly string WinID = new string('b', 32);

    [Fact]
    public void Payload_uses_cross_platform_wire_names()
    {
        var store = new ExtensionStore(TempFile("extensions.json"));
        var record = InstalledExtension.Create(
            ExtensionManifest.Parse("""{"manifest_version":3,"name":"Reader","version":"1.2.0"}""")!,
            ExtensionSourceKind.UserScript,
            @"C:\ext\reader",
            ExtensionPolicy.IdForUnpacked(@"C:\ext\reader"),
            1234);
        record.HostAccess = ExtensionHostAccess.SpecificSites;
        store.AddOrReplace(record);

        var payload = ExtensionSyncPolicy.BuildPayload(store, 4321);
        var extensions = Assert.IsType<List<Dictionary<string, object?>>>(payload["extensions"]);
        var entry = Assert.Single(extensions);
        Assert.Equal("user_script", entry["source"]);
        Assert.Equal("on_specific_sites", entry["hostAccess"]);
        Assert.Equal(4321L, payload["updatedAt"]);

        var parsed = ExtensionSyncPolicy.Parse(JsonSerializer.Serialize(payload, JsonStore.Options), 5000);
        var roundTripped = Assert.Single(parsed.Extensions);
        Assert.Equal(ExtensionSourceKind.UserScript, roundTripped.Source);
        Assert.Equal(ExtensionHostAccess.SpecificSites, roundTripped.HostAccess);
    }

    [Fact]
    public void Merge_collapses_the_same_extension_from_two_devices()
    {
        var now = 1_765_000_000_000L;
        var fingerprint = ExtensionPolicy.Fingerprint("Dark Reader", "4.9.1");

        var local = new ExtensionSyncPayload
        {
            Extensions =
            {
                new ExtensionSyncRecord
                {
                    Id = MacID,
                    Name = "Dark Reader",
                    Version = "4.9.1",
                    Enabled = true,
                    Fingerprint = fingerprint,
                    InstalledAtMs = 1_760_000_000_000,
                    UpdatedAtMs = 1_760_000_100_000,
                },
            },
            Tombstones = { new ExtensionSyncTombstone { Id = "c".PadRight(32, 'c'), DeletedAtMs = 1_760_000_200_000 } },
            UpdatedAtMs = 1_760_000_100_000,
        };

        var remote = new ExtensionSyncPayload
        {
            Extensions =
            {
                new ExtensionSyncRecord
                {
                    Id = WinID,
                    Name = "dark reader",
                    Version = "4.9.1",
                    Enabled = false,
                    HostAccess = ExtensionHostAccess.SpecificSites,
                    AllowedHosts = { "example.com" },
                    Fingerprint = fingerprint,
                    InstalledAtMs = 1_760_000_000_000,
                    UpdatedAtMs = 1_760_000_300_000,
                },
            },
            Tombstones = { new ExtensionSyncTombstone { Id = "d".PadRight(32, 'd'), DeletedAtMs = now - ExtensionPolicy.TombstoneRetentionMs - 1 } },
            UpdatedAtMs = 1_760_000_300_000,
        };

        var merged = ExtensionSyncPolicy.Merge(local, remote, now);
        var winner = Assert.Single(merged.Extensions);
        Assert.Equal(WinID, winner.Id);
        Assert.False(winner.Enabled);
        Assert.Equal(ExtensionHostAccess.SpecificSites, winner.HostAccess);
        Assert.Equal(new[] { "example.com" }, winner.AllowedHosts);
        Assert.Equal(new[] { "c".PadRight(32, 'c') }, merged.Tombstones.Select(item => item.Id));
        Assert.True(merged.UpdatedAtMs >= now);
    }

    [Fact]
    public void Merge_keeps_local_on_exact_ties_and_clamps_unknown_enums()
    {
        var now = 1_765_000_000_000L;
        var record = new ExtensionSyncRecord
        {
            Id = "e".PadRight(32, 'e'),
            Name = "Reader",
            Version = "1.0.0",
            Source = ExtensionSourceKind.Packaged,
            InstalledAtMs = 1_760_000_000_000,
            UpdatedAtMs = 1_760_000_100_000,
        };

        var parsed = ExtensionSyncPolicy.Parse("""
            {"extensions":[{"id":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","name":"Reader","version":"1.0.0",
             "source":"warehouse","hostAccess":"sometimes","updatedAt":1760000100000}]}
            """, now);
        var merged = ExtensionSyncPolicy.Merge(
            new ExtensionSyncPayload { Extensions = { record } },
            parsed,
            now);

        var winner = Assert.Single(merged.Extensions);
        Assert.Equal(ExtensionSourceKind.Unpacked, parsed.Extensions[0].Source);
        Assert.Equal(ExtensionHostAccess.AllSites, parsed.Extensions[0].HostAccess);
        Assert.Equal(record.Id, winner.Id);
    }

    [Fact]
    public void Apply_matches_by_fingerprint_and_queues_unknown_extensions()
    {
        var store = new ExtensionStore(TempFile("extensions.json"));
        var local = InstalledExtension.Create(
            ExtensionManifest.Parse("""{"manifest_version":3,"name":"Dark Reader","version":"4.9.1"}""")!,
            ExtensionSourceKind.Unpacked,
            @"C:\ext\dark",
            ExtensionPolicy.IdForUnpacked(@"C:\ext\dark"),
            1_760_000_000_000);
        local.Enabled = true;
        local.UpdatedAtMs = 1_760_000_100_000;
        store.AddOrReplace(local);

        var payload = new ExtensionSyncPayload
        {
            Extensions =
            {
                new ExtensionSyncRecord
                {
                    Id = MacID,
                    Name = "Dark Reader",
                    Version = "4.9.1",
                    Enabled = false,
                    AllowInPrivate = true,
                    Fingerprint = ExtensionPolicy.Fingerprint("Dark Reader", "4.9.1"),
                    InstalledAtMs = 1_760_000_000_000,
                    UpdatedAtMs = 1_760_000_400_000,
                },
                new ExtensionSyncRecord
                {
                    Id = "f".PadRight(32, 'f'),
                    Name = "Only On Mac",
                    Version = "3.0.0",
                    Source = ExtensionSourceKind.BuiltIn,
                    Fingerprint = ExtensionPolicy.Fingerprint("Only On Mac", "3.0.0"),
                    InstalledAtMs = 1_760_000_000_000,
                    UpdatedAtMs = 1_760_000_400_000,
                },
            },
            UpdatedAtMs = 1_760_000_400_000,
        };

        var result = ExtensionSyncPolicy.Apply(store, payload, 1_765_000_000_000);

        Assert.True(result.Changed);
        Assert.Equal(1, result.Applied);
        Assert.Equal(1, result.Pending);
        Assert.False(local.Enabled);
        Assert.True(local.AllowInPrivate);
        Assert.Equal("Only On Mac", store.Pending[0].Name);
        Assert.True(store.Pending[0].IsPending);
    }

    [Fact]
    public void Apply_ignores_older_remote_records_and_remote_tombstones()
    {
        var store = new ExtensionStore(TempFile("extensions.json"));
        var local = InstalledExtension.Create(
            ExtensionManifest.Parse("""{"manifest_version":3,"name":"Keep","version":"1.0"}""")!,
            ExtensionSourceKind.Unpacked,
            @"C:\ext\keep",
            ExtensionPolicy.IdForUnpacked(@"C:\ext\keep"),
            1_760_000_000_000);
        local.UpdatedAtMs = 1_760_000_500_000;
        store.AddOrReplace(local);

        var payload = new ExtensionSyncPayload
        {
            Extensions =
            {
                new ExtensionSyncRecord
                {
                    Id = local.Id,
                    Name = "Keep",
                    Version = "1.0",
                    Enabled = false,
                    UpdatedAtMs = 1_760_000_100_000,
                },
            },
            Tombstones = { new ExtensionSyncTombstone { Id = local.Id, DeletedAtMs = 1_760_000_600_000 } },
            UpdatedAtMs = 1_760_000_600_000,
        };

        var result = ExtensionSyncPolicy.Apply(store, payload, 1_765_000_000_000);
        Assert.Equal(0, result.Applied);
        Assert.Single(store.Entries);
        Assert.True(store.Entries[0].Enabled);
        // The remote tombstone is adopted so the removal keeps propagating, but it never
        // uninstalls an extension that is already installed here.
        Assert.True(result.Changed);
        Assert.Equal(new[] { local.Id }, store.Tombstones.Select(item => item.Id));
    }

    [Fact]
    public void Pending_records_travel_back_out_so_other_devices_are_not_erased()
    {
        var store = new ExtensionStore(TempFile("extensions.json"));
        var pending = new InstalledExtension
        {
            Id = new string('p', 32),
            Name = "Remote Only",
            Version = "1.0.0",
            Source = ExtensionSourceKind.Packaged,
            Fingerprint = ExtensionPolicy.Fingerprint("Remote Only", "1.0.0"),
            InstalledAtMs = 1_760_000_000_000,
            UpdatedAtMs = 1_760_000_100_000,
            IsPending = true,
        };
        store.ReplacePending(new[] { pending });

        var payload = ExtensionSyncPolicy.BuildPayload(store, 1_760_000_200_000);
        var parsed = ExtensionSyncPolicy.Parse(
            JsonSerializer.Serialize(payload, JsonStore.Options),
            1_760_000_200_000);

        var record = Assert.Single(parsed.Extensions);
        Assert.Equal(pending.Id, record.Id);
        Assert.Equal(new[] { pending.Id }, store.Pending.Select(item => item.Id));

        // A round-trip merge keeps it pending rather than turning it into an install.
        var merged = ExtensionSyncPolicy.Merge(parsed, parsed, 1_760_000_200_000);
        ExtensionSyncPolicy.Apply(store, merged, 1_760_000_200_000);
        Assert.Empty(store.Entries);
        Assert.Single(store.Pending);
    }

    /// <summary>
    /// Golden fixtures are generated/verified by `core/test/sync-policy.test.mjs`; both clients must
    /// merge them to the same payload or the same account would drift per machine.
    /// </summary>
    [Fact]
    public void Golden_fixtures_merge_like_the_shared_policy()
    {
        var directory = FixtureDirectory();
        string Read(string name) => File.ReadAllText(Path.Combine(directory, name));

        var now = 1_765_000_000_000L;
        var local = ExtensionSyncPolicy.Parse(Read("local.json"), now);
        var remote = ExtensionSyncPolicy.Parse(Read("remote.json"), now);
        var merged = ExtensionSyncPolicy.Merge(local, remote, now);

        var encoded = JsonSerializer.Serialize(
            ExtensionSyncPolicy.EncodePayload(merged), JsonStore.Options);
        using var encodedDocument = JsonDocument.Parse(encoded);
        using var goldenDocument = JsonDocument.Parse(Read("merged.json"));
        Assert.True(
            JsonElement.DeepEquals(encodedDocument.RootElement, goldenDocument.RootElement),
            "merged payload differs from the shared golden fixture: " + encoded);
    }

    [Fact]
    public void Merged_fixture_applies_by_fingerprint_and_keeps_unknown_as_pending()
    {
        var directory = FixtureDirectory();
        string Read(string name) => File.ReadAllText(Path.Combine(directory, name));

        var now = 1_765_000_000_000L;
        var local = ExtensionSyncPolicy.Parse(Read("local.json"), now);
        var remote = ExtensionSyncPolicy.Parse(Read("remote.json"), now);
        var merged = ExtensionSyncPolicy.Merge(local, remote, now);

        var store = new ExtensionStore(TempFile("extensions.json"));
        foreach (var record in local.Extensions)
        {
            store.AddOrReplace(ToInstalled(record));
        }

        var result = ExtensionSyncPolicy.Apply(store, merged, now);

        Assert.True(result.Changed);
        Assert.Equal(1, result.Applied);
        Assert.Equal(1, result.Pending);

        // The Windows copy keeps its path-derived id but adopts the newer macOS choices.
        var darkReader = store.FindById("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")!;
        Assert.False(darkReader.Enabled);
        Assert.True(darkReader.AllowInPrivate);
        Assert.Equal(ExtensionHostAccess.SpecificSites, darkReader.HostAccess);
        Assert.Equal(new[] { "example.com" }, darkReader.AllowedHosts);
        Assert.Empty(darkReader.BlockedHosts);

        // The untouched record keeps its state; the remote-only one is queued, not installed.
        var builtIn = store.FindById("ext-dark-reader")!;
        Assert.True(builtIn.Enabled);
        Assert.Equal("dddddddddddddddddddddddddddddddd", store.Pending.Single().Id);
        Assert.Equal(
            new[] { "cccccccccccccccccccccccccccccccc" },
            store.Tombstones.Select(item => item.Id));
    }

    /// <summary>
    /// Generated table verified by the JS and macOS tests as well (overlapping ids, fingerprint
    /// collisions, equal timestamps, tombstone edges). Any merge divergence fails on every client.
    /// </summary>
    [Fact]
    public void Generated_case_table_matches_the_shared_policy()
    {
        var path = Path.Combine(FixtureDirectory(), "cases.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var cases = document.RootElement.GetProperty("cases");
        Assert.True(cases.GetArrayLength() >= 20);

        foreach (var entry in cases.EnumerateArray())
        {
            var name = entry.GetProperty("name").GetString();
            var now = entry.GetProperty("now").GetInt64();
            var local = ExtensionSyncPolicy.Parse(entry.GetProperty("local").GetRawText(), now);
            var remote = ExtensionSyncPolicy.Parse(entry.GetProperty("remote").GetRawText(), now);
            var merged = ExtensionSyncPolicy.EncodePayload(
                ExtensionSyncPolicy.Merge(local, remote, now));
            var actual = JsonSerializer.Serialize(merged, JsonStore.Options);

            using var actualDocument = JsonDocument.Parse(actual);
            Assert.True(
                JsonElement.DeepEquals(actualDocument.RootElement, entry.GetProperty("merged")),
                $"case {name} diverged: {actual}");
        }
    }

    private static InstalledExtension ToInstalled(ExtensionSyncRecord record) => new()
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
        Fingerprint = record.Fingerprint,
        InstalledAtMs = record.InstalledAtMs,
        UpdatedAtMs = record.UpdatedAtMs,
    };

    private static string FixtureDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "core", "spec", "fixtures", "extension-sync");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("core/spec/fixtures/extension-sync is missing");
    }
}
