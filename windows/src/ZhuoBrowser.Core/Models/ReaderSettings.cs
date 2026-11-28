namespace ZhuoBrowser.Core.Models;

public enum ReaderPaper
{
    White = 0,
    Sepia = 1,
    Night = 2,
}

/// <summary>Reader palette, kept byte-identical to the Harmony/Android reader so the exported
/// script renders the same document in every shell.</summary>
public sealed class ReaderTheme
{
    public required string Background { get; init; }
    public required string PillBackground { get; init; }
    public required string PillBorder { get; init; }
    public required string TextPrimary { get; init; }
    public required string TextSecondary { get; init; }
    public required string Border { get; init; }
    public required string Body { get; init; }
    public required string Title { get; init; }
    public string Accent { get; init; } = "#2E6B5C";
    public bool IsDark { get; init; }

    public static ReaderTheme For(ReaderPaper paper) => paper switch
    {
        ReaderPaper.White => new ReaderTheme
        {
            Background = "#FFFFFF",
            PillBackground = "#F4F3EF",
            PillBorder = "#E6E3DC",
            TextPrimary = "#1A1A18",
            TextSecondary = "#7A7870",
            Border = "#EAE7E1",
            Body = "#3A3934",
            Title = "#1A1A18",
        },
        ReaderPaper.Night => new ReaderTheme
        {
            Background = "#26251F",
            PillBackground = "#33322B",
            PillBorder = "#424037",
            TextPrimary = "#F5F3EE",
            TextSecondary = "#8E8B82",
            Border = "#383630",
            Body = "#C9C6BE",
            Title = "#F5F3EE",
            IsDark = true,
        },
        _ => new ReaderTheme
        {
            Background = "#F1EFEA",
            PillBackground = "#E6E3DC",
            PillBorder = "#D8D4CA",
            TextPrimary = "#1A1A18",
            TextSecondary = "#7A7870",
            Border = "#E2DDD5",
            Body = "#3A3934",
            Title = "#1A1A18",
        },
    };
}

public sealed class ReaderSettings
{
    public const int FontMin = 15;
    public const int FontMax = 21;
    public const int FontStep = 2;
    public static readonly int[] LineHeights = { 170, 205, 240 };

    public int FontSize { get; set; } = 17;

    public int LineHeightIndex { get; set; } = 1;

    public ReaderPaper Paper { get; set; } = ReaderPaper.Sepia;

    public ReaderSettings Clone() => new()
    {
        FontSize = FontSize,
        LineHeightIndex = LineHeightIndex,
        Paper = Paper,
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanShrink => FontSize - FontStep >= FontMin;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanGrow => FontSize + FontStep <= FontMax;

    [System.Text.Json.Serialization.JsonIgnore]
    public string LineHeightCss =>
        (LineHeights[Math.Clamp(LineHeightIndex, 0, LineHeights.Length - 1)] / 100.0)
        .ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public ReaderSettings Shrink() => CanShrink ? With(FontSize - FontStep) : this;

    public ReaderSettings Grow() => CanGrow ? With(FontSize + FontStep) : this;

    public ReaderSettings CycleLineHeight() => With(
        FontSize,
        (LineHeightIndex + 1) % LineHeights.Length);

    public ReaderSettings WithPaper(ReaderPaper paper) => new()
    {
        FontSize = FontSize,
        LineHeightIndex = LineHeightIndex,
        Paper = paper,
    };

    public ReaderSettings WithFontSize(int fontSize) => new()
    {
        FontSize = Math.Clamp(fontSize, FontMin, FontMax),
        LineHeightIndex = LineHeightIndex,
        Paper = Paper,
    };

    private ReaderSettings With(int fontSize, int? lineHeightIndex = null) => new()
    {
        FontSize = fontSize,
        LineHeightIndex = lineHeightIndex ?? LineHeightIndex,
        Paper = Paper,
    };

    public void Normalize()
    {
        FontSize = Math.Clamp(FontSize, FontMin, FontMax);
        // Keep the step grid so repeated grow/shrink lands on real sizes.
        if ((FontSize - FontMin) % FontStep != 0)
        {
            FontSize = FontMin;
        }

        LineHeightIndex = Math.Clamp(LineHeightIndex, 0, LineHeights.Length - 1);
        if (!Enum.IsDefined(Paper))
        {
            Paper = ReaderPaper.Sepia;
        }
    }
}
