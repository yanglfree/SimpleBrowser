using System.Windows;
using ZhuoBrowser.Core.Policy;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.App;

/// <summary>
/// Edit a bookmark's title, folder and new-tab favorite flag — or create one from a typed
/// URL/title, which is the only way to save a page that is not the active tab (the start page has
/// no URL of its own).
/// </summary>
public partial class BookmarkEditDialog : Window
{
    private readonly bool _canEditUrl;

    public BookmarkEditDialog(Bookmark bookmark, IReadOnlyList<BookmarkFolder> folders)
    {
        InitializeComponent();
        _canEditUrl = false;
        HeaderText.Text = "编辑收藏";
        UrlBox.Text = bookmark.Url;
        UrlBox.IsReadOnly = true;
        TitleBox.Text = bookmark.Title;
        FavoriteBox.IsChecked = bookmark.IsFavorite;
        PopulateFolders(folders, bookmark.FolderId);
        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        };
    }

    public BookmarkEditDialog(IReadOnlyList<BookmarkFolder> folders)
    {
        InitializeComponent();
        _canEditUrl = true;
        HeaderText.Text = "添加收藏";
        DeleteButton.Visibility = Visibility.Collapsed;
        UrlBox.Text = "https://";
        FavoriteBox.IsChecked = true;
        PopulateFolders(folders, string.Empty);
        Loaded += (_, _) =>
        {
            UrlBox.Focus();
            UrlBox.SelectAll();
        };
    }

    public string Url => UrlBox.Text.Trim();

    public string BookmarkTitle => TitleBox.Text.Trim();

    public string FolderId => (FolderBox.SelectedItem as FolderChoice)?.Id ?? string.Empty;

    public bool IsFavorite => FavoriteBox.IsChecked == true;

    public bool DeleteRequested { get; private set; }

    private void PopulateFolders(IReadOnlyList<BookmarkFolder> folders, string folderId)
    {
        FolderBox.Items.Add(new FolderChoice(string.Empty, "书签栏"));
        foreach (var folder in folders)
        {
            FolderBox.Items.Add(new FolderChoice(folder.Id, folder.Name));
        }

        var selected = FolderBox.Items.Cast<FolderChoice>()
            .FirstOrDefault(choice => choice.Id == folderId);
        FolderBox.SelectedItem = selected ?? FolderBox.Items[0];
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_canEditUrl && UrlPolicy.NormalizeUrlInput(UrlBox.Text).Length == 0)
        {
            MessageBox.Show(this, "请输入有效网址，例如 https://example.com", "添加收藏",
                MessageBoxButton.OK, MessageBoxImage.Information);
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

public sealed record FolderChoice(string Id, string Name)
{
    public override string ToString() => Name;
}
