using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AliveWall.App.Helpers;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using AliveWall.Core.Services;
using Microsoft.Win32;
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
        ShowDirectUploadDialog();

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
            StatusSubtitle.Text = "Fetching live community & official wallpaper packs...";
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
            StatusTitle.Text = result.HasPublishedFeed ? "Community Discover is Live!" : "Could Not Reach Discover";
            StatusSubtitle.Text = result.StatusMessage;
            SubtitleText.Text = $"Upload directly with no account • Auto-refreshes every 5 min • Checked {localTime}";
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
            StatusSubtitle.Text = "Try another category or upload your own wallpaper directly — no account needed!";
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
        string leftLabel = $"{(string.IsNullOrWhiteSpace(entry.TypeLabel) ? "PACK" : entry.TypeLabel.ToUpperInvariant())} • {entry.Category}";
        if (!string.IsNullOrWhiteSpace(entry.SizeLabel))
            leftLabel += $" • {entry.SizeLabel}";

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
                Text = leftLabel,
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

        var menu = new ContextMenu();
        var copyLink = new System.Windows.Controls.MenuItem { Header = "Copy Download Link" };
        copyLink.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(entry.DownloadUrl);
                _mainWindow.ShowToast("Link copied", "Wallpaper download link copied to clipboard.");
            }
            catch { }
        };
        menu.Items.Add(copyLink);

        if (!string.IsNullOrWhiteSpace(entry.SourcePageUrl))
        {
            var viewSrc = new System.Windows.Controls.MenuItem { Header = "View on GitHub" };
            viewSrc.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(entry.SourcePageUrl) { UseShellExecute = true }); } catch { }
            };
            menu.Items.Add(viewSrc);
        }
        card.ContextMenu = menu;

        card.Child = root;
        return card;
    }

    private void ShowDirectUploadDialog()
    {
        var win = new FluentWindow
        {
            Title = "Upload Wallpaper to Discover",
            Width = 540,
            Height = 620,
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

        var uploadableLibrary = _services.Library.Items
            .Where(w => w.Type != WallpaperType.Application && w.Type != WallpaperType.WebUrl &&
                        !string.IsNullOrWhiteSpace(w.FolderPath) && Directory.Exists(w.FolderPath))
            .OrderBy(w => w.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        bool useLibraryMode = false;
        string? selectedFilePath = null;
        string? selectedPreviewPath = null;
        CancellationTokenSource? uploadCts = null;

        // Mode switcher pills
        var fileModeBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 6, 14, 6),
            Content = "Upload File"
        };
        var libraryModeBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(4, 0, 0, 0),
            Content = $"From My Library ({uploadableLibrary.Count})",
            IsEnabled = uploadableLibrary.Count > 0
        };

        var modeSwitcher = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 12)
        };
        modeSwitcher.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush");
        var modeStack = new StackPanel { Orientation = Orientation.Horizontal };
        modeStack.Children.Add(fileModeBtn);
        modeStack.Children.Add(libraryModeBtn);
        modeSwitcher.Child = modeStack;

        // File Picker Panel
        var filePathText = new System.Windows.Controls.TextBlock
        {
            Text = "No file selected (.zip, .mp4, .webm, .gif, .png, .jpg, .html — max 200 MB)",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        filePathText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var browseFileBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 6, 12, 6),
            Content = "Browse File..."
        };

        var filePickerGrid = new Grid { Margin = new Thickness(0, 4, 0, 10) };
        filePickerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filePickerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fileBoxBorder = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 8, 0),
            Child = filePathText
        };
        fileBoxBorder.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
        fileBoxBorder.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        fileBoxBorder.BorderThickness = new Thickness(1);
        Grid.SetColumn(fileBoxBorder, 0);
        Grid.SetColumn(browseFileBtn, 1);
        filePickerGrid.Children.Add(fileBoxBorder);
        filePickerGrid.Children.Add(browseFileBtn);

        var previewPathText = new System.Windows.Controls.TextBlock
        {
            Text = "Optional 16:9 preview image (.png, .jpg, .webp, .gif)",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        previewPathText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var browsePrevBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 6, 12, 6),
            Content = "Browse Preview..."
        };

        var previewPickerGrid = new Grid { Margin = new Thickness(0, 4, 0, 10) };
        previewPickerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        previewPickerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var prevBoxBorder = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 8, 0),
            Child = previewPathText
        };
        prevBoxBorder.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
        prevBoxBorder.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        prevBoxBorder.BorderThickness = new Thickness(1);
        Grid.SetColumn(prevBoxBorder, 0);
        Grid.SetColumn(browsePrevBtn, 1);
        previewPickerGrid.Children.Add(prevBoxBorder);
        previewPickerGrid.Children.Add(browsePrevBtn);

        var fileModePanel = new StackPanel();
        fileModePanel.Children.Add(MakeFieldLabel("Wallpaper File"));
        fileModePanel.Children.Add(filePickerGrid);
        fileModePanel.Children.Add(MakeFieldLabel("Preview Thumbnail (optional)"));
        fileModePanel.Children.Add(previewPickerGrid);

        // Library Picker Panel
        var libraryCombo = new ComboBox
        {
            Margin = new Thickness(0, 4, 0, 10),
            DisplayMemberPath = "Title",
            ItemsSource = uploadableLibrary
        };
        var libraryHint = new System.Windows.Controls.TextBlock
        {
            Text = "AliveWall will automatically pack this wallpaper as a safe .zip and attach its preview image.",
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        libraryHint.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var libraryModePanel = new StackPanel { Visibility = Visibility.Collapsed };
        libraryModePanel.Children.Add(MakeFieldLabel("Choose Wallpaper from Your Library"));
        libraryModePanel.Children.Add(libraryCombo);
        libraryModePanel.Children.Add(libraryHint);

        // Shared metadata fields
        var titleBox = new Wpf.Ui.Controls.TextBox { PlaceholderText = "e.g. Neon Horizon 3D", Margin = new Thickness(0, 4, 0, 10) };
        var authorBox = new Wpf.Ui.Controls.TextBox { PlaceholderText = "Your nickname or @handle (optional — defaults to Anonymous)", Margin = new Thickness(0, 4, 0, 10) };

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

        var descBox = new Wpf.Ui.Controls.TextBox { PlaceholderText = "Short description of your scene (optional)...", Margin = new Thickness(0, 4, 0, 10) };

        // Live Upload Progress Area
        var progressPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 10) };
        var progressLabel = new System.Windows.Controls.TextBlock
        {
            Text = "Preparing upload...",
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        };
        var progressBar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 100, Value = 0 };
        progressPanel.Children.Add(progressLabel);
        progressPanel.Children.Add(progressBar);

        var errorText = new System.Windows.Controls.TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113)),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var uploadBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Primary,
            Foreground = Brushes.White,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(18, 8, 18, 8),
            Content = "Upload & Publish Now"
        };
        var cancelBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(0, 0, 8, 0),
            Content = "Cancel"
        };

        void SyncLibrarySelection()
        {
            if (libraryCombo.SelectedItem is not WallpaperItem item) return;
            titleBox.Text = item.Title;
            if (!string.IsNullOrWhiteSpace(item.Description))
                descBox.Text = item.Description;
            int catIdx = catCombo.Items.IndexOf(item.Category);
            if (catIdx >= 0) catCombo.SelectedIndex = catIdx;
            string fmt = item.Type switch
            {
                WallpaperType.Video => "VIDEO",
                WallpaperType.Gif => "GIF",
                WallpaperType.Image => "PHOTO",
                _ => "WEB"
            };
            int fmtIdx = formatCombo.Items.IndexOf(fmt);
            if (fmtIdx >= 0) formatCombo.SelectedIndex = fmtIdx;
        }

        libraryCombo.SelectionChanged += (_, _) => SyncLibrarySelection();

        fileModeBtn.Click += (_, _) =>
        {
            useLibraryMode = false;
            fileModeBtn.Appearance = ControlAppearance.Secondary;
            libraryModeBtn.Appearance = ControlAppearance.Transparent;
            fileModePanel.Visibility = Visibility.Visible;
            libraryModePanel.Visibility = Visibility.Collapsed;
            errorText.Visibility = Visibility.Collapsed;
        };

        libraryModeBtn.Click += (_, _) =>
        {
            useLibraryMode = true;
            fileModeBtn.Appearance = ControlAppearance.Transparent;
            libraryModeBtn.Appearance = ControlAppearance.Secondary;
            fileModePanel.Visibility = Visibility.Collapsed;
            libraryModePanel.Visibility = Visibility.Visible;
            errorText.Visibility = Visibility.Collapsed;
            if (libraryCombo.SelectedIndex < 0 && uploadableLibrary.Count > 0)
                libraryCombo.SelectedIndex = 0;
            else
                SyncLibrarySelection();
        };

        browseFileBtn.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Wallpaper File to Upload",
                Filter = "Supported Wallpapers|*.zip;*.mp4;*.webm;*.mkv;*.mov;*.m4v;*.avi;*.gif;*.webp;*.png;*.jpg;*.jpeg;*.html;*.htm|ZIP Packages|*.zip|Videos & GIFs|*.mp4;*.webm;*.mkv;*.mov;*.gif;*.webp|Images|*.png;*.jpg;*.jpeg;*.bmp"
            };
            if (dlg.ShowDialog() != true) return;

            selectedFilePath = dlg.FileName;
            var fi = new FileInfo(selectedFilePath);
            filePathText.Text = $"{fi.Name} ({DiscoverService.FormatSize(fi.Length)})";
            filePathText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");

            if (string.IsNullOrWhiteSpace(titleBox.Text))
                titleBox.Text = Path.GetFileNameWithoutExtension(selectedFilePath).Replace('_', ' ').Replace('-', ' ');

            var inferred = DiscoverService.InferTypeLabelFromFile(selectedFilePath);
            int idx = formatCombo.Items.IndexOf(inferred);
            if (idx >= 0) formatCombo.SelectedIndex = idx;
            errorText.Visibility = Visibility.Collapsed;
        };

        browsePrevBtn.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Preview Image",
                Filter = "Images & GIFs|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp"
            };
            if (dlg.ShowDialog() != true) return;

            selectedPreviewPath = dlg.FileName;
            var fi = new FileInfo(selectedPreviewPath);
            previewPathText.Text = $"{fi.Name} ({DiscoverService.FormatSize(fi.Length)})";
            previewPathText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            errorText.Visibility = Visibility.Collapsed;
        };

        void SetInputsEnabled(bool enabled)
        {
            fileModeBtn.IsEnabled = enabled;
            libraryModeBtn.IsEnabled = enabled && uploadableLibrary.Count > 0;
            browseFileBtn.IsEnabled = enabled;
            browsePrevBtn.IsEnabled = enabled;
            libraryCombo.IsEnabled = enabled;
            titleBox.IsEnabled = enabled;
            authorBox.IsEnabled = enabled;
            catCombo.IsEnabled = enabled;
            formatCombo.IsEnabled = enabled;
            descBox.IsEnabled = enabled;
            uploadBtn.IsEnabled = enabled;
        }

        uploadBtn.Click += async (_, _) =>
        {
            errorText.Visibility = Visibility.Collapsed;
            string? tempPackedZip = null;

            try
            {
                string? fileToUpload;
                string? previewToUpload;

                if (useLibraryMode)
                {
                    if (libraryCombo.SelectedItem is not WallpaperItem libItem)
                        throw new InvalidOperationException("Please select a wallpaper from your Library.");

                    SetInputsEnabled(false);
                    progressPanel.Visibility = Visibility.Visible;
                    progressLabel.Text = "Packing wallpaper into a safe .zip...";
                    progressBar.Value = 3;

                    var packed = await Task.Run(() => DiscoverService.PackageLibraryWallpaperForUpload(libItem));
                    tempPackedZip = packed.ZipPath;
                    fileToUpload = packed.ZipPath;
                    previewToUpload = packed.PreviewPath;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(selectedFilePath))
                        throw new InvalidOperationException("Please choose a wallpaper file to upload first.");
                    fileToUpload = selectedFilePath;
                    previewToUpload = selectedPreviewPath;
                    SetInputsEnabled(false);
                    progressPanel.Visibility = Visibility.Visible;
                }

                uploadCts = new CancellationTokenSource();
                var req = new DiscoverUploadRequest
                {
                    Title = titleBox.Text,
                    Author = authorBox.Text,
                    Category = catCombo.SelectedItem as string ?? WallpaperCategories.AbstractFluid,
                    TypeLabel = formatCombo.SelectedItem as string ?? "WEB",
                    Description = descBox.Text,
                    LocalWallpaperFilePath = fileToUpload,
                    LocalPreviewImagePath = previewToUpload
                };

                var progress = new Progress<DiscoverUploadProgress>(p =>
                {
                    progressBar.Value = p.Percent;
                    progressLabel.Text = p.Status;
                });

                var published = await _services.Discover.UploadAndPublishAsync(req, progress, uploadCts.Token);

                _mainWindow.ShowToast(
                    "Published to Discover!",
                    $"\"{published.Title}\" is now live for every AliveWall user.",
                    SymbolRegular.CheckmarkCircle24);

                win.Close();
                _ = LoadCatalogAsync(silent: false);
            }
            catch (OperationCanceledException)
            {
                progressPanel.Visibility = Visibility.Collapsed;
                SetInputsEnabled(true);
            }
            catch (Exception ex)
            {
                progressPanel.Visibility = Visibility.Collapsed;
                errorText.Text = ex.Message;
                errorText.Visibility = Visibility.Visible;
                SetInputsEnabled(true);
            }
            finally
            {
                uploadCts?.Dispose();
                uploadCts = null;
                if (!string.IsNullOrWhiteSpace(tempPackedZip))
                {
                    try { File.Delete(tempPackedZip); } catch { }
                }
            }
        };

        cancelBtn.Click += (_, _) =>
        {
            uploadCts?.Cancel();
            win.Close();
        };

        win.Closing += (_, _) => uploadCts?.Cancel();

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(uploadBtn);

        var body = new StackPanel { Margin = new Thickness(24, 34, 24, 20) };
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Upload to Community Discover",
            FontFamily = (FontFamily)FindResource("FluentDisplayFont"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold
        });
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Share directly from AliveWall — no account or login required. Executables are automatically blocked for safety.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
            Margin = new Thickness(0, 3, 0, 12)
        });
        body.Children.Add(modeSwitcher);
        body.Children.Add(fileModePanel);
        body.Children.Add(libraryModePanel);
        body.Children.Add(MakeFieldLabel("Wallpaper Title"));
        body.Children.Add(titleBox);
        body.Children.Add(MakeFieldLabel("Creator Name (optional)"));
        body.Children.Add(authorBox);
        body.Children.Add(metaGrid);
        body.Children.Add(MakeFieldLabel("Description (optional)"));
        body.Children.Add(descBox);
        body.Children.Add(progressPanel);
        body.Children.Add(errorText);
        body.Children.Add(btnRow);

        win.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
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
