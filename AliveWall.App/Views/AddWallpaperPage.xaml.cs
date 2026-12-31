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
            Title = "Import Wallpapers (Select one or multiple files / Mega-ZIP packs)",
            Multiselect = true,
            Filter = "All Supported|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.m4v;*.gif;*.webp;*.png;*.jpg;*.jpeg;*.bmp;*.html;*.htm;*.zip;*.exe|ZIP Packs|*.zip|Videos|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.m4v|Images & GIFs|*.gif;*.webp;*.png;*.jpg;*.jpeg;*.bmp|Web & HTML|*.html;*.htm|Applications|*.exe"
        };
        if (dlg.ShowDialog() != true || dlg.FileNames.Length == 0) return;

        await ImportPathsBatchAsync(dlg.FileNames);
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Choose a wallpaper folder or library pack (Lively, Wallpaper Engine, or media folder)",
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath))
            return;

        await ImportPathsBatchAsync([dlg.SelectedPath]);
    }

    private async Task ImportPathsBatchAsync(IReadOnlyList<string> paths)
    {
        try
        {
            StatusText.Text = "Scanning & importing wallpapers...";
            var chosenCategory = GetSelectedCategory();
            var progress = new Progress<AliveWall.Core.Services.BatchImportProgress>(p =>
            {
                StatusText.Text = $"Imported {p.ImportedCount}: {p.CurrentLabel}...";
            });

            var imported = await _services.Importer.ImportManyAsync(paths, chosenCategory, progress);
            if (imported.Count == 0)
            {
                StatusText.Text = "No supported wallpapers were found in the selected files or archive.";
                _mainWindow.ShowToast("Nothing imported", "No supported wallpapers found inside the selected files.", SymbolRegular.Warning24);
                return;
            }

            foreach (var item in imported)
                _services.PreviewCapture.EnqueueCapture(item, force: false);

            if (imported.Count == 1)
            {
                var one = imported[0];
                await _services.Engine.ApplyWallpaperAsync(one, null);
                _mainWindow.ShowToast("Imported & applied", $"\"{one.Title}\" added to {one.Category}.");
            }
            else
            {
                _mainWindow.ShowToast("Batch import complete", $"Imported {imported.Count} wallpapers into your library!", SymbolRegular.CheckmarkCircle24);
            }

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