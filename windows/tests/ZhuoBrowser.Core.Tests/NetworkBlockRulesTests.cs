using ZhuoBrowser.Core.Blocking;
using Xunit;

namespace ZhuoBrowser.Core.Tests;

public class NetworkBlockRulesTests
{
    private const string Sample = """
        [
          {"host":"ads.example.com","path":"*/banner/*"},
          {"host":"tracker.test","path":""},
          {"host":"cdn.example.com","path":"/pixel"},
          {"host":"","path":"/ignored"}
        ]
        """;

    [Fact]
    public void Parses_rules_and_ignores_empty_hosts()
    {
        var rules = NetworkBlockRules.Parse(Sample);
        Assert.Equal(3, rules.RuleCount);
        Assert.Equal(3, rules.HostCount);
    }

    [Fact]
    public void Blocks_matching_host_and_path()
    {
        var rules = NetworkBlockRules.Parse(Sample);
        Assert.True(rules.IsBlocked("https://ads.example.com/x/banner/1.png"));
        Assert.False(rules.IsBlocked("https://ads.example.com/x/content.png"));
    }

    [Fact]
    public void Empty_path_blocks_every_path_on_the_host()
    {
        var rules = NetworkBlockRules.Parse(Sample);
        Assert.True(rules.IsBlocked("https://tracker.test/anything?x=1"));
    }

    [Fact]
    public void Subdomains_inherit_parent_host_rules()
    {
        var rules = NetworkBlockRules.Parse(Sample);
        Assert.True(rules.IsBlocked("https://deep.ads.example.com/a/banner/b.js"));
        Assert.True(rules.IsBlocked("https://eu.tracker.test/ping"));
    }

    [Fact]
    public void Unrelated_hosts_are_not_blocked()
    {
        var rules = NetworkBlockRules.Parse(Sample);
        Assert.False(rules.IsBlocked("https://example.com/banner/x.png"));
        Assert.False(rules.IsBlocked("https://not-tracker.test/ping"));
    }

    [Fact]
    public void Empty_rule_set_blocks_nothing()
    {
        Assert.False(NetworkBlockRules.Empty.IsBlocked("https://ads.example.com/banner/1"));
        Assert.Equal(0, NetworkBlockRules.Empty.RuleCount);
    }

    [Theory]
    [InlineData("/pixel", "/pixel", true)]
    [InlineData("/pixel.gif", "/pixel", true)]
    [InlineData("/x/pixel", "/pixel", true)]
    [InlineData("/pix", "/pixel", false)]
    [InlineData("/a/b/c", "*/b/*", true)]
    [InlineData("/a/c", "*/b/*", false)]
    [InlineData("/anything", "", true)]
    public void Path_fragments_match_in_order(string path, string pattern, bool expected) =>
        Assert.Equal(expected, NetworkBlockRules.PathMatches(path, pattern));

    [Fact]
    public void Malformed_json_yields_an_empty_rule_set()
    {
        Assert.Equal(0, NetworkBlockRules.Parse("not json").RuleCount);
        Assert.Equal(0, NetworkBlockRules.Parse("null").RuleCount);
    }

    [Fact]
    public async Task Missing_rule_file_is_tolerated()
    {
        var rules = await NetworkBlockRules.LoadAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
        Assert.Equal(0, rules.RuleCount);
    }
}
