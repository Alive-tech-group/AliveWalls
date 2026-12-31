using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AliveWall.Core.Models;
using AliveWall.Core.Services;
using Wpf.Ui.Controls;

namespace AliveWall.App.Views;

public partial class DiscoverPage
{
    private void UpdateCreatorHeaderUi(CreatorAuthState state)
    {
        if (state.IsSignedInWithGoogle)
        {
            string baseName = string.IsNullOrWhiteSpace(state.DisplayName) ? "My Profile" : state.DisplayName;
            ProfileBtnText.Text = _services.Discover.IsAdminModerator ? $"{baseName} • Admin" : baseName;
            ProfileBtn.ToolTip = _services.Discover.IsAdminModerator
                ? "Admin Moderator • Edit your Creator Profile, manage Discover content, or sign out"
                : "Edit your Creator Profile, add social media links, or sign out";

            if (!string.IsNullOrWhiteSpace(state.PhotoUrl))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 48;
                    bmp.UriSource = new Uri(state.PhotoUrl, UriKind.Absolute);
                    bmp.EndInit();
                    ProfileAvatarImg.Source = bmp;
                    ProfileAvatarClip.Visibility = Visibility.Visible;
                    ProfileIcon.Visibility = Visibility.Collapsed;
                }
                catch
                {
                    ProfileAvatarClip.Visibility = Visibility.Collapsed;
                    ProfileIcon.Visibility = Visibility.Visible;
                }
            }
            else
            {
                ProfileAvatarClip.Visibility = Visibility.Collapsed;
                ProfileIcon.Visibility = Visibility.Visible;
            }
        }
        else
        {
            ProfileBtnText.Text = "Sign in with Google";
            ProfileBtn.ToolTip = "Sign in with Google to create your Creator Profile & add social media links";
            ProfileAvatarClip.Visibility = Visibility.Collapsed;
            ProfileIcon.Visibility = Visibility.Visible;
        }
    }

    private async void ProfileBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_services.Discover.CurrentCreator.IsSignedInWithGoogle)
        {
            ShowEditMyProfileDialog();
            return;
        }

        await TriggerGoogleSignInFlowAsync(openProfileEditorIfNew: true);
    }

    private async Task<bool> TriggerGoogleSignInFlowAsync(bool openProfileEditorIfNew)
    {
        ProfileBtn.IsEnabled = false;
        var prevLabel = ProfileBtnText.Text;
        ProfileBtnText.Text = "Waiting for Google...";
        try
        {
            var state = await _services.Discover.SignInWithGoogleAsync();
            UpdateCreatorHeaderUi(state);
            _mainWindow.ShowToast(
                "Signed in with Google",
                $"Welcome, {state.DisplayName}! Your Creator Profile is ready.",
                SymbolRegular.CheckmarkCircle24);

            // Bring AliveWall back to foreground after browser callback
            _mainWindow.Activate();

            if (openProfileEditorIfNew && string.IsNullOrWhiteSpace(state.Profile?.SocialUrl))
                ShowEditMyProfileDialog();

            return true;
        }
        catch (OperationCanceledException)
        {
            ProfileBtnText.Text = prevLabel;
            return false;
        }
        catch (Exception ex)
        {
            ProfileBtnText.Text = prevLabel;
            _mainWindow.ShowToast("Google Sign-In failed", ex.Message, SymbolRegular.ErrorCircle24);
            return false;
        }
        finally
        {
            ProfileBtn.IsEnabled = true;
            UpdateCreatorHeaderUi(_services.Discover.CurrentCreator);
        }
    }

    private FluentWindow CreateDiscoverDialogWindow(string title, double width, double height) => new()
    {
        Title = title,
        Width = width,
        Height = height,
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

    private void ShowEditMyProfileDialog()
    {
        var state = _services.Discover.CurrentCreator;
        if (!state.IsSignedInWithGoogle) return;

        var profile = state.Profile ?? new CreatorProfile
        {
            Uid = state.Uid,
            DisplayName = state.DisplayName,
            PhotoUrl = state.PhotoUrl
        };

        var win = CreateDiscoverDialogWindow("My Creator Profile", 500, 560);

        var avatarBorder = BuildCircularAvatar(profile.PhotoUrl, 56);
        var myUploadsCount = _allEntries.Count(e => string.Equals(e.AuthorUid, state.Uid, StringComparison.Ordinal));

        var headerDock = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(avatarBorder, Dock.Left);
        headerDock.Children.Add(avatarBorder);

        var headerInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        headerInfo.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Creator Profile",
            FontFamily = (FontFamily)FindResource("FluentDisplayFont"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold
        });
        headerInfo.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = $"Signed in with Google • {myUploadsCount} published wallpaper{(myUploadsCount == 1 ? "" : "s")}",
            FontSize = 12,
            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush")
        });
        headerDock.Children.Add(headerInfo);

        var nameBox = new Wpf.Ui.Controls.TextBox
        {
            Text = profile.DisplayName,
            PlaceholderText = "Your public creator name (e.g. Mas_7er)",
            Margin = new Thickness(0, 4, 0, 10)
        };
        var handleBox = new Wpf.Ui.Controls.TextBox
        {
            Text = profile.Handle,
            PlaceholderText = "@username (optional)",
            Margin = new Thickness(0, 4, 0, 10)
        };
        var bioBox = new Wpf.Ui.Controls.TextBox
        {
            Text = profile.Bio,
            PlaceholderText = "Short bio about the wallpapers you make (optional)...",
            Margin = new Thickness(0, 4, 0, 10)
        };

        var socialCombo = new ComboBox { Margin = new Thickness(0, 4, 8, 10) };
        socialCombo.Items.Add("None");
        foreach (var p in CreatorProfile.SupportedSocialPlatforms)
            socialCombo.Items.Add(p);
        int socIdx = string.IsNullOrWhiteSpace(profile.SocialLabel)
            ? 0
            : Math.Max(0, socialCombo.Items.IndexOf(profile.SocialLabel));
        socialCombo.SelectedIndex = socIdx;

        var socialUrlBox = new Wpf.Ui.Controls.TextBox
        {
            Text = profile.SocialUrl,
            PlaceholderText = "@username or https://t.me/username",
            Margin = new Thickness(0, 4, 0, 10)
        };

        void UpdateSocialPlaceholder()
        {
            var sel = socialCombo.SelectedItem as string ?? "None";
            socialUrlBox.IsEnabled = sel != "None";
            socialUrlBox.PlaceholderText = sel switch
            {
                "Telegram" => "@username or https://t.me/username",
                "GitHub" => "username or https://github.com/username",
                "YouTube" => "@channel or https://youtube.com/@channel",
                "X / Twitter" => "@handle or https://x.com/handle",
                "Instagram" => "@handle or https://instagram.com/handle",
                "TikTok" => "@user or https://tiktok.com/@user",
                "Discord" => "invite-code or https://discord.gg/...",
                "Website" => "https://your-site.com",
                _ => "Select a platform first"
            };
        }
        socialCombo.SelectionChanged += (_, _) => UpdateSocialPlaceholder();
        UpdateSocialPlaceholder();

        var socialGrid = new Grid();
        socialGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(145) });
        socialGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var socPlatStack = new StackPanel();
        socPlatStack.Children.Add(MakeFieldLabel("Social Media"));
        socPlatStack.Children.Add(socialCombo);
        var socLinkStack = new StackPanel();
        socLinkStack.Children.Add(MakeFieldLabel("Handle or Link"));
        socLinkStack.Children.Add(socialUrlBox);
        Grid.SetColumn(socLinkStack, 1);
        socialGrid.Children.Add(socPlatStack);
        socialGrid.Children.Add(socLinkStack);

        var errText = new System.Windows.Controls.TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113)),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 2, 0, 8)
        };

        var signOutBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(12, 8, 12, 8),
            Content = "Sign Out"
        };
        var cancelBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(0, 0, 8, 0),
            Content = "Cancel"
        };
        var saveBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Primary,
            Foreground = Brushes.White,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(18, 8, 18, 8),
            Content = "Save Profile"
        };

        signOutBtn.Click += (_, _) =>
        {
            _services.Discover.SignOutGoogle();
            UpdateCreatorHeaderUi(CreatorAuthState.Guest);
            _mainWindow.ShowToast("Signed out", "You signed out of your Google Creator Profile.");
            win.Close();
        };
        cancelBtn.Click += (_, _) => win.Close();

        saveBtn.Click += async (_, _) =>
        {
            errText.Visibility = Visibility.Collapsed;
            saveBtn.IsEnabled = false;
            saveBtn.Content = "Saving...";
            try
            {
                var chosenPlatform = socialCombo.SelectedItem as string;
                if (chosenPlatform == "None") chosenPlatform = "";

                var updated = await _services.Discover.SaveCreatorProfileAsync(new CreatorProfile
                {
                    Uid = state.Uid,
                    DisplayName = nameBox.Text,
                    Handle = handleBox.Text,
                    Bio = bioBox.Text,
                    PhotoUrl = profile.PhotoUrl,
                    SocialLabel = chosenPlatform ?? "",
                    SocialUrl = string.IsNullOrEmpty(chosenPlatform) ? "" : socialUrlBox.Text
                });

                UpdateCreatorHeaderUi(_services.Discover.CurrentCreator);
                _mainWindow.ShowToast(
                    "Profile saved",
                    string.IsNullOrWhiteSpace(updated.SocialLabel)
                        ? $"Your Creator Profile \"{updated.DisplayName}\" is live!"
                        : $"Saved \"{updated.DisplayName}\" with {updated.SocialLabel} linked.",
                    SymbolRegular.CheckmarkCircle24);
                win.Close();
            }
            catch (Exception ex)
            {
                errText.Text = ex.Message;
                errText.Visibility = Visibility.Visible;
                saveBtn.IsEnabled = true;
                saveBtn.Content = "Save Profile";
            }
        };

        var actionDock = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(signOutBtn, Dock.Left);
        actionDock.Children.Add(signOutBtn);
        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        rightBtns.Children.Add(cancelBtn);
        rightBtns.Children.Add(saveBtn);
        actionDock.Children.Add(rightBtns);

        var body = new StackPanel { Margin = new Thickness(24, 36, 24, 20) };
        body.Children.Add(headerDock);
        body.Children.Add(MakeFieldLabel("Display Name"));
        body.Children.Add(nameBox);
        body.Children.Add(MakeFieldLabel("Handle (optional)"));
        body.Children.Add(handleBox);
        body.Children.Add(MakeFieldLabel("Bio (optional)"));
        body.Children.Add(bioBox);
        body.Children.Add(socialGrid);
        body.Children.Add(errText);
        body.Children.Add(actionDock);

        win.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
        win.ShowDialog();
    }

    private void ShowCreatorProfileDialog(DiscoverWallpaperEntry sourceEntry)
    {
        var win = CreateDiscoverDialogWindow(sourceEntry.Author, 540, 520);

        var avatarHolder = new ContentControl { Content = BuildCircularAvatar(sourceEntry.AuthorPhotoUrl, 60) };
        var nameText = new System.Windows.Controls.TextBlock
        {
            Text = sourceEntry.Author,
            FontFamily = (FontFamily)FindResource("FluentDisplayFont"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold
        };
        var handleText = new System.Windows.Controls.TextBlock
        {
            Text = sourceEntry.IsVerifiedCreator ? "Verified Google Creator" : "Community Contributor",
            FontSize = 12,
            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush")
        };
        var bioText = new System.Windows.Controls.TextBlock
        {
            Text = "",
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var socialBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Primary,
            Foreground = Brushes.White,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 12, 8, 0),
            Visibility = Visibility.Collapsed
        };
        string activeSocialUrl = sourceEntry.AuthorSocialUrl ?? "";
        void ApplySocialButton(string? label, string? url)
        {
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                socialBtn.Visibility = Visibility.Collapsed;
                return;
            }
            activeSocialUrl = url;
            string niceLabel = string.IsNullOrWhiteSpace(label) ? "Social Link" : label;
            socialBtn.Content = $"Open {niceLabel}";
            socialBtn.ToolTip = url;
            socialBtn.Visibility = Visibility.Visible;
        }
        socialBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(activeSocialUrl))
            {
                try { Process.Start(new ProcessStartInfo(activeSocialUrl) { UseShellExecute = true }); } catch { }
            }
        };
        ApplySocialButton(sourceEntry.AuthorSocialLabel, sourceEntry.AuthorSocialUrl);

        var editOwnBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Secondary,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(0, 12, 0, 0),
            Content = "Edit My Profile",
            Visibility = !string.IsNullOrWhiteSpace(sourceEntry.AuthorUid) &&
                         string.Equals(sourceEntry.AuthorUid, _services.Discover.CurrentCreator.Uid, StringComparison.Ordinal)
                ? Visibility.Visible
                : Visibility.Collapsed
        };
        editOwnBtn.Click += (_, _) =>
        {
            win.Close();
            ShowEditMyProfileDialog();
        };

        var headerDock = new DockPanel();
        DockPanel.SetDock(avatarHolder, Dock.Left);
        headerDock.Children.Add(avatarHolder);
        var infoCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        infoCol.Children.Add(nameText);
        infoCol.Children.Add(handleText);
        headerDock.Children.Add(infoCol);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
        btnRow.Children.Add(socialBtn);
        btnRow.Children.Add(editOwnBtn);

        // Fetch live CreatorProfile from Firestore only for non-anonymous verified creators (protects anonymous privacy!)
        bool isAnonymousPost = !sourceEntry.IsVerifiedCreator &&
                               string.Equals(sourceEntry.Author, "Anonymous", StringComparison.OrdinalIgnoreCase);
        if (!isAnonymousPost && !string.IsNullOrWhiteSpace(sourceEntry.AuthorUid))
        {
            _ = Task.Run(async () =>
            {
                var remote = await _services.Discover.GetCreatorProfileAsync(sourceEntry.AuthorUid);
                if (remote is null) return;
                await Dispatcher.InvokeAsync(() =>
                {
                    nameText.Text = remote.DisplayName;
                    handleText.Text = string.IsNullOrWhiteSpace(remote.Handle)
                        ? "Verified Google Creator"
                        : $"{remote.Handle} • Verified Google Creator";
                    if (!string.IsNullOrWhiteSpace(remote.PhotoUrl))
                        avatarHolder.Content = BuildCircularAvatar(remote.PhotoUrl, 60);
                    if (!string.IsNullOrWhiteSpace(remote.Bio))
                    {
                        bioText.Text = remote.Bio;
                        bioText.Visibility = Visibility.Visible;
                    }
                    ApplySocialButton(remote.SocialLabel, remote.SocialUrl);
                });
            });
        }

        // Creator's published wallpapers list
        var creatorUploads = _allEntries
            .Where(e => (!string.IsNullOrWhiteSpace(sourceEntry.AuthorUid) &&
                         string.Equals(e.AuthorUid, sourceEntry.AuthorUid, StringComparison.Ordinal)) ||
                        (string.IsNullOrWhiteSpace(sourceEntry.AuthorUid) &&
                         string.Equals(e.Author, sourceEntry.Author, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var uploadsList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var item in creatorUploads)
        {
            var rowCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 9, 10, 9),
                Margin = new Thickness(0, 0, 0, 8),
                BorderThickness = new Thickness(1)
            };
            rowCard.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
            rowCard.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

            var rowDock = new DockPanel();
            var dlBtn = new Wpf.Ui.Controls.Button
            {
                Appearance = ControlAppearance.Primary,
                Foreground = Brushes.White,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 5, 12, 5),
                Content = "Install"
            };
            var captured = item;
            dlBtn.Click += async (_, _) => await InstallDiscoverEntryAsync(captured, dlBtn);
            DockPanel.SetDock(dlBtn, Dock.Right);
            rowDock.Children.Add(dlBtn);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            titleStack.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = item.Title,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            titleStack.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = $"{item.TypeLabel} • {item.Category}" + (string.IsNullOrWhiteSpace(item.SizeLabel) ? "" : $" • {item.SizeLabel}"),
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextFillColorSecondaryBrush")
            });
            rowDock.Children.Add(titleStack);
            rowCard.Child = rowDock;
            uploadsList.Children.Add(rowCard);
        }

        var body = new StackPanel { Margin = new Thickness(24, 36, 24, 20) };
        body.Children.Add(headerDock);
        body.Children.Add(bioText);
        body.Children.Add(btnRow);
        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = $"PUBLISHED WALLPAPERS ({creatorUploads.Count})",
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
            Margin = new Thickness(0, 18, 0, 2)
        });
        body.Children.Add(uploadsList);

        win.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
        win.ShowDialog();
    }

    private Border BuildCircularAvatar(string? photoUrl, double size)
    {
        var border = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2.0),
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromRgb(42, 46, 84))
        };

        if (!string.IsNullOrWhiteSpace(photoUrl) && Uri.TryCreate(photoUrl, UriKind.Absolute, out var uri))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = (int)Math.Ceiling(size * 2);
                bmp.UriSource = uri;
                bmp.EndInit();
                border.Child = new System.Windows.Controls.Image { Source = bmp, Stretch = Stretch.UniformToFill };
                return border;
            }
            catch { }
        }

        border.Child = new SymbolIcon
        {
            Symbol = SymbolRegular.Person24,
            FontSize = size * 0.52,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        return border;
    }

    private async Task ConfirmAndDeleteMyUploadAsync(DiscoverWallpaperEntry entry)
    {
        bool confirmed = Helpers.FluentDialog.Confirm(
            _mainWindow,
            "Delete Published Wallpaper",
            $"Delete \"{entry.Title}\" from AliveWall Discover?\n\nThis removes it from Discover for everyone.",
            confirmText: "Delete",
            cancelText: "Cancel",
            tone: Helpers.FluentDialogTone.Danger);

        if (!confirmed) return;

        try
        {
            await _services.Discover.DeleteMyWallpaperAsync(entry.Id);
            _mainWindow.ShowToast("Deleted", $"\"{entry.Title}\" was removed from Discover.", SymbolRegular.Delete24);
            _ = LoadCatalogAsync(silent: false);
        }
        catch (Exception ex)
        {
            _mainWindow.ShowToast("Delete failed", ex.Message, SymbolRegular.ErrorCircle24);
        }
    }
}
