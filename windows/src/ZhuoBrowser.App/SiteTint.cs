using System.Windows.Media;

namespace ZhuoBrowser.App;

/// <summary>
/// Deterministic tints for monogram favicon tiles. These are generated content, not chrome, so
/// they live outside the token palette; the values are muted enough to sit on both themes.
/// </summary>
public static class SiteTint
{
    private static readonly Color[] Colors =
    {
        Color.FromRgb(0x2E, 0x6B, 0x5C),
        Color.FromRgb(0x3D, 0x63, 0x8C),
        Color.FromRgb(0x8C, 0x5A, 0x3D),
        Color.FromRgb(0x6B, 0x4F, 0x7A),
        Color.FromRgb(0x7A, 0x6A, 0x35),
        Color.FromRgb(0x3F, 0x6F, 0x72),
        Color.FromRgb(0x7A, 0x45, 0x4B),
        Color.FromRgb(0x4F, 0x5C, 0x33),
    };

    private static readonly SolidColorBrush[] Brushes = Build();

    private static SolidColorBrush[] Build()
    {
        var brushes = new SolidColorBrush[Colors.Length];
        for (var index = 0; index < Colors.Length; index++)
        {
            var brush = new SolidColorBrush(Colors[index]);
            brush.Freeze();
            brushes[index] = brush;
        }

        return brushes;
    }

    public static Brush BrushFor(int index) =>
        Brushes[Math.Abs(index) % Brushes.Length];

    public static Brush SoftFor(int index)
    {
        var color = Colors[Math.Abs(index) % Colors.Length];
        var brush = new SolidColorBrush(Color.FromArgb(0x24, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }
}
