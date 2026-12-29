using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AliveWall.App.Services;
using AliveWall.App.Windows;
using AliveWall.Core.Models;
using Wpf.Ui.Controls;

namespace AliveWall.App.Views;

public partial class DisplaysPage : UserControl
{
    private readonly AppServices _services;
    private readonly MainWindow _mainWindow;

    public DisplaysPage(AppServices services, MainWindow mainWindow)
    {
        InitializeComponent();
        _services = services;
        _mainWindow = mainWindow;
        MonitorCanvas.SizeChanged += OnSizeChanged;
        _services.Engine.StateChanged += OnEngineStateChanged;
        Loaded += OnLoaded;
        Unloaded += (_, _) =>
        {
            _services.Engine.StateChanged -= OnEngineStateChanged;
            MonitorCanvas.SizeChanged -= OnSizeChanged;
            Loaded -= OnLoaded;
        };
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => RenderMonitors();
    private void OnLoaded(object sender, RoutedEventArgs e) => RenderMonitors();
    private void OnEngineStateChanged() => Dispatcher.InvokeAsync(RenderMonitors);

    private void RenderMonitors()
    {
        var arr = _services.Settings.Current.Arrangement;
        BtnPerMonitor.Appearance = arr == WallpaperArrangement.PerMonitor ? ControlAppearance.Secondary : ControlAppearance.Transparent;
        BtnSpan.Appearance = arr == WallpaperArrangement.Span ? ControlAppearance.Secondary : ControlAppearance.Transparent;
        BtnDuplicate.Appearance = arr == WallpaperArrangement.Duplicate ? ControlAppearance.Secondary : ControlAppearance.Transparent;

        var monitors = _services.Displays.GetMonitors();
        MonitorCanvas.Children.Clear();
        MonitorsList.Children.Clear();
        if (monitors.Count == 0) return;

        var vBounds = _services.Displays.GetVirtualScreenBounds();
        double cw = MonitorCanvas.ActualWidth > 0 ? MonitorCanvas.ActualWidth : 880;
        double ch = 240;
        double scale = Math.Min((cw - 64) / Math.Max(1, vBounds.Width), (ch - 48) / Math.Max(1, vBounds.Height));
        double offsetX = (cw - vBounds.Width * scale) / 2.0;
        double offsetY = (ch - vBounds.Height * scale) / 2.0;

        foreach (var m in monitors)
        {
            var active = _services.Engine.GetWallpaperOnMonitor(m.DeviceId);
            double bw = Math.Max(120, m.Bounds.Width * scale - 8);
            double bh = Math.Max(72, m.Bounds.Height * scale - 8);
            double inset = m.IsPrimary ? 2 : 1.5;

            // Realistic bezel-framed display with razor-smooth rounded clipping
            var screenGrid = new Grid
            {
                Background = new SolidColorBrush(Color.FromRgb(12, 16, 28)),
                Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(1, bw - inset * 2), Math.Max(1, bh - inset * 2)), 8, 8)
            };
            var screenPreview = AliveWall.App.Helpers.PreviewImageLoader.LoadStaticFrame(active, 640);
            if (screenPreview is not null)
            {
                var img = new System.Windows.Controls.Image { Source = screenPreview, Stretch = Stretch.UniformToFill, Opacity = 0.9 };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                screenGrid.Children.Add(img);
            }
            screenGrid.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(95, 6, 10, 18))
            });
            screenGrid.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new System.Windows.Controls.TextBlock
                    {
                        Text = m.Index.ToString(),
                        FontFamily = (FontFamily)FindResource("FluentDisplayFont"),
                        FontSize = 30,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    new System.Windows.Controls.TextBlock
                    {
                        Text = active?.Title ?? "Empty",
                        FontSize = 11.5,
                        FontWeight = FontWeights.Medium,
                        Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = Math.Max(60, bw - 24)
                    }
                }
            });

            var box = new Border
            {
                Width = bw,
                Height = bh,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(inset),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = $"Click to pick a wallpaper for {m.FriendlyName}",
                Child = screenGrid
            };
            if (m.IsPrimary)
                box.SetResourceReference(Border.BackgroundProperty, "SystemAccentColorSecondaryBrush");
            else
                box.Background = new SolidColorBrush(Color.FromArgb(130, 148, 163, 184));
            box.MouseLeftButtonUp += (_, _) => _mainWindow.Navigate("library");
            Canvas.SetLeft(box, offsetX + (m.Bounds.Left - vBounds.Left) * scale);
            Canvas.SetTop(box, offsetY + (m.Bounds.Top - vBounds.Top) * scale);
            MonitorCanvas.Children.Add(box);

            // Windows 11 CardControl row per monitor
            var card = new Wpf.Ui.Controls.CardControl
            {
                Margin = new Thickness(0, 0, 0, 6),
                Icon = new SymbolIcon { Symbol = SymbolRegular.Desktop24 },
                Header = new StackPanel
                {
                    Children =
                    {
                        new System.Windows.Controls.TextBlock
                        {
                            Text = $"{m.DisplayTitle} • {m.ResolutionLabel} ({(int)(m.DpiScale * 100)}% DPI)",
                            Style = (Style)FindResource("CardTitleStyle")
                        },
                        new System.Windows.Controls.TextBlock
                        {
                            Text = active is not null ? $"Active: {active.Title} ({active.Type.ToDisplayLabel()})" : "No wallpaper active",
                            Style = (Style)FindResource("CardSubtitleStyle")
                        }
                    }
                }
            };

            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            if (active is not null && (active.HasProperties || active.IsVideo))
            {
                var capturedActive = active;
                var customizeBtn = new Wpf.Ui.Controls.Button { Content = "Customize", Appearance = ControlAppearance.Secondary, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 6, 0) };
                customizeBtn.Click += (_, _) => _mainWindow.OpenCustomizeWindow(capturedActive);
                btns.Children.Add(customizeBtn);
            }

            var chooseBtn = new Wpf.Ui.Controls.Button { Content = "Choose Wallpaper", CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 6, 0) };
            chooseBtn.Click += (_, _) => _mainWindow.Navigate("library");
            btns.Children.Add(chooseBtn);

            if (active is not null)
            {
                var devId = m.DeviceId;
                var clearBtn = new Wpf.Ui.Controls.Button { Content = "Clear", Appearance = ControlAppearance.Transparent, CornerRadius = new CornerRadius(6) };
                clearBtn.Click += async (_, _) =>
                {
                    await _services.Engine.CloseWallpaperOnMonitorAsync(devId);
                    _mainWindow.ShowToast("Display cleared", $"Stopped wallpaper on {m.FriendlyName}.");
                };
                btns.Children.Add(clearBtn);
            }

            card.Content = btns;
            MonitorsList.Children.Add(card);
        }
    }

    private async void Arrangement_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Wpf.Ui.Controls.Button btn || btn.Tag is not string tag) return;
        if (Enum.TryParse<WallpaperArrangement>(tag, out var mode))
        {
            await _services.Engine.SetArrangementAsync(mode);
            var label = mode switch
            {
                WallpaperArrangement.Span => "Span Across All",
                WallpaperArrangement.Duplicate => "Duplicate on All Displays",
                _ => "Per Monitor"
            };
            _mainWindow.ShowToast("Layout updated", $"Arrangement switched to {label}.");
        }
    }

    private async void Identify_Click(object sender, RoutedEventArgs e) =>
        await MonitorIdentifyWindow.ShowAllAsync(_services.Displays.GetMonitors());

    private async void CloseAll_Click(object sender, RoutedEventArgs e)
    {
        await _services.Engine.CloseAllWallpapersAsync(clearSettings: true);
        _mainWindow.ShowToast("Cleared", "All wallpapers stopped and your original desktop wallpaper was restored.");
    }
}
