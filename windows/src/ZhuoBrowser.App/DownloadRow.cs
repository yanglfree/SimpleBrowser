using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using ZhuoBrowser.Core.Models;

namespace ZhuoBrowser.App;

/// <summary>
/// One row in the downloads panel. The <see cref="DownloadRecord"/> is the persisted truth; the
/// WebView2 operation is attached only while the process owns the download, so a relaunch still
/// lists the file and can open it, but cannot resume it.
/// </summary>
public sealed class DownloadRow : INotifyPropertyChanged
{
    public DownloadRow(DownloadRecord record)
    {
        Record = record;
    }

    public DownloadRecord Record { get; }

    public CoreWebView2DownloadOperation? Operation { get; set; }

    /// <summary>
    /// Started from a private tab: the row lives only for this session and is never written to
    /// downloads.json (the download itself is still saved to the user's Downloads folder).
    /// </summary>
    public bool IsPrivate { get; init; }

    public string Id => Record.Id;

    public string Name => Record.FileName;

    public string Path => Record.FilePath;

    public string State => Record.StatusText;

    public string Detail => Record.Detail;

    public double Progress => Record.Progress;

    public bool CanPause => Operation is not null && Record.CanPause;

    public bool CanResume => Operation is not null && Record.CanResume;

    public bool CanCancel => Operation is not null && Record.CanCancel;

    public bool CanOpen => Record.CanOpen;

    public void Refresh()
    {
        foreach (var name in new[]
                 {
                     nameof(State), nameof(Detail), nameof(Progress),
                     nameof(CanPause), nameof(CanResume), nameof(CanCancel), nameof(CanOpen),
                 })
        {
            OnPropertyChanged(name);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A page action offered by the custom WebView2 context menu.</summary>
public enum PageCommand
{
    OpenInNewTab,
    OpenInPrivateTab,
    CopyLink,
    CopySelection,
    SearchSelection,
    AddToFavorites,
    SaveToReading,
    ToggleSiteBlocking,
    ReaderMode,
}

/// <summary>Favicon/monogram choice for a tab or favorite tile.</summary>
public sealed class SiteGlyph
{
    public ImageSource? Icon { get; init; }

    public string Letter { get; init; } = "?";

    public int TintIndex { get; init; }

    public string Host { get; init; } = string.Empty;

    public Brush Tint => SiteTint.BrushFor(TintIndex);

    public Brush SoftTint => SiteTint.SoftFor(TintIndex);

    public bool HasIcon => Icon is not null;
}
