using System.Windows;
using System.Windows.Controls;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.App;

/// <summary>Edit a bookmark's title, folder and new-tab favorite flag.</summary>
public partial class BookmarkEditDialog : Window
{
    public BookmarkEditDialog(Bookmark bookmark, IReadOnlyList<BookmarkFolder> folders)
    {
        InitializeComponent();
        Url = bookmark.Url;
        UrlText.Text = bookmark.Url;
        TitleBox.Text = bookmark.Title;
        FavoriteBox.IsChecked = bookmark.IsFavorite;

        FolderBox.Items.Add(new FolderChoice(string.Empty, "书签栏"));
        foreach (var folder in folders)
        {
            FolderBox.Items.Add(new FolderChoice(folder.Id, folder.Name));
        }

        var selected = FolderBox.Items.Cast<FolderChoice>()
            .FirstOrDefault(choice => choice.Id == bookmark.FolderId);
        FolderBox.SelectedItem = selected ?? FolderBox.Items[0];
        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        };
    }

    public string Url { get; }

    public string BookmarkTitle => TitleBox.Text.Trim();

    public string FolderId => (FolderBox.SelectedItem as FolderChoice)?.Id ?? string.Empty;

    public bool IsFavorite => FavoriteBox.IsChecked == true;

    public bool DeleteRequested { get; private set; }

    private void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;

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
