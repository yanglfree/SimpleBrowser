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
    [InlineData("b 天气", SearchEngine.Bing, "https://m.baidu.com/s?word=%E5%A4%A9%E6%B0%94")]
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
