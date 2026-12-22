using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SuperTray.Core.Models;
using SuperTray.ViewModels;
using SuperTray.Views;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace SuperTray;

/// <summary>
/// Main application window hosting the tray icon catalog, custom titlebar, system tray icon, and backup/settings dialogs.
/// </summary>
public sealed partial class MainWindow : Window
{
    private const int DefaultLogicalWidth = 780;
    private const int DefaultLogicalHeight = 700;
    private const int MinimumLogicalWidth = 620;
    private const int MinimumLogicalHeight = 520;

    private bool _isExiting;
    private bool _trayIconCreated;
    private bool _isSyncingSortCombo;

    public MainWindow()
        : this(new MainViewModel())
    {
    }

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

        RestoreWindowCommand = new RelayCommand(RestoreFromTray);
        CleanStaleFromTrayCommand = new AsyncRelayCommand(CleanStaleFromTrayAsync);
        ToggleBackgroundGuardCommand = new RelayCommand(ToggleBackgroundGuard);
        ExitApplicationCommand = new RelayCommand(ExitApplication);

        InitializeComponent();

        ConfigureWindowChromeAndSizing();
        LoadLocalImageAssets();

        ViewModel.ThemeChanged += OnViewModelThemeChanged;
        RootGrid.ActualThemeChanged += OnRootGridActualThemeChanged;
        AppWindow.Closing += OnAppWindowClosing;
        Closed += OnWindowClosed;
    }

    public MainViewModel ViewModel { get; }

    public IRelayCommand RestoreWindowCommand { get; }
    public IAsyncRelayCommand CleanStaleFromTrayCommand { get; }
    public IRelayCommand ToggleBackgroundGuardCommand { get; }
    public IRelayCommand ExitApplicationCommand { get; }

    public async Task InitializeAsync()
    {
        await ViewModel.InitializeAsync(DispatcherQueue);
        ApplyTheme(ViewModel.ThemePreference);
        SyncSortComboSelection();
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
            // Tray icon creation may be deferred until window load or retried if shell is busy.
        }
    }

    public void RestoreFromTray()
    {
        try
        {
            AppWindow.Show();
            if (AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            Activate();
        }
        catch
        {
            Activate();
        }
    }

    private void ConfigureWindowChromeAndSizing()
    {
        Title = "SuperTray";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(icoPath))
        {
            AppWindow.SetIcon(icoPath);
        }

        double scale = GetDpiScale();
        int width = (int)Math.Round(DefaultLogicalWidth * scale);
        int height = (int)Math.Round(DefaultLogicalHeight * scale);
        AppWindow.Resize(new SizeInt32(width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Round(MinimumLogicalWidth * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(MinimumLogicalHeight * scale);
        }
    }

    private void LoadLocalImageAssets()
    {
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

    private double GetDpiScale()
    {
        try
        {
            nint hwnd = WindowNative.GetWindowHandle(this);
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi >= 96)
            {
                return dpi / 96.0;
            }
        }
        catch
        {
            // Fallback to 100% scale if GetDpiForWindow is unavailable.
        }

        return 1.0;
    }

    private void ApplyTheme(AppThemePreference preference)
    {
        RootGrid.RequestedTheme = preference switch
        {
            AppThemePreference.Light => ElementTheme.Light,
            AppThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        UpdateTitleBarCaptionColors();
    }

    private void UpdateTitleBarCaptionColors()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        AppWindowTitleBar titleBar = AppWindow.TitleBar;
        bool isDark = RootGrid.ActualTheme == ElementTheme.Dark;

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        if (isDark)
        {
            titleBar.ButtonForegroundColor = Colors.White;
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonPressedForegroundColor = Colors.White;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(140, 255, 255, 255);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(24, 255, 255, 255);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(40, 255, 255, 255);
        }
        else
        {
            titleBar.ButtonForegroundColor = Color.FromArgb(255, 24, 24, 27);
            titleBar.ButtonHoverForegroundColor = Colors.Black;
            titleBar.ButtonPressedForegroundColor = Colors.Black;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(140, 24, 24, 27);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(18, 0, 0, 0);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(32, 0, 0, 0);
        }
    }

    private void OnViewModelThemeChanged(object? sender, AppThemePreference theme)
    {
        ApplyTheme(theme);
    }

    private void OnRootGridActualThemeChanged(FrameworkElement sender, object args)
    {
        UpdateTitleBarCaptionColors();
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_isExiting && ViewModel.BackgroundModeEnabled && ViewModel.MinimizeToTrayOnClose)
        {
            args.Cancel = true;
            EnsureTrayIconCreated();
            TrayIcon.Visibility = Visibility.Visible;
            AppWindow.Hide();
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        ViewModel.ThemeChanged -= OnViewModelThemeChanged;
        RootGrid.ActualThemeChanged -= OnRootGridActualThemeChanged;
        AppWindow.Closing -= OnAppWindowClosing;
        Closed -= OnWindowClosed;

        try
        {
            TrayIcon.Dispose();
        }
        catch
        {
            // Ignore tray icon disposal errors during shutdown.
        }

        ViewModel.Dispose();
    }

    private void ExitApplication()
    {
        _isExiting = true;

        try
        {
            TrayIcon.Dispose();
        }
        catch
        {
            // Ignore tray icon disposal errors during exit.
        }

        Close();
    }

    private async Task CleanStaleFromTrayAsync()
    {
        await ViewModel.CleanStaleEntriesCommand.ExecuteAsync(null);
    }

    private void ToggleBackgroundGuard()
    {
        ViewModel.BackgroundModeEnabled = !ViewModel.BackgroundModeEnabled;
        ViewModel.SaveSettings();
    }

    private void SyncSortComboSelection()
    {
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
        if (_isSyncingSortCombo)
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
        if (RootGrid.XamlRoot is null)
        {
            return;
        }

        var dialog = new SettingsDialog(ViewModel)
        {
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme
        };

        await dialog.ShowAsync();
    }

    private async void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"SuperTray-Backup-{DateTime.Now:yyyyMMdd-HHmmss}",
                DefaultFileExtension = ".json"
            };
            picker.FileTypeChoices.Add("JSON Backup", new List<string> { ".json" });

            nint hwnd = WindowNative.GetWindowHandle(this);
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
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeFilter.Add(".json");

            nint hwnd = WindowNative.GetWindowHandle(this);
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
        if (RootGrid.XamlRoot is null)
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
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme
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

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
}
