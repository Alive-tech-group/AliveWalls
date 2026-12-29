using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AliveWall.App.Helpers;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using Wpf.Ui.Controls;

namespace AliveWall.App.Windows;

public partial class CustomizeWindow : FluentWindow
{
    private readonly AppServices _services;
    private readonly MainWindow _mainWindow;
    private WallpaperItem? _item;
    private List<LivelyProperty> _props = [];
    private List<WallpaperPreset> _presets = [];
    private bool _hasUnsyncedChanges;
    private bool _loadingPresets;

    private static readonly string[] PresetColors =
        ["#5C76FF", "#3CE0C4", "#A855F7", "#EC4899", "#38BDF8", "#22C55E", "#FB923C", "#FACC15", "#FFFFFF"];

    public CustomizeWindow(AppServices services, WallpaperItem? item, MainWindow mainWindow)
    {
        InitializeComponent();
        _services = services;
        _mainWindow = mainWindow;
        ApplyBackdrop(_services.Settings.Current.Backdrop);
        if (App.CurrentLogoImage is { } logo)
            Icon = logo;
        DockToRightEdge();
        LoadWallpaper(item);
    }

    public void ApplyBackdrop(AppBackdropMode mode)
    {
        WindowBackdropType = mode switch
        {
            AppBackdropMode.Mica => WindowBackdropType.Mica,
            AppBackdropMode.Acrylic => WindowBackdropType.Acrylic,
            _ => WindowBackdropType.Tabbed
        };
    }

    public void ApplyLogo(ImageSource logo) => Icon = logo;

    private void DockToRightEdge()
    {
        var work = SystemParameters.WorkArea;
        Height = Math.Min(680, Math.Max(480, work.Height - 48));
        Left = work.Right - Width - 18;
        Top = work.Top + (work.Height - Height) / 2.0;
    }

    public void LoadWallpaper(WallpaperItem? item)
    {
        if (_item is not null && !string.Equals(_item.Id, item?.Id, StringComparison.OrdinalIgnoreCase))
            SyncIfActiveWallpaperModified();

        _hasUnsyncedChanges = false;
        _item = item;
        ControlsHost.Children.Clear();

        if (_item is null)
        {
            ResetBtn.IsEnabled = false;
            ApplyNowBtn.Visibility = Visibility.Collapsed;
            PresetBar.Visibility = Visibility.Collapsed;
            HeaderTitle.Text = "No wallpaper selected";
            HeaderSubtitle.Text = "Apply a wallpaper first";
            HeaderThumb.Source = null;
            return;
        }

        Title = $"Customize — {_item.Title}";
        HeaderTitle.Text = _item.Title;
        HeaderSubtitle.Text = $"{_item.Type.ToDisplayLabel()} • {_item.Author}";
        HeaderThumb.Source = PreviewImageLoader.LoadStaticFrame(_item, 180);

        bool isActive = _services.Engine.ActiveHosts.Values.Any(h =>
            string.Equals(h.Wallpaper.Id, _item.Id, StringComparison.OrdinalIgnoreCase));
        ApplyNowBtn.Visibility = isActive ? Visibility.Collapsed : Visibility.Visible;

        bool supportsCustomize = _item.Type != WallpaperType.Application;
        PresetBar.Visibility = supportsCustomize ? Visibility.Visible : Visibility.Collapsed;
        PresetSaveRow.Visibility = Visibility.Collapsed;
        RefreshPresetsDropdown();

        if (_item.IsVideo)
        {
            ResetBtn.IsEnabled = true;
            BuildVideoAdjuster(_item);
            BuildVisualEffectsSection(_item);
            return;
        }

        if (!_item.HasProperties)
        {
            ResetBtn.IsEnabled = supportsCustomize;
            ControlsHost.Children.Add(MakeRowCard(new System.Windows.Controls.TextBlock
            {
                Text = "This wallpaper has no custom scene properties. Use Quick Effects below to adjust blur or dimming.",
                FontSize = 12,
                Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap
            }));
            if (supportsCustomize)
                BuildVisualEffectsSection(_item);
            return;
        }

        ResetBtn.IsEnabled = true;
        _props = _services.Library.LoadProperties(_item).ToList();
        for (int i = 0; i < _props.Count; i++)
        {
            var el = BuildPropertyControl(_props[i], i);
            if (el is not null) ControlsHost.Children.Add(el);
        }

        if (supportsCustomize)
            BuildVisualEffectsSection(_item);
    }

    private void RefreshPresetsDropdown(string? selectName = null)
    {
        if (_item is null) return;
        _loadingPresets = true;
        PresetCombo.Items.Clear();
        _presets = _services.Library.GetPresets(_item).ToList();

        PresetCombo.Items.Add(_presets.Count > 0 ? "Select preset..." : "No saved presets");
        int selectIdx = 0;
        for (int i = 0; i < _presets.Count; i++)
        {
            PresetCombo.Items.Add(_presets[i].Name);
            if (!string.IsNullOrEmpty(selectName) &&
                string.Equals(_presets[i].Name, selectName, StringComparison.OrdinalIgnoreCase))
            {
                selectIdx = i + 1;
            }
        }
        PresetCombo.SelectedIndex = selectIdx;
        DeletePresetBtn.IsEnabled = selectIdx > 0;
        _loadingPresets = false;
    }

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingPresets || _item is null) return;
        int idx = PresetCombo.SelectedIndex - 1;
        DeletePresetBtn.IsEnabled = idx >= 0;
        if (idx < 0 || idx >= _presets.Count) return;

        var chosen = _presets[idx];
        _services.Library.ApplyPreset(_item, chosen);

        if (_item.IsVideo)
        {
            _services.Engine.NotifyVideoAdjustmentsChanged(_item, _services.Library.GetVideoAdjustments(_item));
        }
        else if (_item.HasProperties)
        {
            var updated = _services.Library.LoadProperties(_item);
            foreach (var p in updated)
            {
                object? val = ExtractPropertyJsValue(p);
                if (val is not null)
                    _services.Engine.NotifyPropertyChanged(_item, p.Key, val);
            }
        }

        _services.Engine.NotifyVisualEffectsChanged(_item, _services.Library.GetVisualEffects(_item));

        LoadWallpaper(_item);
        RefreshPresetsDropdown(chosen.Name);
        _hasUnsyncedChanges = true;
        _mainWindow.ShowToast("Preset applied", $"Loaded \"{chosen.Name}\".");
    }

    private void SavePresetToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_item is null) return;
        if (PresetSaveRow.Visibility == Visibility.Visible)
        {
            PresetSaveRow.Visibility = Visibility.Collapsed;
            return;
        }
        PresetNameBox.Text = $"Preset {_presets.Count + 1}";
        PresetSaveRow.Visibility = Visibility.Visible;
        PresetNameBox.Focus();
        PresetNameBox.SelectAll();
    }

    private void CancelSavePreset_Click(object sender, RoutedEventArgs e) =>
        PresetSaveRow.Visibility = Visibility.Collapsed;

    private void PresetNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ConfirmSavePreset_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            PresetSaveRow.Visibility = Visibility.Collapsed;
            e.Handled = true;
        }
    }

    private void ConfirmSavePreset_Click(object sender, RoutedEventArgs e)
    {
        if (_item is null) return;
        var name = PresetNameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = $"Preset {_presets.Count + 1}";

        var saved = _services.Library.SavePreset(_item, name);
        PresetSaveRow.Visibility = Visibility.Collapsed;
        RefreshPresetsDropdown(saved.Name);
        _mainWindow.ShowToast("Preset saved", $"Saved \"{saved.Name}\" for \"{_item.Title}\".", SymbolRegular.Save24);
    }

    private void DeletePresetBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_item is null) return;
        int idx = PresetCombo.SelectedIndex - 1;
        if (idx < 0 || idx >= _presets.Count) return;

        var name = _presets[idx].Name;
        if (_services.Library.DeletePreset(_item, name))
        {
            RefreshPresetsDropdown();
            _mainWindow.ShowToast("Preset deleted", $"Removed \"{name}\".", SymbolRegular.Delete20);
        }
    }

    private Border MakeRowCard(UIElement child, string? tooltip = null) => new()
    {
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12, 10, 12, 10),
        Margin = new Thickness(0, 0, 0, 6),
        Background = (Brush)FindResource("CardBackgroundFillColorDefaultBrush"),
        BorderBrush = (Brush)FindResource("CardStrokeColorDefaultBrush"),
        BorderThickness = new Thickness(1),
        ToolTip = string.IsNullOrWhiteSpace(tooltip) ? null : tooltip,
        Child = child
    };

    private UIElement? BuildPropertyControl(LivelyProperty prop, int index)
    {
        switch (prop)
        {
            case LabelProperty lp:
                return new StackPanel
                {
                    Margin = new Thickness(2, 12, 2, 6),
                    Children =
                    {
                        new System.Windows.Controls.TextBlock
                        {
                            Text = lp.Text.ToUpperInvariant(),
                            FontSize = 10.5,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush")
                        },
                        new Border
                        {
                            Height = 1,
                            Margin = new Thickness(0, 4, 0, 0),
                            Background = (Brush)FindResource("ControlStrokeColorDefaultBrush"),
                            Opacity = 0.55
                        }
                    }
                };

            case SliderProperty s:
            {
                var valText = new System.Windows.Controls.TextBlock
                {
                    Text = FormatNumber(s.Value),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextFillColorPrimaryBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(7, 2, 7, 2),
                    MinWidth = 38,
                    Background = (Brush)FindResource("ControlFillColorSecondaryBrush"),
                    Child = valText
                };
                DockPanel.SetDock(pill, Dock.Right);
                header.Children.Add(pill);
                header.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = s.Text,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = (Brush)FindResource("TextFillColorPrimaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                var slider = new Slider
                {
                    Minimum = s.Min,
                    Maximum = s.Max,
                    Value = s.Value,
                    TickFrequency = s.Step > 0 ? s.Step : (s.Max - s.Min) / 100.0,
                    IsSnapToTickEnabled = s.Step > 0
                };
                slider.ValueChanged += (_, e) =>
                {
                    valText.Text = FormatNumber(e.NewValue);
                    UpdateProp(index, s with { Value = e.NewValue }, e.NewValue);
                };

                var stack = new StackPanel();
                stack.Children.Add(header);
                stack.Children.Add(slider);
                return MakeRowCard(stack, s.Help);
            }

            case CheckboxProperty b:
            {
                var dock = new DockPanel();
                var toggle = new ToggleSwitch { IsChecked = b.Value };
                DockPanel.SetDock(toggle, Dock.Right);
                toggle.Checked += (_, _) => UpdateProp(index, b with { Value = true }, true);
                toggle.Unchecked += (_, _) => UpdateProp(index, b with { Value = false }, false);
                dock.Children.Add(toggle);
                dock.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = b.Text,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = (Brush)FindResource("TextFillColorPrimaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 10, 0)
                });
                return MakeRowCard(dock, b.Help);
            }

            case DropdownProperty d:
            {
                var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) };
                foreach (var opt in d.Items) combo.Items.Add(opt);
                combo.SelectedIndex = d.Value;
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedIndex >= 0)
                        UpdateProp(index, d with { Value = combo.SelectedIndex }, combo.SelectedIndex);
                };
                var stack = new StackPanel();
                stack.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = d.Text,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = (Brush)FindResource("TextFillColorPrimaryBrush")
                });
                stack.Children.Add(combo);
                return MakeRowCard(stack, d.Help);
            }

            case FolderDropdownProperty f:
            {
                var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) };
                foreach (var file in f.Files) combo.Items.Add(file);
                combo.SelectedItem = f.Value;
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is string sel)
                    {
                        var rel = string.IsNullOrEmpty(f.Folder) ? sel : $"{f.Folder}/{sel}".Replace('\\', '/');
                        UpdateProp(index, f with { Value = sel }, rel);
                    }
                };
                var stack = new StackPanel();
                stack.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = f.Text,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = (Brush)FindResource("TextFillColorPrimaryBrush")
                });
                stack.Children.Add(combo);
                return MakeRowCard(stack, f.Help);
            }

            case ColorProperty c:
            {
                var preview = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    Background = TryBrush(c.Value),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(6, 0, 0, 0)
                };
                var hexBox = new Wpf.Ui.Controls.TextBox { Text = c.Value, Width = 88, Padding = new Thickness(6, 3, 6, 3), FontSize = 12 };
                var pickBtn = new Wpf.Ui.Controls.Button
                {
                    Appearance = ControlAppearance.Transparent,
                    Width = 28,
                    Height = 26,
                    Padding = new Thickness(0),
                    Margin = new Thickness(4, 0, 0, 0),
                    CornerRadius = new CornerRadius(5),
                    BorderThickness = new Thickness(0),
                    ToolTip = "Pick custom color...",
                    Content = new SymbolIcon { Symbol = SymbolRegular.Color20, FontSize = 14 }
                };
                pickBtn.Click += (_, _) =>
                {
                    using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true };
                    try
                    {
                        var cur = (Color)ColorConverter.ConvertFromString(hexBox.Text?.Trim() ?? c.Value);
                        dlg.Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B);
                    }
                    catch { }
                    if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        var chosen = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
                        hexBox.Text = chosen;
                        preview.Background = TryBrush(chosen);
                        UpdateProp(index, c with { Value = chosen }, chosen);
                    }
                };
                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(right, Dock.Right);
                right.Children.Add(hexBox);
                right.Children.Add(pickBtn);
                right.Children.Add(preview);

                var top = new DockPanel();
                top.Children.Add(right);
                top.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = c.Text,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = (Brush)FindResource("TextFillColorPrimaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                });

                var swatches = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
                foreach (var hex in PresetColors)
                {
                    var chosen = hex;
                    var dot = new Border
                    {
                        Width = 20,
                        Height = 20,
                        CornerRadius = new CornerRadius(10),
                        Margin = new Thickness(0, 0, 6, 0),
                        Background = TryBrush(hex),
                        BorderThickness = new Thickness(1),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
                        Cursor = Cursors.Hand,
                        ToolTip = hex
                    };
                    dot.MouseLeftButtonUp += (_, _) =>
                    {
                        hexBox.Text = chosen;
                        preview.Background = TryBrush(chosen);
                        UpdateProp(index, c with { Value = chosen }, chosen);
                    };
                    swatches.Children.Add(dot);
                }

                hexBox.TextChanged += (_, _) =>
                {
                    var txt = hexBox.Text?.Trim() ?? "";
                    if (txt.Length is 4 or 7 && txt.StartsWith('#'))
                    {
                        var norm = LivelyPropertiesSerializer.NormalizeHexColor(txt);
                        preview.Background = TryBrush(norm);
                        UpdateProp(index, c with { Value = norm }, norm);
                    }
                };

                var stack = new StackPanel();
                stack.Children.Add(top);
                stack.Children.Add(swatches);
                return MakeRowCard(stack, c.Help);
            }

            case TextboxProperty t:
            {
                var tb = new Wpf.Ui.Controls.TextBox { Text = t.Value, Margin = new Thickness(0, 6, 0, 0) };
                tb.TextChanged += (_, _) => UpdateProp(index, t with { Value = tb.Text }, tb.Text);
                var stack = new StackPanel();
                stack.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = t.Text,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = (Brush)FindResource("TextFillColorPrimaryBrush")
                });
                stack.Children.Add(tb);
                return MakeRowCard(stack, t.Help);
            }

            case ButtonProperty bp:
            {
                var btn = new Wpf.Ui.Controls.Button
                {
                    Content = bp.Text,
                    Appearance = ControlAppearance.Secondary,
                    CornerRadius = new CornerRadius(6),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                btn.Click += (_, _) =>
                {
                    if (_item is not null)
                    {
                        _hasUnsyncedChanges = true;
                        _services.Engine.NotifyPropertyChanged(_item, bp.Key, true);
                    }
                };
                return MakeRowCard(btn, bp.Help);
            }

            default:
                return null;
        }
    }

    private void BuildVideoAdjuster(WallpaperItem item)
    {
        var adj = _services.Library.GetVideoAdjustments(item);

        var sCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) };
        sCombo.Items.Add("Uniform to Fill (Crop)");
        sCombo.Items.Add("Uniform (Fit)");
        sCombo.Items.Add("Stretch Fill");
        sCombo.Items.Add("Original Size");
        sCombo.SelectedIndex = (int)adj.Scaler;
        sCombo.SelectionChanged += (_, _) =>
        {
            adj.Scaler = (VideoScalerMode)Math.Max(0, sCombo.SelectedIndex);
            _hasUnsyncedChanges = true;
            _services.Library.SaveVideoAdjustments(item, adj);
            _services.Engine.NotifyVideoAdjustmentsChanged(item, adj);
        };
        var sStack = new StackPanel();
        sStack.Children.Add(new System.Windows.Controls.TextBlock { Text = "Scaling Mode", FontSize = 12.5, FontWeight = FontWeights.Medium });
        sStack.Children.Add(sCombo);
        ControlsHost.Children.Add(MakeRowCard(sStack));

        void AddSlider(string label, double min, double max, double val, double step, Action<double> apply)
        {
            var valText = new System.Windows.Controls.TextBlock { Text = FormatNumber(val), FontSize = 11.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            var pill = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 2), MinWidth = 38, Background = (Brush)FindResource("ControlFillColorSecondaryBrush"), Child = valText };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(pill, Dock.Right);
            header.Children.Add(pill);
            header.Children.Add(new System.Windows.Controls.TextBlock { Text = label, FontSize = 12.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center });
            var sl = new Slider { Minimum = min, Maximum = max, Value = val, TickFrequency = step, IsSnapToTickEnabled = true };
            sl.ValueChanged += (_, e) =>
            {
                valText.Text = FormatNumber(e.NewValue);
                apply(e.NewValue);
                _hasUnsyncedChanges = true;
                _services.Library.SaveVideoAdjustments(item, adj);
                _services.Engine.NotifyVideoAdjustmentsChanged(item, adj);
            };
            var stack = new StackPanel();
            stack.Children.Add(header);
            stack.Children.Add(sl);
            ControlsHost.Children.Add(MakeRowCard(stack));
        }

        AddSlider("Playback Speed", 0.25, 2.5, adj.Speed, 0.05, v => adj.Speed = v);
        AddSlider("Video Volume", 0, 100, adj.Volume, 1, v => adj.Volume = (int)v);
        AddSlider("Brightness", -50, 50, adj.Brightness, 1, v => adj.Brightness = (int)v);
        AddSlider("Contrast", -50, 50, adj.Contrast, 1, v => adj.Contrast = (int)v);
        AddSlider("Saturation", -100, 100, adj.Saturation, 2, v => adj.Saturation = (int)v);
        AddSlider("Gamma", -50, 50, adj.Gamma, 1, v => adj.Gamma = (int)v);
        AddSlider("Hue Shift", -100, 100, adj.Hue, 2, v => adj.Hue = (int)v);
    }

    private void BuildVisualEffectsSection(WallpaperItem item)
    {
        var fx = _services.Library.GetVisualEffects(item);
        ControlsHost.Children.Add(new StackPanel
        {
            Margin = new Thickness(2, 12, 2, 6),
            Children =
            {
                new System.Windows.Controls.TextBlock
                {
                    Text = "QUICK EFFECTS",
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextFillColorSecondaryBrush")
                },
                new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 4, 0, 0),
                    Background = (Brush)FindResource("ControlStrokeColorDefaultBrush"),
                    Opacity = 0.55
                }
            }
        });

        void AddEffectSlider(string label, double min, double max, double val, double step, string unit, Action<double> apply)
        {
            var valText = new System.Windows.Controls.TextBlock
            {
                Text = $"{FormatNumber(val)}{unit}",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var pill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                MinWidth = 44,
                Background = (Brush)FindResource("ControlFillColorSecondaryBrush"),
                Child = valText
            };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(pill, Dock.Right);
            header.Children.Add(pill);
            header.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = label,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            });

            var sl = new Slider { Minimum = min, Maximum = max, Value = val, TickFrequency = step, IsSnapToTickEnabled = true };
            sl.ValueChanged += (_, e) =>
            {
                valText.Text = $"{FormatNumber(e.NewValue)}{unit}";
                apply(e.NewValue);
                _hasUnsyncedChanges = true;
                _services.Library.SaveVisualEffects(item, fx);
                _services.Engine.NotifyVisualEffectsChanged(item, fx);
            };
            var stack = new StackPanel();
            stack.Children.Add(header);
            stack.Children.Add(sl);
            ControlsHost.Children.Add(MakeRowCard(stack));
        }

        AddEffectSlider("Background Blur", 0, 24, fx.BlurRadius, 1, " px", v => fx.BlurRadius = v);
        AddEffectSlider("Background Dim", 0, 80, fx.DimPercent, 2, "%", v => fx.DimPercent = (int)v);
    }

    private static object? ExtractPropertyJsValue(LivelyProperty p) => p switch
    {
        SliderProperty s => s.Value,
        ColorProperty c => c.Value,
        CheckboxProperty b => b.Value,
        DropdownProperty d => d.Value,
        FolderDropdownProperty f => string.IsNullOrEmpty(f.Folder) ? f.Value : $"{f.Folder}/{f.Value}".Replace('\\', '/'),
        TextboxProperty t => t.Value,
        _ => null
    };

    private void UpdateProp(int index, LivelyProperty updated, object? jsValue)
    {
        if (_item is null || index < 0 || index >= _props.Count) return;
        _props[index] = updated;
        _hasUnsyncedChanges = true;
        _services.Library.SavePropertyOverrides(_item, _props);
        _services.Engine.NotifyPropertyChanged(_item, updated.Key, jsValue);
    }

    private async void ApplyNowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_item is null) return;
        _hasUnsyncedChanges = false;
        await _services.Engine.ApplyWallpaperAsync(_item, null);
        ApplyNowBtn.Visibility = Visibility.Collapsed;
        _mainWindow.ShowToast("Wallpaper applied", $"\"{_item.Title}\" is now active on your desktop.");
    }

    protected override void OnClosed(EventArgs e)
    {
        SyncIfActiveWallpaperModified();
        base.OnClosed(e);
    }

    private void SyncIfActiveWallpaperModified()
    {
        if (!_hasUnsyncedChanges || _item is null) return;

        var modifiedItem = _item;
        _hasUnsyncedChanges = false;

        bool isActive = _services.Engine.ActiveHosts.Values.Any(h =>
            string.Equals(h.Wallpaper.Id, modifiedItem.Id, StringComparison.OrdinalIgnoreCase));
        if (!isActive) return;

        // Capture updated frame and sync static wallpaper + accent color ONCE after closing Customize
        _ = Task.Run(async () =>
        {
            await Task.Delay(200);
            _services.Engine.SyncSystemAppearanceNow();
        });
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true })
                return;
            Close();
            e.Handled = true;
        }
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        PinIcon.Symbol = Topmost ? SymbolRegular.PinOff20 : SymbolRegular.Pin20;
        PinBtn.Appearance = Topmost ? ControlAppearance.Secondary : ControlAppearance.Transparent;
        PinBtn.ToolTip = Topmost ? "Pinned on top — click to unpin" : "Keep window on top";
        _mainWindow.ShowToast(Topmost ? "Pinned on top" : "Unpinned", Topmost ? "Customizer stays above other windows." : "Normal window stacking restored.");
    }

    private void ResetBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_item is null) return;
        if (_item.IsVideo)
        {
            var def = new VideoAdjustments { Scaler = _services.Settings.Current.DefaultVideoScaler };
            _services.Library.SaveVideoAdjustments(_item, def);
            _services.Engine.NotifyVideoAdjustmentsChanged(_item, def);
        }
        else if (_item.HasProperties)
        {
            var defaults = _services.Library.ResetPropertyOverrides(_item);
            foreach (var p in defaults)
            {
                var val = ExtractPropertyJsValue(p);
                if (val is not null) _services.Engine.NotifyPropertyChanged(_item, p.Key, val);
            }
        }
        _services.Library.ResetVisualEffects(_item);
        _services.Engine.NotifyVisualEffectsChanged(_item, new WallpaperVisualEffects());
        LoadWallpaper(_item);
        _hasUnsyncedChanges = true;
        _mainWindow.ShowToast("Reset complete", $"Restored defaults for \"{_item.Title}\".", SymbolRegular.ArrowReset24);
    }

    private static string FormatNumber(double v) =>
        Math.Abs(v - Math.Round(v)) < 0.001 ? ((int)Math.Round(v)).ToString() : v.ToString("0.00");

    private static Brush TryBrush(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return Brushes.White; }
    }
}
