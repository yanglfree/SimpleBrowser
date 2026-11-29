using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ZhuoBrowser.App;

/// <summary>
/// A real web popup window for <c>window.open</c> with size/position features (OAuth, payment and
/// share dialogs rely on the opener relationship). It shares the main environment/profile so
/// cookies and the login state match, and it is closed by the page's <c>window.close()</c>.
/// </summary>
public sealed class WebPopupWindow : Window
{
    private readonly WebView2 _view;
    private readonly CoreWebView2Environment _environment;
    private readonly bool _inPrivate;
    private readonly string _profileName;
    private readonly CoreWebView2WindowFeatures? _features;

    public WebPopupWindow(
        CoreWebView2Environment environment,
        bool inPrivate,
        CoreWebView2WindowFeatures? features,
        string profileName = "默认")
    {
        _environment = environment;
        _inPrivate = inPrivate;
        _profileName = profileName;
        _features = features;

        var width = features is { HasSize: true } ? (int)features.Width : 520;
        var height = features is { HasSize: true } ? (int)features.Height : 720;
        Width = Math.Clamp(width, 360, 1400);
        Height = Math.Clamp(height, 300, 1000);
        MinWidth = 320;
        MinHeight = 240;
        Title = "卓阅浏览器";
        ShowInTaskbar = false;
        // window.open(..., 'left=…,top=…') positions real popups (payment sheets, OAuth windows);
        // ignoring it put every popup in the middle of the owner window.
        if (features is { HasPosition: true })
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            var left = (int)features.Left;
            var top = (int)features.Top;
            Left = Math.Clamp(left, SystemParameters.VirtualScreenLeft, Math.Max(
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width));
            Top = Math.Clamp(top, SystemParameters.VirtualScreenTop, Math.Max(
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height));
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        Background = (Brush)Application.Current.Resources["Brush_page_background"];

        _view = new WebView2
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        Content = _view;
    }

    public CoreWebView2? Core => _view.CoreWebView2;

    public bool IsPrivate => _inPrivate;

    public string ProfileName => _profileName;

    /// <summary>
    /// Handles a popup that asks for another popup. The owner supplies this so a nested OAuth or
    /// payment window keeps its opener instead of being collapsed into this one.
    /// </summary>
    public Func<CoreWebView2NewWindowRequestedEventArgs, Task>? PopupRequested { get; set; }

    /// <summary>Must be called before <see cref="Window.Show"/> so the caller can hand the core to
    /// WebView2's <c>NewWindowRequested.NewWindow</c>.</summary>
    public async Task<CoreWebView2> InitializeAsync()
    {
        if (_view.CoreWebView2 is not null)
        {
            return _view.CoreWebView2;
        }

        if (_inPrivate)
        {
            var options = _environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await _view.EnsureCoreWebView2Async(_environment, options);
        }
        else
        {
            var options = _environment.CreateCoreWebView2ControllerOptions();
            if (ZhuoBrowser.Core.Policy.ProfilePolicy.RuntimeProfileName(
                    _profileName, ZhuoBrowser.Core.Policy.ProfilePolicy.DefaultName) is { } runtimeProfile)
            {
                options.ProfileName = runtimeProfile;
            }

            await _view.EnsureCoreWebView2Async(_environment, options);
        }

        var core = _view.CoreWebView2
                   ?? throw new InvalidOperationException("WebView2 did not create a core for the popup.");
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = false;

        core.WindowCloseRequested += (_, _) => Close();
        core.DocumentTitleChanged += (_, _) =>
        {
            var title = core.DocumentTitle;
            Title = string.IsNullOrWhiteSpace(title) ? "卓阅浏览器" : title.Trim() + " — 卓阅浏览器";
        };

        core.NewWindowRequested += (_, e) =>
        {
            if (PopupRequested is { } handler)
            {
                e.Handled = true;
                _ = handler(e);
                return;
            }

            // No owner to hand it to (should not happen): keep the link usable in this window.
            e.Handled = true;
            if (!string.IsNullOrWhiteSpace(e.Uri))
            {
                core.Navigate(e.Uri);
            }
        };

        return core;
    }

    protected override void OnClosed(EventArgs e)
    {
        try
        {
            _view.Dispose();
        }
        catch (Exception)
        {
            // The browser process may already be gone during shutdown.
        }

        base.OnClosed(e);
    }
}
