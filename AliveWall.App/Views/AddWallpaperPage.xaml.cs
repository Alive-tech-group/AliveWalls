using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace AliveWall.App.Views;

public partial class AddWallpaperPage : UserControl
{
    private const string AutoDetectLabel = "Auto-Detect (Smart)";
    private readonly AppServices _services;
    private readonly MainWindow _mainWindow;

    public AddWallpaperPage(AppServices services, MainWindow mainWindow)
    {
        InitializeComponent();
        _services = services;
        _mainWindow = mainWindow;
        PopulateCategories();
    }

    private void PopulateCategories()
    {
        CategoryCombo.Items.Clear();
        CategoryCombo.Items.Add(AutoDetectLabel);
        foreach (var cat in _services.Library.GetAllCategories())
            CategoryCombo.Items.Add(cat);
        CategoryCombo.SelectedIndex = 0;
    }

    public string? GetSelectedCategory()
    {
        var text = CategoryCombo.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text) ||
            text.Equals(AutoDetectLabel, StringComparison.OrdinalIgnoreCase))
            return null;
        return text;
    }

    private void DropZone_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep)
        {
            var cur = dep;
            while (cur is not null)
            {
                if (cur is System.Windows.Controls.Primitives.ButtonBase) return;
                cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
            }
        }
        BrowseFile_Click(sender, e);
    }

    private async void BrowseFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import Wallpaper",
            Filter = "All Supported|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.m4v;*.gif;*.webp;*.png;*.jpg;*.jpeg;*.bmp;*.html;*.htm;*.zip;*.exe|Videos|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.m4v|Images & GIFs|*.gif;*.webp;*.png;*.jpg;*.jpeg;*.bmp|Web & Packages|*.html;*.htm;*.zip|Applications|*.exe"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            StatusText.Text = "Importing wallpaper...";
            var chosenCategory = GetSelectedCategory();
            var item = await _services.Importer.ImportFileAsync(dlg.FileName, asDepthPhoto: false, customTitle: null, category: chosenCategory);
            _services.PreviewCapture.EnqueueCapture(item, force: false);
            await _services.Engine.ApplyWallpaperAsync(item, null);
            _mainWindow.ShowToast("Imported & applied", $"\"{item.Title}\" added to {item.Category}.");
            _mainWindow.Navigate("library");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Error: {ex.Message}";
            _mainWindow.ShowToast("Import failed", ex.Message, SymbolRegular.ErrorCircle24);
        }
    }

    private async void DepthPhoto_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose Photo for 3D Depth Wallpaper",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            StatusText.Text = "Building interactive 3D Depth scene...";
            var chosenCategory = GetSelectedCategory() ?? WallpaperCategories.Interactive3D;
            var item = await _services.Importer.ImportFileAsync(dlg.FileName, asDepthPhoto: true, customTitle: null, category: chosenCategory);
            _services.PreviewCapture.EnqueueCapture(item, force: false);
            await _services.Engine.ApplyWallpaperAsync(item, null);
            _mainWindow.ShowToast("3D Depth ready", $"Created \"{item.Title}\" in {item.Category}.");
            _mainWindow.Navigate("customize", item);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Error: {ex.Message}";
            _mainWindow.ShowToast("Creation failed", ex.Message, SymbolRegular.ErrorCircle24);
        }
    }

    private void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddUrl_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private async void AddUrl_Click(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            _mainWindow.ShowToast("Missing URL", "Please enter a valid website, YouTube, or Shadertoy link.", SymbolRegular.Warning24);
            return;
        }

        try
        {
            var chosenCategory = GetSelectedCategory();
            var item = _services.Importer.ImportUrl(url, UrlTitleBox.Text, chosenCategory);
            _services.PreviewCapture.EnqueueCapture(item, force: false);
            await _services.Engine.ApplyWallpaperAsync(item, null);
            _mainWindow.ShowToast("URL applied", $"\"{item.Title}\" added to {item.Category}.");
            _mainWindow.Navigate("library");
        }
        catch (Exception ex)
        {
            _mainWindow.ShowToast("URL error", ex.Message, SymbolRegular.ErrorCircle24);
        }
    }
}