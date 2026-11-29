using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.Core.Models;

/// <summary>
/// Chrome colour scheme. Light owns slot 0 because it is the shipped default: settings files
/// written by the preview shell stored <c>System</c> as 0, so an existing install lands on the
/// light default instead of inheriting a dark OS profile it never asked for.
/// </summary>
public enum ThemeMode
{
    Light = 0,
    Dark = 1,
    System = 2,
}

public enum SitePermissionKind
{
    Camera = 0,
    Microphone = 1,
    Location = 2,
    Notifications = 3,
    Clipboard = 4,
}

/// <summary>New-tab background source (macOS parity: none / accent wash / local image).</summary>
public enum WallpaperMode
{
    None = 0,
    Accent = 1,
    Custom = 2,
    Bing = 3,
}

public sealed class SitePermissionGrant
{
    public string Origin { get; set; } = string.Empty;

    public SitePermissionKind Kind { get; set; }

    public bool Allowed { get; set; }
}

public sealed class BrowserSettings
{
    public const int MinLiveTabBudget = TabResidencyPolicy.MinLiveBudget;
    public const int MaxLiveTabBudget = TabResidencyPolicy.MaxLiveBudget;

    /// <summary>Schema 1 shipped the desktop defaults: light chrome and an on-by-default wallpaper.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Written with every save. 0 means the file predates the desktop defaults, so the loader can
    /// adopt them once instead of overriding a source the user picked afterwards. The default is
    /// 0 (not the current version) so a legacy file without the field is still recognisable.
    /// </summary>
    public int SchemaVersion { get; set; }

    public ThemeMode Theme { get; set; } = ThemeMode.Light;

    public SearchEngine Engine { get; set; } = SearchEngine.Bing;

    public bool AdsBlockEnabled { get; set; } = true;

    /// <summary>Runs the shared cleanup script after a load (cookie walls, interstitials).</summary>
    public bool CosmeticCleanupEnabled { get; set; } = true;

    public TrackingPreventionLevel TrackingPrevention { get; set; } = TrackingPreventionLevel.Balanced;

    /// <summary>Upgrade http:// to https:// and retry HTTP only when the secure attempt fails.</summary>
    public bool AlwaysUseSecureConnections { get; set; } = true;

    public bool SendDoNotTrack { get; set; } = true;

    /// <summary>WebView2's built-in form autofill and password save (the desktop analogue of the
    /// macOS credential store). Off means every form is typed from scratch.</summary>
    public bool AutofillEnabled { get; set; } = true;

    /// <summary>Cookies, cache and site settings are removed when the last window closes.</summary>
    public bool ClearOnExit { get; set; }

    /// <summary>Opt-in memory saver. Off means every tab stays resident (macOS default).</summary>
    public bool TabHibernationEnabled { get; set; }

    /// <summary>Only consulted while <see cref="TabHibernationEnabled"/> is on.</summary>
    public int LiveTabBudget { get; set; } = TabResidencyPolicy.DefaultLiveBudget;

    public bool RestoreSessionOnLaunch { get; set; } = true;

    public bool ShowQuickSites { get; set; } = true;

    /// <summary>Explicit new-tab shortcuts, in the user's order. Shipped defaults fill the rest.</summary>
    public List<QuickSite> QuickSites { get; set; } = new();

    /// <summary>Hosts whose default tile the user removed; keeps a shipped default from returning.</summary>
    public List<string> HiddenQuickHosts { get; set; } = new();

    public bool AddressSuggestionsEnabled { get; set; } = true;

    /// <summary>Whether the docked bookmarks/reading/history sidebar is open.</summary>
    public bool SidebarVisible { get; set; }

    /// <summary>Check the configured update manifest on startup.</summary>
    public bool AutoUpdateEnabled { get; set; } = true;

    public long LastUpdateCheckUnix { get; set; }

    /// <summary>Local wall-clock of the last settings edit (ms), used to merge cloud settings.</summary>
    public long UpdatedAtMs { get; set; }

    /// <summary>Last settings scope version acknowledged by the sync server.</summary>
    public int SyncedSettingsVersion { get; set; }

    public double DefaultZoom { get; set; } = SiteZoomPolicy.DefaultZoom;

    public Dictionary<string, double> SiteZoomLevels { get; set; } = new();

    public WallpaperMode WallpaperMode { get; set; } = WallpaperMode.Bing;

    public string WallpaperPath { get; set; } = string.Empty;

    /// <summary>Selected Bing archive date (yyyyMMdd) when <see cref="WallpaperMode.Bing"/> is active.</summary>
    public string BingWallpaperDate { get; set; } = string.Empty;

    /// <summary>
    /// True when the user picked a specific archive date. Startup must not roll such a choice
    /// forward to "today" — that is what made a deliberately pinned Bing date flip every launch.
    /// </summary>
    public bool BingWallpaperPinned { get; set; }

    /// <summary>Display names for WebView2 profiles; each keeps its own cookies/cache/login state.</summary>
    public List<string> Profiles { get; set; } = new() { ProfilePolicy.DefaultName };

    public string ActiveProfile { get; set; } = ProfilePolicy.DefaultName;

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

    /// <summary>Zoom to apply to a URL before the WebView has its own per-site factor.</summary>
    public double ZoomFor(string url) =>
        SiteZoomPolicy.Resolve(url, SiteZoomLevels, DefaultZoom);

    public void RememberZoom(string url, double zoom)
    {
        var host = UrlPolicy.RawHost(url);
        if (host.Length == 0)
        {
            return;
        }

        var clamped = SiteZoomPolicy.Clamp(zoom);
        if (Math.Abs(clamped - SiteZoomPolicy.DefaultZoom) < 0.001)
        {
            SiteZoomLevels.Remove(host);
            return;
        }

        SiteZoomLevels[host] = clamped;
    }

    public static BrowserSettings Default() => new();

    /// <summary>Clamps whatever survived the settings file into a usable shape.</summary>
    public static BrowserSettings Normalize(BrowserSettings? settings)
    {
        var value = settings ?? new BrowserSettings();
        if (!Enum.IsDefined(value.Theme))
        {
            value.Theme = ThemeMode.Light;
        }

        if (!Enum.IsDefined(value.Engine))
        {
            value.Engine = SearchEngine.Bing;
        }

        if (!Enum.IsDefined(value.TrackingPrevention))
        {
            value.TrackingPrevention = TrackingPreventionLevel.Balanced;
        }

        if (!Enum.IsDefined(value.WallpaperMode))
        {
            value.WallpaperMode = WallpaperMode.None;
        }

        // Pre-schema files stored None for "never picked a wallpaper" because None was the old
        // default; adopt the new desktop default once. Any other surviving source is left alone.
        if (value.SchemaVersion < CurrentSchemaVersion)
        {
            if (value.WallpaperMode == WallpaperMode.None)
            {
                value.WallpaperMode = WallpaperMode.Bing;
            }

            value.SchemaVersion = CurrentSchemaVersion;
        }

        value.SchemaVersion = Math.Max(value.SchemaVersion, CurrentSchemaVersion);

        value.LiveTabBudget = Math.Clamp(value.LiveTabBudget, MinLiveTabBudget, MaxLiveTabBudget);
        value.DefaultZoom = SiteZoomPolicy.Clamp(value.DefaultZoom);
        value.SiteZoomLevels = SiteZoomPolicy.Normalize(value.SiteZoomLevels);
        value.QuickSites = QuickSitePolicy.NormalizeCustom(value.QuickSites);
        value.HiddenQuickHosts = QuickSitePolicy.NormalizeHidden(value.HiddenQuickHosts);
        value.WallpaperPath = (value.WallpaperPath ?? string.Empty).Trim();
        value.BingWallpaperDate = (value.BingWallpaperDate ?? string.Empty).Trim();
        if (value.WallpaperMode == WallpaperMode.Custom && value.WallpaperPath.Length == 0)
        {
            value.WallpaperMode = WallpaperMode.None;
        }

        value.Profiles = ProfilePolicy.NormalizeList(value.Profiles);
        value.ActiveProfile = ProfilePolicy.ResolveActive(value.ActiveProfile, value.Profiles);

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
