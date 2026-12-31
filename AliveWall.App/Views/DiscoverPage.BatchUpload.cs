using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AliveWall.Core.Models;
using AliveWall.Core.Services;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace AliveWall.App.Views;

public partial class DiscoverPage
{
    private sealed class BatchQueueEntry
    {
        public WallpaperItem? LibraryItem { get; init; }
        public string? LocalFilePath { get; init; }
        public string Title { get; init; } = "";
        public string Category { get; init; } = WallpaperCategories.AbstractFluid;
        public string TypeLabel { get; init; } = "WEB";
        public string Description { get; init; } = "";
        public CheckBox Check { get; set; } = null!;
        public System.Windows.Controls.TextBlock StatusText { get; set; } = null!;
    }

    private void ShowBatchUploadDialog(IReadOnlyList<WallpaperItem>? preselectedItems = null)
    {
        var win = CreateDiscoverDialogWindow("Batch Publish to Community Discover", 600, 680);

        var queue = new List<BatchQueueEntry>();
        var queuePanel = new StackPanel();
        CancellationTokenSource? batchCts = null;

        void AddQueueRow(BatchQueueEntry entry)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 6),
                BorderThickness = new Thickness(1)
            };
            row.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
            row.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

            var dock = new DockPanel();
            var statusTb = new System.Windows.Controls.TextBlock
            {
                Text = "Ready",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            statusTb.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            DockPanel.SetDock(statusTb, Dock.Right);
            dock.Children.Add(statusTb);

            var chk = new CheckBox
            {
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            DockPanel.SetDock(chk, Dock.Left);
            dock.Children.Add(chk);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = entry.Title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = $"{entry.TypeLabel} • {entry.Category} • {(entry.LibraryItem is not null ? "From Library" : Path.GetFileName(entry.LocalFilePath))}",
                FontSize = 11,
                Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            dock.Children.Add(info);

            entry.Check = chk;
            entry.StatusText = statusTb;
            row.Child = dock;
            queue.Add(entry);
            queuePanel.Children.Add(row);
        }

        if (preselectedItems is not null)
        {
            foreach (var item in preselectedItems)
            {
                if (item.Type == WallpaperType.Application || item.Type == WallpaperType.WebUrl) continue;
                if (string.IsNullOrWhiteSpace(item.FolderPath) || !Directory.Exists(item.FolderPath)) continue;

                AddQueueRow(new BatchQueueEntry
                {
                    LibraryItem = item,
                    Title = item.Title,
                    Category = item.Category,
                    Description = item.Description ?? "",
                    TypeLabel = item.Type switch
                    {
                        WallpaperType.Video => "VIDEO",
                        WallpaperType.Gif => "GIF",
                        WallpaperType.Image => "PHOTO",
                        _ => "WEB"
                    }
                });
            }
        }

        // Creator Profile Strip + Anonymous Toggle
        var creatorStrip = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 10),
            BorderThickness = new Thickness(1)
        };
        creatorStrip.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        creatorStrip.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

        void RefreshStrip()
        {
            var cur = _services.Discover.CurrentCreator;
            var d = new DockPanel();
            if (cur.IsSignedInWithGoogle)
            {
                var editBtn = new Wpf.Ui.Controls.Button
                {
                    Appearance = ControlAppearance.Secondary,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 5, 10, 5),
                    Content = "Edit Profile"
                };
                editBtn.Click += (_, _) => { ShowEditMyProfileDialog(); RefreshStrip(); };
                DockPanel.SetDock(editBtn, Dock.Right);
                d.Children.Add(editBtn);

                var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var av = BuildCircularAvatar(cur.PhotoUrl, 28);
                av.Margin = new Thickness(0, 0, 10, 0);
                left.Children.Add(av);
                left.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = $"Publishing as {cur.DisplayName}",
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                });
                d.Children.Add(left);
            }
            else
            {
                var gBtn = new Wpf.Ui.Controls.Button
                {
                    Appearance = ControlAppearance.Primary,
                    Foreground = Brushes.White,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12, 6, 12, 6),
                    Content = "Sign in with Google"
                };
                gBtn.Click += async (_, _) =>
                {
                    gBtn.IsEnabled = false;
                    gBtn.Content = "Waiting...";
                    if (await TriggerGoogleSignInFlowAsync(openProfileEditorIfNew: false)) RefreshStrip();
                    else { gBtn.IsEnabled = true; gBtn.Content = "Sign in with Google"; }
                };
                DockPanel.SetDock(gBtn, Dock.Right);
                d.Children.Add(gBtn);
                d.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = "Sign in with Google to attach your Creator Profile (or publish as guest/anonymous).",
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
                    Margin = new Thickness(0, 0, 10, 0)
                });
            }
            creatorStrip.Child = d;
        }
        RefreshStrip();

        var publishAnonCheck = new CheckBox
        {
            Content = "Publish all anonymously (hide my name, avatar & social link)",
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 10)
        };
        publishAnonCheck.Checked += (_, _) => creatorStrip.Opacity = 0.55;
        publishAnonCheck.Unchecked += (_, _) => creatorStrip.Opacity = 1.0;

        // Category override & Add Files controls
        var catOverrideCombo = new ComboBox { Width = 220 };
        catOverrideCombo.Items.Add("Keep each wallpaper's category");
        foreach (var c in WallpaperCategories.StandardCategories) catOverrideCombo.Items.Add(c);
        catOverrideCombo.SelectedIndex = 0;

        var addFilesBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 6, 12, 6),
            Content = "+ Add Files..."
        };

        var countLabel = new System.Windows.Controls.TextBlock
        {
            Text = $"{queue.Count} wallpaper{(queue.Count == 1 ? "" : "s")} queued",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush")
        };

        addFilesBtn.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Multiple Wallpapers to Publish",
                Multiselect = true,
                Filter = "Supported Wallpapers|*.zip;*.mp4;*.webm;*.mkv;*.mov;*.gif;*.webp;*.png;*.jpg;*.jpeg;*.html;*.htm"
            };
            if (dlg.ShowDialog() != true) return;
            foreach (var f in dlg.FileNames)
            {
                var title = Path.GetFileNameWithoutExtension(f).Replace('_', ' ').Replace('-', ' ').Trim();
                if (string.IsNullOrWhiteSpace(title)) title = "Wallpaper";
                AddQueueRow(new BatchQueueEntry
                {
                    LocalFilePath = f,
                    Title = title,
                    Category = WallpaperCategories.InferDefaultCategory(title, title, "", WallpaperType.Web),
                    TypeLabel = DiscoverService.InferTypeLabelFromFile(f)
                });
            }
            countLabel.Text = $"{queue.Count} wallpaper{(queue.Count == 1 ? "" : "s")} queued";
        };

        var toolbarDock = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var rightTools = new StackPanel { Orientation = Orientation.Horizontal };
        rightTools.Children.Add(catOverrideCombo);
        addFilesBtn.Margin = new Thickness(8, 0, 0, 0);
        rightTools.Children.Add(addFilesBtn);
        DockPanel.SetDock(rightTools, Dock.Right);
        toolbarDock.Children.Add(rightTools);
        toolbarDock.Children.Add(countLabel);

        var listScroll = new ScrollViewer
        {
            Height = 250,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = queuePanel,
            Margin = new Thickness(0, 0, 0, 12)
        };

        var progressPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
        var overallLabel = new System.Windows.Controls.TextBlock { Text = "Preparing...", FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
        var overallBar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 100, Value = 0 };
        progressPanel.Children.Add(overallLabel);
        progressPanel.Children.Add(overallBar);

        var startBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Primary,
            Foreground = Brushes.White,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(18, 8, 18, 8),
            Content = "Publish All Selected"
        };
        var cancelBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(0, 0, 8, 0),
            Content = "Close"
        };

        startBtn.Click += async (_, _) =>
        {
            var selected = queue.Where(q => q.Check.IsChecked == true).ToList();
            if (selected.Count == 0)
            {
                _mainWindow.ShowToast("Nothing selected", "Check at least one wallpaper or click \"+ Add Files...\" first.", SymbolRegular.Warning24);
                return;
            }

            startBtn.IsEnabled = false;
            addFilesBtn.IsEnabled = false;
            catOverrideCombo.IsEnabled = false;
            publishAnonCheck.IsEnabled = false;
            foreach (var q in queue) q.Check.IsEnabled = false;

            progressPanel.Visibility = Visibility.Visible;
            batchCts = new CancellationTokenSource();
            var ct = batchCts.Token;

            string? forcedCategory = catOverrideCombo.SelectedIndex > 0 ? catOverrideCombo.SelectedItem as string : null;
            bool anon = publishAnonCheck.IsChecked == true;
            string? mpvExe = _services.Mpv.FindMpvExecutable();

            int succeeded = 0;
            int failed = 0;

            try
            {
                for (int i = 0; i < selected.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var entry = selected[i];
                    string? tempZip = null;
                    try
                    {
                        entry.StatusText.Text = "Packing...";
                        overallLabel.Text = $"Publishing {i + 1} / {selected.Count}: \"{entry.Title}\"...";

                        string filePath;
                        string? previewPath = null;
                        if (entry.LibraryItem is not null)
                        {
                            var packed = await Task.Run(() => DiscoverService.PackageLibraryWallpaperForUpload(entry.LibraryItem), ct);
                            tempZip = packed.ZipPath;
                            filePath = packed.ZipPath;
                            previewPath = packed.PreviewPath;
                        }
                        else
                        {
                            filePath = entry.LocalFilePath!;
                        }

                        var req = new DiscoverUploadRequest
                        {
                            Title = entry.Title,
                            Author = anon ? "Anonymous" : (_services.Discover.CurrentCreator.IsSignedInWithGoogle ? _services.Discover.CurrentCreator.DisplayName : "Anonymous"),
                            Category = forcedCategory ?? entry.Category,
                            TypeLabel = entry.TypeLabel,
                            Description = entry.Description,
                            LocalWallpaperFilePath = filePath,
                            LocalPreviewImagePath = previewPath,
                            MpvExecutablePath = mpvExe,
                            PublishAnonymously = anon
                        };

                        int capturedIndex = i;
                        var itemProg = new Progress<DiscoverUploadProgress>(p =>
                        {
                            entry.StatusText.Text = $"{p.Percent:0}%";
                            double overall = ((capturedIndex + (p.Percent / 100.0)) / selected.Count) * 100.0;
                            overallBar.Value = Math.Clamp(overall, 0, 100);
                            overallLabel.Text = $"Publishing {capturedIndex + 1} / {selected.Count}: \"{entry.Title}\" — {p.Status}";
                        });

                        await _services.Discover.UploadAndPublishAsync(req, itemProg, ct);
                        succeeded++;
                        entry.StatusText.Text = "Published ✓";
                        entry.StatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                    }
                    catch (OperationCanceledException)
                    {
                        entry.StatusText.Text = "Cancelled";
                        throw;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        entry.StatusText.Text = "Failed";
                        entry.StatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                        entry.StatusText.ToolTip = ex.Message;
                    }
                    finally
                    {
                        if (!string.IsNullOrWhiteSpace(tempZip))
                        {
                            try { File.Delete(tempZip); } catch { }
                        }
                    }
                }

                overallBar.Value = 100;
                overallLabel.Text = failed == 0
                    ? $"All {succeeded} wallpapers published live to Discover!"
                    : $"Published {succeeded} wallpapers ({failed} failed — hover 'Failed' for details).";

                _mainWindow.ShowToast(
                    "Batch publish complete",
                    $"Published {succeeded} of {selected.Count} wallpapers to Community Discover.",
                    SymbolRegular.CheckmarkCircle24);

                _ = LoadCatalogAsync(silent: false);
                if (failed == 0) win.Close();
            }
            catch (OperationCanceledException)
            {
                overallLabel.Text = $"Cancelled after publishing {succeeded} wallpaper(s).";
                if (succeeded > 0) _ = LoadCatalogAsync(silent: false);
            }
            finally
            {
                batchCts?.Dispose();
                batchCts = null;
                startBtn.IsEnabled = true;
                addFilesBtn.IsEnabled = true;
                catOverrideCombo.IsEnabled = true;
                publishAnonCheck.IsEnabled = true;
                foreach (var q in queue) q.Check.IsEnabled = true;
            }
        };

        cancelBtn.Click += (_, _) => { batchCts?.Cancel(); win.Close(); };
        win.Closing += (_, _) => batchCts?.Cancel();

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(startBtn);

        var body = new StackPanel { Margin = new Thickness(24, 34, 24, 20) };
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Batch Publish to Discover",
            FontFamily = (FontFamily)FindResource("FluentDisplayFont"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold
        });
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Upload multiple wallpapers from your Library or PC in one go. Previews are auto-extracted and executables are blocked.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
            Margin = new Thickness(0, 3, 0, 12)
        });
        body.Children.Add(creatorStrip);
        body.Children.Add(publishAnonCheck);
        body.Children.Add(toolbarDock);
        body.Children.Add(listScroll);
        body.Children.Add(progressPanel);
        body.Children.Add(btnRow);

        win.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
        win.ShowDialog();
    }
}
