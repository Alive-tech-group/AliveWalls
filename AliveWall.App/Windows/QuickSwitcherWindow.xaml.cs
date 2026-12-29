using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AliveWall.App.Helpers;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using Wpf.Ui.Controls;

namespace AliveWall.App.Windows;

public partial class QuickSwitcherWindow : FluentWindow
{
    private readonly AppServices _services;
    private readonly Action<WallpaperItem>? _onApplied;
    private readonly List<WallpaperItem> _filtered = [];
    private bool _closing;

    public QuickSwitcherWindow(AppServices services, Action<WallpaperItem>? onApplied = null)
    {
        InitializeComponent();
        _services = services;
        _onApplied = onApplied;

        WindowBackdropType = _services.Settings.Current.Backdrop switch
        {
            AppBackdropMode.Mica => WindowBackdropType.Mica,
            AppBackdropMode.Acrylic => WindowBackdropType.Acrylic,
            _ => WindowBackdropType.Tabbed
        };

        if (App.CurrentLogoImage is { } logo)
            Icon = logo;

        Loaded += (_, _) =>
        {
            RefreshResults();
            Activate();
            QueryBox.Focus();
        };
    }

    public void FocusQuery()
    {
        Activate();
        QueryBox.Focus();
        QueryBox.SelectAll();
    }

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        PlaceholderHint.Visibility = string.IsNullOrEmpty(QueryBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        RefreshResults();
    }

    private void RefreshResults()
    {
        _filtered.Clear();
        ResultsList.Items.Clear();

        string q = QueryBox.Text?.Trim() ?? "";
        bool filterFavOnly = q.Equals("fav", StringComparison.OrdinalIgnoreCase) ||
                             q.Equals("favorites", StringComparison.OrdinalIgnoreCase);

        var activeId = _services.Engine.GetPrimaryActiveWallpaper()?.Id;

        var queryItems = _services.Library.Items
            .Where(item =>
            {
                if (filterFavOnly)
                    return _services.Library.IsFavorite(item.Id);
                if (string.IsNullOrEmpty(q))
                    return true;
                return item.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                       item.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                       item.TypeBadge.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                       item.Description.Contains(q, StringComparison.OrdinalIgnoreCase);
            })
            .OrderByDescending(w => string.Equals(w.Id, activeId, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(w => _services.Library.IsFavorite(w.Id))
            .ThenBy(w => w.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var item in queryItems)
        {
            _filtered.Add(item);
            ResultsList.Items.Add(BuildRow(item, string.Equals(item.Id, activeId, StringComparison.OrdinalIgnoreCase)));
        }

        CountLabel.Text = $"{_filtered.Count} wallpaper{(_filtered.Count == 1 ? "" : "s")}";
        EmptyText.Visibility = _filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_filtered.Count > 0)
            ResultsList.SelectedIndex = 0;
    }

    private ListBoxItem BuildRow(WallpaperItem item, bool isActive)
    {
        bool isFav = _services.Library.IsFavorite(item.Id);

        var grid = new Grid { Margin = new Thickness(4, 3, 6, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var thumbBorder = new Border
        {
            Width = 64,
            Height = 36,
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromRgb(16, 20, 34)),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var bmp = PreviewImageLoader.LoadStaticFrame(item, 180);
        if (bmp is not null)
        {
            var img = new System.Windows.Controls.Image
            {
                Source = bmp,
                Stretch = Stretch.UniformToFill
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            thumbBorder.Child = img;
        }
        grid.Children.Add(thumbBorder);

        var textStack = new StackPanel
        {
            Margin = new Thickness(10, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(textStack, 1);

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = item.Title,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextFillColorPrimaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 340
        });
        if (isFav)
        {
            titleRow.Children.Add(new SymbolIcon
            {
                Symbol = SymbolRegular.Heart16,
                Filled = true,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(251, 113, 133)),
                Margin = new Thickness(7, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        textStack.Children.Add(titleRow);

        textStack.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = $"{item.Category} • {item.Type.ToDisplayLabel()}",
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        grid.Children.Add(textStack);

        var badgeStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(badgeStack, 2);

        if (isActive)
        {
            var activePill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = "ACTIVE",
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White
                }
            };
            activePill.SetResourceReference(Border.BackgroundProperty, "SystemAccentColorSecondaryBrush");
            badgeStack.Children.Add(activePill);
        }
        else
        {
            badgeStack.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                Background = (Brush)FindResource("ControlFillColorSecondaryBrush"),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = item.TypeBadge,
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextFillColorSecondaryBrush")
                }
            });
        }
        grid.Children.Add(badgeStack);

        return new ListBoxItem
        {
            Content = grid,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(4, 2, 4, 2),
            Cursor = Cursors.Hand,
            Tag = item
        };
    }

    private async Task ApplySelectedAsync()
    {
        int idx = ResultsList.SelectedIndex;
        if (idx < 0 || idx >= _filtered.Count) return;

        var chosen = _filtered[idx];
        CloseSafely();
        await _services.Engine.ApplyWallpaperAsync(chosen, null);
        _onApplied?.Invoke(chosen);
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseSafely();
            return;
        }

        if (e.Key == Key.Down)
        {
            e.Handled = true;
            if (_filtered.Count > 0)
            {
                ResultsList.SelectedIndex = (ResultsList.SelectedIndex + 1) % _filtered.Count;
                ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            }
            return;
        }

        if (e.Key == Key.Up)
        {
            e.Handled = true;
            if (_filtered.Count > 0)
            {
                ResultsList.SelectedIndex = (ResultsList.SelectedIndex - 1 + _filtered.Count) % _filtered.Count;
                ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            }
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ApplySelectedAsync();
            return;
        }

        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            int idx = ResultsList.SelectedIndex;
            if (idx >= 0 && idx < _filtered.Count)
            {
                var target = _filtered[idx];
                _services.Library.ToggleFavorite(target.Id);
                RefreshResults();
                int newIdx = _filtered.FindIndex(w => string.Equals(w.Id, target.Id, StringComparison.OrdinalIgnoreCase));
                if (newIdx >= 0) ResultsList.SelectedIndex = newIdx;
            }
        }
    }

    private async void ResultsList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ResultsList.SelectedIndex >= 0)
            await ApplySelectedAsync();
    }

    private void Window_Deactivated(object? sender, EventArgs e) => CloseSafely();

    public void CloseSafely()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); } catch { }
    }
}