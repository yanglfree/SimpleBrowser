using System.IO;
using System.Net.Http;
using ZhuoBrowser.Core.Models;

namespace ZhuoBrowser.App;

/// <summary>
/// Bing's daily wallpaper feed and 1920×1080 download cache. Network access lives here; parsing
/// and archive metadata are core policy so they stay unit-testable.
/// </summary>
public sealed class BingWallpaperService
{
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ZhuoBrowser/1.0");
        return client;
    }

    public async Task<IReadOnlyList<BingWallpaper>> FetchArchiveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await Client.GetStringAsync(
                BingWallpaperPolicy.ArchiveUrl, cancellationToken).ConfigureAwait(false);
            return BingWallpaperPolicy.ParseArchive(json, 8);
        }
        catch (Exception)
        {
            return Array.Empty<BingWallpaper>();
        }
    }

    /// <summary>Downloads (or reuses) the cached JPEG and returns its path, or null on failure.</summary>
    public async Task<string?> DownloadAsync(
        BingWallpaper wallpaper,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(wallpaper.ImageUrl))
        {
            return null;
        }

        Directory.CreateDirectory(AppPaths.WallpaperCacheFolder);
        var path = Path.Combine(
            AppPaths.WallpaperCacheFolder,
            BingWallpaperPolicy.CacheFileName(wallpaper.Date, wallpaper.UrlBase));

        if (File.Exists(path) && new FileInfo(path).Length > 1024)
        {
            return path;
        }

        try
        {
            using var response = await Client.GetAsync(
                wallpaper.ImageUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var temp = path + ".tmp";
            await using (var target = File.Create(temp))
            {
                await response.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }

            File.Move(temp, path, overwrite: true);
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
