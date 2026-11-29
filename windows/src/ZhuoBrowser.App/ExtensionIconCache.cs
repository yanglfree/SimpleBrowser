using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhuoBrowser.App;

/// <summary>
/// Loads extension icons from their manifest folder. Kept separate from <see cref="FaviconCache"/>
/// because extension art is local, larger, and must never be fetched over the network.
/// </summary>
public static class ExtensionIconCache
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        lock (Cache)
        {
            if (Cache.TryGetValue(path, out var cached))
            {
                return cached;
            }
        }

        var image = Decode(path);
        lock (Cache)
        {
            Cache[path] = image;
        }

        return image;
    }

    private static ImageSource? Decode(string path)
    {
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
            image.DecodePixelWidth = 48;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            // A broken PNG costs the icon, not the row.
            return null;
        }
    }

    public static void Clear()
    {
        lock (Cache)
        {
            Cache.Clear();
        }
    }
}
