using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.Core.Models;

public enum ThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2,
}

public enum SitePermissionKind
{
    Camera = 0,
    Microphone = 1,
    Location = 2,
}

public sealed class SitePermissionGrant
{
    public string Origin { get; set; } = string.Empty;

    public SitePermissionKind Kind { get; set; }

    public bool Allowed { get; set; }
}

public sealed class BrowserSettings
{
    public const int MinLiveTabBudget = 2;
    public const int MaxLiveTabBudget = 12;

    public ThemeMode Theme { get; set; } = ThemeMode.System;

    public SearchEngine Engine { get; set; } = SearchEngine.Bing;

    public bool AdsBlockEnabled { get; set; } = true;

    /// <summary>How many tabs keep a mounted WebView2 before the oldest ones hibernate.</summary>
    public int LiveTabBudget { get; set; } = 5;

    public ReaderSettings Reader { get; set; } = new();

    /// <summary>Exact raw hosts whose requests bypass blocking (Android/Harmony parity).</summary>
    public List<string> BlockAllowHosts { get; set; } = new();

    public List<SitePermissionGrant> PermissionGrants { get; set; } = new();

    public bool IsHostAllowed(string rawHost) =>
        rawHost.Length > 0 && BlockAllowHosts.Any(host => host.Equals(rawHost, StringComparison.OrdinalIgnoreCase));

    public void AllowHost(string rawHost)
    {
        if (rawHost.Length == 0 || IsHostAllowed(rawHost))
        {
            return;
        }

        BlockAllowHosts.Add(rawHost.ToLowerInvariant());
    }

    public void BlockHost(string rawHost)
    {
        BlockAllowHosts.RemoveAll(host => host.Equals(rawHost, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Stored decision for an origin, or null when the user has not answered yet.</summary>
    public bool? PermissionFor(string origin, SitePermissionKind kind)
    {
        var grant = PermissionGrants.FirstOrDefault(
            item => item.Kind == kind && item.Origin.Equals(origin, StringComparison.OrdinalIgnoreCase));
        return grant?.Allowed;
    }

    public void RememberPermission(string origin, SitePermissionKind kind, bool allowed)
    {
        PermissionGrants.RemoveAll(
            item => item.Kind == kind && item.Origin.Equals(origin, StringComparison.OrdinalIgnoreCase));
        PermissionGrants.Add(new SitePermissionGrant { Origin = origin, Kind = kind, Allowed = allowed });
    }

    public static BrowserSettings Default() => new();

    /// <summary>Clamps whatever survived the settings file into a usable shape.</summary>
    public static BrowserSettings Normalize(BrowserSettings? settings)
    {
        var value = settings ?? new BrowserSettings();
        if (!Enum.IsDefined(value.Theme))
        {
            value.Theme = ThemeMode.System;
        }

        if (!Enum.IsDefined(value.Engine))
        {
            value.Engine = SearchEngine.Bing;
        }

        value.LiveTabBudget = Math.Clamp(value.LiveTabBudget, MinLiveTabBudget, MaxLiveTabBudget);
        value.Reader ??= new ReaderSettings();
        value.Reader.Normalize();
        value.BlockAllowHosts ??= new List<string>();
        value.BlockAllowHosts = value.BlockAllowHosts
            .Where(host => !string.IsNullOrWhiteSpace(host))
            .Select(host => host.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        value.PermissionGrants ??= new List<SitePermissionGrant>();
        value.PermissionGrants.RemoveAll(grant =>
            string.IsNullOrWhiteSpace(grant.Origin) || !Enum.IsDefined(grant.Kind));
        return value;
    }
}
