using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ZhuoBrowser.Core.Models;
using ThemeMode = ZhuoBrowser.Core.Models.ThemeMode;

namespace ZhuoBrowser.App;

/// <summary>
/// Applies the shared <c>core/tokens/color.json</c> palette to WPF resources. The chrome must not
/// hard-code hex values (DESIGN.md), so every brush the window uses comes from here.
/// </summary>
public static class ThemeService
{
    private static readonly Dictionary<string, string> FallbackLight = new()
    {
        ["page_background"] = "#FAF9F7",
        ["surface_panel"] = "#FFFFFF",
        ["surface_subtle"] = "#F1EFEA",
        ["text_primary"] = "#1A1A18",
        ["text_secondary"] = "#8B877F",
        ["border"] = "#E5E2DB",
        ["accent"] = "#2E6B5C",
        ["accent_strong"] = "#2E6B5C",
        ["danger"] = "#B3483B",
    };

    private static readonly Dictionary<string, string> FallbackDark = new()
    {
        ["page_background"] = "#131311",
        ["surface_panel"] = "#1D1D1A",
        ["surface_subtle"] = "#26251F",
        ["text_primary"] = "#F5F3EE",
        ["text_secondary"] = "#8B877F",
        ["border"] = "#26251F",
        ["accent"] = "#2E6B5C",
        ["accent_strong"] = "#84A794",
        ["danger"] = "#B3483B",
    };

    private static Dictionary<string, string>? _light;
    private static Dictionary<string, string>? _dark;

    public static bool IsDark { get; private set; }

    public static ThemeMode Mode { get; private set; } = ThemeMode.System;

    /// <summary>Raised after the palette changed so live WebViews can follow the color scheme.</summary>
    public static event EventHandler? Changed;

    public static bool SystemPrefersDark()
    {
        try
        {
            var value = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                1);
            return value is int light && light == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool ResolveIsDark(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => false,
        ThemeMode.Dark => true,
        _ => SystemPrefersDark(),
    };

    public static string Token(string name, bool? dark = null)
    {
        var palette = (dark ?? IsDark) ? EnsureDark() : EnsureLight();
        return palette.TryGetValue(name, out var value)
            ? value
            : (dark ?? IsDark ? FallbackDark : FallbackLight)[name];
    }

    public static Color TokenColor(string name) => (Color)ColorConverter.ConvertFromString(Token(name));

    public static void Apply(ThemeMode mode)
    {
        Mode = mode;
        IsDark = ResolveIsDark(mode);
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        foreach (var name in FallbackLight.Keys)
        {
            var color = TokenColor(name);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            resources["Brush_" + name] = brush;
            resources["Color_" + name] = color;
        }

        var panel = TokenColor("surface_panel");
        var text = TokenColor("text_primary");
        var hover = Blend(panel, text, IsDark ? 0.12 : 0.06);
        var pressed = Blend(panel, text, IsDark ? 0.2 : 0.12);
        resources["Brush_hover"] = Freeze(hover);
        resources["Brush_pressed"] = Freeze(pressed);
        resources["Brush_accent_soft"] = Freeze(Blend(TokenColor("accent"), panel, IsDark ? 0.28 : 0.14));
        resources["Brush_scrim"] = Freeze(Color.FromArgb(0x8C, 0x10, 0x10, 0x0E));
        resources["Brush_on_accent"] = Freeze(Colors.White);

        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color Blend(Color background, Color foreground, double amount)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + ((b - a) * amount));
        return Color.FromRgb(Mix(background.R, foreground.R), Mix(background.G, foreground.G), Mix(background.B, foreground.B));
    }

    private static Dictionary<string, string> EnsureLight() =>
        _light ??= ReadPalette("light") ?? FallbackLight;

    private static Dictionary<string, string> EnsureDark() =>
        _dark ??= ReadPalette("dark") ?? FallbackDark;

    private static Dictionary<string, string>? ReadPalette(string name)
    {
        var path = Path.Combine(AppPaths.AssetsFolder, "tokens", "color.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty(name, out var palette))
            {
                return null;
            }

            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in palette.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    result[property.Name] = property.Value.GetString() ?? string.Empty;
                }
            }

            return result.Count > 0 ? result : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
