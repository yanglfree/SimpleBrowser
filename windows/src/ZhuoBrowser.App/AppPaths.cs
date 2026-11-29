using System.IO;

namespace ZhuoBrowser.App;

/// <summary>
/// Process-wide paths. Windows keeps everything under %LOCALAPPDATA%\ZhuoBrowser so the portable
/// exe never writes beside itself (a folder next to Program Files is read-only) and a per-user
/// WebView2 profile stays private to the account. The smoke run overrides the root so it never
/// touches a real profile.
/// </summary>
public static class AppPaths
{
    public const string StateRootVariable = "ZHUOBROWSER_STATE_ROOT";

    public static string Root { get; } = ResolveRoot();

    private static string ResolveRoot()
    {
        var overrideRoot = Environment.GetEnvironmentVariable(StateRootVariable);
        if (!string.IsNullOrWhiteSpace(overrideRoot))
        {
            return Path.GetFullPath(overrideRoot);
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZhuoBrowser");
    }

    public static string UserDataFolder => Ensure(Path.Combine(Root, "WebView2"));

    public static string StateFolder => Ensure(Path.Combine(Root, "state"));

    public static string AssetsFolder => Path.Combine(AppContext.BaseDirectory, "assets");

    public static string SettingsPath => Path.Combine(StateFolder, "settings.json");

    public static string SessionPath => Path.Combine(StateFolder, "session.json");

    public static string HistoryPath => Path.Combine(StateFolder, "history.json");

    public static string BookmarksPath => Path.Combine(StateFolder, "bookmarks.json");

    public static string DownloadsPath => Path.Combine(StateFolder, "downloads.json");

    public static string ReadingListPath => Path.Combine(StateFolder, "reading-list.json");

    public static string ArticlesFolder => Ensure(Path.Combine(StateFolder, "articles"));

    public static string IconsFolder => Ensure(Path.Combine(StateFolder, "icons"));

    public static string WallpaperCacheFolder => Ensure(Path.Combine(StateFolder, "wallpaper"));

    public static string BingWallpapersPath => Path.Combine(StateFolder, "bing-wallpapers.json");

    public static string ExtensionsPath => Path.Combine(StateFolder, "extensions.json");

    public static string ExtensionsFolder => Ensure(Path.Combine(StateFolder, "extensions"));

    /// <summary>Where `.zip`/`.crx` installs are unpacked (one folder per canonical id).</summary>
    public static string ExtensionPackagesFolder => Ensure(Path.Combine(ExtensionsFolder, "packages"));

    public static string AccountPath => Path.Combine(StateFolder, "account.json");

    /// <summary>The settings-scope document last pulled from the server, so a push can preserve the
    /// fields another client owns instead of replacing the whole document with a Windows subset.</summary>
    public static string SettingsSyncBasePath => Path.Combine(StateFolder, "settings-sync-base.json");

    public static string DownloadsFolder =>
        Ensure(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ZhuoBrowser"));

    private static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}
