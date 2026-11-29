namespace ZhuoBrowser.Core.Models;

/// <summary>
/// One new-tab quick-access tile. User-added tiles persist in settings; the shipped defaults come
/// from <see cref="Policy.QuickSitePolicy"/> so a fresh install is never an empty grid.
/// </summary>
public sealed class QuickSite
{
    public string Title { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public QuickSite Clone() => new() { Title = Title, Url = Url };
}
