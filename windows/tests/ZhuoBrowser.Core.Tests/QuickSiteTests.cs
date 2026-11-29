using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;
using Xunit;

namespace ZhuoBrowser.Core.Tests;

public class QuickSiteTests
{
    [Fact]
    public void Fresh_install_resolves_the_shipped_defaults()
    {
        var sites = QuickSitePolicy.Resolve(null, null);
        Assert.Equal(QuickSitePolicy.DefaultSlots, sites.Count);
        Assert.Equal("知乎", sites[0].Title);
        Assert.All(sites, site => Assert.StartsWith("https://", site.Url, StringComparison.Ordinal));
    }

    [Fact]
    public void Custom_sites_lead_and_defaults_fill_the_rest_without_duplicates()
    {
        var custom = new List<QuickSite>
        {
            new() { Title = "我的站点", Url = "example.com/work" },
            new() { Title = "重复的知乎", Url = "https://www.zhihu.com/" },
        };

        var sites = QuickSitePolicy.Resolve(custom, null);
        Assert.Equal("我的站点", sites[0].Title);
        Assert.Equal("https://example.com/work", sites[0].Url);
        Assert.Equal(QuickSitePolicy.DefaultSlots, sites.Count);
        // The explicit zhihu entry wins (with the user's title) instead of appearing twice.
        Assert.Single(sites, site => QuickSitePolicy.HostOf(site.Url) == "www.zhihu.com");
        Assert.Equal("重复的知乎", sites[1].Title);
    }

    [Fact]
    public void Hidden_hosts_remove_a_default_tile()
    {
        var sites = QuickSitePolicy.Resolve(null, new[] { "36kr.com" });
        Assert.DoesNotContain(sites, site => site.Title == "36氪");
        Assert.Equal(QuickSitePolicy.DefaultSlots - 1, sites.Count);
    }

    [Fact]
    public void Invalid_and_duplicate_shortcuts_are_dropped()
    {
        var normalized = QuickSitePolicy.NormalizeCustom(new List<QuickSite?>
        {
            new() { Title = " 搜索词 ", Url = "not a url" },
            new() { Title = "A", Url = "https://a.test/" },
            new() { Title = "A again", Url = "https://a.test/x" },
            null,
        });

        Assert.Single(normalized);
        Assert.Equal("https://a.test/", normalized[0].Url);
    }

    [Fact]
    public void Shortcut_titles_fall_back_to_the_host()
    {
        Assert.Equal("例子", QuickSitePolicy.ResolveTitle("  例子  ", "https://example.com"));
        Assert.Equal("example.com", QuickSitePolicy.ResolveTitle(string.Empty, "https://example.com/a"));
        Assert.Equal("https://example.com", QuickSitePolicy.NormalizeUrl("https://example.com"));
        Assert.Equal(string.Empty, QuickSitePolicy.NormalizeUrl("搜索关键词"));
    }

    [Fact]
    public void Tiles_move_within_the_user_order()
    {
        var sites = new List<QuickSite>
        {
            new() { Title = "A", Url = "https://a.test/" },
            new() { Title = "B", Url = "https://b.test/" },
            new() { Title = "C", Url = "https://c.test/" },
        };

        Assert.True(QuickSitePolicy.Move(sites, "https://b.test/", -1));
        Assert.Equal(new[] { "B", "A", "C" }, sites.Select(site => site.Title));
        Assert.False(QuickSitePolicy.Move(sites, "https://b.test/", -1));
        Assert.False(QuickSitePolicy.Move(sites, "https://c.test/", 1));
        Assert.False(QuickSitePolicy.Move(sites, "https://missing.test/", 1));
    }

    [Fact]
    public void Settings_round_trip_quick_sites_and_defaults()
    {
        var settings = BrowserSettings.Normalize(new BrowserSettings
        {
            QuickSites = new List<QuickSite>
            {
                new() { Title = "工作台", Url = "work.test" },
                new() { Title = "空", Url = " " },
            },
            HiddenQuickHosts = new List<string> { " Weibo.com ", "weibo.com" },
        });

        Assert.Single(settings.QuickSites);
        Assert.Equal("https://work.test", settings.QuickSites[0].Url);
        Assert.Equal(new[] { "weibo.com" }, settings.HiddenQuickHosts);

        var resolved = QuickSitePolicy.Resolve(settings.QuickSites, settings.HiddenQuickHosts);
        Assert.Equal("工作台", resolved[0].Title);
        Assert.DoesNotContain(resolved, site => site.Title == "微博");
    }

    [Fact]
    public void Shipped_defaults_are_light_theme_with_a_wallpaper()
    {
        var settings = BrowserSettings.Default();
        Assert.Equal(ThemeMode.Light, settings.Theme);
        Assert.Equal(WallpaperMode.Bing, settings.WallpaperMode);
        Assert.True(settings.ShowQuickSites);

        // A file written by the previous preview shell stored System as 0; it must land on light.
        var legacy = BrowserSettings.Normalize(new BrowserSettings { Theme = (ThemeMode)0 });
        Assert.Equal(ThemeMode.Light, legacy.Theme);
    }

    [Fact]
    public void Legacy_settings_adopt_the_desktop_wallpaper_once()
    {
        // The previous shell had no schemaVersion field and defaulted to "no wallpaper".
        var legacy = System.Text.Json.JsonSerializer.Deserialize<BrowserSettings>(
            """{"theme":0,"wallpaperMode":0,"wallpaperPath":""}""",
            ZhuoBrowser.Core.Storage.JsonStore.Options)!;
        Assert.Equal(0, legacy.SchemaVersion);

        var migrated = BrowserSettings.Normalize(legacy);
        Assert.Equal(WallpaperMode.Bing, migrated.WallpaperMode);
        Assert.Equal(BrowserSettings.CurrentSchemaVersion, migrated.SchemaVersion);

        // After the migration an explicit "no wallpaper" choice survives a reload.
        var chosen = BrowserSettings.Normalize(new BrowserSettings
        {
            SchemaVersion = BrowserSettings.CurrentSchemaVersion,
            WallpaperMode = WallpaperMode.None,
        });
        Assert.Equal(WallpaperMode.None, chosen.WallpaperMode);
        Assert.Equal(WallpaperMode.None, BrowserSettings.Normalize(chosen).WallpaperMode);
    }
}
