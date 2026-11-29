using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ZhuoBrowser.Core.Models;

public sealed class CapturedImage
{
    public int Index { get; set; }

    public string Url { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;
}

/// <summary>Raw JSON returned by <c>core/js/article-capture.js</c>.</summary>
public sealed class ArticleCapturePayload
{
    public string Title { get; set; } = string.Empty;

    public string Author { get; set; } = string.Empty;

    public string CanonicalUrl { get; set; } = string.Empty;

    public string SourceUrl { get; set; } = string.Empty;

    public string Html { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public string Markdown { get; set; } = string.Empty;

    public List<CapturedImage> Images { get; set; } = new();

    [JsonIgnore]
    public bool HasContent => Text.Trim().Length >= 20 && Html.Length > 0;
}

public sealed class ReadingArticle
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string SourceUrl { get; set; } = string.Empty;

    public string CanonicalUrl { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Author { get; set; } = string.Empty;

    public string Excerpt { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public string Html { get; set; } = string.Empty;

    public string Markdown { get; set; } = string.Empty;

    public List<CapturedImage> Images { get; set; } = new();

    public long CreatedAtUnix { get; set; }

    public long ReadAtUnix { get; set; }

    [JsonIgnore]
    public bool IsRead => ReadAtUnix > 0;

    [JsonIgnore]
    public int CharacterCount => Text.Length;

    [JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title)
        ? (string.IsNullOrWhiteSpace(SourceUrl) ? "未命名文章" : SourceUrl)
        : Title.Trim();

    [JsonIgnore]
    public string DisplayAuthor => string.IsNullOrWhiteSpace(Author) ? "未知来源" : Author.Trim();

    [JsonIgnore]
    public string StatusText => (IsRead ? "已读" : "未读") + " · " + CharacterCount + " 字";
}

/// <summary>
/// Parsing, cleanup and offline rendering for captured articles. The capture script already strips
/// scripts/forms and most attributes, but the HTML still passes through here so a stored article is
/// safe to render from disk with a restrictive CSP.
/// </summary>
public static class ReadingArticlePolicy
{
    public const int MaxArticles = 200;
    public const int ExcerptLength = 180;

    private static readonly Regex ScriptBlock = new(
        @"<script[\s\S]*?</script>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex EventAttribute = new(
        @"\son[a-z]+\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex JavaScriptUrl = new(
        @"javascript:", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static ArticleCapturePayload? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<ArticleCapturePayload>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
            });
            if (payload is null)
            {
                return null;
            }

            payload.Images ??= new List<CapturedImage>();
            return payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static ReadingArticle CreateArticle(ArticleCapturePayload payload, long nowUnix)
    {
        var html = SanitizeHtml(RestoreImageSources(payload.Html, payload.Images));
        html = RemoveDuplicateHeading(html, payload.Title);
        var text = (payload.Text ?? string.Empty).Replace("\r\n", "\n").Trim();
        var source = string.IsNullOrWhiteSpace(payload.SourceUrl) ? payload.CanonicalUrl : payload.SourceUrl;

        return new ReadingArticle
        {
            SourceUrl = source ?? string.Empty,
            CanonicalUrl = payload.CanonicalUrl ?? string.Empty,
            Title = string.IsNullOrWhiteSpace(payload.Title) ? source ?? string.Empty : payload.Title.Trim(),
            Author = (payload.Author ?? string.Empty).Trim(),
            Excerpt = Excerpt(text),
            Text = text,
            Html = html,
            Markdown = payload.Markdown ?? string.Empty,
            Images = payload.Images ?? new List<CapturedImage>(),
            CreatedAtUnix = nowUnix,
        };
    }

    public static string Excerpt(string text, int length = ExcerptLength)
    {
        var value = Regex.Replace(text ?? string.Empty, @"\s+", " ").Trim();
        if (value.Length <= length)
        {
            return value;
        }

        return value[..length].TrimEnd() + "…";
    }

    /// <summary>The capture script rewrites <c>src</c> to offline paths; without downloading images
    /// we point them back at the original URLs so the page still renders online.</summary>
    public static string RestoreImageSources(string? html, IReadOnlyList<CapturedImage>? images)
    {
        var value = html ?? string.Empty;
        foreach (var image in images ?? Array.Empty<CapturedImage>())
        {
            if (string.IsNullOrWhiteSpace(image.FileName) || string.IsNullOrWhiteSpace(image.Url))
            {
                continue;
            }

            var encoded = WebUtility.HtmlEncode(image.Url.Trim());
            value = value
                .Replace("src=\"images/" + image.FileName + "\"", "src=\"" + encoded + "\"", StringComparison.Ordinal)
                .Replace("src='images/" + image.FileName + "'", "src='" + encoded + "'", StringComparison.Ordinal);
        }

        return value;
    }

    public static string SanitizeHtml(string? html)
    {
        var value = ScriptBlock.Replace(html ?? string.Empty, string.Empty);
        value = EventAttribute.Replace(value, string.Empty);
        value = JavaScriptUrl.Replace(value, string.Empty);
        return value.Trim();
    }

    private static readonly Regex FirstHeading = new(
        @"<h1[^>]*>([\s\S]*?)</h1>", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The offline template renders the title; the captured body often still contains the
    /// article's own h1, which would print it twice.</summary>
    public static string RemoveDuplicateHeading(string html, string? title)
    {
        var value = html ?? string.Empty;
        var heading = FirstHeading.Match(value);
        if (!heading.Success)
        {
            return value;
        }

        var headingText = Regex.Replace(heading.Groups[1].Value, "<[^>]+>", string.Empty);
        headingText = WebUtility.HtmlDecode(Regex.Replace(headingText, @"\s+", " ")).Trim();
        var cleanTitle = Regex.Replace(title ?? string.Empty, @"\s+", " ").Trim();
        if (cleanTitle.Length == 0 ||
            !headingText.Equals(cleanTitle, StringComparison.OrdinalIgnoreCase) &&
            !cleanTitle.Contains(headingText, StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        return value.Remove(heading.Index, heading.Length).TrimStart();
    }

    /// <summary>Offline document with reader typography and a CSP that forbids scripts.</summary>
    public static string BuildOfflineHtml(ReadingArticle article, ReadingSettings? settings = null)
    {
        var font = settings?.FontSize ?? 17;
        var lineHeight = settings?.LineHeightCss ?? "2.05";
        var paper = ReaderTheme.For(settings?.Paper ?? ReaderPaper.Sepia);
        var title = WebUtility.HtmlEncode(article.DisplayTitle);
        var author = WebUtility.HtmlEncode(article.DisplayAuthor);
        var source = WebUtility.HtmlEncode(article.SourceUrl);
        var saved = DateTimeOffset.FromUnixTimeSeconds(article.CreatedAtUnix).ToLocalTime()
            .ToString("yyyy-MM-dd HH:mm");

        return """
            <!doctype html>
            <html lang="zh-CN">
            <head>
            <meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy"
                  content="default-src 'none'; img-src http: https: data:; style-src 'unsafe-inline';">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>__TITLE__</title>
            <style>
              html,body{margin:0;padding:0;background:__PAPER__;color:__BODY__;
                font-family:"Noto Serif SC","Songti SC",Georgia,serif;}
              article{box-sizing:border-box;max-width:720px;margin:0 auto;padding:40px 24px 72px;}
              h1{font-size:__TITLE_SIZE__px;line-height:1.45;margin:0 0 12px;color:__TITLE_COLOR__;}
              .meta{font-size:13px;color:__SECONDARY__;line-height:1.7;margin:0 0 26px;}
              .meta a{color:__ACCENT__;text-decoration:none;}
              .body{font-size:__FONT__px;line-height:__LINE_HEIGHT__;text-align:justify;}
              .body p{margin:0 0 1.2em;}
              .body img{max-width:100%;height:auto;border-radius:10px;display:block;margin:22px auto;}
              .body a{color:__ACCENT__;}
              .body h2,.body h3{line-height:1.5;margin:1.6em 0 .6em;color:__TITLE_COLOR__;}
              .body pre,.body code{font-family:ui-monospace,Consolas,monospace;font-size:__CODE__px;}
              .body pre{overflow-x:auto;padding:14px;border-radius:10px;background:rgba(128,128,128,.12);}
              .body blockquote{margin:1.4em 0;padding-left:16px;border-left:2px solid __ACCENT__;opacity:.85;}
            </style>
            </head>
            <body>
            <article>
              <h1>__TITLE__</h1>
              <p class="meta">__AUTHOR__ · 保存于 __SAVED__<br><a href="__SOURCE__">__SOURCE_LABEL__</a></p>
              <div class="body">__CONTENT__</div>
            </article>
            </body>
            </html>
            """
            .Replace("__TITLE__", title, StringComparison.Ordinal)
            .Replace("__AUTHOR__", author, StringComparison.Ordinal)
            .Replace("__SAVED__", saved, StringComparison.Ordinal)
            .Replace("__SOURCE__", source, StringComparison.Ordinal)
            .Replace("__SOURCE_LABEL__", source, StringComparison.Ordinal)
            .Replace("__CONTENT__", article.Html, StringComparison.Ordinal)
            .Replace("__PAPER__", paper.Background, StringComparison.Ordinal)
            .Replace("__BODY__", paper.Body, StringComparison.Ordinal)
            .Replace("__TITLE_COLOR__", paper.Title, StringComparison.Ordinal)
            .Replace("__SECONDARY__", paper.TextSecondary, StringComparison.Ordinal)
            .Replace("__ACCENT__", paper.Accent, StringComparison.Ordinal)
            .Replace("__TITLE_SIZE__", (font + 8).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("__FONT__", font.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("__CODE__", (font - 3).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("__LINE_HEIGHT__", lineHeight, StringComparison.Ordinal);
    }

    public static string FileNameFor(ReadingArticle article) => article.Id + ".html";
}

/// <summary>Reader typography shared by the offline article template and the live reader.</summary>
public sealed class ReadingSettings
{
    public int FontSize { get; init; } = 17;

    public ReaderPaper Paper { get; init; } = ReaderPaper.Sepia;

    public string LineHeightCss { get; init; } = "2.05";

    public static ReadingSettings From(ReaderSettings settings) => new()
    {
        FontSize = settings.FontSize,
        Paper = settings.Paper,
        LineHeightCss = settings.LineHeightCss,
    };
}
