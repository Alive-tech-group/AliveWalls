using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using Wpf.Ui.Controls;

namespace AliveWall.App.Helpers;

public enum FluentDialogTone
{
    Info,
    Warning,
    Danger
}

/// <summary>
/// Native Windows 11 Tabbed/Mica Fluent modal dialog replacing all legacy Win32 MessageBox popups.
/// </summary>
public static class FluentDialog
{
    public static bool Confirm(
        Window owner,
        string title,
        string message,
        string confirmText = "Confirm",
        string cancelText = "Cancel",
        FluentDialogTone tone = FluentDialogTone.Warning)
    {
        bool confirmed = false;
        var win = BuildWindow(owner, title, message, tone, confirmText, cancelText, () => confirmed = true);
        win.ShowDialog();
        return confirmed;
    }

    public static void Alert(
        Window owner,
        string title,
        string message,
        string okText = "OK",
        FluentDialogTone tone = FluentDialogTone.Warning)
    {
        var win = BuildWindow(owner, title, message, tone, okText, cancelText: null, onConfirm: null);
        win.ShowDialog();
    }

    private static FluentWindow BuildWindow(
        Window owner,
        string title,
        string message,
        FluentDialogTone tone,
        string primaryText,
        string? cancelText,
        Action? onConfirm)
    {
        var backdrop = AppServices.Instance?.Settings.Current.Backdrop switch
        {
            AppBackdropMode.Mica => WindowBackdropType.Mica,
            AppBackdropMode.Acrylic => WindowBackdropType.Acrylic,
            _ => WindowBackdropType.Tabbed
        };

        var win = new FluentWindow
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ExtendsContentIntoTitleBar = true,
            WindowBackdropType = backdrop
        };

        var (iconSymbol, badgeBg, iconFg, primaryAppearance) = tone switch
        {
            FluentDialogTone.Danger => (
                SymbolRegular.Delete24,
                Color.FromArgb(46, 239, 68, 68),
                Color.FromRgb(248, 113, 113),
                ControlAppearance.Danger),
            FluentDialogTone.Warning => (
                SymbolRegular.ShieldError24,
                Color.FromArgb(46, 245, 158, 11),
                Color.FromRgb(251, 191, 36),
                ControlAppearance.Primary),
            _ => (
                SymbolRegular.Info24,
                Color.FromArgb(46, 99, 102, 241),
                Color.FromRgb(129, 140, 248),
                ControlAppearance.Primary)
        };

        var iconCircle = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(22),
            Background = new SolidColorBrush(badgeBg),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 14, 0),
            Child = new SymbolIcon
            {
                Symbol = iconSymbol,
                FontSize = 22,
                Foreground = new SolidColorBrush(iconFg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var titleTb = new System.Windows.Controls.TextBlock
        {
            Text = title,
            FontFamily = Application.Current.TryFindResource("FluentDisplayFont") as FontFamily ?? new FontFamily("Segoe UI"),
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        titleTb.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");

        var msgTb = new System.Windows.Controls.TextBlock
        {
            Text = message,
            FontSize = 13,
            LineHeight = 19,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        };
        msgTb.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var headerDock = new DockPanel();
        DockPanel.SetDock(iconCircle, Dock.Left);
        headerDock.Children.Add(iconCircle);
        var textCol = new StackPanel();
        textCol.Children.Add(titleTb);
        textCol.Children.Add(msgTb);
        headerDock.Children.Add(textCol);

        var primaryBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = primaryAppearance,
            Foreground = Brushes.White,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(18, 8, 18, 8),
            Content = primaryText,
            IsDefault = true
        };
        primaryBtn.Click += (_, _) =>
        {
            onConfirm?.Invoke();
            win.Close();
        };

        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 22, 0, 0)
        };

        if (!string.IsNullOrWhiteSpace(cancelText))
        {
            var cancelBtn = new Wpf.Ui.Controls.Button
            {
                Appearance = ControlAppearance.Secondary,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(16, 8, 16, 8),
                Margin = new Thickness(0, 0, 8, 0),
                Content = cancelText,
                IsCancel = true
            };
            cancelBtn.Click += (_, _) => win.Close();
            btnRow.Children.Add(cancelBtn);
        }
        btnRow.Children.Add(primaryBtn);

        var root = new StackPanel { Margin = new Thickness(24, 38, 24, 22) };
        root.Children.Add(headerDock);
        root.Children.Add(btnRow);

        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                win.Close();
                e.Handled = true;
            }
        };

        win.Content = root;
        return win;
    }
}
