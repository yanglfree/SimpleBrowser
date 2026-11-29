using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Storage;
using ZhuoBrowser.Core.Suggestions;
using ZhuoBrowser.Core.Policy;
using Xunit;

namespace ZhuoBrowser.Core.Tests;

public class StorageTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), "zhuo-tests", Guid.NewGuid() + ".json");

    [Fact]
    public void History_records_once_and_counts_visits()
    {
        var store = new HistoryStore(TempFile());
        Assert.True(store.Record("https://example.com/a", "Example"));
        Assert.True(store.Record("https://example.com/a", "Example 2"));

        var entry = Assert.Single(store.Entries);
        Assert.Equal(2, entry.Visits);
        Assert.Equal("Example 2", entry.Title);
    }

    [Fact]
    public void History_skips_home_and_non_web_urls()
    {
        var store = new HistoryStore(TempFile());
        Assert.False(store.Record(UrlPolicy.HomeUrl, "home"));
        Assert.False(store.Record("file:///C:/x.html", "file"));
        Assert.False(store.Record("javascript:alert(1)", "js"));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void History_round_trips_through_disk()
    {
        var path = TempFile();
        var store = new HistoryStore(path);
        store.Record("https://example.com/a", "Example");
        store.Save();

        var reloaded = HistoryStore.Load(path);
        Assert.Equal(1, reloaded.Count);
        Assert.Equal("example.com", UrlPolicy.RawHost(reloaded.Entries[0].Url));
    }

    [Fact]
    public void Top_sites_dedupe_by_host()
    {
        var store = new HistoryStore(TempFile());
        store.Record("https://example.com/a", "A");
        store.Record("https://example.com/b", "B");
        store.Record("https://other.test/c", "C");

        var sites = store.TopSites(4);
        Assert.Equal(2, sites.Count);
        Assert.Contains(sites, entry => UrlPolicy.RawHost(entry.Url) == "example.com");
    }

    [Fact]
    public void History_search_matches_title_and_url()
    {
        var store = new HistoryStore(TempFile());
        store.Record("https://example.com/rust", "Rust language");
        store.Record("https://other.test/x", "Something else");

        Assert.Single(store.Search("rust", 5));
        Assert.Single(store.Search("other.test", 5));
        Assert.Empty(store.Search("missing", 5));
    }

    [Fact]
    public void Bookmarks_toggle_and_persist()
    {
        var path = TempFile();
        var store = new BookmarkStore(path);
        Assert.True(store.Toggle("https://example.com", "Example"));
        Assert.True(store.Contains("https://example.com"));

        store.Save();
        var reloaded = BookmarkStore.Load(path);
        Assert.True(reloaded.Contains("https://example.com"));

        Assert.False(reloaded.Toggle("https://example.com", "Example"));
        Assert.False(reloaded.Contains("https://example.com"));
    }

    [Fact]
    public void Json_store_survives_corrupt_files()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not json");
        Assert.Null(JsonStore.Load<List<HistoryEntry>>(path));
    }

    [Fact]
    public void Settings_normalize_clamps_and_cleans()
    {
        var settings = BrowserSettings.Normalize(new BrowserSettings
        {
            LiveTabBudget = 99,
            BlockAllowHosts = new List<string> { " Example.COM ", "example.com", "" },
        });

        Assert.Equal(BrowserSettings.MaxLiveTabBudget, settings.LiveTabBudget);
        Assert.Equal(new[] { "example.com" }, settings.BlockAllowHosts);
        Assert.True(settings.IsHostAllowed("EXAMPLE.com"));
        Assert.True(settings.IsHostAllowed("example.com"));
    }

    [Fact]
    public void Settings_allow_list_matches_exact_host_only()
    {
        var settings = BrowserSettings.Normalize(new BrowserSettings());
        settings.AllowHost("example.com");
        Assert.True(settings.IsHostAllowed("example.com"));
        Assert.False(settings.IsHostAllowed("ads.example.com"));

        settings.BlockHost("example.com");
        Assert.False(settings.IsHostAllowed("example.com"));
    }

    [Fact]
    public void Permission_grants_are_per_origin_and_kind()
    {
        var settings = new BrowserSettings();
        Assert.Null(settings.PermissionFor("https://example.com", SitePermissionKind.Camera));

        settings.RememberPermission("https://example.com", SitePermissionKind.Camera, true);
        Assert.True(settings.PermissionFor("https://example.com", SitePermissionKind.Camera));
        Assert.Null(settings.PermissionFor("https://example.com", SitePermissionKind.Microphone));

        settings.RememberPermission("https://example.com", SitePermissionKind.Camera, false);
        Assert.False(settings.PermissionFor("https://example.com", SitePermissionKind.Camera));
    }
}

public class SuggestionTests
{
    private static readonly HistoryEntry[] History =
    {
        new() { Url = "https://example.com/rust-book", Title = "The Rust Book", Visits = 9, VisitedAtUnix = 10 },
        new() { Url = "https://other.test/", Title = "Other", Visits = 2, VisitedAtUnix = 5 },
    };

    private static readonly Bookmark[] Bookmarks =
    {
        new() { Url = "https://rust-lang.org/", Title = "Rust 官网" },
    };

    [Fact]
    public void Typed_url_comes_first()
    {
        var suggestions = OmniSuggestions.Build("example.com", History, Bookmarks, SearchEngine.Bing);
        Assert.Equal(SuggestionKind.Url, suggestions[0].Kind);
        Assert.Equal("https://example.com", suggestions[0].Url);
    }

    [Fact]
    public void Bookmarks_outrank_history_for_the_same_match()
    {
        var suggestions = OmniSuggestions.Build("rust", History, Bookmarks, SearchEngine.Bing);
        Assert.Equal(SuggestionKind.Bookmark, suggestions[0].Kind);
        Assert.Contains(suggestions, item => item.Kind == SuggestionKind.History);
        Assert.Equal(SuggestionKind.Search, suggestions[^1].Kind);
    }

    [Fact]
    public void Search_fallback_uses_the_selected_engine()
    {
        var suggestions = OmniSuggestions.Build("下雨 天气", Array.Empty<HistoryEntry>(),
            Array.Empty<Bookmark>(), SearchEngine.Baidu);
        var search = Assert.Single(suggestions);
        Assert.Equal(SuggestionKind.Search, search.Kind);
        Assert.StartsWith("https://m.baidu.com/s?word=", search.Url);
    }

    [Fact]
    public void No_duplicate_urls_are_suggested()
    {
        var history = new[]
        {
            new HistoryEntry { Url = "https://a.test/", Title = "Alpha" },
            new HistoryEntry { Url = "https://a.test/", Title = "Alpha again" },
        };

        var suggestions = OmniSuggestions.Build("alpha", history, Array.Empty<Bookmark>(), SearchEngine.Bing);
        Assert.Single(suggestions, item => item.Url == "https://a.test/");
    }

    [Fact]
    public void Empty_input_has_no_suggestions() =>
        Assert.Empty(OmniSuggestions.Build("  ", History, Bookmarks, SearchEngine.Bing));
}

public class ReaderTests
{
    [Fact]
    public void Reader_settings_clamp_and_step()
    {
        var settings = new ReaderSettings { FontSize = 17 };
        Assert.True(settings.CanGrow);
        Assert.Equal(19, settings.Grow().FontSize);
        Assert.Equal(17, settings.Grow().Shrink().FontSize);

        var max = new ReaderSettings { FontSize = ReaderSettings.FontMax };
        Assert.False(max.CanGrow);
        Assert.Equal(ReaderSettings.FontMax, max.Grow().FontSize);

        var min = new ReaderSettings { FontSize = ReaderSettings.FontMin };
        Assert.False(min.CanShrink);
        Assert.Equal(ReaderSettings.FontMin, min.Shrink().FontSize);
    }

    [Fact]
    public void Reader_line_height_cycles_and_formats()
    {
        var settings = new ReaderSettings();
        Assert.Equal("2.05", settings.LineHeightCss);
        Assert.Equal("2.40", settings.CycleLineHeight().LineHeightCss);
        Assert.Equal("1.70", settings.CycleLineHeight().CycleLineHeight().LineHeightCss);
    }

    [Fact]
    public void Normalize_forces_a_valid_paper_and_size()
    {
        var settings = new ReaderSettings { FontSize = 16, LineHeightIndex = 99, Paper = (ReaderPaper)7 };
        settings.Normalize();
        Assert.Equal(ReaderSettings.FontMin, settings.FontSize);
        Assert.Equal(ReaderSettings.LineHeights.Length - 1, settings.LineHeightIndex);
        Assert.Equal(ReaderPaper.Sepia, settings.Paper);
    }
}

public class ScriptTests
{
    [Fact]
    public void Reader_script_injects_settings_into_the_shared_core()
    {
        var script = ZhuoBrowser.Core.Scripts.ReaderScriptBuilder.Apply(
            "window.__zhuoReaderExtract = function(){ return {}; };",
            new ReaderSettings { FontSize = 19, Paper = ReaderPaper.Night });

        Assert.Contains("window.__zhuoReaderExtract", script);
        Assert.Contains("font-size:19px", script);
        Assert.Contains("#26251F", script);
        Assert.DoesNotContain("__FONT_SIZE__", script);
        Assert.DoesNotContain("__PAPER__", script);
    }

    [Fact]
    public void Reader_status_and_counts_parse_from_json()
    {
        Assert.True(ZhuoBrowser.Core.Scripts.ScriptBundle.IsReaderStatus("{\"status\":\"reader\"}"));
        Assert.False(ZhuoBrowser.Core.Scripts.ScriptBundle.IsReaderStatus("{\"status\":\"no-article\"}"));
        Assert.False(ZhuoBrowser.Core.Scripts.ScriptBundle.IsReaderStatus(null));

        Assert.Equal(3, ZhuoBrowser.Core.Scripts.ScriptBundle.ReadCount(
            "{\"ads\":3,\"popups\":1,\"cookieBanners\":0}", "ads"));
        Assert.Equal(0, ZhuoBrowser.Core.Scripts.ScriptBundle.ReadCount("null", "ads"));
    }

    [Fact]
    public void Session_snapshot_drops_private_tabs_and_clamps_the_active_index()
    {
        var snapshot = new SessionSnapshot
        {
            Tabs = new List<TabSnapshot>
            {
                new() { Url = "https://a.test/", Title = "A" },
                new() { Url = "https://private.test/", IsPrivate = true },
            },
            ActiveIndex = 7,
        }.Sanitized();

        Assert.Single(snapshot.Tabs);
        Assert.Equal(0, snapshot.ActiveIndex);
        Assert.False(snapshot.Tabs[0].IsPrivate);
    }

    [Fact]
    public void Empty_session_still_has_one_home_tab()
    {
        var snapshot = new SessionSnapshot().Sanitized();
        Assert.Single(snapshot.Tabs);
        Assert.Equal(UrlPolicy.HomeUrl, snapshot.Tabs[0].Url);
    }
}

public class SecureConnectionFallbackTests
{
    [Fact]
    public void Certificate_failures_never_downgrade_to_cleartext()
    {
        Assert.False(SecurityPolicy.AllowsCleartextFallback(SecureConnectionFault.CertificateInvalid));
        Assert.False(SecurityPolicy.AllowsCleartextFallback(SecureConnectionFault.Unknown));
        Assert.False(SecurityPolicy.AllowsCleartextFallback(SecureConnectionFault.Canceled));
    }

    [Fact]
    public void A_host_without_a_working_tls_listener_may_fall_back()
    {
        Assert.True(SecurityPolicy.AllowsCleartextFallback(SecureConnectionFault.ConnectionRefused));
        Assert.True(SecurityPolicy.AllowsCleartextFallback(SecureConnectionFault.ConnectionReset));
        Assert.True(SecurityPolicy.AllowsCleartextFallback(SecureConnectionFault.Timeout));
        Assert.True(SecurityPolicy.AllowsCleartextFallback(SecureConnectionFault.ServerUnreachable));
        Assert.True(SecurityPolicy.AllowsCleartextFallback(SecureConnectionFault.InvalidServerResponse));
        Assert.True(SecurityPolicy.AllowsCleartextFallback(SecureConnectionFault.ProtocolUnsupported));
    }
}
