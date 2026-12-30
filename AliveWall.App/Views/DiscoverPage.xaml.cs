using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AliveWall.App.Helpers;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using AliveWall.Core.Services;
using Wpf.Ui.Controls;

namespace AliveWall.App.Views;

public partial class DiscoverPage : UserControl
{
    private static readonly TimeSpan AutoRefreshInterval = TimeSpan.FromMinutes(5);

    private readonly AppServices _services;
    private readonly MainWindow _mainWindow;
    private readonly List<Wpf.Ui.Controls.Button> _filterButtons = [];
    private readonly DispatcherTimer _autoRefreshTimer;
    private CancellationTokenSource? _loadCts;
    private IReadOnlyList<DiscoverWallpaperEntry> _allEntries = [];
    private string _activeFilter = "all";

    public DiscoverPage(AppServices services, MainWindow mainWindow)
    {
        InitializeComponent();
        _services = services;
        _mainWindow = mainWindow;

        BuildFilterPills();

        _autoRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = AutoRefreshInterval
        };
        _autoRefreshTimer.Tick += (_, _) => _ = LoadCatalogAsync(silent: true);

        Unloaded += (_, _) =>
        {
            _autoRefreshTimer.Stop();
            _loadCts?.Cancel();
        };

        Loaded += (_, _) =>
        {
            _autoRefreshTimer.Start();
            if (_services.Discover.LastResult is { } cached && cached.Items.Count > 0)
            {
                _allEntries = cached.Items;
                RenderFilteredCards(animate: false);
                bool stale = (DateTime.UtcNow - cached.FetchedAtUtc) > TimeSpan.FromMinutes(2);
                _ = LoadCatalogAsync(silent: !stale);
            }
            else
            {
                _ = LoadCatalogAsync(silent: false);
            }
        };
    }

    private void BuildFilterPills()
    {
        FilterPillsPanel.Children.Clear();
        _filterButtons.Clear();

        AddFilterPill("all", "All");
        AddFilterPill("official", "Official");
        AddFilterPill("community", "Community");

        foreach (var cat in WallpaperCategories.StandardCategories)
            AddFilterPill(cat, cat);

        UpdateFilterAppearances();
    }

    private void AddFilterPill(string tag, string label)
    {
        var btn = new Wpf.Ui.Controls.Button
        {
            Tag = tag,
            Content = new System.Windows.Controls.TextBlock { Text = label, FontSize = 12.5 },
            BorderThickness = new Thickness(0),
            BorderBrush = Brushes.Transparent,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 5.5, 12, 5.5),
            Margin = new Thickness(0, 0, 2, 0),
            Appearance = ControlAppearance.Transparent
        };
        btn.Click += FilterPill_Click;
        _filterButtons.Add(btn);
        FilterPillsPanel.Children.Add(btn);
    }

    private void FilterPill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Wpf.Ui.Controls.Button btn || btn.Tag is not string tag) return;
        _activeFilter = tag;
        UpdateFilterAppearances();
        RenderFilteredCards(animate: true);
    }

    private void UpdateFilterAppearances()
    {
        foreach (var btn in _filterButtons)
        {
            bool active = string.Equals(btn.Tag as string, _activeFilter, StringComparison.OrdinalIgnoreCase);
            btn.Appearance = active ? ControlAppearance.Secondary : ControlAppearance.Transparent;
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
        RenderFilteredCards(animate: false);

    private void RefreshBtn_Click(object sender, RoutedEventArgs e) =>
        _ = LoadCatalogAsync(silent: false);

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo(DiscoverService.RepositoryUrl) { UseShellExecute = true });
    }

    private void SubmitWallpaper_Click(object sender, RoutedEventArgs e) =>
        ShowSubmitWallpaperDialog();

    private async Task LoadCatalogAsync(bool silent)
    {
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        RefreshBtn.IsEnabled = false;
        if (!silent && _allEntries.Count == 0)
        {
            RemoteCardsPanel.Children.Clear();
            RemoteCardsPanel.ResetTracking();
            StatusBanner.Visibility = Visibility.Visible;
            EmptyActionRow.Visibility = Visibility.Collapsed;
            StatusTitle.Text = "Loading Discover Feed...";
            StatusSubtitle.Text = "Fetching official packs & community submissions from Alive-tech-group/AliveWalls...";
        }

        var result = await _services.Discover.FetchCatalogAsync(ct);
        if (ct.IsCancellationRequested) return;

        RefreshBtn.IsEnabled = true;
        _allEntries = result.Items;

        var localTime = result.FetchedAtUtc.ToLocalTime().ToString("HH:mm");
        if (_allEntries.Count == 0)
        {
            RemoteCardsPanel.Children.Clear();
            RemoteCardsPanel.ResetTracking();
            StatusBanner.Visibility = Visibility.Visible;
            EmptyActionRow.Visibility = Visibility.Visible;
            StatusTitle.Text = result.HasPublishedFeed ? "Community Discover is Open!" : "Could Not Reach GitHub";
            StatusSubtitle.Text = result.StatusMessage;
            SubtitleText.Text = $"Auto-refreshes every 5 min • Last checked {localTime}";
            return;
        }

        SubtitleText.Text = $"{_allEntries.Count} pack{(_allEntries.Count == 1 ? "" : "s")} available • Auto-refreshes every 5 min • Updated {localTime}";
        RenderFilteredCards(animate: !silent);
    }

    private void RenderFilteredCards(bool animate)
    {
        RemoteCardsPanel.Children.Clear();
        RemoteCardsPanel.ResetTracking();

        if (_allEntries.Count == 0)
            return;

        string query = SearchBox.Text?.Trim() ?? "";
        var filtered = _allEntries.Where(entry =>
        {
            if (!string.IsNullOrEmpty(query) &&
                !entry.Title.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !entry.Author.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !entry.Description.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !entry.Category.Contains(query, StringComparison.OrdinalIgnoreCase))
                return false;

            return _activeFilter switch
            {
                "all" => true,
                "official" => !entry.IsCommunity,
                "community" => entry.IsCommunity,
                _ => string.Equals(entry.Category, _activeFilter, StringComparison.OrdinalIgnoreCase)
            };
        }).ToList();

        if (filtered.Count == 0)
        {
            StatusBanner.Visibility = Visibility.Visible;
            EmptyActionRow.Visibility = Visibility.Visible;
            StatusTitle.Text = "No matching wallpapers in this section";
            StatusSubtitle.Text = "Try another category or submit your own wallpaper to this collection!";
            return;
        }

        StatusBanner.Visibility = Visibility.Collapsed;
        for (int i = 0; i < filtered.Count; i++)
        {
            var card = BuildRemoteCard(filtered[i]);
            RemoteCardsPanel.Children.Add(card);
            if (animate) MotionHelper.AnimateCardStagger(card, i);
        }
    }

    private Border BuildRemoteCard(DiscoverWallpaperEntry entry)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromRgb(14, 18, 32)),
            ClipToBounds = true
        };

        var root = new Grid { ClipToBounds = true };
        root.SizeChanged += (_, _) =>
        {
            if (root.ActualWidth > 0 && root.ActualHeight > 0)
                root.Clip = new RectangleGeometry(new Rect(0, 0, root.ActualWidth, root.ActualHeight), 12, 12);
        };

        if (!string.IsNullOrWhiteSpace(entry.PreviewUrl))
        {
            try
            {
                var img = new System.Windows.Controls.Image
                {
                    Stretch = Stretch.UniformToFill,
                    Source = new BitmapImage(new Uri(entry.PreviewUrl, UriKind.Absolute))
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                root.Children.Add(img);
            }
            catch { }
        }
        else
        {
            root.Background = new LinearGradientBrush(
                Color.FromRgb(26, 24, 58),
                Color.FromRgb(12, 16, 30),
                45);
        }

        // Cinema scrim
        root.Children.Add(new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.2),
                EndPoint = new Point(0, 1),
                GradientStops =
                [
                    new GradientStop(Color.FromArgb(30, 8, 12, 24), 0.0),
                    new GradientStop(Color.FromArgb(232, 8, 12, 24), 1.0)
                ]
            }
        });

        // Top-left Format • Category pill
        root.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(182, 10, 14, 26)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(10, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Child = new System.Windows.Controls.TextBlock
            {
                Text = $"{(string.IsNullOrWhiteSpace(entry.TypeLabel) ? "PACK" : entry.TypeLabel.ToUpperInvariant())} • {entry.Category}",
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            }
        });

        // Top-right Official / Community badge
        var sourceBadge = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Margin = new Thickness(0, 10, 10, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Child = new System.Windows.Controls.TextBlock
            {
                Text = entry.IsCommunity ? "COMMUNITY" : "OFFICIAL",
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            }
        };
        if (entry.IsCommunity)
            sourceBadge.Background = new SolidColorBrush(Color.FromArgb(200, 13, 148, 136));
        else
            sourceBadge.SetResourceReference(Border.BackgroundProperty, "SystemAccentColorSecondaryBrush");
        root.Children.Add(sourceBadge);

        var dock = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 12, 12) };
        var installBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Primary,
            Foreground = Brushes.White,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(13, 6, 13, 6),
            Content = "Install",
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(8, 0, 0, 0)
        };
        installBtn.Click += async (_, _) =>
        {
            installBtn.IsEnabled = false;
            installBtn.Content = "Downloading...";
            try
            {
                var pkgPath = await _services.Discover.DownloadPackageAsync(entry.DownloadUrl, entry.Title);
                var item = await _services.Importer.ImportFileAsync(pkgPath, asDepthPhoto: false, customTitle: entry.Title, category: entry.Category);
                _services.PreviewCapture.EnqueueCapture(item, force: false);
                await _services.Engine.ApplyWallpaperAsync(item, null);
                installBtn.Content = "Installed ✓";
                _mainWindow.ShowToast("Pack installed", $"\"{item.Title}\" added to {item.Category} and applied.");
            }
            catch (Exception ex)
            {
                installBtn.IsEnabled = true;
                installBtn.Content = "Install";
                _mainWindow.ShowToast("Download failed", ex.Message, SymbolRegular.ErrorCircle24);
            }
        };
        DockPanel.SetDock(installBtn, Dock.Right);
        dock.Children.Add(installBtn);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        textStack.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = entry.Title,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        textStack.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = string.IsNullOrWhiteSpace(entry.Description)
                ? $"by {entry.Author}"
                : $"{entry.Author} • {entry.Description}",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(205, 226, 232, 240)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        dock.Children.Add(textStack);
        root.Children.Add(dock);

        if (!string.IsNullOrWhiteSpace(entry.SourcePageUrl))
        {
            var menu = new ContextMenu();
            var viewSrc = new System.Windows.Controls.MenuItem { Header = "View Submission on GitHub" };
            viewSrc.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(entry.SourcePageUrl) { UseShellExecute = true }); } catch { }
            };
            menu.Items.Add(viewSrc);
            card.ContextMenu = menu;
        }

        card.Child = root;
        return card;
    }

    private void ShowSubmitWallpaperDialog()
    {
        var win = new FluentWindow
        {
            Title = "Submit Wallpaper to Community Discover",
            Width = 520,
            Height = 560,
            Owner = _mainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ExtendsContentIntoTitleBar = true,
            WindowBackdropType = _services.Settings.Current.Backdrop switch
            {
                AppBackdropMode.Mica => WindowBackdropType.Mica,
                AppBackdropMode.Acrylic => WindowBackdropType.Acrylic,
                _ => WindowBackdropType.Tabbed
            }
        };

        var titleBox = new Wpf.Ui.Controls.TextBox { PlaceholderText = "e.g. Neon Horizon 3D", Margin = new Thickness(0, 4, 0, 10) };
        var authorBox = new Wpf.Ui.Controls.TextBox { PlaceholderText = "Your name or @handle (optional)", Margin = new Thickness(0, 4, 0, 10) };

        var catCombo = new ComboBox { Margin = new Thickness(0, 4, 8, 10) };
        foreach (var c in WallpaperCategories.StandardCategories) catCombo.Items.Add(c);
        catCombo.SelectedIndex = 0;

        var formatCombo = new ComboBox { Margin = new Thickness(0, 4, 0, 10) };
        foreach (var f in new[] { "WEB", "VIDEO", "GIF", "PHOTO", "3D" }) formatCombo.Items.Add(f);
        formatCombo.SelectedIndex = 0;

        var metaGrid = new Grid();
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        var catStack = new StackPanel();
        catStack.Children.Add(MakeFieldLabel("Category"));
        catStack.Children.Add(catCombo);
        var fmtStack = new StackPanel();
        fmtStack.Children.Add(MakeFieldLabel("Format"));
        fmtStack.Children.Add(formatCombo);
        Grid.SetColumn(fmtStack, 1);
        metaGrid.Children.Add(catStack);
        metaGrid.Children.Add(fmtStack);

        var descBox = new Wpf.Ui.Controls.TextBox { PlaceholderText = "Short description of your scene...", Margin = new Thickness(0, 4, 0, 10) };
        var dlBox = new Wpf.Ui.Controls.TextBox { PlaceholderText = "Direct HTTPS link (.zip / .mp4 / .gif / image) — or leave blank to drag & drop on GitHub", Margin = new Thickness(0, 4, 0, 10) };
        var prevBox = new Wpf.Ui.Controls.TextBox { PlaceholderText = "Optional 16:9 preview image URL — or drag & drop on GitHub", Margin = new Thickness(0, 4, 0, 12) };

        var submitBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Primary,
            Foreground = Brushes.White,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(18, 8, 18, 8),
            Content = "Publish on GitHub Discover"
        };
        var cancelBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(0, 0, 8, 0),
            Content = "Cancel"
        };

        submitBtn.Click += (_, _) =>
        {
            var url = DiscoverService.BuildSubmissionUrl(
                titleBox.Text,
                authorBox.Text,
                catCombo.SelectedItem as string,
                formatCombo.SelectedItem as string,
                descBox.Text,
                dlBox.Text,
                prevBox.Text);

            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                _mainWindow.ShowToast(
                    "Opened GitHub Submission",
                    "Attach your file (if needed) and submit — it appears automatically in Discover!",
                    SymbolRegular.CloudArrowUp24);
                win.Close();
            }
            catch (Exception ex)
            {
                _mainWindow.ShowToast("Could not open browser", ex.Message, SymbolRegular.ErrorCircle24);
            }
        };
        cancelBtn.Click += (_, _) => win.Close();

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(submitBtn);

        var body = new StackPanel { Margin = new Thickness(24, 34, 24, 20) };
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Submit to Community Discover",
            FontFamily = (FontFamily)FindResource("FluentDisplayFont"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold
        });
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Anyone can share a wallpaper! Submitting opens a pre-filled GitHub form — drag & drop your .zip/.mp4/image and it appears live in Discover automatically.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
            Margin = new Thickness(0, 3, 0, 14)
        });
        body.Children.Add(MakeFieldLabel("Wallpaper Title"));
        body.Children.Add(titleBox);
        body.Children.Add(MakeFieldLabel("Author / Handle"));
        body.Children.Add(authorBox);
        body.Children.Add(metaGrid);
        body.Children.Add(MakeFieldLabel("Description"));
        body.Children.Add(descBox);
        body.Children.Add(MakeFieldLabel("Download Link (or attach on GitHub)"));
        body.Children.Add(dlBox);
        body.Children.Add(MakeFieldLabel("Preview Screenshot URL (optional)"));
        body.Children.Add(prevBox);
        body.Children.Add(btnRow);

        win.Content = body;
        win.Loaded += (_, _) => titleBox.Focus();
        win.ShowDialog();
    }

    private System.Windows.Controls.TextBlock MakeFieldLabel(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = (Brush)FindResource("TextFillColorSecondaryBrush")
    };
}