using System.Windows;
using ZhuoBrowser.Core.Models;

namespace ZhuoBrowser.App;

/// <summary>
/// In-app permission prompt. The question is asked before the OS prompt (matching the phone
/// shells), so a site cannot inherit a Windows-wide camera grant silently.
/// </summary>
public partial class PermissionDialog : Window
{
    private readonly SitePermissionKind _kind;

    public PermissionDialog(string origin, SitePermissionKind kind, bool isPrivate)
    {
        InitializeComponent();
        _kind = kind;
        TitleText.Text = KindLabel(kind) + "请求";
        OriginText.Text = origin;
        HintText.Text = isPrivate
            ? "隐私标签页中的决定不会被记住；离开标签页后即失效。"
            : "允许后，该网站可以在需要时使用此权限。你可以随时在设置中清除站点权限。";
        RememberBox.IsEnabled = !isPrivate;
        RememberBox.IsChecked = !isPrivate;
        RememberBox.Visibility = isPrivate ? Visibility.Collapsed : Visibility.Visible;
    }

    public bool Allowed { get; private set; }

    public bool Remember { get; private set; }

    private static string KindLabel(SitePermissionKind kind) => kind switch
    {
        SitePermissionKind.Camera => "摄像头",
        SitePermissionKind.Microphone => "麦克风",
        SitePermissionKind.Notifications => "通知",
        SitePermissionKind.Clipboard => "剪贴板",
        _ => "位置信息",
    };

    private void OnAllowClick(object sender, RoutedEventArgs e)
    {
        Allowed = true;
        Remember = RememberBox.IsChecked == true;
        DialogResult = true;
    }

    private void OnDenyClick(object sender, RoutedEventArgs e)
    {
        Allowed = false;
        Remember = RememberBox.IsChecked == true;
        DialogResult = false;
    }
}
