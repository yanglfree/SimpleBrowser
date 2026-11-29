using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.App;

public partial class StartPage : UserControl
{
    private const int MaxTiles = 16;
    private BrowserShell? _shell;
    private bool _isPrivate;
    private int _quickSiteTiles;

    public StartPage()
    {
        InitializeComponent();
        SearchBox.TextChanged += (_, _) =>
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => SearchBox.Focus();

        ThemeService.Changed += OnThemeChanged;
        Unloaded += (_, _) => ThemeService.Changed -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e) => RefreshChrome();

    /// <summary>Raised when the page's 背景 chip asks the window to switch wallpaper source.</summary>
    public event EventHandler<WallpaperMode>? WallpaperRequested;

    /// <summary>Kept for the host's quick-site dialog wiring.</summary>
    public event EventHandler? AddQuickSiteRequested;

    public event EventHandler<QuickSite>? EditQuickSiteRequested;

    public bool HasWallpaperImage { get; private set; }

    public bool HasWallpaperBackground => BackgroundLayer.Children.Count > 0;

    /// <summary>Number of quick-site tiles shown in the favorites grid.</summary>
    public int QuickSiteCount => _quickSiteTiles;

    public void Bind(BrowserShell shell, bool isPrivate)
    {
        _shell = shell;
        _isPrivate = isPrivate;
        PrivateNote.Visibility = isPrivate ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.Text = string.Empty;
        SearchHint.Visibility = Visibility.Visible;
        RefreshChrome();
    }

    public void RefreshChrome()
    {
        if (_shell is null)
        {
            return;
        }

        RebuildBackground();
        RebuildTiles();
        UpdateColors();
        UpdateStatus();
        UpdateWallpaperCredit();
    }

    // ---------------------------------------------------------- wallpaper

    private void RebuildBackground()
    {
        BackgroundLayer.Children.Clear();
        HasWallpaperImage = false;
        var settings = _shell!.Settings;

        var path = settings.WallpaperPath;
        if (settings.WallpaperMode is WallpaperMode.Custom or WallpaperMode.Bing &&
            !string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                BackgroundLayer.Children.Add(new Image
                {
                    Source = LoadBitmap(path),
                    Stretch = Stretch.UniformToFill,
                });
                HasWallpaperImage = true;
            }
            catch (Exception)
            {
                // A corrupt or half-downloaded file falls back to the accent wash.
            }
        }

        if (!HasWallpaperImage)
        {
            if (settings.WallpaperMode == WallpaperMode.None)
            {
                // "无背景（纯色）" used to fall through to the accent wash, so the option never
                // produced the plain paper colour it promises.
                BackgroundLayer.Children.Add(new Border
                {
                    Background = ThemeBrush("Brush_page_background"),
                });
            }
            else
            {
                AddAccentWash();
            }
        }

        BackgroundScrim.Background = HasWallpaperImage
            ? CreateScrim()
            : Brushes.Transparent;
    }

    private static Brush CreateScrim()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x26, 0, 0, 0), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x52, 0, 0, 0), 0.55));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x8C, 0, 0, 0), 1));
        brush.Freeze();
        return brush;
    }

    private void AddAccentWash()
    {
        var accent = ThemeService.TokenColor("accent");
        var soft = ThemeService.TokenColor("surface_subtle");
        var brush = new LinearGradientBrush(
            Color.FromArgb(0xFF, soft.R, soft.G, soft.B),
            Color.FromArgb(0x66, accent.R, accent.G, accent.B),
            new Point(0, 0),
            new Point(1, 1));
        brush.Freeze();
        BackgroundLayer.Children.Add(new Border { Background = brush });
    }

    private void UpdateColors()
    {
        var primary = HasWallpaperImage ? Brushes.White : ThemeBrush("Brush_text_primary");
        var secondary = HasWallpaperImage
            ? new SolidColorBrush(Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF))
            : ThemeBrush("Brush_text_secondary");
        var accent = ThemeService.TokenColor("accent");

        BrandTitle.Foreground = primary;
        BrandSubtitle.Foreground = secondary;
        FavoritesHeader.Foreground = primary;
        FavoritesHint.Foreground = secondary;
        WallpaperCredit.Foreground = secondary;
        StatusText.Foreground = HasWallpaperImage ? Brushes.White : primary;
        StatusIcon.Foreground = HasWallpaperImage ? Brushes.White : primary;
        PrivateNote.Foreground = secondary;
        SearchBox.Foreground = primary;
        SearchHint.Foreground = secondary;
        SearchIcon.Foreground = secondary;

        LogoBadge.Background = HasWallpaperImage
            ? new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF))
            : new SolidColorBrush(accent);
        LogoText.Foreground = HasWallpaperImage ? new SolidColorBrush(accent) : Brushes.White;

        SearchCapsule.Background = HasWallpaperImage
            ? ThemeService.TranslucentPanel(0.24)
            : ThemeBrush("Brush_surface_panel");
        SearchCapsule.BorderBrush = HasWallpaperImage
            ? new SolidColorBrush(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF))
            : ThemeBrush("Brush_border");

        GoButton.Background = new SolidColorBrush(accent);
        GoButton.Foreground = Brushes.White;

        var actionForeground = HasWallpaperImage ? Brushes.White : primary;
        var actionBackground = HasWallpaperImage
            ? new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF))
            : Brushes.Transparent;
        var actionBorder = HasWallpaperImage
            ? new SolidColorBrush(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF))
            : ThemeBrush("Brush_border");
        foreach (var button in new[] { AddBookmarkButton, NewFolderButton, ManageBookmarksButton })
        {
            button.Foreground = actionForeground;
            button.Background = actionBackground;
            button.BorderBrush = actionBorder;
        }

        WallpaperButton.Foreground = actionForeground;
        WallpaperButton.Background = actionBackground;
        WallpaperButton.BorderBrush = actionBorder;
        WallpaperIcon.Foreground = actionForeground;
        WallpaperButtonText.Foreground = actionForeground;

        StatusPill.Background = HasWallpaperImage
            ? new SolidColorBrush(Color.FromArgb(0xB3, 0x12, 0x12, 0x10))
            : ThemeBrush("Brush_surface_panel");
        StatusPill.BorderBrush = HasWallpaperImage
            ? new SolidColorBrush(Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF))
            : ThemeBrush("Brush_border");
    }

    private static Brush ThemeBrush(string key) =>
        (Brush)Application.Current.FindResource(key);

    private void UpdateStatus()
    {
        StatusText.Text = _shell!.Settings.TabHibernationEnabled
            ? $"内存节省模式：后台标签会冻结 · 当前 {_shell.LiveTabCount} 个页面常驻"
            : "标签全部常驻：切换即可瞬时恢复，不重新加载页面";
    }

    private void UpdateWallpaperCredit()
    {
        var settings = _shell!.Settings;
        var record = settings.WallpaperMode == WallpaperMode.Bing
            ? _shell.BingWallpapers.Find(settings.BingWallpaperDate)
            : null;
        if (!HasWallpaperImage || record is null)
        {
            WallpaperCredit.Visibility = Visibility.Collapsed;
            WallpaperCredit.Text = string.Empty;
            return;
        }

        var text = "必应壁纸 · " + BingWallpaperPolicy.DisplayDate(record.Date);
        if (!string.IsNullOrWhiteSpace(record.Title))
        {
            text += " · " + record.Title.Trim();
        }

        if (!string.IsNullOrWhiteSpace(record.Copyright))
        {
            text += " · " + record.Copyright.Trim();
        }

        WallpaperCredit.Text = text;
        WallpaperCredit.Visibility = Visibility.Visible;
    }

    private static ImageSource LoadBitmap(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 1920;
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void OnWallpaperClick(object sender, RoutedEventArgs e)
    {
        var mode = _shell?.Settings.WallpaperMode ?? WallpaperMode.None;
        var menu = new ContextMenu
        {
            PlacementTarget = WallpaperButton,
            Placement = PlacementMode.Bottom,
        };

        void Add(string header, WallpaperMode target)
        {
            var item = new MenuItem
            {
                Header = mode == target ? header + "（当前）" : header,
            };
            item.Click += (_, _) => WallpaperRequested?.Invoke(this, target);
            menu.Items.Add(item);
        }

        Add("无背景（纯色）", WallpaperMode.None);
        Add("品牌色渐变", WallpaperMode.Accent);
        Add("必应每日壁纸", WallpaperMode.Bing);
        Add("选择本地图片…", WallpaperMode.Custom);
        menu.IsOpen = true;
    }

    // ---------------------------------------------------------- favorites

    private void RebuildTiles()
    {
        FavoritesPanel.Children.Clear();
        _quickSiteTiles = 0;
        FavoritesHint.Visibility = Visibility.Collapsed;

        if (_shell is null || !_shell.Settings.ShowQuickSites)
        {
            return;
        }

        var favorites = _shell.Bookmarks.Favorites.Take(12).ToList();
        var folders = _shell.Bookmarks.Folders.ToList();
        foreach (var bookmark in favorites)
        {
            FavoritesPanel.Children.Add(BuildBookmarkTile(bookmark));
        }

        foreach (var folder in folders)
        {
            if (FavoritesPanel.Children.Count >= MaxTiles)
            {
                break;
            }

            FavoritesPanel.Children.Add(BuildFolderTile(folder));
        }

        if (FavoritesPanel.Children.Count == 0)
        {
            // New users still get a useful grid: the seeded quick sites, then history.
            var quickSites = _shell.QuickSites;
            foreach (var site in quickSites)
            {
                if (FavoritesPanel.Children.Count >= MaxTiles)
                {
                    break;
                }

                FavoritesPanel.Children.Add(BuildQuickSiteTile(site));
                _quickSiteTiles++;
            }

            if (FavoritesPanel.Children.Count == 0)
            {
                // Nothing pinned and no quick sites yet: fall back to the most visited pages so a
                // brand-new install is not an empty grid.
                foreach (var site in _shell.History.TopSites(10))
                {
                    if (FavoritesPanel.Children.Count >= MaxTiles)
                    {
                        break;
                    }

                    FavoritesPanel.Children.Add(BuildBookmarkTile(new Bookmark
                    {
                        Url = site.Url,
                        Title = string.IsNullOrWhiteSpace(site.Title)
                            ? UrlPolicy.DisplayHost(site.Url)
                            : site.Title,
                    }));
                }
            }

            // The "add" tile is always the last slot; adding it before the history fallback made
            // that fallback (and the empty-state hint) unreachable.
            if (_quickSiteTiles < QuickSitePolicy.MaxSlots &&
                FavoritesPanel.Children.Count < MaxTiles)
            {
                FavoritesPanel.Children.Add(BuildAddQuickSiteTile());
            }
        }

        if (FavoritesPanel.Children.Count == 0)
        {
            FavoritesHint.Visibility = Visibility.Visible;
        }
    }

    private Button BuildBookmarkTile(Bookmark bookmark)
    {
        var title = string.IsNullOrWhiteSpace(bookmark.Title) ? bookmark.Url : bookmark.Title;
        var button = BuildTile(
            title,
            FaviconCache.Load(bookmark.Url),
            FaviconPolicy.Monogram(title, UrlPolicy.RawHost(bookmark.Url)),
            FaviconPolicy.ColorIndex(UrlPolicy.RawHost(bookmark.Url)),
            url: bookmark.Url,
            folderCount: null);

        var menu = new ContextMenu();
        var edit = new MenuItem { Header = "编辑收藏…" };
        edit.Click += (_, _) => EditFavorite(bookmark.Url);
        var manage = new MenuItem { Header = "在书签管理器中打开" };
        manage.Click += (_, _) => OpenManager(bookmark.FolderId);
        var remove = new MenuItem { Header = "从主页移除" };
        remove.Click += (_, _) =>
        {
            _shell?.ToggleFavorite(bookmark.Url);
            RefreshChrome();
        };
        var moveLeft = new MenuItem { Header = "左移一位" };
        moveLeft.Click += (_, _) => MoveFavoriteTile(bookmark.Url, -1);
        var moveRight = new MenuItem { Header = "右移一位" };
        moveRight.Click += (_, _) => MoveFavoriteTile(bookmark.Url, 1);
        menu.Items.Add(edit);
        menu.Items.Add(manage);
        menu.Items.Add(new Separator());
        menu.Items.Add(moveLeft);
        menu.Items.Add(moveRight);
        menu.Items.Add(new Separator());
        menu.Items.Add(remove);
        button.ContextMenu = menu;
        return button;
    }

    private Button BuildFolderTile(BookmarkFolder folder)
    {
        var count = _shell!.Bookmarks.Entries.Count(bookmark => bookmark.FolderId == folder.Id);
        var button = BuildTile(
            folder.Name,
            icon: null,
            letter: string.Empty,
            tintIndex: 0,
            url: null,
            folderCount: count);

        var menu = new ContextMenu();
        var manage = new MenuItem { Header = "管理此分组" };
        manage.Click += (_, _) => OpenManager(folder.Id);
        var rename = new MenuItem { Header = "重命名分组" };
        rename.Click += (_, _) => RenameFolder(folder);
        var remove = new MenuItem { Header = "删除分组（保留书签）" };
        remove.Click += (_, _) =>
        {
            _shell?.DeleteBookmarkFolder(folder);
            RefreshChrome();
        };
        menu.Items.Add(manage);
        menu.Items.Add(rename);
        menu.Items.Add(new Separator());
        menu.Items.Add(remove);
        button.ContextMenu = menu;
        button.Click += (_, _) => OpenManager(folder.Id);
        return button;
    }

    private Button BuildQuickSiteTile(QuickSite site)
    {
        var title = QuickSitePolicy.ResolveTitle(site.Title, site.Url);
        var button = BuildTile(
            title,
            FaviconCache.Load(site.Url),
            FaviconPolicy.Monogram(title, UrlPolicy.RawHost(site.Url)),
            FaviconPolicy.ColorIndex(UrlPolicy.RawHost(site.Url)),
            url: site.Url,
            folderCount: null);

        var menu = new ContextMenu();
        var open = new MenuItem { Header = "打开" };
        open.Click += (_, _) => OpenUrl(site.Url);
        var edit = new MenuItem { Header = "编辑名称与网址…" };
        edit.Click += (_, _) => EditQuickSiteRequested?.Invoke(this, site);
        var remove = new MenuItem { Header = "从快捷访问移除" };
        remove.Click += (_, _) =>
        {
            _shell?.RemoveQuickSite(site.Url);
            RefreshChrome();
        };
        var moveLeft = new MenuItem { Header = "左移一位" };
        moveLeft.Click += (_, _) => MoveQuickSiteTile(site.Url, -1);
        var moveRight = new MenuItem { Header = "右移一位" };
        moveRight.Click += (_, _) => MoveQuickSiteTile(site.Url, 1);
        menu.Items.Add(open);
        menu.Items.Add(edit);
        menu.Items.Add(new Separator());
        menu.Items.Add(moveLeft);
        menu.Items.Add(moveRight);
        menu.Items.Add(new Separator());
        menu.Items.Add(remove);
        button.ContextMenu = menu;
        return button;
    }

    /// <summary>
    /// Reordering had no caller at all, so the grid order could never change. A context-menu pair
    /// is the accessible route (DESIGN.md: a drag gesture is never the only way to a task).
    /// </summary>
    private void MoveFavoriteTile(string url, int delta)
    {
        _shell?.MoveFavorite(url, delta);
        RefreshChrome();
    }

    private void MoveQuickSiteTile(string url, int delta)
    {
        _shell?.MoveQuickSite(url, delta);
        RefreshChrome();
    }

    /// <summary>74-px tile matching the macOS FavoritesSectionView: 56-px icon + two-line title.</summary>
    private Button BuildTile(
        string title,
        ImageSource? icon,
        string letter,
        int tintIndex,
        string? url,
        int? folderCount)
    {
        var primary = HasWallpaperImage ? Brushes.White : ThemeBrush("Brush_text_primary");
        var iconGrid = new Grid
        {
            Width = 56,
            Height = 56,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        if (folderCount is { } count)
        {
            var folderBrush = new SolidColorBrush(Color.FromRgb(0x3E, 0x82, 0xF0));
            iconGrid.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = folderBrush,
            });
            iconGrid.Children.Add(new TextBlock
            {
                Text = "\uE8B7",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 28,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
            iconGrid.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(4, 0, 4, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 2, 2),
                Child = new TextBlock
                {
                    Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    FontSize = 9,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = folderBrush,
                },
            });
        }
        else
        {
            iconGrid.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = SiteTint.SoftFor(tintIndex),
            });
            iconGrid.Children.Add(new TextBlock
            {
                Text = letter,
                FontSize = 23,
                FontWeight = FontWeights.SemiBold,
                Foreground = SiteTint.BrushFor(tintIndex),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (icon is not null)
            {
                iconGrid.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF)),
                });
                iconGrid.Children.Add(new Image
                {
                    Source = icon,
                    Width = 38,
                    Height = 38,
                    Stretch = Stretch.Uniform,
                });
            }
        }

        var label = new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = primary,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 30,
            Margin = new Thickness(0, 7, 0, 0),
            Width = 74,
        };

        var stack = new StackPanel { Width = 74 };
        stack.Children.Add(iconGrid);
        stack.Children.Add(label);

        var button = new Button
        {
            Style = (Style)FindResource("Chip"),
            Content = stack,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 10, 14),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            ToolTip = title,
            Tag = url,
        };
        if (!string.IsNullOrWhiteSpace(url))
        {
            button.Click += (_, _) => OpenUrl(url);
        }

        return button;
    }

    private Button BuildAddQuickSiteTile()
    {
        var icon = new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            BorderBrush = HasWallpaperImage
                ? new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF))
                : ThemeBrush("Brush_border"),
            Background = Brushes.Transparent,
            Child = new TextBlock
            {
                Text = "\uE710",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 18,
                Foreground = HasWallpaperImage ? Brushes.White : ThemeBrush("Brush_text_secondary"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var stack = new StackPanel { Width = 74 };
        stack.Children.Add(icon);
        stack.Children.Add(new TextBlock
        {
            Text = "添加快捷",
            FontSize = 11,
            Foreground = HasWallpaperImage ? Brushes.White : ThemeBrush("Brush_text_secondary"),
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 7, 0, 0),
        });

        var button = new Button
        {
            Style = (Style)FindResource("Chip"),
            Content = stack,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 10, 14),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            ToolTip = "添加快捷访问",
        };
        button.Click += (_, _) => AddQuickSiteRequested?.Invoke(this, EventArgs.Empty);
        return button;
    }

    private void RenameFolder(BookmarkFolder folder)
    {
        var owner = Window.GetWindow(this);
        if (owner is null)
        {
            return;
        }

        var name = TextPromptDialog.Ask(owner, "重命名分组", "新的分组名称", folder.Name);
        if (name is null)
        {
            return;
        }

        _shell?.RenameBookmarkFolder(folder, name);
        RefreshChrome();
    }

    private void OnAddBookmarkClick(object sender, RoutedEventArgs e)
    {
        if (_shell is null)
        {
            return;
        }

        // The start page only renders for a home tab, so there is no page URL to save. Opening the
        // manager used to be the whole behaviour, which made "+ 添加书签" unable to add anything.
        if (_shell.ActiveTab is { IsHome: false } tab)
        {
            _shell.AddBookmark(tab, favorite: true);
            RefreshChrome();
            return;
        }

        var owner = Window.GetWindow(this);
        if (owner is null)
        {
            return;
        }

        var dialog = new BookmarkEditDialog(_shell.Bookmarks.Folders) { Owner = owner };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var url = UrlPolicy.NormalizeUrlInput(dialog.Url);
        if (url.Length == 0)
        {
            _shell.ToastMessage("请输入有效网址");
            return;
        }

        _shell.AddManualBookmark(url, dialog.BookmarkTitle, dialog.FolderId, dialog.IsFavorite);
        RefreshChrome();
    }

    private void OnNewFolderClick(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this);
        if (owner is null)
        {
            return;
        }

        var name = TextPromptDialog.Ask(owner, "新建分组", "分组名称（如 AI 工具、阅读列表）");
        if (name is null)
        {
            return;
        }

        _shell?.CreateBookmarkFolder(name);
        RefreshChrome();
    }

    private void OnManageBookmarksClick(object sender, RoutedEventArgs e) => OpenManager(string.Empty);

    private void OpenManager(string folderId)
    {
        if (Window.GetWindow(this) is MainWindow window)
        {
            window.ShowLibraryForUser(folderId);
        }
    }

    private void EditFavorite(string url)
    {
        if (_shell is null)
        {
            return;
        }

        var bookmark = _shell.Bookmarks.Find(url);
        var owner = Window.GetWindow(this);
        if (bookmark is null || owner is null)
        {
            return;
        }

        var dialog = new BookmarkEditDialog(bookmark, _shell.Bookmarks.Folders) { Owner = owner };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (dialog.DeleteRequested)
        {
            _shell.RemoveBookmark(bookmark);
        }
        else
        {
            _shell.UpdateBookmark(bookmark.Url, dialog.BookmarkTitle, dialog.FolderId, dialog.IsFavorite);
        }

        RefreshChrome();
    }

    // ------------------------------------------------------------- search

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

        _ = _shell.NavigateAsync(tab, text);
    }

    private void OpenUrl(string url)
    {
        if (_shell?.ActiveTab is { } tab)
        {
            _ = _shell.NavigateAsync(tab, url);
        }
    }
}
