using System.IO;

namespace ZhuoBrowser.App;

/// <summary>
/// Process-wide paths. Windows keeps everything under %LOCALAPPDATA%\ZhuoBrowser so the portable
/// exe never writes beside itself (a folder next to Program Files is read-only) and a per-user
/// WebView2 profile stays private to the account.
/// </summary>
public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZhuoBrowser");

    public static string UserDataFolder => Ensure(Path.Combine(Root, "WebView2"));

    public static string StateFolder => Ensure(Path.Combine(Root, "state"));

    public static string AssetsFolder => Path.Combine(AppContext.BaseDirectory, "assets");

    public static string SettingsPath => Path.Combine(StateFolder, "settings.json");

    public static string SessionPath => Path.Combine(StateFolder, "session.json");

    public static string HistoryPath => Path.Combine(StateFolder, "history.json");

    public static string BookmarksPath => Path.Combine(StateFolder, "bookmarks.json");

    public static string DownloadsFolder =>
        Ensure(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ZhuoBrowser"));

    private static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}
