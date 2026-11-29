using System.Text.Json.Serialization;

namespace ZhuoBrowser.Core.Models;

public enum DownloadState
{
    Downloading = 0,
    Paused = 1,
    Completed = 2,
    Failed = 3,
    Cancelled = 4,
}

/// <summary>
/// One persisted download. The record survives relaunches (macOS parity), so the downloads panel
/// can still open a file after the browser restarts; the live WebView2 operation is attached by the
/// app layer under <see cref="Id"/>.
/// </summary>
public sealed class DownloadRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string SourceUrl { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public string FilePath { get; set; } = string.Empty;

    public long ReceivedBytes { get; set; }

    public long TotalBytes { get; set; }

    public DownloadState State { get; set; } = DownloadState.Downloading;

    public string ErrorMessage { get; set; } = string.Empty;

    /// <summary>Unix seconds; every shell stores the same numeric field.</summary>
    public long CreatedAtUnix { get; set; }

    public long? CompletedAtUnix { get; set; }

    /// <summary>True while the user has paused the live operation (WebView2 keeps State=InProgress).</summary>
    [JsonIgnore]
    public bool IsUserPaused { get; set; }

    [JsonIgnore]
    public double Progress => TotalBytes > 0
        ? Math.Clamp(ReceivedBytes / (double)TotalBytes, 0, 1)
        : State == DownloadState.Completed ? 1 : 0;

    [JsonIgnore]
    public string StatusText => State switch
    {
        DownloadState.Downloading => TotalBytes > 0
            ? $"{DownloadPolicy.FormatBytes(ReceivedBytes)} / {DownloadPolicy.FormatBytes(TotalBytes)}"
            : DownloadPolicy.FormatBytes(ReceivedBytes),
        DownloadState.Paused => "已暂停 · " + DownloadPolicy.FormatBytes(ReceivedBytes),
        DownloadState.Completed => "已完成 · " + DownloadPolicy.FormatBytes(Math.Max(ReceivedBytes, TotalBytes)),
        DownloadState.Cancelled => "已取消",
        DownloadState.Failed => string.IsNullOrWhiteSpace(ErrorMessage) ? "下载失败" : ErrorMessage,
        _ => string.Empty,
    };

    [JsonIgnore]
    public bool CanPause => State == DownloadState.Downloading;

    [JsonIgnore]
    public bool CanResume => State == DownloadState.Paused;

    [JsonIgnore]
    public bool CanCancel => State is DownloadState.Downloading or DownloadState.Paused;

    [JsonIgnore]
    public bool CanOpen => State == DownloadState.Completed && File.Exists(FilePath);

    /// <summary>Options used by the downloads panel for the secondary row.</summary>
    [JsonIgnore]
    public string Detail => string.IsNullOrWhiteSpace(FilePath)
        ? StatusText
        : Path.GetDirectoryName(FilePath) ?? StatusText;
}

/// <summary>Pure helpers shared by the store, the app and the tests.</summary>
public static class DownloadPolicy
{
    /// <summary>NTFS-forbidden characters and trailing dots/spaces become underscores.</summary>
    public static string SanitizeFileName(string? suggested, string fallback = "download")
    {
        var value = (suggested ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return fallback;
        }

        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value)
        {
            builder.Append(IsFileNameIllegal(ch) ? '_' : ch);
        }

        var cleaned = builder.ToString().Trim().TrimEnd('.', ' ');
        if (cleaned.Length == 0 || cleaned == "." || cleaned == "..")
        {
            return fallback;
        }

        // Keep the extension visible for the common "very long title" case.
        if (cleaned.Length > 160)
        {
            var extension = Path.GetExtension(cleaned);
            var stem = Path.GetFileNameWithoutExtension(cleaned);
            cleaned = stem[..Math.Min(stem.Length, 150)] + extension;
        }

        return cleaned;
    }

    /// <summary>Appends " (1)", " (2)" … until <paramref name="exists"/> says the path is free.</summary>
    public static string UniqueName(string fileName, Func<string, bool> exists)
    {
        if (!exists(fileName))
        {
            return fileName;
        }

        var extension = Path.GetExtension(fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        for (var index = 1; index < 1000; index++)
        {
            var candidate = $"{stem} ({index}){extension}";
            if (!exists(candidate))
            {
                return candidate;
            }
        }

        return $"{stem}-{Guid.NewGuid():N}{extension}";
    }

    public static string GuessFileName(string? uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            var name = Path.GetFileName(parsed.LocalPath);
            if (!string.IsNullOrWhiteSpace(name))
            {
                return SanitizeFileName(Uri.UnescapeDataString(name));
            }
        }

        return "download-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
    }

    /// <summary>Executable/script extensions that deserve an explicit confirmation before writing.</summary>
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle",
        ".bat", ".cmd", ".com", ".scr", ".pif", ".cpl", ".msc", ".reg", ".lnk",
        ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".ps1", ".ps1xml",
        ".jar", ".dll", ".sys", ".iso", ".img", ".vhd", ".vhdx", ".dmg", ".pkg",
    };

    /// <summary>
    /// True when the file type can execute code or mount a disk image. WebView2's own SmartScreen
    /// gate only runs for downloads it manages, and this shell writes the file itself, so the
    /// shell has to ask before handing over one of these.
    /// </summary>
    public static bool IsPotentiallyDangerous(string? fileName) =>
        DangerousExtensions.Contains(Path.GetExtension(fileName ?? string.Empty));

    /// <summary>
    /// Windows' reserved filename characters plus the control range. The set is fixed rather than
    /// <see cref="Path.GetInvalidFileNameChars"/> so the same name is produced and asserted on every
    /// host (the test suite runs on macOS too).
    /// </summary>
    public static bool IsFileNameIllegal(char ch) =>
        ch < 32 || ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*';

    /// <summary>Bytes as a short human label; keeps one decimal for MB/GB.</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        var kb = bytes / 1024.0;
        if (kb < 1024)
        {
            return bytes < 1024 ? $"{bytes} B" : $"{kb:0} KB";
        }

        var mb = kb / 1024.0;
        if (mb < 1024)
        {
            return $"{mb:0.0} MB";
        }

        return $"{mb / 1024.0:0.00} GB";
    }

    /// <summary>State transition guard, so a late WebView2 event cannot revive a cancelled record.</summary>
    public static DownloadState Apply(DownloadState current, DownloadState next) => current switch
    {
        DownloadState.Cancelled => DownloadState.Cancelled,
        DownloadState.Completed => next == DownloadState.Cancelled ? DownloadState.Cancelled : DownloadState.Completed,
        DownloadState.Failed when next == DownloadState.Downloading => DownloadState.Failed,
        _ => next,
    };
}
