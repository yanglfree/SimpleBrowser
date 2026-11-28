using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhuoBrowser.App;

/// <summary>
/// Headless-ish verification: drives the real shell through a fixture page, checks that blocking,
/// reader mode and private tabs actually work, captures screenshots, and exits with a status code.
/// Invoked by <c>ZhuoBrowser.exe --smoke</c> so CI (and a reviewer) can prove the build renders.
/// </summary>
public static class SmokeRunner
{
    public static async Task RunAsync(MainWindow window, BrowserShell shell)
    {
        var report = new Dictionary<string, object?>();
        var failures = new List<string>();
        var dir = Path.Combine(AppPaths.StateFolder, "smoke");
        Directory.CreateDirectory(dir);

        try
        {
            report["ruleCount"] = shell.Rules.RuleCount;
            report["hostCount"] = shell.Rules.HostCount;
            report["sourceFiles"] = shell.Scripts.Names.Count;
            if (shell.Rules.RuleCount < 1000)
            {
                failures.Add("rule set did not load");
            }

            if (shell.Scripts.Get("reader-extraction-core.js") is null)
            {
                failures.Add("core/js snapshot missing");
            }

            var tab = shell.ActiveTab ?? throw new InvalidOperationException("no active tab");

            // 1. Start page renders natively.
            await Task.Delay(400);
            CaptureWindow(window, Path.Combine(dir, "01-home.png"));
            report["homeScreenshot"] = Path.Combine(dir, "01-home.png");

            // 2. Article fixture: blocked subresource, cookie wall, readable body.
            var fixture = Path.Combine(dir, "fixture-article.html");
            File.WriteAllText(fixture, ArticleFixture);
            var fixtureUri = new Uri(fixture).AbsoluteUri;
            await shell.LoadUrlAsync(tab, fixtureUri);
            if (!await WaitUntilAsync(() => !tab.IsLoading && (tab.Core?.Source.Length ?? 0) > 0, 20000))
            {
                failures.Add("article navigation timed out");
            }

            await Task.Delay(1200);
            report["webViewRuntime"] = tab.Core?.Environment.BrowserVersionString ?? "unknown";
            report["blockedCount"] = tab.BlockedCount;
            report["title"] = tab.Title;
            report["url"] = tab.Url;
            if (tab.BlockedCount < 1)
            {
                failures.Add("network blocking did not fire on the fixture");
            }

            CaptureWindow(window, Path.Combine(dir, "02-article.png"));

            // 3. Reader mode takes over the document.
            await shell.ToggleReaderAsync(tab);
            await Task.Delay(700);
            report["readerActive"] = tab.IsReader;
            if (!tab.IsReader)
            {
                failures.Add("reader mode did not activate");
            }

            CaptureWindow(window, Path.Combine(dir, "03-reader.png"));

            // 4. Reader typography change stays applied.
            shell.UpdateReaderSettings(settings => settings.WithFontSize(17));
            var grew = shell.UpdateReaderSettings(settings => settings.Grow());
            await Task.Delay(300);
            report["readerFontGrew"] = grew;
            if (!grew)
            {
                failures.Add("reader font size did not change");
            }

            // 5. Desktop mode toggles without losing the tab.
            await shell.ToggleDesktopAsync(tab);
            await Task.Delay(500);
            report["desktopMode"] = tab.IsDesktop;

            // 6. Private tab: separate in-private profile, never persisted.
            var privateTab = await shell.NewTabAsync(isPrivate: true);
            await shell.LoadUrlAsync(privateTab, fixtureUri + "?private=1");
            await WaitUntilAsync(() => !privateTab.IsLoading, 15000);
            await Task.Delay(600);
            shell.SaveSessionNow();
            await Task.Delay(200);
            report["privateTabLoaded"] = privateTab.Core is not null;
            var sessionText = File.Exists(AppPaths.SessionPath) ? File.ReadAllText(AppPaths.SessionPath) : string.Empty;
            report["privateNotPersisted"] = !sessionText.Contains("private=1", StringComparison.Ordinal);
            if (report["privateNotPersisted"] is not true)
            {
                failures.Add("private tab leaked into session.json");
            }

            CaptureWindow(window, Path.Combine(dir, "04-private.png"));

            // 7. Panels are rendered in a popup HWND so they compose over the WebView2 surface.
            window.Activate();
            window.ShowSettingsForSmoke();
            await Task.Delay(600);
            report["settingsPanelCaptured"] = ScreenCapture.TryCapturePopup(
                window.OverlayForSmoke, Path.Combine(dir, "05-settings.png"));
            window.ClosePanelsForSmoke();
            await Task.Delay(300);

            // 8. Real network navigation. Informational: a CI box may be offline.
            var webTab = await shell.NewTabAsync("https://example.com");
            var webOk = await WaitUntilAsync(
                () => !webTab.IsLoading && (webTab.Core?.Source.StartsWith("https://example.com", StringComparison.OrdinalIgnoreCase) ?? false),
                20000);
            report["networkNavigation"] = webOk;
            if (webOk)
            {
                CaptureWindow(window, Path.Combine(dir, "06-web.png"));
            }

            await shell.CloseTabAsync(webTab);

            // 9. Live-tab budget: extra tabs may hibernate instead of holding a renderer.
            var secondTab = await shell.NewTabAsync(isPrivate: false);
            report["tabCount"] = shell.Tabs.Count;
            await shell.ActivateTabAsync(tab);
            report["hibernationBudget"] = shell.Settings.LiveTabBudget;
            report["liveTabs"] = shell.Tabs.Count(item => item.View is not null);
            await shell.CloseTabAsync(secondTab);
            await shell.CloseTabAsync(privateTab);
            shell.ShowHome(tab);
            await Task.Delay(400);
            CaptureWindow(window, Path.Combine(dir, "07-home-restored.png"));

            // 10. Session file shape survives a relaunch (the window reads this on next start).
            shell.SaveSessionNow();
            var snapshot = ZhuoBrowser.Core.Storage.JsonStore.Load<ZhuoBrowser.Core.Models.SessionSnapshot>(
                AppPaths.SessionPath);
            report["sessionTabs"] = snapshot?.Tabs.Count ?? -1;
            if (snapshot is null)
            {
                failures.Add("session.json was not written");
            }
        }
        catch (Exception ex)
        {
            failures.Add(ex.ToString());
        }

        report["failures"] = failures;
        report["ok"] = failures.Count == 0;
        report["finishedAt"] = DateTimeOffset.Now.ToString("O");

        var jsonPath = Path.Combine(dir, "smoke.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));

        // Give the writes a beat to flush before the process exits.
        await Task.Delay(200);
        Application.Current.Shutdown(failures.Count == 0 ? 0 : 1);
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(100);
        }

        return condition();
    }

    private static void CaptureWindow(Window window, string path)
    {
        if (ScreenCapture.TryCapture(window, path))
        {
            return;
        }

        CaptureViaRenderTarget(window, path);
    }

    /// <summary>Fallback for environments where PrintWindow is not composited (RDP sessions).</summary>
    private static void CaptureViaRenderTarget(Window window, string path)
    {
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private const string ArticleFixture = """
        <!doctype html>
        <html lang="zh-CN">
        <head>
          <meta charset="utf-8" />
          <title>平台工程实践：把浏览体验做薄</title>
          <style>
            body { font-family: "Segoe UI", "Microsoft YaHei", sans-serif; margin: 0; background: #fff; color: #222; }
            .cookie-wall { position: fixed; inset: auto 0 0 0; height: 120px; background: #f3f1ec;
                           display: flex; align-items: center; justify-content: center; font-size: 14px; }
            article { max-width: 720px; margin: 0 auto; padding: 40px 24px 200px; line-height: 1.75; }
            h1 { font-size: 30px; line-height: 1.35; }
            .byline { color: #888; font-size: 13px; margin-bottom: 24px; }
            p { margin: 0 0 18px; }
          </style>
        </head>
        <body>
          <article>
            <h1>平台工程实践：把浏览体验做薄</h1>
            <div class="byline">卓阅实验室 · 2026-11-28</div>
            <p>浏览器最容易被低估的部分，是它什么都不做的那些时刻。页面加载完成之前，用户看到的只有一层底色；加载完成之后，剩下的每一像素都应该属于内容本身。</p>
            <p>我们把界面按“薄”来设计：标签栏只保留标题和关闭，地址栏承担导航与站点状态，其余能力收进同一层浮层。这样做的代价是每个能力都要有一个明确的入口，回报是任何一次点击都不会把用户推进迷宫。</p>
            <p>性能预算同样重要。每个活动标签都会占用一个独立渲染进程，因此我们把同时活动的标签数量做成可配置项，超出预算的标签会休眠，切回时按地址重新加载。对多数人来说，这个策略让占用从线性增长变成常数级。</p>
            <p>拦截是另一条主线。规则由宿主统一编译成紧凑的域名/路径表，命中时直接返回空响应，既不阻塞导航，也不会让页面出现资源加载的错误提示。命中计数汇总到地址栏的盾牌，用户随时可以看到这个页面被挡下了多少请求。</p>
            <p>阅读模式是把“内容优先”推到极致的实验：抽取正文、移除浮层、接管排版。它不追求在所有页面都可用，但一旦可用，就应该让阅读这件事本身变得安静。</p>
            <p>最后是隐私。隐私标签页不会写入历史、Cookie 或站点权限；窗口关闭之后，这些数据不留在磁盘上。这个约束写在会话策略的测试里，任何新增的记录信号都必须先回答一个问题：它是否属于隐私标签页。</p>
          </article>
          <img src="http://154.7.80.158/pixel.gif" width="1" height="1" alt="" />
          <div class="cookie-wall">本站使用 Cookie 以改善体验，继续浏览即表示同意。</div>
        </body>
        </html>
        """;
}
