using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AliveWall.App.Helpers;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace AliveWall.App.Views;

public partial class LibraryPage : UserControl
{
    private readonly AppServices _services;
    private readonly MainWindow _mainWindow;
    private string _activeCategory = "all"; // "all", "favorites", or category name
    private bool _initialized;
    private bool _isSelectionMode;
    private readonly HashSet<string> _selectedIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WallpaperItem> _lastVisibleItems = [];
    private DispatcherTimer? _hoverTimer;
    private readonly List<Wpf.Ui.Controls.Button> _categoryButtons = [];
    private readonly Dictionary<string, (Border Card, Grid Root, Border ActiveBadge, Border FavBadge, Border FavBtn, bool IsActive, Border SelectBadge, SymbolIcon SelectCheckIcon)> _cardRefs = new(StringComparer.OrdinalIgnoreCase);

    public LibraryPage(AppServices services, MainWindow mainWindow)
    {
        InitializeComponent();
        _services = services;
        _mainWindow = mainWindow;
        _services.Library.LibraryChanged += OnLibraryChanged;
        _services.Engine.StateChanged += OnEngineStateChanged;
        _services.PreviewCapture.PreviewReady += OnPreviewReady;
        _services.PreviewCapture.CaptureStateChanged += OnCaptureStateChanged;
        Unloaded += (_, _) =>
        {
            StopHoverPreview();
            _services.Library.LibraryChanged -= OnLibraryChanged;
            _services.Engine.StateChanged -= OnEngineStateChanged;
            _services.PreviewCapture.PreviewReady -= OnPreviewReady;
            _services.PreviewCapture.CaptureStateChanged -= OnCaptureStateChanged;
        };
        Loaded += (_, _) =>
        {
            MotionHelper.StartPulseAnimation(HeroDot, 0.35, 1.0, 1150);
            UpdateHeroClip();
            UpdateCategoryScrollVisuals();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _isSelectionMode)
            {
                SetSelectionMode(false);
                e.Handled = true;
            }
        };

        RebuildCategoryPills();
        _initialized = true;
        UpdateHero();
        RenderCards(animate: true);
    }

    private void HeroBanner_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateHeroClip();

    private void UpdateHeroClip()
    {
        if (HeroInnerGrid.ActualWidth > 0 && HeroInnerGrid.ActualHeight > 0)
            HeroInnerGrid.Clip = new RectangleGeometry(new Rect(0, 0, HeroInnerGrid.ActualWidth, HeroInnerGrid.ActualHeight), 9, 9);
    }

    private void RebuildCategoryPills()
    {
        CategoryPillsPanel.Children.Clear();
        _categoryButtons.Clear();

        AddCategoryPill("all", "All");
        AddCategoryPill("favorites", "Favorites", isFavorites: true);

        foreach (var cat in _services.Library.GetAllCategories())
            AddCategoryPill(cat, cat);

        // If previously selected custom category was removed, fall back to "all"
        if (!_categoryButtons.Any(b => string.Equals(b.Tag as string, _activeCategory, StringComparison.OrdinalIgnoreCase)))
            _activeCategory = "all";

        UpdateCategoryPillAppearances();
        Dispatcher.InvokeAsync(UpdateCategoryScrollVisuals, DispatcherPriority.Loaded);
    }

    private void CategoryScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e) =>
        UpdateCategoryScrollVisuals();

    private void CategoryScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateCategoryScrollVisuals();

    private void CatScrollLeft_Click(object sender, RoutedEventArgs e) =>
        SmoothScrollHelper.ScrollHorizontalBy(CategoryScrollViewer, -220);

    private void CatScrollRight_Click(object sender, RoutedEventArgs e) =>
        SmoothScrollHelper.ScrollHorizontalBy(CategoryScrollViewer, 220);

    private void UpdateCategoryScrollVisuals()
    {
        if (CategoryScrollViewer is null) return;

        double max = CategoryScrollViewer.ScrollableWidth;
        double offset = CategoryScrollViewer.HorizontalOffset;
        bool canLeft = max > 2 && offset > 2;
        bool canRight = max > 2 && offset < max - 2;

        CatScrollLeftBtn.Visibility = canLeft ? Visibility.Visible : Visibility.Collapsed;
        CatScrollRightBtn.Visibility = canRight ? Visibility.Visible : Visibility.Collapsed;

        // Smooth edge opacity fade only on sides with overflow so pills dissolve cleanly
        if (!canLeft && !canRight)
        {
            CategoryScrollViewer.OpacityMask = null;
            return;
        }

        double vw = Math.Max(120, CategoryScrollViewer.ViewportWidth);
        double fadeFrac = Math.Clamp(36.0 / vw, 0.04, 0.14);

        var stops = new GradientStopCollection();
        if (canLeft)
        {
            stops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.0));
            stops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), fadeFrac));
        }
        else
        {
            stops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.0));
        }

        if (canRight)
        {
            stops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 1.0 - fadeFrac));
            stops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1.0));
        }
        else
        {
            stops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 1.0));
        }

        var mask = new LinearGradientBrush(stops, new Point(0, 0.5), new Point(1, 0.5));
        mask.Freeze();
        CategoryScrollViewer.OpacityMask = mask;
    }

    private void AddCategoryPill(string tag, string label, bool isFavorites = false)
    {
        var btn = new Wpf.Ui.Controls.Button
        {
            Tag = tag,
            BorderThickness = new Thickness(0),
            BorderBrush = Brushes.Transparent,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(isFavorites ? 11 : 12, 5.5, 12, 5.5),
            Margin = new Thickness(0, 0, 2, 0),
            Appearance = ControlAppearance.Transparent
        };

        if (isFavorites)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new SymbolIcon
            {
                Symbol = SymbolRegular.Heart16,
                FontSize = 13,
                Filled = true,
                Foreground = new SolidColorBrush(Color.FromRgb(251, 113, 133)),
                Margin = new Thickness(0, 0, 5, 0)
            });
            sp.Children.Add(new System.Windows.Controls.TextBlock { Text = label, FontSize = 12.5 });
            btn.Content = sp;
        }
        else
        {
            btn.Content = new System.Windows.Controls.TextBlock { Text = label, FontSize = 12.5 };
        }

        btn.Click += CategoryPill_Click;
        _categoryButtons.Add(btn);
        CategoryPillsPanel.Children.Add(btn);
    }

    private void UpdateCategoryPillAppearances()
    {
        foreach (var btn in _categoryButtons)
        {
            bool active = string.Equals(btn.Tag as string, _activeCategory, StringComparison.OrdinalIgnoreCase);
            btn.Appearance = active ? ControlAppearance.Secondary : ControlAppearance.Transparent;
        }
    }

    private void CategoryPill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Wpf.Ui.Controls.Button btn || btn.Tag is not string tag) return;
        _activeCategory = tag;
        UpdateCategoryPillAppearances();
        EnsureCategoryPillInView(btn);
        RenderCards(animate: true);
    }

    private void EnsureCategoryPillInView(FrameworkElement pill)
    {
        if (CategoryScrollViewer is null || CategoryScrollViewer.ScrollableWidth <= 0) return;
        try
        {
            var pt = pill.TranslatePoint(new Point(0, 0), CategoryPillsPanel);
            double pillLeft = pt.X;
            double pillRight = pillLeft + pill.ActualWidth;
            double viewLeft = CategoryScrollViewer.HorizontalOffset;
            double viewRight = viewLeft + CategoryScrollViewer.ViewportWidth;
            const double pad = 34;

            if (pillLeft - pad < viewLeft)
                SmoothScrollHelper.ScrollHorizontalTo(CategoryScrollViewer, pillLeft - pad);
            else if (pillRight + pad > viewRight)
                SmoothScrollHelper.ScrollHorizontalTo(CategoryScrollViewer, pillRight + pad - CategoryScrollViewer.ViewportWidth);
        }
        catch { }
    }

    private void TypeFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        RenderCards(animate: true);
    }

    private void SortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        RenderCards(animate: true);
    }

    private void OnLibraryChanged() => Dispatcher.InvokeAsync(() =>
    {
        RebuildCategoryPills();
        UpdateHero();
        RenderCards(animate: false);
    });

    private void OnEngineStateChanged() => Dispatcher.InvokeAsync(() =>
    {
        UpdateHero();
        RefreshCardActiveStates();
    });

    private void RefreshCardActiveStates()
    {
        var activeIds = _services.Engine.ActiveHosts.Values
            .Select(h => h.Wallpaper.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (id, entry) in _cardRefs.ToList())
        {
            bool nowActive = activeIds.Contains(id);
            if (nowActive == entry.IsActive) continue;

            double inset = nowActive ? 2 : 0;
            if (nowActive)
            {
                entry.Card.SetResourceReference(Border.BackgroundProperty, "SystemAccentColorSecondaryBrush");
            }
            else
            {
                entry.Card.ClearValue(Border.BackgroundProperty);
                entry.Card.Background = Brushes.Transparent;
            }
            entry.Card.Padding = new Thickness(inset);
            UpdateCardClip(entry.Root, nowActive);
            entry.ActiveBadge.Visibility = nowActive ? Visibility.Visible : Visibility.Collapsed;
            _cardRefs[id] = (entry.Card, entry.Root, entry.ActiveBadge, entry.FavBadge, entry.FavBtn, nowActive, entry.SelectBadge, entry.SelectCheckIcon);
        }
    }

    private static void UpdateCardClip(Grid root, bool isActive)
    {
        if (root.ActualWidth <= 0 || root.ActualHeight <= 0) return;
        double radius = isActive ? 10 : 12;
        root.Clip = new RectangleGeometry(new Rect(0, 0, root.ActualWidth, root.ActualHeight), radius, radius);
    }

    private void OnPreviewReady(WallpaperItem item) => Dispatcher.InvokeAsync(() =>
    {
        PreviewImageLoader.Invalidate(item.Id);
        UpdateHero();
        RenderCards(animate: false);
    });

    private void OnCaptureStateChanged(string wallpaperId) => Dispatcher.InvokeAsync(() =>
    {
        RenderCards(animate: false);
    });

    private void StopHoverPreview()
    {
        if (_hoverTimer is not null)
        {
            _hoverTimer.Stop();
            _hoverTimer = null;
        }
    }

    public void FocusSearchBox()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RenderCards(animate: false);
    private void HeroCustomize_Click(object sender, RoutedEventArgs e) => _mainWindow.NavigateToCustomizeActive();

    private async void ShuffleBtn_Click(object sender, RoutedEventArgs e)
    {
        var pick = await _services.Engine.ShuffleWallpaperAsync();
        if (pick is null)
        {
            _mainWindow.ShowToast("Library is empty", "Add a wallpaper first.", SymbolRegular.Warning24);
            return;
        }
        _mainWindow.ShowToast("Random wallpaper applied", $"\"{pick.Title}\" ({pick.Category}) is now active.");
    }

    private void UpdateHero()
    {
        var active = _services.Engine.GetPrimaryActiveWallpaper() ?? _services.Library.Items.FirstOrDefault();
        bool hasActive = _services.Engine.ActiveHosts.Count > 0;
        bool paused = _services.Engine.IsPaused;
        bool focusMode = _services.Engine.IsFocusModeActive;

        bool canCustomize = active is not null && active.Type != WallpaperType.Application;
        HeroCustomizeBtn.IsEnabled = canCustomize;
        HeroCustomizeBtn.ToolTip = canCustomize
            ? "Customize active wallpaper"
            : "This wallpaper has no customizable options";

        if (active is null)
        {
            HeroTitle.Text = "No wallpaper active";
            HeroSubtitle.Text = "Import a video, photo, HTML page, or pick one below";
            HeroEyebrow.Text = "READY";
            HeroDot.Fill = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            HeroThumbImage.Source = null;
            HeroBgImage.Source = null;
            return;
        }

        HeroTitle.Text = active.Title;
        var modeLabel = _services.Settings.Current.Arrangement switch
        {
            WallpaperArrangement.Span => "Spanned Across Displays",
            WallpaperArrangement.Duplicate => "Duplicated on All Displays",
            _ => $"{_services.Engine.ActiveHosts.Count} Active Display{(_services.Engine.ActiveHosts.Count == 1 ? "" : "s")}"
        };
        HeroSubtitle.Text = $"{active.Category} • {active.Type.ToDisplayLabel()} • {modeLabel}";

        if (!hasActive)
        {
            HeroEyebrow.Text = "FEATURED";
            HeroEyebrow.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
            HeroDot.Fill = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        }
        else if (focusMode)
        {
            HeroEyebrow.Text = "FOCUS / ZEN MODE ACTIVE";
            HeroEyebrow.Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252));
            HeroDot.Fill = new SolidColorBrush(Color.FromRgb(192, 132, 252));
        }
        else if (paused)
        {
            HeroEyebrow.Text = "PAUSED ON DESKTOP";
            HeroEyebrow.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
            HeroDot.Fill = new SolidColorBrush(Color.FromRgb(251, 191, 36));
        }
        else
        {
            HeroEyebrow.Text = "NOW ON DESKTOP";
            HeroEyebrow.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            HeroDot.Fill = new SolidColorBrush(Color.FromRgb(52, 211, 36 + 117));
        }

        var bmp = PreviewImageLoader.LoadStaticFrame(active, 640);
        HeroThumbImage.Source = bmp;
        HeroBgImage.Source = bmp;
    }

    private void RenderCards(bool animate)
    {
        StopHoverPreview();
        CardsPanel.Children.Clear();
        CardsPanel.ResetTracking();
        EmptyStateHost.Content = null;
        EmptyStateHost.Visibility = Visibility.Collapsed;
        _cardRefs.Clear();
        var query = SearchBox.Text?.Trim() ?? "";
        int typeFilterIdx = TypeFilterCombo?.SelectedIndex ?? 0;
        int sortIdx = SortCombo?.SelectedIndex ?? 0;

        var filtered = _services.Library.Items.Where(item =>
        {
            if (!string.IsNullOrEmpty(query) &&
                !item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !item.Description.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !item.Category.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !item.Author.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !item.TypeBadge.Contains(query, StringComparison.OrdinalIgnoreCase))
                return false;

            bool catMatch = _activeCategory switch
            {
                "all" => true,
                "favorites" => _services.Library.IsFavorite(item.Id),
                _ => string.Equals(item.Category, _activeCategory, StringComparison.OrdinalIgnoreCase)
            };
            if (!catMatch) return false;

            return typeFilterIdx switch
            {
                1 => item.Type == WallpaperType.Web,
                2 => item.Type is WallpaperType.Video or WallpaperType.VideoStream or WallpaperType.Gif,
                3 => item.Type is WallpaperType.Image or WallpaperType.DepthPhoto,
                4 => item.Type is WallpaperType.Application or WallpaperType.WebUrl,
                _ => true
            };
        });

        List<WallpaperItem> items = sortIdx switch
        {
            1 => filtered.OrderBy(w => w.Category, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(w => w.Title, StringComparer.OrdinalIgnoreCase)
                         .ToList(),
            2 => filtered.OrderByDescending(w => _services.Library.IsFavorite(w.Id))
                         .ThenBy(w => w.Title, StringComparer.OrdinalIgnoreCase)
                         .ToList(),
            3 => filtered.OrderByDescending(w => !w.IsBuiltIn)
                         .ThenByDescending(w => w.CreatedAt)
                         .ThenBy(w => w.Title, StringComparer.OrdinalIgnoreCase)
                         .ToList(),
            _ => filtered.OrderBy(w => w.Title, StringComparer.OrdinalIgnoreCase).ToList()
        };

        string catSuffix = _activeCategory switch
        {
            "all" => $"{_services.Library.GetAllCategories().Count} collections",
            "favorites" => "Favorites",
            _ => _activeCategory
        };
        SubtitleText.Text = $"{items.Count} wallpaper{(items.Count == 1 ? "" : "s")} • {catSuffix} • Hover for animated preview, click to apply";

        _lastVisibleItems.Clear();
        _lastVisibleItems.AddRange(items);

        for (int i = 0; i < items.Count; i++)
        {
            var card = BuildCard(items[i]);
            CardsPanel.Children.Add(card);
            if (animate) MotionHelper.AnimateCardStagger(card, i);
        }
        UpdateSelectionBar();

        if (items.Count == 0)
        {
            bool libEmpty = _services.Library.Items.Count == 0;
            bool favEmpty = !libEmpty && _activeCategory == "favorites" && string.IsNullOrEmpty(query) && typeFilterIdx == 0;
            var actionBtn = new Wpf.Ui.Controls.Button
            {
                Appearance = ControlAppearance.Primary,
                Foreground = Brushes.White,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(16, 8, 16, 8),
                Margin = new Thickness(0, 14, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Content = libEmpty ? "Add Wallpaper" : (favEmpty ? "Browse All Wallpapers" : "Reset Search & Filters")
            };
            actionBtn.Click += (_, _) =>
            {
                if (libEmpty)
                    _mainWindow.Navigate("add");
                else
                {
                    SearchBox.Text = "";
                    _activeCategory = "all";
                    if (TypeFilterCombo is not null) TypeFilterCombo.SelectedIndex = 0;
                    UpdateCategoryPillAppearances();
                    RenderCards(animate: true);
                }
            };

            EmptyStateHost.Content = new Border
            {
                MinWidth = 420,
                Margin = new Thickness(0, 24, 0, 12),
                Padding = new Thickness(32, 28, 32, 28),
                CornerRadius = new CornerRadius(10),
                Background = (Brush)FindResource("CardBackgroundFillColorDefaultBrush"),
                BorderBrush = (Brush)FindResource("CardStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new SymbolIcon
                        {
                            Symbol = favEmpty ? SymbolRegular.Heart24 : SymbolRegular.Search24,
                            FontSize = 30,
                            Foreground = favEmpty
                                ? new SolidColorBrush(Color.FromRgb(251, 113, 133))
                                : (Brush)FindResource("TextFillColorSecondaryBrush"),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Margin = new Thickness(0, 0, 0, 10)
                        },
                        new System.Windows.Controls.TextBlock
                        {
                            Text = libEmpty ? "Your library is empty" : (favEmpty ? "No favorite wallpapers yet" : "No wallpapers match your filters"),
                            FontSize = 15,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = (Brush)FindResource("TextFillColorPrimaryBrush"),
                            HorizontalAlignment = HorizontalAlignment.Center
                        },
                        new System.Windows.Controls.TextBlock
                        {
                            Text = libEmpty
                                ? "Drop files anywhere or click below to import your first wallpaper."
                                : (favEmpty ? "Click the heart button on any wallpaper card to save it here." : "Try a different category, format, or keyword."),
                            FontSize = 12.5,
                            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Margin = new Thickness(0, 4, 0, 0)
                        },
                        actionBtn
                    }
                }
            };
            EmptyStateHost.Visibility = Visibility.Visible;
        }
    }

    private FrameworkElement BuildCard(WallpaperItem item)
    {
        bool isActive = _services.Engine.ActiveHosts.Values.Any(h =>
            string.Equals(h.Wallpaper.Id, item.Id, StringComparison.OrdinalIgnoreCase));
        bool isCapturing = _services.PreviewCapture.IsCapturing(item.Id);

        var normalThick = new Thickness(isActive ? 2 : 1);
        var hoverThick = new Thickness(isActive ? 2 : 1.5);
        double inset = isActive ? 2 : 0;

        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(inset),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        if (isActive)
            card.SetResourceReference(Border.BackgroundProperty, "SystemAccentColorSecondaryBrush");
        else
            card.Background = Brushes.Transparent;

        var root = new Grid
        {
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromRgb(13, 17, 30))
        };
        var itemId = item.Id;
        root.SizeChanged += (_, _) =>
        {
            bool activeNow = _cardRefs.TryGetValue(itemId, out var r) ? r.IsActive : isActive;
            UpdateCardClip(root, activeNow);
        };

        System.Windows.Controls.Image? previewImage = null;
        FrameworkElement? zoomTarget = null;
        var staticBmp = PreviewImageLoader.LoadStaticFrame(item, 640);

        if (staticBmp is not null)
        {
            previewImage = new System.Windows.Controls.Image
            {
                Source = staticBmp,
                Stretch = Stretch.UniformToFill
            };
            RenderOptions.SetBitmapScalingMode(previewImage, BitmapScalingMode.HighQuality);
            root.Children.Add(previewImage);
            zoomTarget = previewImage;
        }
        else
        {
            root.Background = new LinearGradientBrush(Color.FromRgb(18, 22, 36), Color.FromRgb(9, 12, 22), 45);
            var placeholder = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -14, 0, 0),
                Children =
                {
                    new SymbolIcon
                    {
                        Symbol = item.IsVideo ? SymbolRegular.Video24 : SymbolRegular.Image24,
                        FontSize = 32,
                        Foreground = new SolidColorBrush(Color.FromArgb(145, 199, 210, 254)),
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    new System.Windows.Controls.TextBlock
                    {
                        Text = isCapturing ? "Capturing preview..." : "Waiting for preview...",
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromArgb(170, 203, 213, 225)),
                        Margin = new Thickness(0, 6, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            };
            root.Children.Add(placeholder);
            zoomTarget = placeholder;
        }

        // Smooth bottom cinema gradient scrim
        root.Children.Add(new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.25),
                EndPoint = new Point(0, 1),
                GradientStops =
                [
                    new GradientStop(Color.FromArgb(0, 6, 9, 18), 0.0),
                    new GradientStop(Color.FromArgb(135, 6, 9, 18), 0.62),
                    new GradientStop(Color.FromArgb(224, 6, 9, 18), 1.0)
                ]
            }
        });

        // Top-left: Selection checkbox badge (visible in Multi-Select mode) + minimal Format/Category pill
        var topLeftStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(10, 10, 0, 0),
            IsHitTestVisible = false
        };

        bool isSelected = _selectedIds.Contains(item.Id);
        var selectCheckIcon = new SymbolIcon
        {
            Symbol = SymbolRegular.Checkmark16,
            FontSize = 12,
            Foreground = Brushes.White,
            Visibility = isSelected ? Visibility.Visible : Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var selectBadge = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 6, 0),
            BorderThickness = new Thickness(1.5),
            Visibility = _isSelectionMode ? Visibility.Visible : Visibility.Collapsed,
            Child = selectCheckIcon
        };
        ApplySelectBadgeVisual(selectBadge, selectCheckIcon, isSelected);
        topLeftStack.Children.Add(selectBadge);

        topLeftStack.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(178, 10, 14, 26)),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new System.Windows.Controls.TextBlock
            {
                Text = $"{item.TypeBadge} • {item.Category}",
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            }
        });
        root.Children.Add(topLeftStack);

        // Top-right Favorite, Active & Capturing pills
        bool isFav = _services.Library.IsFavorite(item.Id);
        var topRightStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 10, 0),
            IsHitTestVisible = false
        };

        var favBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(185, 16, 18, 30)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 3, 6, 3),
            Margin = new Thickness(0, 0, 6, 0),
            Visibility = isFav ? Visibility.Visible : Visibility.Collapsed,
            Child = new SymbolIcon
            {
                Symbol = SymbolRegular.Heart20,
                FontSize = 12,
                Filled = true,
                Foreground = new SolidColorBrush(Color.FromRgb(251, 113, 133))
            }
        };
        topRightStack.Children.Add(favBadge);

        var activeBadge = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Visibility = isActive ? Visibility.Visible : Visibility.Collapsed,
            Child = new System.Windows.Controls.TextBlock
            {
                Text = "✓ ACTIVE",
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            }
        };
        activeBadge.SetResourceReference(Border.BackgroundProperty, "SystemAccentColorSecondaryBrush");
        topRightStack.Children.Add(activeBadge);

        if (!isActive && isCapturing)
        {
            topRightStack.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(180, 18, 24, 42)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 2.5, 8, 2.5),
                Margin = new Thickness(6, 0, 0, 0),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = "CAPTURING...",
                    FontSize = 8.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(199, 210, 254))
                }
            });
        }
        root.Children.Add(topRightStack);

        // Bottom overlay
        var bottomDock = new DockPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(13, 0, 10, 11)
        };

        var hoverActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(8, 0, 0, 0)
        };
        DockPanel.SetDock(hoverActions, Dock.Right);

        Border favPill = null!;
        favPill = CreateOverlayIconButton(
            SymbolRegular.Heart20,
            isFav ? "Remove from Favorites" : "Add to Favorites",
            () => ToggleCardFavorite(item, favBadge, favPill),
            isFav ? Color.FromRgb(251, 113, 133) : Colors.White,
            filled: isFav);
        favPill.Margin = new Thickness(0, 0, 6, 0);
        hoverActions.Children.Add(favPill);

        if (item.Type != WallpaperType.Application && item.Type != WallpaperType.WebUrl)
        {
            Border? sharePill = null;
            sharePill = CreateOverlayIconButton(SymbolRegular.Share20, "Share or Publish to Discover", () =>
            {
                var shareMenu = new ContextMenu();
                var pubMi = new System.Windows.Controls.MenuItem { Header = "Publish to Discover..." };
                pubMi.Click += (_, _) => _mainWindow.Navigate("discover", item);
                shareMenu.Items.Add(pubMi);

                var expMi = new System.Windows.Controls.MenuItem { Header = "Export / Share as .zip..." };
                expMi.Click += (_, _) => ExportWallpaperZip(item);
                shareMenu.Items.Add(expMi);

                if (sharePill is not null)
                {
                    shareMenu.PlacementTarget = sharePill;
                    shareMenu.IsOpen = true;
                }
            });
            sharePill.Margin = new Thickness(0, 0, 6, 0);
            hoverActions.Children.Add(sharePill);
        }

        if (item.HasProperties || item.IsVideo)
        {
            var custPill = CreateOverlayIconButton(SymbolRegular.Options20, "Customize", () => _mainWindow.Navigate("customize", item));
            custPill.Margin = new Thickness(0, 0, 6, 0);
            hoverActions.Children.Add(custPill);
        }

        Border? morePill = null;
        morePill = CreateOverlayIconButton(SymbolRegular.MoreVertical20, "More options", () =>
        {
            if (card.ContextMenu is not null && morePill is not null)
            {
                card.ContextMenu.PlacementTarget = morePill;
                card.ContextMenu.IsOpen = true;
            }
        });
        hoverActions.Children.Add(morePill);
        bottomDock.Children.Add(hoverActions);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        textStack.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = item.Title,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        textStack.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = string.IsNullOrWhiteSpace(item.Description) ? item.Author : item.Description,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(205, 226, 232, 240)),
            Margin = new Thickness(0, 1, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        bottomDock.Children.Add(textStack);
        root.Children.Add(bottomDock);

        card.Child = root;
        card.ContextMenu = BuildContextMenu(item);
        _cardRefs[item.Id] = (card, root, activeBadge, favBadge, favPill, isActive, selectBadge, selectCheckIcon);
        if (_isSelectionMode && isSelected)
        {
            card.SetResourceReference(Border.BorderBrushProperty, "SystemAccentColorSecondaryBrush");
            card.BorderThickness = new Thickness(2);
        }

        card.MouseLeftButtonUp += async (_, ev) =>
        {
            if (ev.OriginalSource is DependencyObject dep && IsInsideButton(dep, card))
                return;

            // Ctrl+Click automatically enters Multi-Select mode; clicking in Selection Mode toggles selection
            if (_isSelectionMode || (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (!_isSelectionMode) SetSelectionMode(true);
                ToggleCardSelected(item.Id);
                return;
            }

            await _services.Engine.ApplyWallpaperAsync(item, null);
            _mainWindow.ShowToast("Wallpaper applied", $"\"{item.Title}\" is now active on your desktop.");
        };

        MotionHelper.AttachCardHoverEffects(card, zoomTarget, hoverActions, null, null, normalThick, hoverThick);

        // Play fully composited GIF preview smoothly at native per-frame timing while hovering
        if (previewImage is not null && item.HasAnimatedPreview)
        {
            card.MouseEnter += (_, _) => StartHoverPreview(item, previewImage);
            card.MouseLeave += (_, _) =>
            {
                StopHoverPreview();
                previewImage.Source = staticBmp;
            };
        }

        return card;
    }

    private void StartHoverPreview(WallpaperItem item, System.Windows.Controls.Image target)
    {
        StopHoverPreview();
        var frames = PreviewImageLoader.LoadAllGifFrames(item);
        if (frames is null || frames.Length < 2) return;

        int frameIdx = 0;
        target.Source = frames[0].Image;
        _hoverTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(frames[0].DelayMs)
        };
        _hoverTimer.Tick += (_, _) =>
        {
            frameIdx = (frameIdx + 1) % frames.Length;
            target.Source = frames[frameIdx].Image;
            if (_hoverTimer is not null)
                _hoverTimer.Interval = TimeSpan.FromMilliseconds(frames[frameIdx].DelayMs);
        };
        _hoverTimer.Start();
    }

    private void ToggleCardFavorite(WallpaperItem item, Border favBadge, Border favPill)
    {
        bool isFav = _services.Library.ToggleFavorite(item.Id);
        favBadge.Visibility = isFav ? Visibility.Visible : Visibility.Collapsed;
        favPill.ToolTip = isFav ? "Remove from Favorites" : "Add to Favorites";
        if (favPill.Child is SymbolIcon si)
        {
            si.Filled = isFav;
            si.Foreground = new SolidColorBrush(isFav ? Color.FromRgb(251, 113, 133) : Colors.White);
        }

        _mainWindow.ShowToast(
            isFav ? "Added to Favorites" : "Removed from Favorites",
            $"\"{item.Title}\" {(isFav ? "saved to" : "removed from")} your favorites.",
            SymbolRegular.Heart24);

        if (_activeCategory == "favorites")
            RenderCards(animate: false);
        else if (_cardRefs.TryGetValue(item.Id, out var r))
            r.Card.ContextMenu = BuildContextMenu(item);
    }

    private static Border CreateOverlayIconButton(SymbolRegular symbol, string tooltip, Action onClick, Color? iconColor = null, bool filled = false)
    {
        var normalBg = new SolidColorBrush(Color.FromArgb(195, 15, 20, 34));
        var hoverBg = new SolidColorBrush(Color.FromArgb(235, 38, 48, 72));
        var pill = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(8),
            Background = normalBg,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Tag = "card-action",
            Child = new SymbolIcon
            {
                Symbol = symbol,
                FontSize = 15,
                Filled = filled,
                Foreground = new SolidColorBrush(iconColor ?? Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        pill.MouseEnter += (_, _) => pill.Background = hoverBg;
        pill.MouseLeave += (_, _) => pill.Background = normalBg;
        pill.MouseLeftButtonUp += (_, ev) =>
        {
            ev.Handled = true;
            onClick();
        };
        return pill;
    }

    private static bool IsInsideButton(DependencyObject source, DependencyObject stopAt)
    {
        var cur = source;
        while (cur is not null && cur != stopAt)
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase) return true;
            if (cur is FrameworkElement fe && Equals(fe.Tag, "card-action")) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private ContextMenu BuildContextMenu(WallpaperItem item)
    {
        var menu = new ContextMenu();
        var monitors = _services.Displays.GetMonitors();
        if (monitors.Count > 1)
        {
            foreach (var m in monitors)
            {
                var captured = m;
                var mi = new System.Windows.Controls.MenuItem { Header = $"Apply to {m.DisplayTitle}" };
                mi.Click += async (_, _) =>
                {
                    await _services.Engine.ApplyWallpaperAsync(item, captured.DeviceId);
                    _mainWindow.ShowToast("Applied", $"\"{item.Title}\" set on {captured.FriendlyName}.");
                };
                menu.Items.Add(mi);
            }
        }
        else
        {
            var mi = new System.Windows.Controls.MenuItem { Header = "Set as Wallpaper" };
            mi.Click += async (_, _) =>
            {
                await _services.Engine.ApplyWallpaperAsync(item, null);
                _mainWindow.ShowToast("Wallpaper applied", $"\"{item.Title}\" is now active.");
            };
            menu.Items.Add(mi);
        }

        if (item.HasProperties || item.IsVideo)
        {
            var cust = new System.Windows.Controls.MenuItem { Header = "Customize Properties..." };
            cust.Click += (_, _) => _mainWindow.Navigate("customize", item);
            menu.Items.Add(cust);
        }

        var selectMi = new System.Windows.Controls.MenuItem
        {
            Header = _isSelectionMode && _selectedIds.Contains(item.Id) ? "Deselect" : "Select"
        };
        selectMi.Click += (_, _) =>
        {
            if (!_isSelectionMode)
                SetSelectionMode(true);
            ToggleCardSelected(item.Id);
        };
        menu.Items.Add(selectMi);

        bool isFav = _services.Library.IsFavorite(item.Id);
        var favMi = new System.Windows.Controls.MenuItem { Header = isFav ? "Remove from Favorites" : "Add to Favorites" };
        favMi.Click += (_, _) =>
        {
            if (_cardRefs.TryGetValue(item.Id, out var r))
                ToggleCardFavorite(item, r.FavBadge, r.FavBtn);
        };
        menu.Items.Add(favMi);

        // Set Category Submenu
        var catMenu = new System.Windows.Controls.MenuItem { Header = $"Category ({item.Category})" };
        foreach (var cat in _services.Library.GetAllCategories())
        {
            var targetCat = cat;
            var catMi = new System.Windows.Controls.MenuItem
            {
                Header = targetCat,
                IsCheckable = true,
                IsChecked = string.Equals(item.Category, targetCat, StringComparison.OrdinalIgnoreCase)
            };
            catMi.Click += (_, _) =>
            {
                _services.Library.SetCategory(item, targetCat);
                _mainWindow.ShowToast("Category updated", $"Moved \"{item.Title}\" to {targetCat}.", SymbolRegular.Tag24);
            };
            catMenu.Items.Add(catMi);
        }
        catMenu.Items.Add(new Separator());
        var customCatMi = new System.Windows.Controls.MenuItem { Header = "New Custom Category..." };
        customCatMi.Click += (_, _) => PromptCustomCategory(item);
        catMenu.Items.Add(customCatMi);
        menu.Items.Add(catMenu);

        if (item.Type != WallpaperType.Application)
        {
            var regen = new System.Windows.Controls.MenuItem { Header = "Regenerate Preview" };
            regen.Click += (_, _) =>
            {
                _services.PreviewCapture.EnqueueCapture(item, force: true);
                _mainWindow.ShowToast("Capturing preview", $"Recording high-quality preview for \"{item.Title}\"...");
            };
            menu.Items.Add(regen);
        }

        menu.Items.Add(new Separator());

        var openFolder = new System.Windows.Controls.MenuItem { Header = "Show in File Explorer" };
        openFolder.Click += (_, _) =>
        {
            if (Directory.Exists(item.FolderPath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{item.FolderPath}\"") { UseShellExecute = true });
        };
        menu.Items.Add(openFolder);

        if (item.Type != WallpaperType.Application && item.Type != WallpaperType.WebUrl)
        {
            var shareDiscover = new System.Windows.Controls.MenuItem { Header = "Publish to Discover..." };
            shareDiscover.Click += (_, _) => _mainWindow.Navigate("discover", item);
            menu.Items.Add(shareDiscover);
        }

        var export = new System.Windows.Controls.MenuItem { Header = "Export as .zip Package..." };
        export.Click += (_, _) => ExportWallpaperZip(item);
        menu.Items.Add(export);

        if (!item.IsBuiltIn)
        {
            menu.Items.Add(new Separator());
            var del = new System.Windows.Controls.MenuItem { Header = "Delete Wallpaper" };
            del.Click += async (_, _) =>
            {
                bool ok = FluentDialog.Confirm(
                    _mainWindow,
                    "Delete Wallpaper",
                    $"Remove \"{item.Title}\" from your library?\n\nThis deletes the local wallpaper files from your library folder.",
                    confirmText: "Delete",
                    cancelText: "Cancel",
                    tone: FluentDialogTone.Danger);
                if (ok)
                {
                    foreach (var h in _services.Engine.ActiveHosts.Values.Where(x => x.Wallpaper.Id == item.Id).ToList())
                        await _services.Engine.CloseWallpaperOnMonitorAsync(h.MonitorDeviceId);
                    _services.Library.Delete(item);
                    _mainWindow.ShowToast("Deleted", $"Removed \"{item.Title}\" from library.", SymbolRegular.Delete24);
                }
            };
            menu.Items.Add(del);
        }

        return menu;
    }

    private void ExportWallpaperZip(WallpaperItem item)
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Wallpaper Package (*.zip)|*.zip",
            FileName = $"{item.Title.Replace(' ', '_')}.zip"
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _services.Importer.ExportToZip(item, dlg.FileName);
                _mainWindow.ShowToast("Exported", $"Saved package as {Path.GetFileName(dlg.FileName)}.");
            }
            catch (Exception ex)
            {
                _mainWindow.ShowToast("Export failed", ex.Message, SymbolRegular.ErrorCircle24);
            }
        }
    }

    private void ExitSelectMode_Click(object sender, RoutedEventArgs e) =>
        SetSelectionMode(false);

    private void SetSelectionMode(bool enabled)
    {
        _isSelectionMode = enabled;
        if (!enabled) _selectedIds.Clear();

        foreach (var (id, r) in _cardRefs)
        {
            bool sel = enabled && _selectedIds.Contains(id);
            r.SelectBadge.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            ApplySelectBadgeVisual(r.SelectBadge, r.SelectCheckIcon, sel);
            ApplyCardBorderVisual(r.Card, r.IsActive, sel);
        }

        UpdateSelectionBar();
    }

    private void ToggleCardSelected(string wallpaperId)
    {
        if (!_selectedIds.Add(wallpaperId))
            _selectedIds.Remove(wallpaperId);

        if (_cardRefs.TryGetValue(wallpaperId, out var r))
        {
            bool sel = _selectedIds.Contains(wallpaperId);
            ApplySelectBadgeVisual(r.SelectBadge, r.SelectCheckIcon, sel);
            ApplyCardBorderVisual(r.Card, r.IsActive, sel);
        }

        UpdateSelectionBar();
    }

    private void ApplySelectBadgeVisual(Border badge, SymbolIcon checkIcon, bool selected)
    {
        if (selected)
        {
            badge.SetResourceReference(Border.BackgroundProperty, "SystemAccentColorSecondaryBrush");
            badge.SetResourceReference(Border.BorderBrushProperty, "SystemAccentColorSecondaryBrush");
            checkIcon.Visibility = Visibility.Visible;
        }
        else
        {
            badge.Background = new SolidColorBrush(Color.FromArgb(170, 12, 16, 28));
            badge.BorderBrush = new SolidColorBrush(Color.FromArgb(180, 226, 232, 240));
            checkIcon.Visibility = Visibility.Collapsed;
        }
    }

    private void ApplyCardBorderVisual(Border card, bool isActive, bool isSelected)
    {
        if (isSelected || isActive)
        {
            card.SetResourceReference(Border.BorderBrushProperty, "SystemAccentColorSecondaryBrush");
            card.BorderThickness = new Thickness(isSelected ? 2 : 1.5);
        }
        else
        {
            card.BorderBrush = Brushes.Transparent;
            card.BorderThickness = new Thickness(0);
        }
    }

    private void UpdateSelectionBar()
    {
        if (SelectionBar is null) return;
        SelectionBar.Visibility = _isSelectionMode ? Visibility.Visible : Visibility.Collapsed;
        int count = _selectedIds.Count;
        SelectionCountText.Text = $"{count} selected";
        BatchPublishBtn.IsEnabled = count > 0;
        BatchPublishBtnText.Text = count > 0 ? $"Publish to Discover ({count})" : "Publish to Discover";
    }

    private void SelectAllVisible_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _lastVisibleItems)
            _selectedIds.Add(item.Id);

        foreach (var (id, r) in _cardRefs)
        {
            bool sel = _selectedIds.Contains(id);
            ApplySelectBadgeVisual(r.SelectBadge, r.SelectCheckIcon, sel);
            ApplyCardBorderVisual(r.Card, r.IsActive, sel);
        }
        UpdateSelectionBar();
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e)
    {
        _selectedIds.Clear();
        foreach (var (_, r) in _cardRefs)
        {
            ApplySelectBadgeVisual(r.SelectBadge, r.SelectCheckIcon, false);
            ApplyCardBorderVisual(r.Card, r.IsActive, false);
        }
        UpdateSelectionBar();
    }

    private List<WallpaperItem> GetSelectedWallpaperItems() =>
        _services.Library.Items.Where(w => _selectedIds.Contains(w.Id)).ToList();

    private void BatchPublishSelected_Click(object sender, RoutedEventArgs e)
    {
        var items = GetSelectedWallpaperItems()
            .Where(w => w.Type != WallpaperType.Application && w.Type != WallpaperType.WebUrl)
            .ToList();
        if (items.Count == 0)
        {
            _mainWindow.ShowToast("Nothing shareable selected", "Select at least one web, video, GIF, or photo wallpaper.", SymbolRegular.Warning24);
            return;
        }
        SetSelectionMode(false);
        _mainWindow.OpenDiscoverBatchUpload(items);
    }

    private void BatchCategorySelected_Click(object sender, RoutedEventArgs e)
    {
        var items = GetSelectedWallpaperItems();
        if (items.Count == 0) return;

        var win = new FluentWindow
        {
            Title = $"Move {items.Count} Wallpapers to Category",
            Width = 390,
            Height = 200,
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

        var combo = new ComboBox { IsEditable = true, Margin = new Thickness(0, 10, 0, 14) };
        foreach (var c in _services.Library.GetAllCategories()) combo.Items.Add(c);
        combo.SelectedIndex = 0;

        var okBtn = new Wpf.Ui.Controls.Button { Appearance = ControlAppearance.Primary, Foreground = Brushes.White, Content = "Apply", Padding = new Thickness(16, 6, 16, 6), CornerRadius = new CornerRadius(6) };
        var cancelBtn = new Wpf.Ui.Controls.Button { Appearance = ControlAppearance.Secondary, Content = "Cancel", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(6) };

        okBtn.Click += (_, _) =>
        {
            var cat = combo.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(cat))
            {
                foreach (var it in items)
                    _services.Library.SetCategory(it, cat);
                _mainWindow.ShowToast("Category updated", $"Moved {items.Count} wallpaper(s) to {cat}.", SymbolRegular.Tag24);
                SetSelectionMode(false);
                win.Close();
            }
        };
        cancelBtn.Click += (_, _) => win.Close();

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(okBtn);

        var body = new StackPanel { Margin = new Thickness(20, 38, 20, 16) };
        body.Children.Add(new System.Windows.Controls.TextBlock { Text = $"Choose collection for {items.Count} selected wallpapers:", FontSize = 13, FontWeight = FontWeights.SemiBold });
        body.Children.Add(combo);
        body.Children.Add(btnRow);
        win.Content = body;
        win.ShowDialog();
    }

    private async void BatchDeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        var deletable = GetSelectedWallpaperItems().Where(w => !w.IsBuiltIn).ToList();
        if (deletable.Count == 0)
        {
            _mainWindow.ShowToast("Protected built-ins", "Built-in wallpapers cannot be deleted; select imported wallpapers to delete.", SymbolRegular.Info24);
            return;
        }

        bool confirmed = FluentDialog.Confirm(
            _mainWindow,
            "Delete Selected Wallpapers",
            $"Delete {deletable.Count} imported wallpaper{(deletable.Count == 1 ? "" : "s")} from your library?\n\nBuilt-in wallpapers are preserved automatically.",
            confirmText: $"Delete ({deletable.Count})",
            cancelText: "Cancel",
            tone: FluentDialogTone.Danger);
        if (!confirmed)
            return;

        foreach (var item in deletable)
        {
            foreach (var h in _services.Engine.ActiveHosts.Values.Where(x => x.Wallpaper.Id == item.Id).ToList())
                await _services.Engine.CloseWallpaperOnMonitorAsync(h.MonitorDeviceId);
            _services.Library.Delete(item);
        }

        SetSelectionMode(false);
        _mainWindow.ShowToast("Deleted", $"Removed {deletable.Count} wallpaper(s) from library.", SymbolRegular.Delete24);
    }

    private void PromptCustomCategory(WallpaperItem item)
    {
        var win = new FluentWindow
        {
            Title = "Set Custom Category",
            Width = 380,
            Height = 195,
            Owner = _mainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ExtendsContentIntoTitleBar = true,
            WindowBackdropType = WindowBackdropType.Tabbed
        };

        var input = new Wpf.Ui.Controls.TextBox
        {
            Text = item.Category,
            PlaceholderText = "e.g. Anime, Minimal, Cars...",
            Margin = new Thickness(0, 12, 0, 16)
        };

        var saveBtn = new Wpf.Ui.Controls.Button
        {
            Content = "Save Category",
            Appearance = ControlAppearance.Primary,
            Foreground = Brushes.White,
            Padding = new Thickness(16, 7, 16, 7)
        };
        var cancelBtn = new Wpf.Ui.Controls.Button
        {
            Content = "Cancel",
            Appearance = ControlAppearance.Secondary,
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 0)
        };

        saveBtn.Click += (_, _) =>
        {
            var chosen = input.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(chosen))
            {
                _services.Library.SetCategory(item, chosen);
                _mainWindow.ShowToast("Category updated", $"Moved \"{item.Title}\" to {chosen}.", SymbolRegular.Tag24);
            }
            win.Close();
        };
        cancelBtn.Click += (_, _) => win.Close();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) saveBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            else if (e.Key == Key.Escape) win.Close();
        };

        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(saveBtn);

        var body = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = $"Category for \"{item.Title}\"",
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold
        });
        body.Children.Add(input);
        body.Children.Add(btnRow);

        win.Content = body;
        win.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        win.ShowDialog();
    }
}