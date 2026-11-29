using System.Windows;
using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.App;

/// <summary>Add or edit one new-tab quick-access shortcut.</summary>
public partial class QuickSiteDialog : Window
{
    public QuickSiteDialog(QuickSite? site)
    {
        InitializeComponent();
        OriginalUrl = site?.Url ?? string.Empty;
        if (site is null)
        {
            HeaderText.Text = "添加快捷访问";
            DeleteButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            HeaderText.Text = "编辑快捷访问";
            TitleBox.Text = site.Title;
            UrlBox.Text = site.Url;
        }

        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        };
    }

    public string OriginalUrl { get; }

    public string SiteTitle => TitleBox.Text.Trim();

    public string SiteUrl => UrlBox.Text.Trim();

    public bool DeleteRequested { get; private set; }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (QuickSitePolicy.NormalizeUrl(UrlBox.Text).Length == 0)
        {
            ErrorText.Visibility = Visibility.Visible;
            UrlBox.Focus();
            return;
        }

        DialogResult = true;
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        DeleteRequested = true;
        DialogResult = true;
    }
}
