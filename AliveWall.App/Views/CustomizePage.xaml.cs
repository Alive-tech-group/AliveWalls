using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using Wpf.Ui.Controls;

namespace AliveWall.App.Views;

public partial class CustomizePage : UserControl
{
    private readonly AppServices _services;
    private readonly WallpaperItem? _item;
    private readonly MainWindow _mainWindow;
    private List<LivelyProperty> _props = [];

    private static readonly string[] PresetColors =
        ["#5C76FF", "#3CE0C4", "#A855F7", "#EC4899", "#38BDF8", "#22C55E", "#FB923C", "#FACC15", "#FFFFFF"];

    public CustomizePage(AppServices services, WallpaperItem? item, MainWindow mainWindow)
    {
        InitializeComponent();
        _services = services;
        _item = item;
        _mainWindow = mainWindow;
        BuildControls();
    }

    private void BuildControls()
    {
        ControlsHost.Children.Clear();
        if (_item is null)
        {
            ResetBtn.IsEnabled = false;
            HeaderTitle.Text = "No wallpaper selected";
            WallpaperSubtitle.Text = "Apply a wallpaper from Library to customize its properties";
            HeaderThumb.Source = null;
            return;
        }

        HeaderTitle.Text = _item.Title;
        WallpaperSubtitle.Text = $"{_item.Type.ToDisplayLabel()} • {_item.Author}";
        HeaderThumb.Source = AliveWall.App.Helpers.PreviewImageLoader.LoadStaticFrame(_item, 240);

        if (_item.IsVideo)
        {
            BuildVideoAdjuster(_item);
            return;
        }

        if (!_item.HasProperties)
        {
            ResetBtn.IsEnabled = false;
            ControlsHost.Children.Add(new Wpf.Ui.Controls.Card
            {
                Padding = new Thickness(18),
                Content = new System.Windows.Controls.TextBlock
                {
                    Text = "This wallpaper has no customizable properties.",
                    Foreground = (Brush)FindResource("TextFillColorSecondaryBrush")
                }
            });
            return;
        }

        _props = _services.Library.LoadProperties(_item).ToList();
        for (int i = 0; i < _props.Count; i++)
        {
            var card = BuildPropertyCard(_props[i], i);
            if (card is not null) ControlsHost.Children.Add(card);
        }
    }

    private FrameworkElement BuildHeader(string title, string? help)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = title,
            Style = (Style)FindResource("CardTitleStyle")
        });
        if (!string.IsNullOrWhiteSpace(help))
        {
            panel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = help,
                Style = (Style)FindResource("CardSubtitleStyle"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 560
            });
        }
        return panel;
    }

    private UIElement? BuildPropertyCard(LivelyProperty prop, int index)
    {
        switch (prop)
        {
            case SliderProperty s:
            {
                var valLabel = new System.Windows.Controls.TextBlock { Text = FormatNumber(s.Value), FontWeight = FontWeights.SemiBold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
                var slider = new Slider
                {
                    Width = 220,
                    Minimum = s.Min,
                    Maximum = s.Max,
                    Value = s.Value,
                    TickFrequency = s.Step > 0 ? s.Step : (s.Max - s.Min) / 100.0,
                    IsSnapToTickEnabled = s.Step > 0,
                    VerticalAlignment = VerticalAlignment.Center
                };
                slider.ValueChanged += (_, e) =>
                {
                    valLabel.Text = FormatNumber(e.NewValue);
                    UpdateProp(index, s with { Value = e.NewValue }, e.NewValue);
                };
                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                right.Children.Add(slider);
                right.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 3, 8, 3),
                    Margin = new Thickness(10, 0, 0, 0),
                    MinWidth = 48,
                    Background = (Brush)FindResource("ControlFillColorSecondaryBrush"),
                    Child = valLabel
                });

                return new Wpf.Ui.Controls.CardControl
                {
                    Margin = new Thickness(0, 0, 0, 6),
                    Icon = new SymbolIcon { Symbol = SymbolRegular.Options24 },
                    Header = BuildHeader(s.Text, s.Help),
                    Content = right
                };
            }
            case CheckboxProperty b:
            {
                var toggle = new ToggleSwitch { IsChecked = b.Value };
                toggle.Checked += (_, _) => UpdateProp(index, b with { Value = true }, true);
                toggle.Unchecked += (_, _) => UpdateProp(index, b with { Value = false }, false);
                return new Wpf.Ui.Controls.CardControl
                {
                    Margin = new Thickness(0, 0, 0, 6),
                    Icon = new SymbolIcon { Symbol = SymbolRegular.ToggleRight24 },
                    Header = BuildHeader(b.Text, b.Help),
                    Content = toggle
                };
            }
            case ColorProperty c:
            {
                var stack = new StackPanel();
                var top = new DockPanel();
                var preview = new Border
                {
                    Width = 28,
                    Height = 28,
                    CornerRadius = new CornerRadius(14),
                    BorderBrush = Brushes.White,
                    BorderThickness = new Thickness(1.5),
                    Background = TryBrush(c.Value),
                    Margin = new Thickness(8, 0, 0, 0)
                };
                var hexBox = new Wpf.Ui.Controls.TextBox { Text = c.Value, Width = 104 };
                var right = new StackPanel { Orientation = Orientation.Horizontal };
                DockPanel.SetDock(right, Dock.Right);
                right.Children.Add(hexBox);
                right.Children.Add(preview);
                top.Children.Add(right);
                top.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new SymbolIcon { Symbol = SymbolRegular.Color24, Margin = new Thickness(0,0,12,0) },
                        new System.Windows.Controls.TextBlock { Text = c.Text, Style = (Style)FindResource("CardTitleStyle") }
                    }
                });
                stack.Children.Add(top);

                var swatches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(34, 12, 0, 0) };
                foreach (var hex in PresetColors)
                {
                    var chosen = hex;
                    var dot = new Border
                    {
                        Width = 24,
                        Height = 24,
                        CornerRadius = new CornerRadius(12),
                        Margin = new Thickness(0, 0, 8, 0),
                        Background = TryBrush(hex),
                        BorderThickness = new Thickness(hex.Equals(c.Value, StringComparison.OrdinalIgnoreCase) ? 2 : 1),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)),
                        Cursor = System.Windows.Input.Cursors.Hand,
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
                stack.Children.Add(swatches);
                return new Wpf.Ui.Controls.Card { Margin = new Thickness(0, 0, 0, 5), Padding = new Thickness(16), Content = stack };
            }
            case DropdownProperty d:
            {
                var combo = new ComboBox { Width = 220 };
                foreach (var opt in d.Items) combo.Items.Add(opt);
                combo.SelectedIndex = d.Value;
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedIndex >= 0) UpdateProp(index, d with { Value = combo.SelectedIndex }, combo.SelectedIndex);
                };
                return new Wpf.Ui.Controls.CardControl
                {
                    Margin = new Thickness(0, 0, 0, 6),
                    Icon = new SymbolIcon { Symbol = SymbolRegular.ChevronCircleDown24 },
                    Header = BuildHeader(d.Text, d.Help),
                    Content = combo
                };
            }
            case FolderDropdownProperty f:
            {
                var combo = new ComboBox { Width = 220 };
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
                return new Wpf.Ui.Controls.CardControl
                {
                    Margin = new Thickness(0, 0, 0, 6),
                    Icon = new SymbolIcon { Symbol = SymbolRegular.Folder24 },
                    Header = BuildHeader(f.Text, f.Help),
                    Content = combo
                };
            }
            case TextboxProperty t:
            {
                var tb = new Wpf.Ui.Controls.TextBox { Text = t.Value, Width = 260 };
                tb.TextChanged += (_, _) => UpdateProp(index, t with { Value = tb.Text }, tb.Text);
                return new Wpf.Ui.Controls.CardControl
                {
                    Margin = new Thickness(0, 0, 0, 6),
                    Icon = new SymbolIcon { Symbol = SymbolRegular.TextT24 },
                    Header = BuildHeader(t.Text, t.Help),
                    Content = tb
                };
            }
            case ButtonProperty bp:
            {
                var btn = new Wpf.Ui.Controls.Button { Content = bp.Text, Appearance = ControlAppearance.Primary, CornerRadius = new CornerRadius(6) };
                btn.Click += (_, _) => { if (_item is not null) _services.Engine.NotifyPropertyChanged(_item, bp.Key, true); };
                return new Wpf.Ui.Controls.CardControl
                {
                    Margin = new Thickness(0, 0, 0, 6),
                    Icon = new SymbolIcon { Symbol = SymbolRegular.Flash24 },
                    Header = BuildHeader(bp.Text, bp.Help),
                    Content = btn
                };
            }
            case LabelProperty lp:
                return new System.Windows.Controls.TextBlock { Text = lp.Text, Style = (Style)FindResource("SectionHeaderStyle") };
            default:
                return null;
        }
    }

    private void BuildVideoAdjuster(WallpaperItem item)
    {
        var adj = _services.Library.GetVideoAdjustments(item);

        var sCombo = new ComboBox { Width = 220 };
        sCombo.Items.Add("Uniform to Fill (Crop)");
        sCombo.Items.Add("Uniform (Fit)");
        sCombo.Items.Add("Stretch Fill");
        sCombo.Items.Add("Original Size");
        sCombo.SelectedIndex = (int)adj.Scaler;
        sCombo.SelectionChanged += (_, _) =>
        {
            adj.Scaler = (VideoScalerMode)Math.Max(0, sCombo.SelectedIndex);
            _services.Library.SaveVideoAdjustments(item, adj);
            _services.Engine.NotifyVideoAdjustmentsChanged(item, adj);
        };
        ControlsHost.Children.Add(new Wpf.Ui.Controls.CardControl
        {
            Margin = new Thickness(0, 0, 0, 5),
            Icon = new SymbolIcon { Symbol = SymbolRegular.FullScreenMaximize24 },
            Header = new System.Windows.Controls.TextBlock { Text = "Scaling Mode", Style = (Style)FindResource("CardTitleStyle") },
            Content = sCombo
        });

        void AddSlider(string label, SymbolRegular icon, double min, double max, double val, double step, Action<double> apply)
        {
            var valText = new System.Windows.Controls.TextBlock { Text = FormatNumber(val), FontWeight = FontWeights.SemiBold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
            var sl = new Slider { Width = 220, Minimum = min, Maximum = max, Value = val, TickFrequency = step, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            sl.ValueChanged += (_, e) =>
            {
                valText.Text = FormatNumber(e.NewValue);
                apply(e.NewValue);
                _services.Library.SaveVideoAdjustments(item, adj);
                _services.Engine.NotifyVideoAdjustmentsChanged(item, adj);
            };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(sl);
            right.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(10, 0, 0, 0),
                MinWidth = 48,
                Background = (Brush)FindResource("ControlFillColorSecondaryBrush"),
                Child = valText
            });
            ControlsHost.Children.Add(new Wpf.Ui.Controls.CardControl
            {
                Margin = new Thickness(0, 0, 0, 5),
                Icon = new SymbolIcon { Symbol = icon },
                Header = new System.Windows.Controls.TextBlock { Text = label, Style = (Style)FindResource("CardTitleStyle") },
                Content = right
            });
        }

        AddSlider("Playback Speed", SymbolRegular.TopSpeed24, 0.25, 2.5, adj.Speed, 0.05, v => adj.Speed = v);
        AddSlider("Video Volume", SymbolRegular.Speaker224, 0, 100, adj.Volume, 1, v => adj.Volume = (int)v);
        AddSlider("Brightness", SymbolRegular.BrightnessHigh24, -50, 50, adj.Brightness, 1, v => adj.Brightness = (int)v);
        AddSlider("Contrast", SymbolRegular.CircleHalfFill24, -50, 50, adj.Contrast, 1, v => adj.Contrast = (int)v);
        AddSlider("Saturation", SymbolRegular.Color24, -100, 100, adj.Saturation, 2, v => adj.Saturation = (int)v);
        AddSlider("Gamma", SymbolRegular.WeatherSunny24, -50, 50, adj.Gamma, 1, v => adj.Gamma = (int)v);
        AddSlider("Hue Shift", SymbolRegular.ColorBackground24, -100, 100, adj.Hue, 2, v => adj.Hue = (int)v);
    }

    private void UpdateProp(int index, LivelyProperty updated, object? jsValue)
    {
        if (_item is null || index < 0 || index >= _props.Count) return;
        _props[index] = updated;
        _services.Library.SavePropertyOverrides(_item, _props);
        _services.Engine.NotifyPropertyChanged(_item, updated.Key, jsValue);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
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
                object? val = p switch
                {
                    SliderProperty s => s.Value,
                    ColorProperty c => c.Value,
                    CheckboxProperty b => b.Value,
                    DropdownProperty d => d.Value,
                    TextboxProperty t => t.Value,
                    _ => null
                };
                if (val is not null) _services.Engine.NotifyPropertyChanged(_item, p.Key, val);
            }
        }
        BuildControls();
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
