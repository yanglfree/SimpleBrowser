using System.Globalization;
using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;
using ZhuoBrowser.Core.Storage;
using ZhuoBrowser.Core.Suggestions;
using Xunit;

namespace ZhuoBrowser.Core.Tests;

public class TabResidencyTests
{
    private static TabResidencyCandidate Tab(string id, bool home = false, long ticks = 0) => new(id, home, ticks);

    [Fact]
    public void Resident_mode_keeps_every_page_alive_by_default()
    {
        var tabs = new[] { Tab("a", ticks: 1), Tab("b", ticks: 2), Tab("c", ticks: 3) };
        var plan = TabResidencyPolicy.Evaluate(tabs, "a", budget: 1);

        Assert.Equal(3, plan.KeepAlive.Count);
        Assert.Empty(plan.Hibernate);
        Assert.Equal(3, plan.EffectiveBudget);
    }

    [Fact]
    public void Hibernation_keeps_active_plus_most_recent_within_budget()
    {
        var tabs = new[] { Tab("a", ticks: 1), Tab("b", ticks: 2), Tab("c", ticks: 3), Tab("d", ticks: 4) };
        var plan = TabResidencyPolicy.Evaluate(tabs, "a", budget: 2, hibernationEnabled: true);

        Assert.Contains("a", plan.KeepAlive);
        Assert.Contains("d", plan.KeepAlive);
        Assert.Contains("b", plan.Hibernate);
        Assert.Contains("c", plan.Hibernate);
    }

    [Fact]
    public void Home_tabs_do_not_consume_a_live_slot()
    {
        var tabs = new[] { Tab("home", home: true), Tab("a", ticks: 1), Tab("b", ticks: 2) };
        var plan = TabResidencyPolicy.Evaluate(tabs, "home", budget: 2, hibernationEnabled: true);

        Assert.Contains("a", plan.KeepAlive);
        Assert.Contains("b", plan.KeepAlive);
        Assert.DoesNotContain("home", plan.Hibernate);
    }

    [Fact]
    public void Critical_pressure_freezes_even_in_resident_mode()
    {
        var tabs = new[] { Tab("a", ticks: 1), Tab("b", ticks: 2), Tab("c", ticks: 3) };
        var plan = TabResidencyPolicy.Evaluate(
            tabs, "a", hibernationEnabled: false, pressure: MemoryPressureLevel.Critical);

        Assert.Contains("a", plan.KeepAlive);
        Assert.Equal(1, plan.EffectiveBudget);
        Assert.Equal(2, plan.Hibernate.Count);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(4, 4)]
    [InlineData(99, 8)]
    public void Budget_clamps_and_derates(int requested, int expected)
    {
        Assert.Equal(expected, TabResidencyPolicy.EffectiveBudget(requested));
        Assert.Equal(1, TabResidencyPolicy.EffectiveBudget(requested, MemoryPressureLevel.Critical));
    }

    [Fact]
    public void Restore_policy_uses_snapshot_age_thresholds()
    {
        Assert.Equal(TabRestoreStrategy.ReuseLive, TabRestorePolicy.Evaluate(true, true, 999).Strategy);
        Assert.Equal(TabRestoreStrategy.Reload, TabRestorePolicy.Evaluate(false, false, 0).Strategy);
        Assert.Equal(TabRestoreStrategy.RestoreScroll, TabRestorePolicy.Evaluate(false, true, 60).Strategy);

        var stale = TabRestorePolicy.Evaluate(false, true, 20 * 60);
        Assert.Equal(TabRestoreStrategy.RestoreScrollMarkedStale, stale.Strategy);
        Assert.True(stale.ShowsStaleBadge);

        var expired = TabRestorePolicy.Evaluate(false, true, 2 * 60 * 60);
        Assert.Equal(TabRestoreStrategy.RestoreThenRefresh, expired.Strategy);
        Assert.True(expired.RefreshesAfterRestore);
    }
}

public class ZoomAndSecurityTests
{
    [Fact]
    public void Zoom_steps_clamp_and_round()
    {
        Assert.Equal(1.1, SiteZoomPolicy.StepUp(1.0));
        Assert.Equal(0.9, SiteZoomPolicy.StepDown(1.0));
        Assert.Equal(SiteZoomPolicy.MaxZoom, SiteZoomPolicy.StepUp(SiteZoomPolicy.MaxZoom));
        Assert.Equal(SiteZoomPolicy.MinZoom, SiteZoomPolicy.StepDown(SiteZoomPolicy.MinZoom));
        Assert.Equal(1.3, SiteZoomPolicy.Clamp(1.26));
        Assert.Equal("110%", SiteZoomPolicy.Label(1.1));
    }

    [Fact]
    public void Zoom_resolves_site_override_then_default()
    {
        var overrides = new Dictionary<string, double> { ["example.com"] = 1.5 };
        Assert.Equal(1.5, SiteZoomPolicy.Resolve("https://example.com/a", overrides, 1.0));
        Assert.Equal(1.0, SiteZoomPolicy.Resolve("https://other.test/", overrides, 1.0));
        Assert.Equal(1.2, SiteZoomPolicy.Resolve("https://other.test/", overrides, 1.2));

        var normalized = SiteZoomPolicy.Normalize(overrides.Concat(new[]
        {
            new KeyValuePair<string, double>("same.test", 1.0),
            new KeyValuePair<string, double>("bad.test", double.NaN),
        }));
        Assert.Single(normalized);
    }

    [Fact]
    public void Settings_remember_and_forget_site_zoom()
    {
        var settings = BrowserSettings.Normalize(new BrowserSettings());
        settings.RememberZoom("https://example.com/a", 1.4);
        Assert.Equal(1.4, settings.ZoomFor("https://example.com/b"));

        settings.RememberZoom("https://example.com/a", 1.0);
        Assert.Empty(settings.SiteZoomLevels);
    }

    [Theory]
    [InlineData("http://example.com/a", "https://example.com/a")]
    [InlineData("http://example.com:80/a", "https://example.com/a")]
    [InlineData("http://localhost:3000/", null)]
    [InlineData("http://127.0.0.1/", null)]
    [InlineData("http://192.168.1.10/", null)]
    [InlineData("http://intranet/", null)]
    [InlineData("http://example.com:8080/", null)]
    [InlineData("https://example.com/", null)]
    public void Https_upgrade_skips_hosts_that_cannot_answer(string input, string? expected) =>
        Assert.Equal(expected, SecurityPolicy.UpgradeToHttps(input));

    [Fact]
    public void Security_mapping_and_clear_scope_are_stable()
    {
        Assert.Equal(3, SecurityPolicy.WebViewTrackingLevel(TrackingPreventionLevel.Strict));
        Assert.Equal(BrowsingDataKinds.None, SecurityPolicy.ClearOnExitKinds(false));
        Assert.True(SecurityPolicy.ClearOnExitKinds(true).HasFlag(BrowsingDataKinds.Cookies));
        Assert.True(SecurityPolicy.AllKinds().HasFlag(BrowsingDataKinds.History));
    }

    [Fact]
    public void Favicon_fallback_is_stable_per_host()
    {
        Assert.Equal("example.com.png", FaviconPolicy.CacheFileName(" Example.COM "));
        Assert.Equal(FaviconPolicy.ColorIndex("example.com"), FaviconPolicy.ColorIndex("example.com"));
        Assert.NotEqual(FaviconPolicy.ColorIndex("example.com"), FaviconPolicy.ColorIndex("other.test"));
        Assert.Equal("卓", FaviconPolicy.Monogram("", "卓阅.test"));
        Assert.Equal("E", FaviconPolicy.Monogram("Example", "example.com"));
        Assert.Equal(
            "https://example.com/favicon.ico",
            FaviconPolicy.ConventionalIconUrl("https://example.com/a/b"));
    }
}

public class DownloadTests
{
    [Fact]
    public void File_names_are_sanitized_and_made_unique()
    {
        Assert.Equal("a_b.mp4", DownloadPolicy.SanitizeFileName("a:b.mp4"));
        Assert.Equal("download", DownloadPolicy.SanitizeFileName("  "));
        Assert.Equal("x (1).zip", DownloadPolicy.UniqueName("x.zip", name => name != "x (1).zip"));
    }

    [Fact]
    public void Dangerous_file_types_are_flagged_for_confirmation()
    {
        Assert.True(DownloadPolicy.IsPotentiallyDangerous("setup.exe"));
        Assert.True(DownloadPolicy.IsPotentiallyDangerous("REPORT.MSI"));
        Assert.True(DownloadPolicy.IsPotentiallyDangerous("invoice.js"));
        Assert.False(DownloadPolicy.IsPotentiallyDangerous("readme.pdf"));
        Assert.False(DownloadPolicy.IsPotentiallyDangerous("photo.jpeg"));
        Assert.False(DownloadPolicy.IsPotentiallyDangerous(null));
    }

    [Fact]
    public void Guess_and_format_helpers_are_sane()
    {
        Assert.Equal("report.pdf", DownloadPolicy.GuessFileName("https://example.com/files/report.pdf?token=1"));
        Assert.Equal("1.0 MB", DownloadPolicy.FormatBytes(1024 * 1024));
        Assert.Equal("512 B", DownloadPolicy.FormatBytes(512));
    }

    [Fact]
    public void Cancelled_state_is_terminal()
    {
        Assert.Equal(DownloadState.Cancelled,
            DownloadPolicy.Apply(DownloadState.Cancelled, DownloadState.Downloading));
        Assert.Equal(DownloadState.Completed,
            DownloadPolicy.Apply(DownloadState.Completed, DownloadState.Failed));
    }

    [Fact]
    public void Download_store_round_trips_and_clears_finished_rows()
    {
        var path = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");
        var store = new DownloadStore(path);
        var record = store.Add(new DownloadRecord
        {
            SourceUrl = "https://example.com/a.zip",
            FileName = "a.zip",
            FilePath = Path.Combine(Path.GetTempPath(), "a.zip"),
            State = DownloadState.Completed,
            TotalBytes = 2048,
            ReceivedBytes = 2048,
        });

        store.Save();
        var loaded = DownloadStore.Load(path);
        Assert.Single(loaded.Entries);
        Assert.Equal(record.Id, loaded.Entries[0].Id);
        Assert.Equal(1.0, loaded.Entries[0].Progress);

        Assert.Equal(1, loaded.ClearCompleted());
        Assert.Empty(loaded.Entries);
    }
}

public class BookmarkFolderTests
{
    [Fact]
    public void Legacy_flat_array_still_loads()
    {
        var path = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,
            "[{\"url\":\"https://example.com\",\"title\":\"Example\",\"addedAtUnix\":1}]");

        var store = BookmarkStore.Load(path);
        Assert.Single(store.Entries);
        Assert.Equal("Example", store.Entries[0].Title);
        Assert.Empty(store.Folders);
    }

    [Fact]
    public void Folders_move_and_delete_keep_bookmarks()
    {
        var path = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");
        var store = new BookmarkStore(path);
        var folder = store.CreateFolder("工作");
        Assert.NotNull(folder);

        store.Add("https://a.test/", "A", folder!.Id);
        store.Add("https://b.test/", "B");
        Assert.Equal("工作", store.FolderName(folder.Id));

        store.Move("https://b.test/", folder.Id);
        Assert.Equal(folder.Id, store.Find("https://b.test/")!.FolderId);

        store.DeleteFolder(folder.Id);
        Assert.All(store.Entries, entry => Assert.Equal(string.Empty, entry.FolderId));
        Assert.Equal(2, store.Entries.Count);
    }

    [Fact]
    public void Favorites_keep_order_and_survive_a_reload()
    {
        var path = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");
        var store = new BookmarkStore(path);
        store.Add("https://one.test/", "One", favorite: true);
        store.Add("https://two.test/", "Two", favorite: true);
        Assert.Equal(2, store.Favorites.Count);
        Assert.True(store.ReorderFavorite("https://two.test/", -1));
        Assert.Equal("https://two.test/", store.Favorites[0].Url);

        store.Save();
        var loaded = BookmarkStore.Load(path);
        Assert.Equal("https://two.test/", loaded.Favorites[0].Url);
        Assert.Equal(2, loaded.Favorites.Count);
    }

    [Fact]
    public void Normalize_drops_duplicates_and_orphan_folders()
    {
        var path = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");
        var store = new BookmarkStore(path,
            new List<Bookmark>
            {
                new() { Url = "https://a.test/", Title = "A", FolderId = "missing" },
                new() { Url = "https://a.test/", Title = "A again" },
                new() { Url = " ", Title = "blank" },
            },
            new List<BookmarkFolder> { new() { Id = "f", Name = "  " } });

        Assert.True(store.Normalize());
        Assert.Single(store.Entries);
        Assert.Equal(string.Empty, store.Entries[0].FolderId);
        Assert.Empty(store.Folders);
    }
}

public class SettingsAndSessionTests
{
    [Fact]
    public void Profile_names_normalize_and_map_to_stable_runtime_keys()
    {
        Assert.Equal("工作 - 项目", ProfilePolicy.Sanitize("  工作 / 项目  "));
        Assert.Equal(ProfilePolicy.DefaultName, ProfilePolicy.Sanitize("   "));

        var profiles = ProfilePolicy.NormalizeList(new[] { "默认", "工作", "工作", "  " });
        Assert.Equal(2, profiles.Count);
        Assert.Contains("工作", profiles);
        Assert.Equal("默认", ProfilePolicy.ResolveActive("不存在", profiles));
        Assert.Equal("工作", ProfilePolicy.ResolveActive("工作", profiles));
        Assert.Null(ProfilePolicy.RuntimeProfileName("默认"));
        Assert.NotNull(ProfilePolicy.RuntimeProfileName("工作"));
        Assert.NotEqual(
            ProfilePolicy.RuntimeProfileName("工作"),
            ProfilePolicy.RuntimeProfileName("生活"));
        Assert.Equal(
            ProfilePolicy.RuntimeProfileName("工作"),
            ProfilePolicy.RuntimeProfileName("工作"));
        Assert.True(ProfilePolicy.CanCreate("生活", profiles));
        Assert.False(ProfilePolicy.CanCreate("工作", profiles));
    }

    [Fact]
    public void New_settings_fields_normalize()
    {
        var settings = BrowserSettings.Normalize(new BrowserSettings
        {
            LiveTabBudget = -4,
            DefaultZoom = 9,
            WallpaperMode = WallpaperMode.Custom,
            WallpaperPath = "  ",
            TrackingPrevention = (TrackingPreventionLevel)42,
            SiteZoomLevels = new Dictionary<string, double> { ["a.test"] = 2.5, [""] = 1.4 },
            Profiles = new List<string> { " 默认 ", "工作", "工作", "" },
            ActiveProfile = "工作",
        });

        Assert.Equal(2, settings.Profiles.Count);
        Assert.Equal("工作", settings.ActiveProfile);

        Assert.Equal(BrowserSettings.MinLiveTabBudget, settings.LiveTabBudget);
        Assert.Equal(SiteZoomPolicy.MaxZoom, settings.DefaultZoom);
        Assert.Equal(WallpaperMode.None, settings.WallpaperMode);
        Assert.Equal(TrackingPreventionLevel.Balanced, settings.TrackingPrevention);
        Assert.Single(settings.SiteZoomLevels);
        Assert.False(settings.TabHibernationEnabled);
        Assert.True(settings.AlwaysUseSecureConnections);
        Assert.True(settings.AutofillEnabled);
    }

    [Fact]
    public void Local_files_do_not_display_the_scheme_as_a_host()
    {
        Assert.Equal("本地文件", UrlPolicy.DisplayHost("file:///C:/Users/me/a.html"));
        Assert.Equal("数据页面", UrlPolicy.DisplayHost("data:text/html,hello"));
    }

    [Fact]
    public void Favorite_grid_is_bounded_and_drops_the_oldest_slot()
    {
        var path = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");
        var store = new BookmarkStore(path);
        for (var index = 0; index < BookmarkStore.MaxFavorites + 2; index++)
        {
            store.Add($"https://{index}.test/", "Site " + index, favorite: true);
        }

        Assert.Equal(BookmarkStore.MaxFavorites, store.Favorites.Count);
        // The newest favorite is always visible; the cap trims an older slot instead.
        Assert.Contains(store.Favorites, entry => entry.Url == $"https://{BookmarkStore.MaxFavorites + 1}.test/");
    }

    [Fact]
    public void Session_preserves_a_two_pane_split_layout()
    {
        var snapshot = new SessionSnapshot
        {
            Tabs = new List<TabSnapshot>
            {
                new() { Url = "https://left.test/", Pane = 0 },
                new() { Url = "https://right.test/", Pane = 1 },
            },
            SplitEnabled = true,
            ActivePane = 1,
        }.Sanitized();

        Assert.True(snapshot.SplitEnabled);
        Assert.Equal(1, snapshot.ActivePane);
        Assert.Equal(0, snapshot.Tabs[0].Pane);
        Assert.Equal(1, snapshot.Tabs[1].Pane);

        var broken = new SessionSnapshot
        {
            Tabs = new List<TabSnapshot> { new() { Url = "https://only.test/", Pane = 0 } },
            SplitEnabled = true,
        }.Sanitized();
        Assert.False(broken.SplitEnabled);
    }

    [Fact]
    public void Session_keeps_pinned_zoom_scroll_and_closed_tabs()
    {        var snapshot = new SessionSnapshot
        {
            Tabs = new List<TabSnapshot>
            {
                new() { Url = "https://a.test/", IsPinned = true, Zoom = 1.4, ScrollY = 120, ProfileName = "工作" },
                new() { Url = "https://private.test/", IsPrivate = true },
                new() { Url = "https://b.test/", Zoom = 99, ScrollY = -4 },
            },
            ActiveIndex = 99,
            ClosedTabs = new List<ClosedTabSnapshot>
            {
                new() { Url = "https://closed.test/", ClosedAtUnix = 2 },
                new() { Url = "https://private.test/", IsPrivate = true, ClosedAtUnix = 3 },
            },
        }.Sanitized();

        Assert.Equal(2, snapshot.Tabs.Count);
        Assert.True(snapshot.Tabs[0].IsPinned);
        Assert.Equal(1.4, snapshot.Tabs[0].Zoom);
        Assert.Equal(120, snapshot.Tabs[0].ScrollY);
        Assert.Equal("工作", snapshot.Tabs[0].ProfileName);
        Assert.Equal(SiteZoomPolicy.MaxZoom, snapshot.Tabs[1].Zoom);
        Assert.Equal(0, snapshot.Tabs[1].ScrollY);
        Assert.Equal(1, snapshot.ActiveIndex);
        Assert.Single(snapshot.ClosedTabs);
    }
}

public class ReadingListTests
{
    private const string Json = """
        {
          "title": "测试文章",
          "author": "测试作者",
          "canonicalUrl": "https://example.com/a",
          "sourceUrl": "https://example.com/a",
          "html": "<h1>测试文章</h1><p>这里的正文足够长，用来验证离线文章。</p><img src=\"images/image-0.png\">",
          "text": "测试文章 这里的正文足够长，用来验证离线文章。",
          "markdown": "# 测试文章",
          "images": [{ "index": 0, "url": "https://cdn.test/a.png", "fileName": "image-0.png" }]
        }
        """;

    [Fact]
    public void Capture_json_parses_and_cleans_for_offline_reading()
    {
        var payload = ReadingArticlePolicy.Parse(Json);
        Assert.NotNull(payload);
        Assert.True(payload!.HasContent);

        var article = ReadingArticlePolicy.CreateArticle(payload, 100);
        Assert.Equal("测试文章", article.Title);
        Assert.DoesNotContain("<h1", article.Html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://cdn.test/a.png", article.Html);
        Assert.Equal(100, article.CreatedAtUnix);
        Assert.False(article.IsRead);

        var html = ReadingArticlePolicy.BuildOfflineHtml(article);
        Assert.Contains("Content-Security-Policy", html);
        Assert.Contains("测试文章", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Unsafe_markup_is_stripped()
    {
        var cleaned = ReadingArticlePolicy.SanitizeHtml(
            "<p onclick=\"x()\">ok</p><script>alert(1)</script><a href=\"javascript:bad\">link</a>");
        Assert.DoesNotContain("onclick", cleaned, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", cleaned, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", cleaned, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Store_round_trips_and_replaces_by_url()
    {
        var path = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");
        var store = new ReadingListStore(path);
        var payload = ReadingArticlePolicy.Parse(Json)!;
        var article = store.AddOrReplace(ReadingArticlePolicy.CreateArticle(payload, 100));
        store.MarkRead(article.Id);
        store.Save();

        var reloaded = ReadingListStore.Load(path);
        Assert.Single(reloaded.Entries);
        Assert.True(reloaded.Entries[0].IsRead);
        Assert.Equal(0, reloaded.UnreadCount);

        var updated = reloaded.AddOrReplace(ReadingArticlePolicy.CreateArticle(payload, 200));
        Assert.Equal(article.Id, updated.Id);
        Assert.Single(reloaded.Entries);
        Assert.True(updated.IsRead);
        Assert.Equal("测试文章", reloaded.Find("https://example.com/a")?.Title);
    }

    [Fact]
    public void Search_matches_title_author_and_text()
    {
        var store = new ReadingListStore(Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json"));
        var payload = ReadingArticlePolicy.Parse(Json)!;
        store.AddOrReplace(ReadingArticlePolicy.CreateArticle(payload, 1));

        Assert.Single(store.Search("测试作者"));
        Assert.Single(store.Search("离线文章"));
        Assert.Empty(store.Search("不存在"));
    }
}

public class BingWallpaperTests
{
    private const string Json = """
        {
          "images": [
            {
              "startdate": "20241128",
              "fullstartdate": "202411281600",
              "title": "雪后的山谷",
              "copyright": "© Example",
              "urlbase": "/th?id=OHR.SnowValley_ZH-CN123"
            },
            {
              "startdate": "20241127",
              "title": "海边灯塔",
              "copyright": "",
              "urlbase": "/th?id=OHR.Lighthouse_ZH-CN456"
            }
          ]
        }
        """;

    [Fact]
    public void Archive_json_parses_into_download_urls()
    {
        var archive = BingWallpaperPolicy.ParseArchive(Json);
        Assert.Equal(2, archive.Count);
        Assert.Equal("20241128", archive[0].Date);
        Assert.Equal("雪后的山谷", archive[0].Title);
        Assert.Equal(
            "https://www.bing.com/th?id=OHR.SnowValley_ZH-CN123_1920x1080.jpg",
            archive[0].ImageUrl);
        Assert.Equal("2024年11月28日", BingWallpaperPolicy.DisplayDate("20241128"));
    }

    [Fact]
    public void Cache_names_are_stable_and_avoid_path_characters()
    {
        var name = BingWallpaperPolicy.CacheFileName("20241128", "/th?id=OHR.SnowValley_ZH-CN123");
        Assert.StartsWith("bing-20241128-", name);
        Assert.EndsWith(".jpg", name);
        Assert.DoesNotContain("/", name);
        Assert.Equal(name, BingWallpaperPolicy.CacheFileName("20241128", "/th?id=OHR.SnowValley_ZH-CN123"));
    }

    [Fact]
    public void Today_key_uses_the_feed_date_format()
    {
        Assert.Equal("20261129", BingWallpaperPolicy.TodayKey(new DateTime(2026, 11, 29)));
        Assert.Equal(8, BingWallpaperPolicy.TodayKey().Length);
    }

    [Fact]
    public void Archive_store_replaces_by_date_and_is_bounded()
    {
        var path = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");
        var store = new BingWallpaperStore(path);
        var archive = BingWallpaperPolicy.ParseArchive(Json);
        foreach (var wallpaper in archive)
        {
            store.AddOrReplace(new BingWallpaperRecord
            {
                Date = wallpaper.Date,
                Title = wallpaper.Title,
                ImageUrl = wallpaper.ImageUrl,
                FilePath = "C:\\cache\\" + wallpaper.Date + ".jpg",
                DownloadedAtUnix = 1,
            });
        }

        store.Save();
        var loaded = BingWallpaperStore.Load(path);
        Assert.Equal(2, loaded.Entries.Count);
        Assert.NotNull(loaded.Find("20241128"));
        Assert.Equal("雪后的山谷", loaded.Find("20241128")!.Title);
    }
}

public class DefaultBrowserTests
{
    [Fact]
    public void Command_quotes_the_executable_and_keeps_the_url_placeholder()
    {
        var command = DefaultBrowserPolicy.OpenCommand(@"C:\Program Files\ZhuoBrowser\ZhuoBrowser.exe");
        Assert.Equal(
            "\"C:\\Program Files\\ZhuoBrowser\\ZhuoBrowser.exe\" \"%1\"", command);
        Assert.True(DefaultBrowserPolicy.IsZhuoCommand(command));
        Assert.Equal(
            @"C:\Program Files\ZhuoBrowser\ZhuoBrowser.exe",
            DefaultBrowserPolicy.ExecutableFromCommand(command));
    }

    [Fact]
    public void Foreign_commands_are_not_treated_as_ours()
    {
        Assert.False(DefaultBrowserPolicy.IsZhuoCommand("\"C:\\Chrome\\chrome.exe\" \"%1\""));
        Assert.Null(DefaultBrowserPolicy.ExecutableFromCommand(""));
        Assert.Equal("ms-settings:defaultapps", DefaultBrowserPolicy.SettingsUri);
    }

    [Fact]
    public void A_moved_portable_build_is_no_longer_reported_as_registered()
    {
        var directory = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var current = Path.Combine(directory, "ZhuoBrowser.exe");
        File.WriteAllText(current, "stub");
        var command = DefaultBrowserPolicy.OpenCommand(current);

        Assert.True(DefaultBrowserPolicy.RegistrationIsCurrent(command, current));
        Assert.False(DefaultBrowserPolicy.RegistrationIsCurrent(command, Path.Combine(directory, "Other.exe")));
        Assert.False(DefaultBrowserPolicy.RegistrationIsCurrent(
            "\"C:\\gone\\ZhuoBrowser.exe\" \"%1\"", current));
        Assert.False(DefaultBrowserPolicy.RegistrationIsCurrent(null, current));
    }

    [Fact]
    public void User_choice_must_name_our_prog_id()
    {
        Assert.True(DefaultBrowserPolicy.UserChoiceIsOurs(DefaultBrowserPolicy.ProgId));
        Assert.True(DefaultBrowserPolicy.UserChoiceIsOurs("zhuobrowser.html"));
        Assert.False(DefaultBrowserPolicy.UserChoiceIsOurs("ChromeHTML"));
        Assert.False(DefaultBrowserPolicy.UserChoiceIsOurs(null));
    }
}

public class ExtensionAndUpdateTests
{
    [Fact]
    public void Extension_manifest_is_validated_and_named()
    {
        var folder = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "manifest.json"),
            """{"manifest_version":3,"name":"阅读增强","version":"1.0"}""");

        Assert.True(ExtensionPolicy.IsValidFolder(folder));
        Assert.Equal("阅读增强", ExtensionManifest.Load(folder)!.Name);
        Assert.False(ExtensionPolicy.IsValidFolder(Path.Combine(folder, "missing")));

        var store = new ExtensionStore(Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json"));
        var manifest = ExtensionManifest.Load(folder)!;
        var registration = store.AddOrReplace(InstalledExtension.Create(
            manifest,
            ExtensionSourceKind.Unpacked,
            folder,
            ExtensionPolicy.IdForUnpacked(folder),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        Assert.Same(registration, store.FindByPath(folder));
        Assert.NotNull(store.FindById(registration.Id));
        Assert.True(store.Remove(registration.Id, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        Assert.Null(store.FindById(registration.Id));
    }

    [Fact]
    public void Update_manifest_compares_versions_and_hashes()
    {
        var manifest = UpdatePolicy.Parse("""
            {"version":"v1.10.0","url":"https://example.com/ZhuoBrowser-setup.exe",
             "sha256":"ABC","notes":"fixes","mandatory":true}
            """);
        Assert.NotNull(manifest);
        Assert.Equal("1.10.0", manifest!.Version);
        Assert.True(manifest.Mandatory);
        Assert.True(UpdatePolicy.IsNewer("1.9.0", "1.10.0"));
        Assert.False(UpdatePolicy.IsNewer("1.10.0", "1.10.0"));
        Assert.False(UpdatePolicy.IsNewer("bad", "1.11.0"));
        Assert.Null(UpdatePolicy.Parse("{}"));

        var file = Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".bin");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "update");
        var hash = UpdatePolicy.ComputeSha256(file);
        Assert.True(UpdatePolicy.MatchesHash(file, hash.ToUpperInvariant()));
        Assert.False(UpdatePolicy.MatchesHash(file, "deadbeef"));
        Assert.Equal("ZhuoBrowser-setup.exe", UpdatePolicy.FileName(manifest.Url, manifest.Version));
    }
}

public class SettingsSyncTests
{
    [Fact]
    public void Payload_uses_cross_platform_field_names()
    {
        var settings = new BrowserSettings
        {
            AdsBlockEnabled = true,
            CosmeticCleanupEnabled = false,
            ShowQuickSites = true,
            Engine = SearchEngine.DuckDuckGo,
            BlockAllowHosts = new List<string> { "example.com" },
            UpdatedAtMs = 1234,
        };

        var payload = SettingsSyncPolicy.BuildPayload(settings, 1234);
        Assert.Equal(true, payload["adBlockEnabled"]);
        Assert.Equal(false, payload["cosmeticCleanupEnabled"]);
        Assert.Equal("DuckDuckGo", payload["searchEngine"]);
        Assert.Equal(1234L, payload["updatedAt"]);
    }

    [Fact]
    public void Remote_settings_apply_only_when_newer()
    {
        var settings = new BrowserSettings { UpdatedAtMs = 2_000_000, Engine = SearchEngine.Bing };
        var older = """
            {"adBlockEnabled":false,"quickSitesEnabled":false,"searchEngine":"Baidu","updatedAt":1000}
            """;
        Assert.False(SettingsSyncPolicy.ApplyRemote(settings, older).Changed);
        Assert.Equal(SearchEngine.Bing, settings.Engine);

        var newer = """
            {"adBlockEnabled":false,"blockTrackers":true,
             "adBlockAllowlistedHosts":[" Example.COM ","example.com",""],
             "quickSitesEnabled":false,"searchEngine":"Google",
             "alwaysUseSecureConnections":false,"updatedAt":3000}
            """;
        var result = SettingsSyncPolicy.ApplyRemote(settings, newer);
        Assert.True(result.Changed);
        Assert.False(settings.AdsBlockEnabled);
        Assert.True(settings.CosmeticCleanupEnabled);
        Assert.False(settings.ShowQuickSites);
        Assert.Equal(SearchEngine.Google, settings.Engine);
        Assert.False(settings.AlwaysUseSecureConnections);
        Assert.Equal(new[] { "example.com" }, settings.BlockAllowHosts);
        Assert.Equal(3_000_000, settings.UpdatedAtMs);
    }

    [Fact]
    public void Second_timestamps_are_normalized_to_milliseconds()
    {
        using var document = System.Text.Json.JsonDocument.Parse("""{"updatedAt":1700000000}""");
        Assert.Equal(1_700_000_000_000, SettingsSyncPolicy.ReadTimestamp(document.RootElement));
    }

    [Fact]
    public void Push_preserves_fields_owned_by_other_clients()
    {
        var settings = new BrowserSettings { AdsBlockEnabled = true, UpdatedAtMs = 5_000 };
        var pulled = """
            {"blockAds":true,"safeBrowsingLevel":"standard","secureDNSEnabled":true,
             "secureDNSProvider":"cloudflare","customSecureDNSURL":"https://dns.example/dns-query",
             "javascriptJITOptimizationEnabled":false,"webDarkMode":2,
             "webDarkModeExcludedHosts":["keep.test"],"minimumFontSize":14,
             "customSearchTemplate":"https://search.test/?q=%s","updatedAt":4000}
            """;

        var payload = SettingsSyncPolicy.BuildPayload(settings, 5_000, pulled);
        Assert.Equal("standard", payload["safeBrowsingLevel"]);
        Assert.Equal(true, payload["secureDNSEnabled"]);
        Assert.Equal("cloudflare", payload["secureDNSProvider"]);
        Assert.Equal(2L, payload["webDarkMode"]);
        Assert.Equal(new object?[] { "keep.test" }, (List<object?>)payload["webDarkModeExcludedHosts"]!);
        Assert.Equal(14L, payload["minimumFontSize"]);
        Assert.Equal("https://search.test/?q=%s", payload["customSearchTemplate"]);
    }

    [Fact]
    public void Push_does_not_echo_stale_values_for_owned_keys()
    {
        var settings = new BrowserSettings { AdsBlockEnabled = false, UpdatedAtMs = 9_000 };
        var payload = SettingsSyncPolicy.BuildPayload(settings, 9_000, """{"blockAds":true,"updatedAt":1}""");
        Assert.Equal(false, payload["blockAds"]);
        Assert.Equal(false, payload["adBlockEnabled"]);
        Assert.Equal(9_000L, payload["updatedAt"]);
    }

    [Fact]
    public void Canonical_appearance_and_reader_fields_round_trip()
    {
        var settings = new BrowserSettings
        {
            Theme = ThemeMode.Dark,
            Reader = new ReaderSettings { FontSize = 21, LineHeightIndex = 2, Paper = ReaderPaper.Night },
            AddressSuggestionsEnabled = false,
        };
        var payload = SettingsSyncPolicy.BuildPayload(settings, 1);
        Assert.Equal(2, payload["appearance"]);
        Assert.Equal(21, payload["readerFontSize"]);
        Assert.Equal(240, payload["readerLineHeight"]);
        Assert.Equal(2, payload["readerPaper"]);
        Assert.Equal(false, payload["searchSuggestionsEnabled"]);

        var target = new BrowserSettings { UpdatedAtMs = 1 };
        var applied = SettingsSyncPolicy.ApplyRemote(target,
            """{"appearance":1,"readerFontSize":15,"readerLineHeight":170,"readerPaper":0,"searchSuggestionsEnabled":false,"updatedAt":1000}""");
        Assert.True(applied.Changed);
        Assert.Equal(ThemeMode.Light, target.Theme);
        Assert.Equal(15, target.Reader.FontSize);
        Assert.Equal(0, target.Reader.LineHeightIndex);
        Assert.Equal(ReaderPaper.White, target.Reader.Paper);
        Assert.False(target.AddressSuggestionsEnabled);
    }

    [Fact]
    public void Theme_wire_order_differs_from_the_windows_enum_order()
    {
        Assert.Equal(0, SettingsSyncPolicy.ToWireAppearance(ThemeMode.System));
        Assert.Equal(1, SettingsSyncPolicy.ToWireAppearance(ThemeMode.Light));
        Assert.Equal(2, SettingsSyncPolicy.ToWireAppearance(ThemeMode.Dark));
        Assert.Equal(ThemeMode.System, SettingsSyncPolicy.FromWireAppearance(0));
        Assert.Equal(ThemeMode.Light, SettingsSyncPolicy.FromWireAppearance(1));
        Assert.Equal(ThemeMode.Dark, SettingsSyncPolicy.FromWireAppearance(2));
        Assert.Equal(1, SettingsSyncPolicy.LineHeightIndex(205));
        Assert.Equal(2, SettingsSyncPolicy.LineHeightIndex(239));
    }
}

public class BookmarkSyncTests
{
    private static string TempStore() =>
        Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [Fact]
    public void Payload_contains_folders_items_and_tombstones()
    {
        var store = new BookmarkStore(TempStore());
        var folder = store.CreateFolder("工作")!;
        store.Add("https://example.com", "Example", folder.Id, favorite: true);
        store.Add("https://removed.test/", "Removed");
        store.Remove("https://removed.test/");

        var payload = BookmarkSyncPolicy.BuildPayload(store);
        Assert.Equal(3, payload["version"]);
        Assert.Single((List<object>)payload["folders"]!);
        Assert.Single((List<object>)payload["items"]!);
        Assert.Contains((List<object>)payload["tombstones"]!, item =>
            ((Dictionary<string, object?>)item)["url"]?.ToString() == "https://removed.test/");
    }

    [Fact]
    public void Payload_round_trips_every_cross_platform_field()
    {
        var store = new BookmarkStore(TempStore());
        var folder = store.CreateFolder("稍后阅读")!;
        folder.IconName = "book.closed.fill";
        folder.IsPinnedToStartPage = false;
        var bookmark = store.Add("https://example.com/article", "Long form title", folder.Id, favorite: true)!;
        bookmark.ShortTitle = "长文";
        bookmark.IsRead = false;
        bookmark.Tags = new List<string> { "reading", "tech" };
        bookmark.ColorHex = "#A1B2C3";
        bookmark.IconLetter = "长";
        bookmark.SortOrder = 7;

        var payload = BookmarkSyncPolicy.BuildPayload(store);
        var folders = (List<object>)payload["folders"]!;
        var folderWire = (Dictionary<string, object?>)folders[0];
        Assert.Equal("book.closed.fill", folderWire["iconName"]);
        Assert.Equal(false, folderWire["isPinnedToStartPage"]);
        Assert.Equal(0, folderWire["sortOrder"]);

        var items = (List<object>)payload["items"]!;
        var item = (Dictionary<string, object?>)items[0];
        Assert.Equal("长文", item["shortTitle"]);
        Assert.Equal(false, item["isRead"]);
        Assert.Equal(new[] { "reading", "tech" }, (string[])item["tags"]!);
        Assert.Equal("#A1B2C3", item["colorHex"]);
        Assert.Equal("长", item["iconLetter"]);
        Assert.Equal(7, item["sortOrder"]);
        Assert.Equal(true, item["isPinnedToStartPage"]);
        Assert.Equal(folder.Id, item["folderId"]);
    }

    [Fact]
    public void Remote_millisecond_timestamps_survive_the_local_round_trip()
    {
        var store = new BookmarkStore(TempStore());
        var remote = """
            {"items":[{"id":"b1","url":"https://remote.test/","title":"Remote",
                       "createdAt":1700000000123,"updatedAt":1700000000789}]}
            """;
        Assert.True(BookmarkSyncPolicy.MergeRemote(store, remote));
        var stored = store.Find("https://remote.test/")!;
        Assert.Equal(1_700_000_000_123, stored.AddedAtMs);
        Assert.Equal(1_700_000_000_789, stored.UpdatedAtMs);

        var payload = BookmarkSyncPolicy.BuildPayload(store);
        var item = (Dictionary<string, object?>)((List<object>)payload["items"]!)[0];
        Assert.Equal(1_700_000_000_123, item["createdAt"]);
        Assert.Equal(1_700_000_000_789, item["updatedAt"]);
    }

    [Fact]
    public void Merge_adds_remote_entries_and_applies_tombstones()
    {
        var store = new BookmarkStore(TempStore());
        store.Add("https://old.test/", "Old");
        store.Add("https://local-newer.test/", "Local newer");
        var now = Now();
        store.Find("https://local-newer.test/")!.UpdatedAtMs = now + 60_000;

        var remote = """
            {
              "folders": [{"id":"f1","name":"远程","createdAt":1700000000000,"updatedAt":1700000000000}],
              "items": [
                {"id":"b1","url":"https://remote.test/","title":"Remote","folderId":"f1",
                 "createdAt":1700000000000,"updatedAt":1700000000000,"isPinnedToStartPage":true,"sortOrder":0},
                {"id":"b2","url":"https://local-newer.test/","title":"Remote older",
                 "createdAt":1600000000000,"updatedAt":1600000000000}
              ],
              "tombstones": [{"id":"old","url":"https://old.test/","isFolder":false,"deletedAt":__NOW__}]
            }
            """.Replace("__NOW__", now.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        Assert.True(BookmarkSyncPolicy.MergeRemote(store, remote));
        Assert.Null(store.Find("https://old.test/"));
        Assert.NotNull(store.Find("https://remote.test/"));
        Assert.Equal("远程", store.FolderName(store.Find("https://remote.test/")!.FolderId));
        Assert.Equal("Local newer", store.Find("https://local-newer.test/")!.Title);
        Assert.True(store.Find("https://remote.test/")!.IsFavorite);
    }

    [Fact]
    public void Folder_tombstone_keeps_its_items_at_the_root()
    {
        var store = new BookmarkStore(TempStore());
        var folder = store.CreateFolder("临时")!;
        store.Add("https://inside.test/", "Inside", folder.Id);

        var remote = """
            {"tombstones":[{"id":"__ID__","isFolder":true,"deletedAt":__NOW__}]}
            """.Replace("__ID__", folder.Id, StringComparison.Ordinal)
               .Replace("__NOW__", Now().ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        BookmarkSyncPolicy.MergeRemote(store, remote);

        Assert.Null(store.FindFolder(folder.Id));
        Assert.Equal(string.Empty, store.Find("https://inside.test/")!.FolderId);
    }

    [Fact]
    public void Tombstone_older_than_the_item_does_not_delete_it()
    {
        var store = new BookmarkStore(TempStore());
        var bookmark = store.Add("https://recreated.test/", "Recreated")!;
        bookmark.UpdatedAtMs = Now();

        var remote = """
            {"tombstones":[{"id":"__ID__","url":"https://recreated.test/","isFolder":false,"deletedAt":__OLD__}]}
            """.Replace("__ID__", bookmark.Id, StringComparison.Ordinal)
               .Replace("__OLD__", (bookmark.UpdatedAtMs - 60_000).ToString(CultureInfo.InvariantCulture),
                        StringComparison.Ordinal);

        BookmarkSyncPolicy.MergeRemote(store, remote);
        Assert.NotNull(store.Find("https://recreated.test/"));
    }

    [Fact]
    public void Local_edits_stay_dirty_until_the_scope_push_is_acknowledged()
    {
        var path = TempStore();
        var store = new BookmarkStore(path);
        Assert.False(store.IsDirty);
        var bookmark = store.Add("https://dirty.test/", "Dirty")!;
        Assert.True(store.IsDirty);

        // The flag survives a restart so an edit made before the first sync is still pushed.
        store.Save();
        Assert.True(BookmarkStore.Load(path).IsDirty);

        store.MarkSynced();
        store.Save();
        Assert.False(BookmarkStore.Load(path).IsDirty);
        Assert.Equal("Dirty", bookmark.Title);
    }

    [Fact]
    public void Legacy_second_timestamps_are_migrated_on_load()
    {
        var path = TempStore();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            {"version":3,"folders":[],"entries":[
              {"id":"b1","url":"https://legacy.test/","title":"Legacy",
               "addedAtUnix":1700000000,"updatedAtUnix":1700000100}],
             "tombstones":[]}
            """);

        var store = BookmarkStore.Load(path);
        var bookmark = store.Find("https://legacy.test/")!;
        Assert.Equal(1_700_000_000_000, bookmark.AddedAtMs);
        Assert.Equal(1_700_000_100_000, bookmark.UpdatedAtMs);
    }

}

public class OmniboxRankingTests
{
    [Fact]
    public void Recent_visits_raise_a_history_row_but_never_past_a_bookmark()
    {
        var history = new[]
        {
            new HistoryEntry
            {
                Url = "https://example.com/rust",
                Title = "Rust language",
                Visits = 15,
                VisitedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            },
        };
        var bookmarks = new[] { new Bookmark { Url = "https://rust-lang.org/", Title = "Rust 官网" } };

        var suggestions = OmniSuggestions.Build("rust", history, bookmarks, SearchEngine.Bing);
        Assert.Equal(SuggestionKind.Bookmark, suggestions[0].Kind);
    }

    [Fact]
    public void Inline_completion_only_returns_the_remainder()
    {
        Assert.Equal("mple.com", OmniSuggestions.InlineRemainder("exa", "https://example.com"));
        Assert.Equal(string.Empty, OmniSuggestions.InlineRemainder("zzz", "https://example.com"));
        Assert.Equal(string.Empty, OmniSuggestions.InlineRemainder("example.com", "https://example.com"));
    }

    [Fact]
    public void Frecency_is_bounded()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.Equal(21, OmniSuggestions.Frecency(
            new HistoryEntry { Visits = 99, VisitedAtUnix = now }, now));
        Assert.Equal(15, OmniSuggestions.Frecency(
            new HistoryEntry { Visits = 15, VisitedAtUnix = 0 }, now));
    }
}
