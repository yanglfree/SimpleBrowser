using ZhuoBrowser.Core.Policy;
using Xunit;

namespace ZhuoBrowser.Core.Tests;

public class UrlPolicyTests
{
    [Theory]
    [InlineData("browser://home")]
    [InlineData("")]
    public void Home_urls_are_recognized(string url) => Assert.True(UrlPolicy.IsHomeUrl(url));

    [Theory]
    [InlineData("example.com", true)]
    [InlineData("https://example.com/path", true)]
    [InlineData("localhost:3000", true)]
    [InlineData("192.168.1.4", true)]
    [InlineData("[::1]:8080", true)]
    [InlineData("hello world", false)]
    [InlineData("how to build a browser", false)]
    [InlineData("example", false)]
    [InlineData("example..com", false)]
    [InlineData("-example.com", false)]
    [InlineData("256.1.1.1", false)]
    public void Looks_like_url_matches_android_policy(string input, bool expected) =>
        Assert.Equal(expected, UrlPolicy.LooksLikeUrl(input));

    [Theory]
    [InlineData("example.com", "https://example.com")]
    [InlineData("example.com/docs?q=1", "https://example.com/docs?q=1")]
    [InlineData("localhost:3000", "http://localhost:3000")]
    [InlineData("127.0.0.1:8080", "http://127.0.0.1:8080")]
    [InlineData("http://insecure.test", "http://insecure.test")]
    [InlineData("browser://home", "browser://home")]
    public void Address_normalization_adds_the_right_scheme(string input, string expected) =>
        Assert.Equal(expected, UrlPolicy.NormalizeAddress(input));

    [Theory]
    [InlineData("hello world", SearchEngine.Bing, "https://www.bing.com/search?q=hello%20world")]
    [InlineData("b 天气", SearchEngine.Bing, "https://www.baidu.com/s?wd=%E5%A4%A9%E6%B0%94")]
    [InlineData("g rust async", SearchEngine.Bing, "https://www.google.com/search?q=rust%20async")]
    [InlineData("ddg privacy", SearchEngine.Bing, "https://duckduckgo.com/?q=privacy")]
    [InlineData("单字", SearchEngine.DuckDuckGo, "https://duckduckgo.com/?q=%E5%8D%95%E5%AD%97")]
    public void Search_prefixes_and_encoding_follow_the_phone_shells(
        string input, SearchEngine engine, string expected) =>
        Assert.Equal(expected, UrlPolicy.NormalizeAddress(input, engine));

    [Fact]
    public void Empty_input_returns_home() =>
        Assert.Equal(UrlPolicy.HomeUrl, UrlPolicy.NormalizeAddress("   "));

    [Theory]
    [InlineData("https://www.example.com/a", "example.com")]
    [InlineData("https://m.weibo.cn/x", "weibo.cn")]
    [InlineData("https://sub.example.com:8443/x", "sub.example.com")]
    public void Display_host_trims_www_m_and_port(string url, string expected) =>
        Assert.Equal(expected, UrlPolicy.DisplayHost(url));

    [Fact]
    public void Display_host_is_empty_for_home() =>
        Assert.Equal(string.Empty, UrlPolicy.DisplayHost(UrlPolicy.HomeUrl));

    [Fact]
    public void Raw_host_keeps_subdomains_and_drops_port() =>
        Assert.Equal("sub.example.com", UrlPolicy.RawHost("https://SUB.example.com:8443/x"));

    [Fact]
    public void Desktop_url_rewrites_mobile_weibo() =>
        Assert.Equal("https://weibo.com/u/1", UrlPolicy.DesktopUrl("https://m.weibo.cn/u/1"));

    [Fact]
    public void Desktop_url_leaves_other_sites_alone() =>
        Assert.Equal("https://example.com/x", UrlPolicy.DesktopUrl("https://example.com/x"));
}

public class InternalRouteTests
{
    [Theory]
    [InlineData("zhuo://", InternalRoute.Home)]
    [InlineData("zhuo://home", InternalRoute.Home)]
    [InlineData("zhuo://newtab", InternalRoute.Home)]
    [InlineData("zhuo://settings", InternalRoute.Settings)]
    [InlineData("zhuo://settings?tab=reader", InternalRoute.Settings)]
    [InlineData("chrome://extensions", InternalRoute.Extensions)]
    [InlineData("zhuo://extensions/", InternalRoute.Extensions)]
    [InlineData("zhuo://downloads", InternalRoute.Downloads)]
    [InlineData("zhuo://history", InternalRoute.Library)]
    [InlineData("zhuo://unknown", InternalRoute.None)]
    [InlineData("https://example.com", InternalRoute.None)]
    [InlineData("", InternalRoute.None)]
    public void Pseudo_urls_resolve_to_a_route(string input, InternalRoute expected) =>
        Assert.Equal(expected, InternalRoutePolicy.Parse(input));

    [Fact]
    public void Only_pseudo_urls_look_internal()
    {
        Assert.True(InternalRoutePolicy.LooksInternal("zhuo://extensions"));
        Assert.True(InternalRoutePolicy.LooksInternal("chrome://settings"));
        Assert.False(InternalRoutePolicy.LooksInternal("https://example.com/zhuo://x"));
        Assert.False(InternalRoutePolicy.LooksInternal(null));
    }

    [Fact]
    public void Command_line_arguments_become_navigable_targets()
    {
        Assert.Equal("https://example.com", InternalRoutePolicy.FromArgument("https://example.com"));
        Assert.Equal("zhuo://settings", InternalRoutePolicy.FromArgument(" zhuo://settings "));
        Assert.Null(InternalRoutePolicy.FromArgument("--private"));
        Assert.Null(InternalRoutePolicy.FromArgument("not-a-url"));

        var file = Path.Combine(Path.GetTempPath(), "zhuo-route-" + Guid.NewGuid().ToString("N") + ".html");
        File.WriteAllText(file, "<html></html>");
        Assert.StartsWith("file://", InternalRoutePolicy.FromArgument(file)!);
    }
}

public class OAuthPopupTests
{
    [Theory]
    [InlineData("https://accounts.google.com/o/oauth2/v2/auth?client_id=x&response_type=code")]
    [InlineData("https://appleid.apple.com/auth/authorize")]
    [InlineData("https://login.microsoftonline.com/common/oauth2/v2.0/authorize")]
    [InlineData("https://github.com/login/oauth/authorize?client_id=x")]
    [InlineData("https://auth.example.com/oauth/authorize")]
    [InlineData("https://accounts.example.com/oauth2/token")]
    [InlineData("https://example.com/callback?response_type=code&client_id=x")]
    [InlineData("https://example.com/connect?display=popup")]
    public void Authentication_destinations_are_recognised(string url) =>
        Assert.True(OAuthPolicy.IsOAuthOrLoginUrl(url));

    [Theory]
    [InlineData("https://example.com/article")]
    [InlineData("https://example.com/search?q=oauth")]
    [InlineData("about:blank")]
    [InlineData("not a url")]
    public void Ordinary_pages_are_not_treated_as_login(string url) =>
        Assert.False(OAuthPolicy.IsOAuthOrLoginUrl(url));

    [Fact]
    public void A_popup_is_opened_for_geometry_chrome_hints_or_login()
    {
        Assert.True(OAuthPolicy.ShouldOpenAsPopup(true, false, true, true, true, "https://example.com"));
        Assert.True(OAuthPolicy.ShouldOpenAsPopup(false, false, true, true, true, "https://example.com"));
        Assert.True(OAuthPolicy.ShouldOpenAsPopup(
            false, false, true, true, true, "https://accounts.google.com/o/oauth2/auth"));
        Assert.False(OAuthPolicy.ShouldOpenAsPopup(false, false, false, false, false, "https://example.com/post"));
    }

    [Fact]
    public void Blank_targets_are_recognised()
    {
        Assert.True(OAuthPolicy.IsBlankTarget(""));
        Assert.True(OAuthPolicy.IsBlankTarget(null));
        Assert.True(OAuthPolicy.IsBlankTarget("about:blank"));
        Assert.False(OAuthPolicy.IsBlankTarget("https://example.com"));
    }

    [Fact]
    public void Non_web_schemes_are_handed_to_the_system()
    {
        Assert.True(OAuthPolicy.ShouldHandOffToSystem("mailto:a@b.test"));
        Assert.True(OAuthPolicy.ShouldHandOffToSystem("ms-settings:defaultapps"));
        Assert.False(OAuthPolicy.ShouldHandOffToSystem("https://example.com"));
        Assert.False(OAuthPolicy.ShouldHandOffToSystem("zhuo://settings"));
        Assert.False(OAuthPolicy.ShouldHandOffToSystem("about:blank"));
    }
}
