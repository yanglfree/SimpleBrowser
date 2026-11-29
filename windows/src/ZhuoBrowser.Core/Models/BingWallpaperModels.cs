using System.Text.Json;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.Core.Models;

/// <summary>One Bing daily wallpaper entry from the HPImageArchive feed.</summary>
public sealed class BingWallpaper
{
    public string Date { get; set; } = string.Empty;

    public string FullDate { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Copyright { get; set; } = string.Empty;

    public string UrlBase { get; set; } = string.Empty;

    public string ImageUrl { get; set; } = string.Empty;
}

/// <summary>A downloaded archive entry; <see cref="FilePath"/> is the cached 1920×1080 JPEG.</summary>
public sealed class BingWallpaperRecord
{
    public string Date { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Copyright { get; set; } = string.Empty;

    public string ImageUrl { get; set; } = string.Empty;

    public string FilePath { get; set; } = string.Empty;

    public long DownloadedAtUnix { get; set; }
}

/// <summary>
/// Pure Bing feed parsing. The archive endpoint returns up to eight daily images; we keep the
/// date, title, copyright and the <c>urlbase</c> needed for the 1920×1080 download URL.
/// </summary>
public static class BingWallpaperPolicy
{
    public const string ArchiveUrl =
        "https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=8&mkt=zh-CN";

    public const int MaxArchive = 16;

    public static IReadOnlyList<BingWallpaper> ParseArchive(string? json, int limit = 8)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<BingWallpaper>();
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("images", out var images) ||
                images.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<BingWallpaper>();
            }

            var result = new List<BingWallpaper>();
            foreach (var item in images.EnumerateArray())
            {
                if (result.Count >= Math.Clamp(limit, 1, MaxArchive))
                {
                    break;
                }

                var urlBase = String(item, "urlbase");
                var date = String(item, "startdate");
                if (urlBase.Length == 0 || date.Length == 0)
                {
                    continue;
                }

                result.Add(new BingWallpaper
                {
                    Date = date,
                    FullDate = String(item, "fullstartdate"),
                    Title = String(item, "title"),
                    Copyright = String(item, "copyright"),
                    UrlBase = urlBase,
                    ImageUrl = ImageUrl(urlBase),
                });
            }

            return result;
        }
        catch (JsonException)
        {
            return Array.Empty<BingWallpaper>();
        }
    }

    public static string ImageUrl(string urlBase, int width = 1920, int height = 1080)
    {
        var value = (urlBase ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return string.Empty;
        }

        return "https://www.bing.com" + value + "_" + width + "x" + height + ".jpg";
    }

    /// <summary>Stable cache name; the date is the archive key and the id avoids overwriting a
    /// same-day re-issue.</summary>
    public static string CacheFileName(string date, string urlBase)
    {
        var day = new string((date ?? string.Empty).Where(char.IsDigit).ToArray());
        if (day.Length < 8)
        {
            day = "unknown";
        }

        var id = new string((urlBase ?? string.Empty)
            .Where(ch => char.IsLetterOrDigit(ch)).ToArray());
        if (id.Length > 24)
        {
            id = id[^24..];
        }

        return "bing-" + day + "-" + (id.Length == 0 ? "image" : id) + ".jpg";
    }

    public static string DisplayDate(string date) =>
        date.Length == 8 && DateTime.TryParseExact(
            date, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var parsed)
            ? parsed.ToString("yyyy年M月d日")
            : date;

    /// <summary>Today's archive key (<c>yyyyMMdd</c>), so a stale daily image can be refreshed.</summary>
    public static string TodayKey(DateTime? now = null) =>
        (now ?? DateTime.Now).ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);

    public static string DisplayTitle(BingWallpaperRecord record) =>
        string.IsNullOrWhiteSpace(record.Title) ? DisplayDate(record.Date) : record.Title.Trim();

    private static string String(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
}

/// <summary>Persisted archive metadata; the JPEGs live beside it in the state folder.</summary>
public sealed class BingWallpaperStore
{
    private readonly string _path;
    private readonly List<BingWallpaperRecord> _entries;

    public BingWallpaperStore(string path, List<BingWallpaperRecord>? entries = null)
    {
        _path = path;
        _entries = entries ?? new List<BingWallpaperRecord>();
    }

    public static BingWallpaperStore Load(string path) =>
        new(path, JsonStore.Load<List<BingWallpaperRecord>>(path));

    public IReadOnlyList<BingWallpaperRecord> Entries => _entries;

    public BingWallpaperRecord? Find(string date) =>
        _entries.FirstOrDefault(entry => entry.Date == date);

    public BingWallpaperRecord AddOrReplace(BingWallpaperRecord record)
    {
        var existing = Find(record.Date);
        if (existing is not null)
        {
            _entries.Remove(existing);
            if (record.DownloadedAtUnix <= 0)
            {
                record.DownloadedAtUnix = existing.DownloadedAtUnix;
            }
        }

        _entries.Insert(0, record);
        if (_entries.Count > BingWallpaperPolicy.MaxArchive)
        {
            _entries.RemoveRange(
                BingWallpaperPolicy.MaxArchive,
                _entries.Count - BingWallpaperPolicy.MaxArchive);
        }

        return record;
    }

    public void Save() => JsonStore.Save(_path, _entries);
}
