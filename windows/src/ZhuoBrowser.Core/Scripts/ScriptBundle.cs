using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.Core.Scripts;

/// <summary>
/// Loads the generated <c>core/js</c> snapshot and composes the reader bundle. Windows ships the
/// same scripts as the other shells — never a hand-edited copy — so a reader fix lands everywhere.
/// </summary>
public sealed class ScriptBundle
{
    private readonly Dictionary<string, string> _scripts;

    private ScriptBundle(Dictionary<string, string> scripts)
    {
        _scripts = scripts;
    }

    public static ScriptBundle Empty { get; } = new(new Dictionary<string, string>(StringComparer.Ordinal));

    public IReadOnlyCollection<string> Names => _scripts.Keys;

    public static ScriptBundle Load(string assetsJsFolder)
    {
        if (!Directory.Exists(assetsJsFolder))
        {
            return Empty;
        }

        var scripts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(assetsJsFolder, "*.js"))
        {
            scripts[Path.GetFileName(file)] = File.ReadAllText(file);
        }

        return new ScriptBundle(scripts);
    }

    public string? Get(string name) => _scripts.TryGetValue(name, out var script) ? script : null;

    /// <summary>Cookie-wall / interstitial cleanup. Runs after DOM ready; returns hit counts.</summary>
    public string ContentCleanupStandard => Get("content-cleanup-standard.js") ?? string.Empty;

    public string DesktopViewport => Get("desktop-viewport.js") ?? string.Empty;

    /// <summary>Article capture: returns title/author/html/text/markdown/images as JSON.</summary>
    public string ArticleCapture => Get("article-capture.js") ?? string.Empty;

    public string ReaderExit => Get("reader-exit.js") ?? "(function(){return 'not-reader'})();";

    public string ReaderApply(ReaderSettings settings)
    {
        var core = Get("reader-extraction-core.js") ?? string.Empty;
        return ReaderScriptBuilder.Apply(core, settings);
    }

    /// <summary>True when the reader reported that it took over the document.</summary>
    public static bool IsReaderStatus(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        return json.Contains("\"status\":\"reader\"", StringComparison.Ordinal) ||
               json.Contains("\"status\": \"reader\"", StringComparison.Ordinal);
    }

    /// <summary>Reads a numeric field out of the cleanup script's JSON reply.</summary>
    public static int ReadCount(string? json, string field)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return 0;
        }

        var marker = "\"" + field + "\":";
        var index = json.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return 0;
        }

        var cursor = index + marker.Length;
        var end = cursor;
        while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '-'))
        {
            end++;
        }

        return int.TryParse(json[cursor..end], out var value) ? Math.Max(0, value) : 0;
    }
}

/// <summary>
/// Builds the reader injection: the shared extraction core plus the same paper typography the
/// phone shells use. Keep the CSS in sync with <c>ReaderScripts.kt</c>.
/// </summary>
public static class ReaderScriptBuilder
{
    public static string Apply(string core, ReaderSettings settings)
    {
        var theme = ReaderTheme.For(settings.Paper);
        var fontSize = settings.FontSize;
        var script = Template
            .Replace("__FONT_SIZE__", fontSize.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("__LINE_HEIGHT__", settings.LineHeightCss)
            .Replace("__PAPER__", theme.Background)
            .Replace("__BODY__", theme.Body)
            .Replace("__TITLE__", theme.Title)
            .Replace("__ACCENT__", theme.Accent);
        return core + "\n" + script;
    }

    private const string Template = """
        (function() {
          var S = window.__mbReader || (window.__mbReader = {});

          if (!S.active) {
            var extraction = window.__zhuoReaderExtract(document);
            if (!extraction || !extraction.node || extraction.result === 'unavailable') {
              return JSON.stringify({ status: 'no-article', result: extraction ? extraction.result : 'unavailable' });
            }

            S.bodyStyle = document.body.getAttribute('style');
            S.scroll = window.scrollY;
            S.metrics = extraction;
            S.documentHandlers = {
              selectstart: document.onselectstart,
              copy: document.oncopy,
              contextmenu: document.oncontextmenu
            };
            S.bodyHandlers = {
              selectstart: document.body.onselectstart,
              copy: document.body.oncopy,
              contextmenu: document.body.oncontextmenu
            };

            var viewport = document.querySelector('meta[name="viewport"]');
            S.viewportExisted = !!viewport;
            S.viewportContent = viewport ? viewport.getAttribute('content') : null;
            if (!viewport) {
              viewport = document.createElement('meta');
              viewport.setAttribute('name', 'viewport');
              document.head.appendChild(viewport);
            }
            viewport.setAttribute('content', 'width=device-width, initial-scale=1, user-scalable=yes, maximum-scale=5');

            var article = document.createElement('article');
            article.id = '__mb-reader';

            var titleNode = document.createElement('h1');
            titleNode.textContent = extraction.title;
            article.appendChild(titleNode);

            var wrapper = document.createElement('div');
            wrapper.className = '__mb-reader-body';
            wrapper.appendChild(extraction.node);

            // The extraction node can still carry the article's own <h1>; the reader already
            // renders the title, so drop the duplicate heading instead of printing it twice.
            var duplicate = wrapper.querySelector('h1');
            if (duplicate && extraction.title &&
                duplicate.textContent.trim() === String(extraction.title).trim()) {
              duplicate.remove();
            }

            article.appendChild(wrapper);

            document.body.appendChild(article);
            window.scrollTo(0, 0);
            S.active = true;
          }

          try {
            document.onselectstart = null;
            document.oncopy = null;
            document.oncontextmenu = null;
            if (document.body) {
              document.body.onselectstart = null;
              document.body.oncopy = null;
              document.body.oncontextmenu = null;
            }
          } catch (e) {}

          var sheet = document.getElementById('__mb-reader-css');
          if (!sheet) {
            sheet = document.createElement('style');
            sheet.id = '__mb-reader-css';
            document.head.appendChild(sheet);
          }
          sheet.textContent =
            'html,body{background:__PAPER__ !important;margin:0 !important;padding:0 !important;' +
              '-webkit-user-select:text !important;user-select:text !important}' +
            '#__mb-reader, #__mb-reader *{-webkit-user-select:text !important;user-select:text !important}' +
            'body > :not(#__mb-reader){display:none !important}' +
            '#__mb-reader{box-sizing:border-box;width:100%;max-width:680px;margin:0 auto;padding:26px 22px 64px;' +
              'font-family:"Noto Serif SC","Songti SC",Georgia,serif;color:__BODY__}' +
            '#__mb-reader h1{font-size:' + (__FONT_SIZE__ + 8) + 'px;line-height:1.55;font-weight:600;' +
              'color:__TITLE__;margin:0 0 22px;text-wrap:pretty}' +
            '#__mb-reader .__mb-reader-body{font-size:__FONT_SIZE__px;line-height:__LINE_HEIGHT__;' +
              'text-align:justify;color:__BODY__}' +
            '#__mb-reader p{margin:0 0 ' + Math.round(__FONT_SIZE__ * 1.3) + 'px}' +
            '#__mb-reader h2,#__mb-reader h3{color:__TITLE__;line-height:1.5;margin:1.6em 0 .6em}' +
            '#__mb-reader img{max-width:100%;height:auto;border-radius:10px;display:block;margin:22px auto}' +
            '#__mb-reader a{color:__ACCENT__;text-decoration:none}' +
            '#__mb-reader pre,#__mb-reader code{font-family:ui-monospace,Menlo,monospace;font-size:' +
              (__FONT_SIZE__ - 3) + 'px}' +
            '#__mb-reader pre{overflow-x:auto;padding:14px;border-radius:10px;background:rgba(128,128,128,.12)}' +
            '#__mb-reader blockquote{margin:1.4em 0;padding-left:16px;border-left:2px solid __ACCENT__;opacity:.85}';

          document.body.setAttribute('style', 'margin:0;background:__PAPER__;font-size:0;-webkit-user-select:text !important;user-select:text !important;');
          var metrics = S.metrics || {};
          return JSON.stringify({ status: 'reader', result: metrics.result || 'complete',
            strategy: metrics.strategy || 'unknown', candidateChars: metrics.candidateChars || 0,
            outputChars: metrics.outputChars || 0, retainedRatio: metrics.retainedRatio || 0,
            paragraphCount: metrics.paragraphCount || 0, imageCount: metrics.imageCount || 0,
            durationMs: metrics.durationMs || 0 });
        })();
        """;

    /// <summary>Desktop user-agent used when a tab asks for the desktop site.</summary>
    public const string DesktopUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    public static bool IsHomeUrl(string? url) => UrlPolicy.IsHomeUrl(url);
}
