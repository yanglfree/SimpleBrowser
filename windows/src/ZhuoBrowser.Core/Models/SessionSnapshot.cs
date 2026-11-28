using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.Core.Models;

public sealed class TabSnapshot
{
    public string Url { get; set; } = UrlPolicy.HomeUrl;

    public string Title { get; set; } = string.Empty;

    public bool IsDesktop { get; set; }

    /// <summary>Private tabs never reach disk; the field exists so a saved file can be validated.</summary>
    public bool IsPrivate { get; set; }
}

public sealed class WindowSnapshot
{
    // Nullable: JSON cannot carry NaN, and "no saved position" must stay distinguishable.
    public double? Left { get; set; }

    public double? Top { get; set; }

    public double Width { get; set; } = 1200;

    public double Height { get; set; } = 820;

    public bool Maximized { get; set; }
}

public sealed class SessionSnapshot
{
    public List<TabSnapshot> Tabs { get; set; } = new();

    public int ActiveIndex { get; set; }

    public WindowSnapshot Window { get; set; } = new();

    /// <summary>Drops private tabs and keeps only resumable web URLs.</summary>
    public SessionSnapshot Sanitized()
    {
        var tabs = (Tabs ?? new List<TabSnapshot>())
            .Where(tab => !tab.IsPrivate)
            .Where(tab => !string.IsNullOrWhiteSpace(tab.Url))
            .Take(30)
            .ToList();

        if (tabs.Count == 0)
        {
            tabs.Add(new TabSnapshot());
        }

        return new SessionSnapshot
        {
            Tabs = tabs,
            ActiveIndex = Math.Clamp(ActiveIndex, 0, tabs.Count - 1),
            Window = Window ?? new WindowSnapshot(),
        };
    }
}
