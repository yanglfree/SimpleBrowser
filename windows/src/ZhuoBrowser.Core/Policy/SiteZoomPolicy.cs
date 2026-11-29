namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Per-site zoom, the Chrome/Safari model: a page inherits the default zoom, a site the user
/// adjusted keeps its own factor, and reset removes the override. Values are clamped to a range
/// WebView2 renders sanely, and the key is the raw host so a scheme change does not split a site.
/// </summary>
public static class SiteZoomPolicy
{
    public const double MinZoom = 0.5;
    public const double MaxZoom = 3.0;
    public const double Step = 0.1;
    public const double DefaultZoom = 1.0;

    /// <summary>Small steps feel wrong at the edges; round to one decimal to keep the label stable.</summary>
    public static double Clamp(double value) =>
        Math.Round(Math.Clamp(double.IsFinite(value) ? value : DefaultZoom, MinZoom, MaxZoom), 1);

    public static double StepUp(double value) => Clamp(value + Step);

    public static double StepDown(double value) => Clamp(value - Step);

    public static double Reset() => DefaultZoom;

    /// <summary>Resolves the zoom to apply: the site override, else the user default, clamped.</summary>
    public static double Resolve(string url, IReadOnlyDictionary<string, double>? overrides, double defaultZoom)
    {
        var fallback = Clamp(defaultZoom);
        if (overrides is null)
        {
            return fallback;
        }

        var host = UrlPolicy.RawHost(url);
        return host.Length > 0 && overrides.TryGetValue(host, out var value) ? Clamp(value) : fallback;
    }

    public static Dictionary<string, double> Normalize(IEnumerable<KeyValuePair<string, double>>? overrides)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        if (overrides is null)
        {
            return result;
        }

        foreach (var pair in overrides)
        {
            var host = (pair.Key ?? string.Empty).Trim().ToLowerInvariant();
            if (host.Length == 0 || !double.IsFinite(pair.Value) || Math.Abs(pair.Value - DefaultZoom) < 0.001)
            {
                // A value equal to the default is not an override; dropping it keeps the map small.
                continue;
            }

            result[host] = Clamp(pair.Value);
        }

        return result;
    }

    public static string Label(double zoom) =>
        (zoom * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
}
