using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.App;

/// <summary>
/// On-disk favicon cache (<c>%LOCALAPPDATA%\ZhuoBrowser\state\icons</c>). WebView2 reports icon
/// bytes per page; caching them by host keeps tabs and the new-tab grid stable across launches and
/// avoids a network request just to paint a tile.
/// </summary>
public static class FaviconCache
{
    private static readonly object Gate = new();

    public static ImageSource? Load(string rawHost)
    {
        var host = UrlPolicy.RawHost(rawHost);
        var path = PathFor(host);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = 32;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static async Task<ImageSource?> SaveAsync(string rawHost, Stream source)
    {
        var host = UrlPolicy.RawHost(rawHost);
        if (host.Length == 0)
        {
            return null;
        }

        var path = PathFor(host);
        try
        {
            Directory.CreateDirectory(AppPaths.IconsFolder);
            var temp = path + ".tmp";
            await using (var target = File.Create(temp))
            {
                await source.CopyToAsync(target).ConfigureAwait(false);
            }

            lock (Gate)
            {
                File.Move(temp, path, overwrite: true);
            }
        }
        catch (Exception)
        {
            return null;
        }

        return Load(host);
    }

    public static string PathFor(string rawHost) =>
        Path.Combine(AppPaths.IconsFolder, FaviconPolicy.CacheFileName(rawHost));

    public static void Clear()
    {
        try
        {
            if (Directory.Exists(AppPaths.IconsFolder))
            {
                Directory.Delete(AppPaths.IconsFolder, recursive: true);
            }
        }
        catch (IOException)
        {
            // A locked icon file is cosmetic; leave it for the next clear.
        }
    }
}
