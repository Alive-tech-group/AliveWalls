using System.Windows;
using System.Windows.Controls;
using AliveWall.App.Services;

namespace AliveWall.App.Views;

public partial class ScreensaverPage : UserControl
{
    private readonly AppServices _services;
    private readonly MainWindow _mainWindow;
    private bool _loading = true;
    private readonly List<string?> _ids = [];

    public ScreensaverPage(AppServices services, MainWindow mainWindow)
    {
        InitializeComponent();
        _services = services;
        _mainWindow = mainWindow;
        var s = _services.Settings.Current;

        EnabledToggle.IsChecked = s.ScreensaverEnabled;
        LockToggle.IsChecked = s.ScreensaverLockOnResume;
        IdleSlider.Value = Math.Clamp(s.ScreensaverIdleMinutes, 1, 60);
        IdleValueText.Text = $"{(int)IdleSlider.Value} min";

        WallpaperCombo.Items.Add("Same as Active Desktop");
        _ids.Add(null);
        int selectedIdx = 0;

        foreach (var item in _services.Library.Items)
        {
            WallpaperCombo.Items.Add(item.Title);
            _ids.Add(item.Id);
            if (string.Equals(item.Id, s.ScreensaverWallpaperId, StringComparison.OrdinalIgnoreCase))
                selectedIdx = _ids.Count - 1;
        }
        WallpaperCombo.SelectedIndex = selectedIdx;
        _loading = false;
    }

    private void EnabledToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _services.Settings.Current;
        s.ScreensaverEnabled = EnabledToggle.IsChecked == true;
        _services.Settings.Save();
        _mainWindow.ShowToast("Screensaver updated", s.ScreensaverEnabled ? "Automatic screensaver enabled." : "Automatic screensaver disabled.");
    }

    private void LockToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _services.Settings.Current;
        s.ScreensaverLockOnResume = LockToggle.IsChecked == true;
        _services.Settings.Save();
        _mainWindow.ShowToast("Lock setting updated", s.ScreensaverLockOnResume ? "Windows will lock when waking from screensaver." : "PC will resume directly without locking.");
    }

    private void IdleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IdleValueText is null) return;
        IdleValueText.Text = $"{(int)e.NewValue} min";
        if (_loading) return;
        _services.Settings.Current.ScreensaverIdleMinutes = (int)e.NewValue;
        _services.Settings.Save();
    }

    private void WallpaperCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || WallpaperCombo.SelectedIndex < 0) return;
        _services.Settings.Current.ScreensaverWallpaperId = _ids[WallpaperCombo.SelectedIndex];
        _services.Settings.Save();
    }

    private async void Preview_Click(object sender, RoutedEventArgs e) =>
        await _services.Engine.StartScreensaverAsync();
}
