using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ZhuoBrowser.Core.Policy;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.App;

public partial class StartPage : UserControl
{
    private BrowserShell? _shell;

    public StartPage()
    {
        InitializeComponent();
        SearchBox.TextChanged += (_, _) =>
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => SearchBox.Focus();
    }

    public void Bind(BrowserShell shell, bool isPrivate)
    {
        _shell = shell;
        PrivateNote.Visibility = isPrivate ? Visibility.Visible : Visibility.Collapsed;
        ShortcutHint.Text = "Ctrl+T 新建标签页 · Ctrl+Shift+N 隐私标签页 · Ctrl+L 定位地址栏 · Ctrl+F 页内查找";
        SearchBox.Text = string.Empty;

        var topSites = shell.History.TopSites(8);
        TopSitesPanel.Children.Clear();
        foreach (var site in topSites)
        {
            TopSitesPanel.Children.Add(CreateChip(
                string.IsNullOrWhiteSpace(site.Title) ? UrlPolicy.DisplayHost(site.Url) : site.Title,
                UrlPolicy.DisplayHost(site.Url),
                site.Url));
        }

        if (topSites.Count == 0)
        {
            TopSitesPanel.Children.Add(CreateHint("浏览记录会在这里生成快捷方式"));
        }

        var bookmarks = shell.Bookmarks.Entries.Take(8).ToList();
        BookmarksPanel.Children.Clear();
        BookmarksHeader.Visibility = bookmarks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var bookmark in bookmarks)
        {
            BookmarksPanel.Children.Add(CreateChip(
                string.IsNullOrWhiteSpace(bookmark.Title) ? UrlPolicy.DisplayHost(bookmark.Url) : bookmark.Title,
                UrlPolicy.DisplayHost(bookmark.Url),
                bookmark.Url));
        }
    }

    private UIElement CreateChip(string title, string host, string url)
    {
        var button = new Button
        {
            Style = (Style)FindResource("Chip"),
            Tag = url,
            Content = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = Truncate(title, 18),
                        FontSize = 13,
                        Foreground = (System.Windows.Media.Brush)FindResource("Brush_text_primary"),
                    },
                    new TextBlock
                    {
                        Text = host,
                        FontSize = 11,
                        Margin = new Thickness(0, 2, 0, 0),
                        Foreground = (System.Windows.Media.Brush)FindResource("Brush_text_secondary"),
                    },
                },
            },
        };
        button.Click += (_, _) => OpenUrl(url);
        return button;
    }

    private UIElement CreateHint(string text) => new TextBlock
    {
        Text = text,
        Style = (Style)FindResource("Meta"),
        Margin = new Thickness(2, 0, 0, 0),
    };

    private static string Truncate(string value, int limit) =>
        value.Length <= limit ? value : value[..(limit - 1)] + "…";

    private void OnSearchClick(object sender, RoutedEventArgs e) => Submit();

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Submit();
            e.Handled = true;
        }
    }

    private void Submit()
    {
        var text = SearchBox.Text.Trim();
        if (text.Length == 0 || _shell?.ActiveTab is not { } tab)
        {
            return;
        }

        _shell.NavigateAsync(tab, text);
    }

    private void OpenUrl(string url)
    {
        if (_shell?.ActiveTab is { } tab)
        {
            _shell.NavigateAsync(tab, url);
        }
    }
}
