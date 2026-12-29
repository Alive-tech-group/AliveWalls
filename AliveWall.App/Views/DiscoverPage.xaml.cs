using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AliveWall.App.Services;
using AliveWall.Core.Services;
using Wpf.Ui.Controls;

namespace AliveWall.App.Views;

public partial class DiscoverPage : UserControl
{
    private readonly AppServices _services;
    private readonly MainWindow _mainWindow;
    private CancellationTokenSource? _loadCts;

    public DiscoverPage(AppServices services, MainWindow mainWindow)
    {
        InitializeComponent();
        _services = services;
        _mainWindow = mainWindow;
        Unloaded += (_, _) => _loadCts?.Cancel();
        Loaded += (_, _) => _ = LoadCatalogAsync();
    }

    private void RefreshBtn_Click(object sender, RoutedEventArgs e) => _ = LoadCatalogAsync();

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo(DiscoverService.RepositoryUrl) { UseShellExecute = true });
    }

    private async Task LoadCatalogAsync()
    {
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        RefreshBtn.IsEnabled = false;
        RemoteCardsPanel.Children.Clear();
        RemoteCardsPanel.ResetTracking();
        StatusBanner.Visibility = Visibility.Visible;
        StatusTitle.Text = "Checking AliveWalls Catalog...";
        StatusSubtitle.Text = "Connecting to github.com/Alive-tech-group/AliveWalls...";

        var result = await _services.Discover.FetchCatalogAsync(ct);
        if (ct.IsCancellationRequested) return;

        RefreshBtn.IsEnabled = true;

        if (!result.HasPublishedFeed || result.Items.Count == 0)
        {
            StatusBanner.Visibility = Visibility.Visible;
            StatusTitle.Text = result.HasPublishedFeed ? "No wallpapers published yet" : "Repository Feed Not Published Yet";
            StatusSubtitle.Text = result.StatusMessage;
            return;
        }

        StatusBanner.Visibility = Visibility.Collapsed;
        SubtitleText.Text = $"{result.Items.Count} pack{(result.Items.Count == 1 ? "" : "s")} available from Alive-tech-group/AliveWalls";

        foreach (var entry in result.Items)
            RemoteCardsPanel.Children.Add(BuildRemoteCard(entry));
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

        root.Children.Add(new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.2),
                EndPoint = new Point(0, 1),
                GradientStops =
                [
                    new GradientStop(Color.FromArgb(40, 8, 12, 24), 0.0),
                    new GradientStop(Color.FromArgb(228, 8, 12, 24), 1.0)
                ]
            }
        });

        root.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(180, 10, 14, 26)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(10, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new System.Windows.Controls.TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.TypeLabel) ? "PACK" : entry.TypeLabel.ToUpperInvariant(),
                FontSize = 9.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            }
        });

        var dock = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 12, 12) };
        var installBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Primary,
            Foreground = Brushes.White,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 6, 12, 6),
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
                var item = await _services.Importer.ImportFileAsync(pkgPath);
                _services.PreviewCapture.EnqueueCapture(item, force: false);
                await _services.Engine.ApplyWallpaperAsync(item, null);
                installBtn.Content = "Installed ✓";
                _mainWindow.ShowToast("Pack installed", $"\"{item.Title}\" downloaded and applied.");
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
            Text = string.IsNullOrWhiteSpace(entry.Description) ? $"by {entry.Author}" : entry.Description,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(205, 226, 232, 240)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        dock.Children.Add(textStack);
        root.Children.Add(dock);

        card.Child = root;
        return card;
    }
}
