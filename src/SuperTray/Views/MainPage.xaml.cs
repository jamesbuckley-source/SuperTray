using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SuperTray.Core.Models;
using SuperTray.Services;
using SuperTray.ViewModels;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.ViewManagement;
using WinRT.Interop;

namespace SuperTray.Views;

/// <summary>
/// Primary UI page hosting the custom titlebar content, tray icon catalog, dialogs, file pickers, and H.NotifyIcon TaskbarIcon.
/// </summary>
public sealed partial class MainPage : Page
{
    private readonly UISettings _uiSettings = new();

    private MainWindow? _ownerWindow;
    private bool _trayIconCreated;
    private bool _isSyncingSortCombo;

    public MainPage()
    {
        RestoreWindowCommand = new RelayCommand(RestoreFromTray);
        CleanStaleFromTrayCommand = new AsyncRelayCommand(CleanStaleFromTrayAsync);
        ToggleBackgroundGuardCommand = new RelayCommand(ToggleBackgroundGuard);
        CheckForUpdatesFromTrayCommand = new AsyncRelayCommand(CheckForUpdatesFromTrayAsync);
        ExitApplicationCommand = new RelayCommand(RequestExit);

        InitializeComponent();
    }

    public MainViewModel ViewModel { get; private set; } = null!;

    public UIElement TitleBarElement => AppTitleBar;

    public IRelayCommand RestoreWindowCommand { get; }
    public IAsyncRelayCommand CleanStaleFromTrayCommand { get; }
    public IRelayCommand ToggleBackgroundGuardCommand { get; }
    public IAsyncRelayCommand CheckForUpdatesFromTrayCommand { get; }
    public IRelayCommand ExitApplicationCommand { get; }

    public void AttachWindow(MainWindow ownerWindow, MainViewModel viewModel)
    {
        _ownerWindow = ownerWindow ?? throw new ArgumentNullException(nameof(ownerWindow));
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

        LoadLocalImageAssets();
        UpdateTrayContextMenuSizing();

        _uiSettings.TextScaleFactorChanged -= OnTextScaleFactorChanged;
        _uiSettings.TextScaleFactorChanged += OnTextScaleFactorChanged;

        ViewModel.ThemeChanged -= OnViewModelThemeChanged;
        ViewModel.ThemeChanged += OnViewModelThemeChanged;

        ViewModel.BackgroundModeChanged -= OnViewModelBackgroundModeChanged;
        ViewModel.BackgroundModeChanged += OnViewModelBackgroundModeChanged;

        ViewModel.PortableUpdateExitRequested -= OnPortableUpdateExitRequested;
        ViewModel.PortableUpdateExitRequested += OnPortableUpdateExitRequested;

        ActualThemeChanged -= OnPageActualThemeChanged;
        ActualThemeChanged += OnPageActualThemeChanged;

        Bindings?.Initialize();
    }

    public async Task InitializeAsync()
    {
        await ViewModel.InitializeAsync(DispatcherQueue);
        ApplyTheme(ViewModel.ThemePreference);
        SyncSortComboSelection();
        UpdateTrayIconVisibility(ViewModel.BackgroundModeEnabled);
    }

    public void EnsureTrayIconCreated()
    {
        if (_trayIconCreated || TrayIcon.IsCreated)
        {
            _trayIconCreated = true;
            return;
        }

        try
        {
            TrayIcon.Visibility = Visibility.Visible;
            TrayIcon.ForceCreate(enablesEfficiencyMode: false);
            _trayIconCreated = true;
        }
        catch
        {
            // Tray icon creation may be deferred until page load or retried if shell is busy.
        }
    }

    public void UpdateTrayIconVisibility(bool backgroundGuardEnabled)
    {
        try
        {
            ShowTrayIcon();
            TrayIcon.ToolTipText = backgroundGuardEnabled
                ? "SuperTray — Background Guard Active"
                : "SuperTray";
        }
        catch
        {
            // Ignore tray icon update errors if shell is unavailable.
        }
    }

    public void ShowTrayIcon()
    {
        if (!_trayIconCreated && !TrayIcon.IsCreated)
        {
            try
            {
                TrayIcon.Visibility = Visibility.Visible;
                TrayIcon.ForceCreate(enablesEfficiencyMode: false);
                _trayIconCreated = true;
            }
            catch
            {
                // Ignore deferred creation failures.
            }
        }
        else
        {
            TrayIcon.Visibility = Visibility.Visible;
        }
    }

    public void DisposeTrayIcon()
    {
        try
        {
            TrayIcon.Dispose();
        }
        catch
        {
            // Ignore tray icon disposal errors during shutdown.
        }
    }

    public void Cleanup()
    {
        _uiSettings.TextScaleFactorChanged -= OnTextScaleFactorChanged;

        if (ViewModel is not null)
        {
            ViewModel.ThemeChanged -= OnViewModelThemeChanged;
            ViewModel.BackgroundModeChanged -= OnViewModelBackgroundModeChanged;
            ViewModel.PortableUpdateExitRequested -= OnPortableUpdateExitRequested;
            ViewModel.Dispose();
        }

        ActualThemeChanged -= OnPageActualThemeChanged;
        DisposeTrayIcon();
    }

    private void OnTextScaleFactorChanged(UISettings sender, object args)
    {
        DispatcherQueue?.TryEnqueue(UpdateTrayContextMenuSizing);
    }

    private void UpdateTrayContextMenuSizing()
    {
        try
        {
            double textScale = Math.Max(1.0, _uiSettings.TextScaleFactor);
            int longestChars = 0;

            foreach (MenuFlyoutItemBase itemBase in TrayContextFlyout.Items)
            {
                if (itemBase is MenuFlyoutItem item && !string.IsNullOrEmpty(item.Text))
                {
                    longestChars = Math.Max(longestChars, item.Text.Length);
                }
            }

            // H.NotifyIcon's SecondWindow host sizes from initial MenuFlyoutItem.DesiredSize before
            // Windows TextScaleFactor expansion is reflected; explicitly scale MinWidth/MinHeight and
            // raise MenuFlyoutPresenter MaxWidth so zoomed system text never clips.
            double targetWidth = Math.Ceiling(Math.Max(240.0, longestChars * 8.5 + 76.0) * textScale);
            double targetItemHeight = Math.Ceiling(36.0 * textScale);
            double maxWidth = Math.Max(targetWidth + 80.0, 800.0);

            foreach (MenuFlyoutItemBase itemBase in TrayContextFlyout.Items)
            {
                if (itemBase is MenuFlyoutItem item)
                {
                    item.MinWidth = targetWidth;
                    item.MinHeight = targetItemHeight;
                }
            }

            var presenterStyle = new Style(typeof(MenuFlyoutPresenter));
            presenterStyle.Setters.Add(new Setter(MinWidthProperty, targetWidth));
            presenterStyle.Setters.Add(new Setter(MaxWidthProperty, maxWidth));
            TrayContextFlyout.MenuFlyoutPresenterStyle = presenterStyle;
        }
        catch
        {
            // Ignore sizing errors if UISettings or flyout is unavailable.
        }
    }

    private void LoadLocalImageAssets()
    {
        try
        {
            if (PackageEnvironment.IsPackaged())
            {
                TitleBarIconImage.Source = new BitmapImage(new Uri("ms-appx:///Assets/Square44x44Logo.targetsize-24_altform-unplated.png"));
                TrayIcon.IconSource = new BitmapImage(new Uri("ms-appx:///Assets/AppIcon.ico"));
                return;
            }

            string logoPath = Path.Combine(
                AppContext.BaseDirectory,
                "Assets",
                "Square44x44Logo.targetsize-24_altform-unplated.png");
            if (File.Exists(logoPath))
            {
                TitleBarIconImage.Source = new BitmapImage(new Uri(logoPath));
            }

            string trayIcoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(trayIcoPath))
            {
                TrayIcon.IconSource = new BitmapImage(new Uri(trayIcoPath));
            }
        }
        catch
        {
            // Ignore asset load errors if icon files are unavailable.
        }
    }

    private void ApplyTheme(AppThemePreference preference)
    {
        RequestedTheme = preference switch
        {
            AppThemePreference.Light => ElementTheme.Light,
            AppThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        _ownerWindow?.UpdateTitleBarCaptionColors(ActualTheme == ElementTheme.Dark);
    }

    private void OnViewModelThemeChanged(object? sender, AppThemePreference theme)
    {
        ApplyTheme(theme);
    }

    private void OnViewModelBackgroundModeChanged(object? sender, bool enabled)
    {
        UpdateTrayIconVisibility(enabled);
    }

    private void OnPortableUpdateExitRequested(object? sender, EventArgs e)
    {
        if (DispatcherQueue is not null && !DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(RequestExit);
        }
        else
        {
            RequestExit();
        }
    }

    private void OnPageActualThemeChanged(FrameworkElement sender, object args)
    {
        _ownerWindow?.UpdateTitleBarCaptionColors(ActualTheme == ElementTheme.Dark);
    }

    private void RestoreFromTray()
    {
        _ownerWindow?.RestoreFromTray();
    }

    private void RequestExit()
    {
        _ownerWindow?.RequestExit();
    }

    private async Task CleanStaleFromTrayAsync()
    {
        if (ViewModel is not null)
        {
            await ViewModel.CleanStaleEntriesCommand.ExecuteAsync(null);
        }
    }

    private async Task CheckForUpdatesFromTrayAsync()
    {
        _ownerWindow?.RestoreFromTray();
        if (ViewModel is not null)
        {
            await ViewModel.CheckForUpdatesCoreAsync(isManual: true);
        }
    }

    private void UpdateInfoBar_CloseButtonClick(InfoBar sender, object args)
    {
        if (ViewModel is not null && !ViewModel.IsDownloadingUpdate)
        {
            ViewModel.SkipAvailableUpdate();
        }
    }

    private void ToggleBackgroundGuard()
    {
        if (ViewModel is null)
        {
            return;
        }

        ViewModel.BackgroundModeEnabled = !ViewModel.BackgroundModeEnabled;
        ViewModel.SaveSettings();
    }

    private void SyncSortComboSelection()
    {
        if (ViewModel is null)
        {
            return;
        }

        _isSyncingSortCombo = true;
        try
        {
            string targetTag = ViewModel.SelectedSort.ToString();
            foreach (object obj in SortComboBox.Items)
            {
                if (obj is ComboBoxItem item &&
                    string.Equals(item.Tag as string, targetTag, StringComparison.OrdinalIgnoreCase))
                {
                    SortComboBox.SelectedItem = item;
                    break;
                }
            }
        }
        finally
        {
            _isSyncingSortCombo = false;
        }
    }

    private void SortComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingSortCombo || ViewModel is null)
        {
            return;
        }

        if (SortComboBox.SelectedItem is ComboBoxItem item &&
            item.Tag is string tag &&
            Enum.TryParse(tag, out TraySortMode sortMode))
        {
            ViewModel.SetSortOrder(sortMode);
        }
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SearchQuery = string.Empty;
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SearchQuery = string.Empty;
        ViewModel.SelectedFilter = TrayFilterMode.All;
    }

    private async void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null)
        {
            return;
        }

        var dialog = new SettingsDialog(ViewModel)
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };

        await dialog.ShowAsync();
    }

    private async void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_ownerWindow is null)
        {
            return;
        }

        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"SuperTray-Backup-{DateTime.Now:yyyyMMdd-HHmmss}",
                DefaultFileExtension = ".json"
            };
            picker.FileTypeChoices.Add("JSON Backup", new List<string> { ".json" });

            nint hwnd = WindowNative.GetWindowHandle(_ownerWindow);
            InitializeWithWindow.Initialize(picker, hwnd);

            StorageFile? file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            string json = ViewModel.ExportSnapshotJson("Manual export");
            await FileIO.WriteTextAsync(file, json);
            ShowInfoStatus($"Exported backup to '{file.Name}'.", isError: false);
        }
        catch (Exception ex)
        {
            ShowInfoStatus($"Failed to export backup: {ex.Message}", isError: true);
        }
    }

    private async void ImportBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_ownerWindow is null)
        {
            return;
        }

        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeFilter.Add(".json");

            nint hwnd = WindowNative.GetWindowHandle(_ownerWindow);
            InitializeWithWindow.Initialize(picker, hwnd);

            StorageFile? file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            bool confirmed = await ShowConfirmationDialogAsync(
                "Restore JSON Backup?",
                $"Restore tray icon visibility and any deleted entries from '{file.Name}'?\n\nSuperTray will save an automatic JSON safety backup before applying changes.",
                "Restore");

            if (!confirmed)
            {
                return;
            }

            string json = await FileIO.ReadTextAsync(file);
            await ViewModel.ImportSnapshotJsonAsync(json, restoreDeletedEntries: true);
        }
        catch (Exception ex)
        {
            ShowInfoStatus($"Failed to import backup: {ex.Message}", isError: true);
        }
    }

    private async void RestoreLatestBackup_Click(object sender, RoutedEventArgs e)
    {
        FileInfo? latest = ViewModel.GetRecentAutoBackups().FirstOrDefault();
        if (latest is null)
        {
            ShowInfoStatus("No automatic backups were found.", isError: false);
            return;
        }

        string localTimestamp = latest.LastWriteTime.ToString("g");
        bool confirmed = await ShowConfirmationDialogAsync(
            "Restore Latest Auto-Backup?",
            $"Restore tray icon settings from '{latest.Name}' (saved {localTimestamp})?\n\nSuperTray will save another automatic JSON safety backup before restoring.",
            "Restore");

        if (!confirmed)
        {
            return;
        }

        await ViewModel.RestoreAutoBackupFileAsync(latest.FullName);
    }

    private void OpenBackupsFolder_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.OpenBackupsFolder();
    }

    private async void CleanStaleEntries_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.StaleCount == 0)
        {
            ShowInfoStatus("No stale entries detected.", isError: false);
            return;
        }

        int count = ViewModel.StaleCount;
        bool confirmed = await ShowConfirmationDialogAsync(
            "Clean Stale Entries (Safe Mode)?",
            $"Remove {count} stale tray {(count == 1 ? "entry" : "entries")} whose executables are missing on ready fixed local drives?\n\nWindows/Store, network, and removable-drive entries remain protected, and an automatic JSON safety backup will be saved first.",
            "Clean Entries");

        if (!confirmed)
        {
            return;
        }

        await ViewModel.CleanStaleEntriesCommand.ExecuteAsync(null);
    }

    private void CardHeader_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (IsDescendantOf<ToggleSwitch>(e.OriginalSource as DependencyObject, sender as DependencyObject) ||
            IsDescendantOf<ButtonBase>(e.OriginalSource as DependencyObject, sender as DependencyObject))
        {
            return;
        }

        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            item.IsExpanded = !item.IsExpanded;
        }
    }

    private void OpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.OpenFileLocation(item);
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.CopyPath(item);
        }
    }

    private void PinShown_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.PinRuleForItem(item, isPromoted: true);
        }
    }

    private void PinHidden_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.PinRuleForItem(item, isPromoted: false);
        }
    }

    private void ClearRule_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.ClearRuleForItem(item);
        }
    }

    private async void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            await ConfirmAndDeleteEntryAsync(item);
        }
    }

    private async void ContextToggleVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            await ViewModel.HandleUserToggleAsync(item, !item.IsPromoted);
        }
    }

    private void ContextPinShown_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.PinRuleForItem(item, isPromoted: true);
        }
    }

    private void ContextPinHidden_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.PinRuleForItem(item, isPromoted: false);
        }
    }

    private void ContextClearRule_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.ClearRuleForItem(item);
        }
    }

    private void ContextOpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.OpenFileLocation(item);
        }
    }

    private void ContextCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            ViewModel.CopyPath(item);
        }
    }

    private async void ContextDeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (GetItemFromSender(sender) is TrayIconItemViewModel item)
        {
            await ConfirmAndDeleteEntryAsync(item);
        }
    }

    private async Task ConfirmAndDeleteEntryAsync(TrayIconItemViewModel item)
    {
        bool confirmed = await ShowConfirmationDialogAsync(
            "Delete Registry Entry?",
            $"Delete '{item.AppName}' ({item.SubKeyName}) from the Windows tray registry?\n\nAn automatic JSON safety backup will be saved first.",
            "Delete");

        if (!confirmed)
        {
            return;
        }

        await ViewModel.DeleteEntryAsync(item);
    }

    private async Task<bool> ShowConfirmationDialogAsync(string title, string message, string primaryButtonText)
    {
        if (XamlRoot is null)
        {
            return false;
        }

        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = primaryButtonText,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };

        ContentDialogResult result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary;
    }

    private void ShowInfoStatus(string message, bool isError)
    {
        ViewModel.StatusMessage = message;
        ViewModel.IsStatusError = isError;
        ViewModel.IsStatusOpen = !string.IsNullOrWhiteSpace(message);
    }

    private static TrayIconItemViewModel? GetItemFromSender(object sender)
    {
        if (sender is FrameworkElement element)
        {
            if (element.Tag is TrayIconItemViewModel tagged)
            {
                return tagged;
            }

            if (element.DataContext is TrayIconItemViewModel ctx)
            {
                return ctx;
            }
        }

        return null;
    }

    private static bool IsDescendantOf<T>(DependencyObject? source, DependencyObject? stopAt)
        where T : DependencyObject
    {
        DependencyObject? current = source;
        while (current is not null && !ReferenceEquals(current, stopAt))
        {
            if (current is T)
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }
}
