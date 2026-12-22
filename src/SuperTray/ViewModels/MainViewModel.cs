using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using SuperTray.Core.Interfaces;
using SuperTray.Core.Models;
using SuperTray.Core.Services;
using SuperTray.Services;
using Windows.ApplicationModel.DataTransfer;

namespace SuperTray.ViewModels;

/// <summary>
/// Main coordinator ViewModel for SuperTray, orchestrating catalog loading, filtering,
/// rule evaluation, registry monitoring, snapshots/backups, startup registration, and settings.
/// </summary>
public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly ITrayRegistryStore _registryStore;
    private readonly ISettingsStore _settingsStore;
    private readonly KnownFolderPathResolver _pathResolver;
    private readonly TrayCatalogService _catalogService;
    private readonly TrayFilterEngine _filterEngine;
    private readonly TrayRuleEngine _ruleEngine;
    private readonly SnapshotService _snapshotService;
    private readonly RegistryWatcherService _registryWatcher;
    private readonly WindowsIconLoader _iconLoader;
    private readonly StartupRegistrationService _startupRegistrationService;
    private readonly AppUpdateService _updateService;

    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private readonly Dictionary<string, TrayIconItemViewModel> _itemViewModelsBySubKey = new(StringComparer.OrdinalIgnoreCase);

    private DispatcherQueue? _dispatcherQueue;
    private AppSettings _settings = new();
    private List<TrayIconEntry> _allEntries = new();
    private CancellationTokenSource? _iconLoadCts;
    private CancellationTokenSource? _updateTimerCts;
    private bool _suppressFilterRefresh;
    private bool _isInitialized;
    private bool _disposed;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private TrayFilterMode _selectedFilter = TrayFilterMode.All;

    [ObservableProperty]
    private TraySortMode _selectedSort = TraySortMode.AppNameAsc;

    [ObservableProperty]
    private int _allCount;

    [ObservableProperty]
    private int _shownCount;

    [ObservableProperty]
    private int _hiddenCount;

    [ObservableProperty]
    private int _runningCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStaleEntries))]
    private int _staleCount;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private string _emptyStateMessage = "No system tray icons found.";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isStatusOpen;

    [ObservableProperty]
    private bool _isStatusError;

    [ObservableProperty]
    private bool _backgroundModeEnabled;

    [ObservableProperty]
    private bool _minimizeToTrayOnClose = true;

    [ObservableProperty]
    private bool _runAtStartup;

    [ObservableProperty]
    private bool _pinHidePersistenceEnabled = true;

    [ObservableProperty]
    private NewIconPolicy _newIconDefaultPolicy = NewIconPolicy.WindowsDefault;

    [ObservableProperty]
    private bool _autoCleanStaleEnabled;

    [ObservableProperty]
    private AppThemePreference _themePreference = AppThemePreference.System;

    [ObservableProperty]
    private int _savedRuleCount;

    [ObservableProperty]
    private string _packageModeLabel = PackageEnvironment.PackageModeLabel;

    [ObservableProperty]
    private string _guardStatusText = "Guard Off";

    [ObservableProperty]
    private int _autoBackupCount;

    [ObservableProperty]
    private bool _autoCheckUpdatesEnabled = true;

    [ObservableProperty]
    private string _currentVersionText = string.Empty;

    [ObservableProperty]
    private string _lastUpdateCheckText = "Never";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheckForUpdates))]
    private bool _isCheckingForUpdates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheckForUpdates))]
    [NotifyPropertyChangedFor(nameof(CanInstallUpdate))]
    private bool _isDownloadingUpdate;

    [ObservableProperty]
    private double _updateDownloadProgress;

    [ObservableProperty]
    private bool _isUpdateBannerOpen;

    [ObservableProperty]
    private string _updateBannerTitle = string.Empty;

    [ObservableProperty]
    private string _updateBannerMessage = string.Empty;

    [ObservableProperty]
    private string _updateStatusSummary = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAvailableUpdate))]
    [NotifyPropertyChangedFor(nameof(CanInstallUpdate))]
    private UpdateCheckResult? _availableUpdate;

    public MainViewModel()
        : this(
            new WindowsRegistryTrayStore(),
            new JsonSettingsStore(),
            new WindowsKnownFolderResolver(),
            new WindowsFileSystemProbe(),
            new WindowsProcessInspector(),
            new RegistryWatcherService(),
            new WindowsIconLoader(),
            new StartupRegistrationService(),
            new AppUpdateService())
    {
    }

    public MainViewModel(
        ITrayRegistryStore registryStore,
        ISettingsStore settingsStore,
        IKnownFolderResolver knownFolderResolver,
        IFileSystemProbe fileSystemProbe,
        IProcessInspector processInspector,
        RegistryWatcherService registryWatcher,
        WindowsIconLoader iconLoader,
        StartupRegistrationService startupRegistrationService,
        AppUpdateService? updateService = null)
    {
        _registryStore = registryStore ?? throw new ArgumentNullException(nameof(registryStore));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        ArgumentNullException.ThrowIfNull(knownFolderResolver);
        ArgumentNullException.ThrowIfNull(fileSystemProbe);
        ArgumentNullException.ThrowIfNull(processInspector);
        _registryWatcher = registryWatcher ?? throw new ArgumentNullException(nameof(registryWatcher));
        _iconLoader = iconLoader ?? throw new ArgumentNullException(nameof(iconLoader));
        _startupRegistrationService = startupRegistrationService ?? throw new ArgumentNullException(nameof(startupRegistrationService));
        _updateService = updateService ?? new AppUpdateService();

        _currentVersionText = _updateService.CurrentVersionDisplay;
        _updateStatusSummary = $"Current version {_currentVersionText}";

        _pathResolver = new KnownFolderPathResolver(knownFolderResolver);
        var classifier = new StaleEntryClassifier(_pathResolver, fileSystemProbe);
        var appNameResolver = new AppNameResolver(fileSystemProbe);

        _catalogService = new TrayCatalogService(
            _registryStore,
            _pathResolver,
            classifier,
            appNameResolver,
            processInspector,
            fileSystemProbe);
        _filterEngine = new TrayFilterEngine();
        _ruleEngine = new TrayRuleEngine();
        _snapshotService = new SnapshotService();

        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(clearIconCache: false));
    }

    /// <summary>
    /// Raised when the user changes <see cref="ThemePreference"/>.
    /// </summary>
    public event EventHandler<AppThemePreference>? ThemeChanged;

    /// <summary>
    /// Raised when <see cref="BackgroundModeEnabled"/> changes.
    /// </summary>
    public event EventHandler<bool>? BackgroundModeChanged;

    /// <summary>
    /// Raised when a portable update has been staged and the application must exit so files can be swapped.
    /// </summary>
    public event EventHandler? PortableUpdateExitRequested;

    public ObservableCollection<TrayIconItemViewModel> FilteredItems { get; } = new();

    public IAsyncRelayCommand RefreshCommand { get; }

    public bool HasStaleEntries => StaleCount > 0;
    public bool HasFilteredEntries => FilteredItems.Count > 0;
    public bool HasAvailableUpdate => AvailableUpdate is { IsUpdateAvailable: true };
    public bool CanCheckForUpdates => !IsCheckingForUpdates && !IsDownloadingUpdate;
    public bool CanInstallUpdate => HasAvailableUpdate && !IsDownloadingUpdate;

    /// <summary>
    /// Initializes settings, startup state, initial catalog, first-run known subkeys, and live registry watching.
    /// </summary>
    public async Task InitializeAsync(DispatcherQueue dispatcherQueue)
    {
        _dispatcherQueue = dispatcherQueue ?? throw new ArgumentNullException(nameof(dispatcherQueue));

        if (_isInitialized)
        {
            return;
        }

        _settings = _settingsStore.Load();
        SyncPropertiesFromSettings(_settings);

        bool actualStartup = await _startupRegistrationService.IsStartupEnabledAsync();
        RunAtStartup = actualStartup;
        if (_settings.RunAtStartup != actualStartup)
        {
            _settings.RunAtStartup = actualStartup;
            _settingsStore.Save(_settings);
        }

        await RefreshCoreAsync(clearIconCache: false, evaluateRulesIfActive: false);

        if (_settings.KnownSubKeys.Count == 0 && _allEntries.Count > 0)
        {
            foreach (TrayIconEntry entry in _allEntries)
            {
                if (!string.IsNullOrWhiteSpace(entry.SubKeyName))
                {
                    _settings.KnownSubKeys.Add(entry.SubKeyName);
                }
            }

            _settingsStore.Save(_settings);
        }

        if (_settings.BackgroundModeEnabled)
        {
            await RefreshCoreAsync(clearIconCache: false, evaluateRulesIfActive: true);
        }

        RefreshAutoBackupCount();

        _registryWatcher.RegistryChanged += OnRegistryChanged;
        _registryWatcher.Start();
        _isInitialized = true;

        StartScheduledUpdateCheckLoop();
    }

    /// <summary>
    /// Reloads the tray icon catalog from the Windows registry and updates the filtered list.
    /// </summary>
    public Task RefreshAsync(bool clearIconCache = false)
    {
        return RefreshCoreAsync(clearIconCache, evaluateRulesIfActive: BackgroundModeEnabled);
    }

    [RelayCommand]
    private void SetFilter(object? filter)
    {
        if (filter is TrayFilterMode mode)
        {
            SelectedFilter = mode;
            return;
        }

        if (filter is string text && Enum.TryParse(text, ignoreCase: true, out TrayFilterMode parsed))
        {
            SelectedFilter = parsed;
        }
    }

    [RelayCommand]
    private void SelectAllFilter() => SelectedFilter = TrayFilterMode.All;

    [RelayCommand]
    private void SelectShownFilter() => SelectedFilter = TrayFilterMode.Shown;

    [RelayCommand]
    private void SelectHiddenFilter() => SelectedFilter = TrayFilterMode.Hidden;

    [RelayCommand]
    private void SelectRunningFilter() => SelectedFilter = TrayFilterMode.Running;

    [RelayCommand]
    private void SelectStaleFilter() => SelectedFilter = TrayFilterMode.Stale;

    public void SetSortOrder(TraySortMode sortMode)
    {
        SelectedSort = sortMode;
    }

    [RelayCommand]
    private Task ShowAllFilteredAsync() => SetFilteredVisibilityAsync(targetIsPromoted: true);

    [RelayCommand]
    private Task HideAllFilteredAsync() => SetFilteredVisibilityAsync(targetIsPromoted: false);

    [RelayCommand]
    private async Task CleanStaleEntriesAsync()
    {
        await _operationLock.WaitAsync();
        try
        {
            IsBusy = true;

            List<TrayIconEntry> deletable = _allEntries
                .Where(e => e.Status == TrayIconStatus.Stale && !e.IsProtectedFromAutoClean)
                .ToList();

            if (deletable.Count == 0)
            {
                SetStatus("No unprotected stale entries found.", isError: false);
                return;
            }

            await Task.Run(() =>
            {
                TraySnapshot backup = _snapshotService.CreateSnapshot(_registryStore, _pathResolver, "Pre-CleanStale");
                _snapshotService.SaveAutoBackup(backup, _settingsStore.GetBackupDirectory());

                _registryWatcher.SuppressNotifications(TimeSpan.FromMilliseconds(900));
                foreach (TrayIconEntry entry in deletable)
                {
                    _registryStore.DeleteEntry(entry.SubKeyName);
                }
            });

            RefreshAutoBackupCount();
            await ReloadCatalogLockedAsync(clearIconCache: false, evaluateRulesIfActive: false);
            SetStatus($"Cleaned {deletable.Count} stale tray {(deletable.Count == 1 ? "entry" : "entries")} (auto-backup saved).", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Failed to clean stale entries: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            _operationLock.Release();
        }
    }

    /// <summary>
    /// Persists a user-initiated show/hide toggle to the registry and optionally saves a pinned rule.
    /// </summary>
    public async Task HandleUserToggleAsync(TrayIconItemViewModel item, bool newIsPromoted)
    {
        ArgumentNullException.ThrowIfNull(item);

        await _operationLock.WaitAsync();
        try
        {
            _registryWatcher.SuppressNotifications(TimeSpan.FromMilliseconds(800));
            await Task.Run(() => _registryStore.SetIsPromoted(item.SubKeyName, newIsPromoted));

            item.SetIsPromotedSilently(newIsPromoted);

            TrayIconEntry? matchingEntry = _allEntries.FirstOrDefault(
                e => string.Equals(e.SubKeyName, item.SubKeyName, StringComparison.OrdinalIgnoreCase));
            if (matchingEntry is not null)
            {
                matchingEntry.IsPromoted = newIsPromoted;
            }

            if (PinHidePersistenceEnabled && !string.IsNullOrWhiteSpace(item.NormalizedExeKey))
            {
                _settings.VisibilityRules[item.NormalizedExeKey] = new VisibilityRule
                {
                    NormalizedExeKey = item.NormalizedExeKey,
                    IsPromoted = newIsPromoted,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    DisplayHint = item.AppName
                };

                item.PinnedRuleIsPromoted = newIsPromoted;
                if (matchingEntry is not null)
                {
                    matchingEntry.PinnedRuleIsPromoted = newIsPromoted;
                }

                _settingsStore.Save(_settings);
                SavedRuleCount = _settings.VisibilityRules.Count;
            }

            UpdateCounts();
            SetStatus(
                newIsPromoted
                    ? $"Shown '{item.AppName}' on taskbar."
                    : $"Hidden '{item.AppName}' in overflow.",
                isError: false);
        }
        catch (Exception ex)
        {
            item.SetIsPromotedSilently(!newIsPromoted);
            SetStatus($"Failed to update '{item.AppName}': {ex.Message}", isError: true);
        }
        finally
        {
            _operationLock.Release();
        }
    }

    /// <summary>
    /// Creates an automatic backup and deletes the specified tray icon subkey from the registry.
    /// </summary>
    public async Task DeleteEntryAsync(TrayIconItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        await _operationLock.WaitAsync();
        try
        {
            IsBusy = true;

            await Task.Run(() =>
            {
                TraySnapshot backup = _snapshotService.CreateSnapshot(_registryStore, _pathResolver, "Pre-DeleteEntry");
                _snapshotService.SaveAutoBackup(backup, _settingsStore.GetBackupDirectory());

                _registryWatcher.SuppressNotifications(TimeSpan.FromMilliseconds(800));
                _registryStore.DeleteEntry(item.SubKeyName);
            });

            RefreshAutoBackupCount();
            await ReloadCatalogLockedAsync(clearIconCache: false, evaluateRulesIfActive: false);
            SetStatus($"Deleted '{item.AppName}' (auto-backup saved).", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Failed to delete '{item.AppName}': {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            _operationLock.Release();
        }
    }

    /// <summary>
    /// Creates or updates a pinned visibility rule for <paramref name="item"/> and applies it if needed.
    /// </summary>
    public void PinRuleForItem(TrayIconItemViewModel item, bool isPromoted)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (string.IsNullOrWhiteSpace(item.NormalizedExeKey))
        {
            return;
        }

        _settings.VisibilityRules[item.NormalizedExeKey] = new VisibilityRule
        {
            NormalizedExeKey = item.NormalizedExeKey,
            IsPromoted = isPromoted,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            DisplayHint = item.AppName
        };

        item.PinnedRuleIsPromoted = isPromoted;
        _settingsStore.Save(_settings);
        SavedRuleCount = _settings.VisibilityRules.Count;

        if (item.IsPromoted != isPromoted)
        {
            try
            {
                _registryWatcher.SuppressNotifications(TimeSpan.FromMilliseconds(800));
                _registryStore.SetIsPromoted(item.SubKeyName, isPromoted);
                item.SetIsPromotedSilently(isPromoted);
                UpdateCounts();
            }
            catch (Exception ex)
            {
                SetStatus($"Rule saved, but failed to apply visibility to '{item.AppName}': {ex.Message}", isError: true);
                return;
            }
        }

        SetStatus(
            $"Pinned '{item.AppName}' as {(isPromoted ? "Shown" : "Hidden")}.",
            isError: false);
    }

    /// <summary>
    /// Removes any pinned visibility rule associated with <paramref name="item"/>.
    /// </summary>
    public void ClearRuleForItem(TrayIconItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!string.IsNullOrWhiteSpace(item.NormalizedExeKey) &&
            _settings.VisibilityRules.Remove(item.NormalizedExeKey))
        {
            _settingsStore.Save(_settings);
            SavedRuleCount = _settings.VisibilityRules.Count;
        }

        item.PinnedRuleIsPromoted = null;
        SetStatus($"Cleared pinned rule for '{item.AppName}'.", isError: false);
    }

    [RelayCommand]
    private void ClearAllRules()
    {
        int count = _settings.VisibilityRules.Count;
        _settings.VisibilityRules.Clear();
        _settingsStore.Save(_settings);
        SavedRuleCount = 0;

        foreach (TrayIconEntry entry in _allEntries)
        {
            entry.PinnedRuleIsPromoted = null;
        }

        foreach (TrayIconItemViewModel vm in _itemViewModelsBySubKey.Values)
        {
            vm.PinnedRuleIsPromoted = null;
        }

        SetStatus(
            count > 0 ? $"Cleared {count} pinned visibility {(count == 1 ? "rule" : "rules")}." : "No pinned rules to clear.",
            isError: false);
    }

    /// <summary>
    /// Opens Windows Explorer with the entry's executable selected.
    /// </summary>
    public void OpenFileLocation(TrayIconItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (string.IsNullOrWhiteSpace(item.ResolvedExecutablePath))
        {
            SetStatus("No local file path is available for this entry.", isError: true);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{item.ResolvedExecutablePath}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SetStatus($"Could not open Explorer: {ex.Message}", isError: true);
        }
    }

    /// <summary>
    /// Copies the entry's display path to the Windows clipboard.
    /// </summary>
    public void CopyPath(TrayIconItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        string text = item.DisplayPath;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            var dataPackage = new DataPackage();
            dataPackage.SetText(text);
            Clipboard.SetContent(dataPackage);
            SetStatus("Copied path to clipboard.", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Failed to copy path: {ex.Message}", isError: true);
        }
    }

    /// <summary>
    /// Captures and serializes the current registry state as a JSON snapshot.
    /// </summary>
    public string ExportSnapshotJson(string reason = "Manual export")
    {
        TraySnapshot snapshot = _snapshotService.CreateSnapshot(_registryStore, _pathResolver, reason);
        return _snapshotService.Serialize(snapshot);
    }

    /// <summary>
    /// Takes an automatic safety backup and restores tray visibility and optionally deleted entries from snapshot JSON.
    /// </summary>
    public async Task<SnapshotRestoreReport> ImportSnapshotJsonAsync(string json, bool restoreDeletedEntries = true)
    {
        TraySnapshot snapshot = _snapshotService.Deserialize(json);

        await _operationLock.WaitAsync();
        try
        {
            IsBusy = true;

            SnapshotRestoreReport report = await Task.Run(() =>
            {
                TraySnapshot preRestoreBackup = _snapshotService.CreateSnapshot(_registryStore, _pathResolver, "Pre-Restore");
                _snapshotService.SaveAutoBackup(preRestoreBackup, _settingsStore.GetBackupDirectory());

                _registryWatcher.SuppressNotifications(TimeSpan.FromSeconds(1));
                return _snapshotService.RestoreSnapshot(snapshot, _registryStore, _pathResolver, restoreDeletedEntries);
            });

            RefreshAutoBackupCount();
            await ReloadCatalogLockedAsync(clearIconCache: false, evaluateRulesIfActive: false);
            SetStatus(
                $"Snapshot restored: {report.UpdatedCount} updated, {report.RestoredDeletedCount} restored, {report.SkippedCount} skipped.",
                isError: false);

            return report;
        }
        catch (Exception ex)
        {
            SetStatus($"Failed to restore snapshot: {ex.Message}", isError: true);
            throw;
        }
        finally
        {
            IsBusy = false;
            _operationLock.Release();
        }
    }

    /// <summary>
    /// Lists recent automatic backup files ordered newest first.
    /// </summary>
    public IReadOnlyList<FileInfo> GetRecentAutoBackups()
    {
        try
        {
            string backupDir = _settingsStore.GetBackupDirectory();
            var dirInfo = new DirectoryInfo(backupDir);
            if (!dirInfo.Exists)
            {
                return Array.Empty<FileInfo>();
            }

            return dirInfo
                .GetFiles("*.json", SearchOption.TopDirectoryOnly)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ThenByDescending(f => f.Name, StringComparer.Ordinal)
                .ToList();
        }
        catch
        {
            return Array.Empty<FileInfo>();
        }
    }

    /// <summary>
    /// Restores a previously saved automatic backup file by path.
    /// </summary>
    public async Task<SnapshotRestoreReport?> RestoreAutoBackupFileAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            SetStatus("Backup file could not be found.", isError: true);
            return null;
        }

        try
        {
            string json = await File.ReadAllTextAsync(filePath);
            return await ImportSnapshotJsonAsync(json, restoreDeletedEntries: true);
        }
        catch (Exception ex)
        {
            SetStatus($"Failed to restore backup file: {ex.Message}", isError: true);
            return null;
        }
    }

    /// <summary>
    /// Opens the SuperTray automatic backups folder in Windows Explorer.
    /// </summary>
    public void OpenBackupsFolder()
    {
        try
        {
            string backupDir = _settingsStore.GetBackupDirectory();
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{backupDir}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SetStatus($"Could not open backups folder: {ex.Message}", isError: true);
        }
    }

    /// <summary>
    /// Enables or disables Windows startup registration and persists the resulting state.
    /// </summary>
    public async Task SetRunAtStartupAsync(bool enabled)
    {
        (bool actualEnabled, string? message) = await _startupRegistrationService.SetStartupEnabledAsync(enabled);
        RunAtStartup = actualEnabled;
        _settings.RunAtStartup = actualEnabled;
        _settingsStore.Save(_settings);

        if (!string.IsNullOrWhiteSpace(message))
        {
            SetStatus(message, isError: actualEnabled != enabled);
        }
        else
        {
            SetStatus(
                actualEnabled ? "SuperTray will launch at Windows sign-in." : "Removed SuperTray from Windows startup.",
                isError: false);
        }
    }

    /// <summary>
    /// Persists settings to disk, notifies listeners of theme/background-mode changes,
    /// and immediately evaluates rules if background guard is enabled.
    /// </summary>
    public void SaveSettings()
    {
        bool previousBackgroundMode = _settings.BackgroundModeEnabled;
        AppThemePreference previousTheme = _settings.Theme;

        _settings.BackgroundModeEnabled = BackgroundModeEnabled;
        _settings.MinimizeToTrayOnClose = MinimizeToTrayOnClose;
        _settings.RunAtStartup = RunAtStartup;
        _settings.PinHidePersistenceEnabled = PinHidePersistenceEnabled;
        _settings.NewIconDefaultPolicy = NewIconDefaultPolicy;
        _settings.AutoCleanStaleEnabled = AutoCleanStaleEnabled;
        _settings.Theme = ThemePreference;
        _settings.AutoCheckUpdatesEnabled = AutoCheckUpdatesEnabled;

        _settingsStore.Save(_settings);
        LastUpdateCheckText = FormatLastUpdateCheck(_settings.LastUpdateCheckUtc);
        UpdateGuardStatusText();

        if (previousTheme != ThemePreference)
        {
            ThemeChanged?.Invoke(this, ThemePreference);
        }

        if (previousBackgroundMode != BackgroundModeEnabled)
        {
            BackgroundModeChanged?.Invoke(this, BackgroundModeEnabled);
        }

        if (BackgroundModeEnabled && _isInitialized)
        {
            _ = RefreshCoreAsync(clearIconCache: false, evaluateRulesIfActive: true);
        }
    }

    [RelayCommand]
    public Task CheckForUpdatesAsync() => CheckForUpdatesCoreAsync(isManual: true);

    /// <summary>
    /// Checks GitHub Releases for a newer version of SuperTray and updates banner/status properties.
    /// </summary>
    public async Task<UpdateCheckResult?> CheckForUpdatesCoreAsync(bool isManual, CancellationToken cancellationToken = default)
    {
        if (_disposed || IsCheckingForUpdates || IsDownloadingUpdate)
        {
            return null;
        }

        if (!isManual && !GitHubReleaseParser.ShouldRunScheduledCheck(_settings, DateTimeOffset.UtcNow))
        {
            return null;
        }

        IsCheckingForUpdates = true;
        try
        {
            using var linkedCts = _updateTimerCts is not null
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _updateTimerCts.Token)
                : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync(linkedCts.Token);
            if (_disposed)
            {
                return result;
            }

            _settings.LastUpdateCheckUtc = DateTimeOffset.UtcNow;
            LastUpdateCheckText = FormatLastUpdateCheck(_settings.LastUpdateCheckUtc);
            _settingsStore.Save(_settings);

            if (result.IsUpdateAvailable)
            {
                AvailableUpdate = result;
                UpdateBannerTitle = $"SuperTray {result.LatestTag} is available";
                UpdateBannerMessage = $"You are on {CurrentVersionText}. Click Update Now to download and install.";
                UpdateStatusSummary = $"{result.LatestTag} available";

                if (isManual || !string.Equals(_settings.SkippedUpdateVersion, result.LatestTag, StringComparison.OrdinalIgnoreCase))
                {
                    IsUpdateBannerOpen = true;
                }
            }
            else if (result.NoReleasesPublished)
            {
                AvailableUpdate = null;
                IsUpdateBannerOpen = false;
                UpdateStatusSummary = $"Up to date ({CurrentVersionText})";

                if (isManual)
                {
                    SetStatus($"No published GitHub Releases yet. You are running {CurrentVersionText}.", isError: false);
                }
            }
            else if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                UpdateStatusSummary = "Update check failed";

                if (isManual)
                {
                    SetStatus($"Update check failed: {result.ErrorMessage}", isError: true);
                }
            }
            else
            {
                AvailableUpdate = null;
                IsUpdateBannerOpen = false;
                UpdateStatusSummary = $"Up to date ({CurrentVersionText})";

                if (isManual)
                {
                    SetStatus($"SuperTray {CurrentVersionText} is up to date.", isError: false);
                }
            }

            return result;
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    [RelayCommand]
    public async Task InstallAvailableUpdateAsync()
    {
        if (AvailableUpdate is null || !AvailableUpdate.IsUpdateAvailable || IsDownloadingUpdate)
        {
            return;
        }

        IsDownloadingUpdate = true;
        UpdateDownloadProgress = 0;
        UpdateBannerMessage = "Downloading update...";
        IsUpdateBannerOpen = true;

        var progress = new Progress<double>(percent =>
        {
            void ApplyProgress()
            {
                UpdateDownloadProgress = percent;
                UpdateBannerMessage = percent >= 100.0
                    ? "Verifying and extracting update..."
                    : $"Downloading update... {percent:0}%";
            }

            if (_dispatcherQueue is not null && !_dispatcherQueue.HasThreadAccess)
            {
                _dispatcherQueue.TryEnqueue(ApplyProgress);
            }
            else
            {
                ApplyProgress();
            }
        });

        try
        {
            CancellationToken token = _updateTimerCts?.Token ?? CancellationToken.None;
            (bool launched, bool shouldExitForPortableSwap, string? errorMessage) =
                await _updateService.DownloadAndApplyUpdateAsync(AvailableUpdate, progress, token);

            if (!launched)
            {
                string message = errorMessage ?? "Failed to install the update.";
                SetStatus(message, isError: true);
                UpdateBannerMessage = message;
                IsDownloadingUpdate = false;
                return;
            }

            if (shouldExitForPortableSwap)
            {
                UpdateBannerMessage = "Applying portable update and restarting...";
                IsDownloadingUpdate = false;
                PortableUpdateExitRequested?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                UpdateBannerMessage = "Installer launched — SuperTray will restart once updated.";
                IsDownloadingUpdate = false;
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Failed to install update: {ex.Message}", isError: true);
            UpdateBannerMessage = ex.Message;
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand]
    public void OpenAvailableReleaseNotes()
    {
        string? url = AvailableUpdate?.ReleasePageUrl;
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            SetStatus("Release notes URL is not available.", isError: true);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SetStatus($"Could not open release notes: {ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    public void SkipAvailableUpdate()
    {
        if (AvailableUpdate is not null && !string.IsNullOrWhiteSpace(AvailableUpdate.LatestTag))
        {
            _settings.SkippedUpdateVersion = AvailableUpdate.LatestTag;
            _settingsStore.Save(_settings);
        }

        IsUpdateBannerOpen = false;
    }

    partial void OnSearchQueryChanged(string value)
    {
        if (!_suppressFilterRefresh)
        {
            ApplyFilterAndSort();
        }
    }

    partial void OnSelectedFilterChanged(TrayFilterMode value)
    {
        if (!_suppressFilterRefresh)
        {
            ApplyFilterAndSort();
        }
    }

    partial void OnSelectedSortChanged(TraySortMode value)
    {
        if (!_suppressFilterRefresh)
        {
            ApplyFilterAndSort();
        }
    }

    partial void OnBackgroundModeEnabledChanged(bool value)
    {
        UpdateGuardStatusText();
    }

    private async Task RefreshCoreAsync(bool clearIconCache, bool evaluateRulesIfActive)
    {
        await _operationLock.WaitAsync();
        try
        {
            IsBusy = true;
            await ReloadCatalogLockedAsync(clearIconCache, evaluateRulesIfActive);
        }
        catch (Exception ex)
        {
            SetStatus($"Failed to load tray icons: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            _operationLock.Release();
        }
    }

    private async Task ReloadCatalogLockedAsync(bool clearIconCache, bool evaluateRulesIfActive)
    {
        if (clearIconCache)
        {
            _iconLoader.ClearCache();
        }

        IReadOnlyList<TrayIconEntry> entries = await Task.Run(() => _catalogService.BuildCatalog(_settings));

        if (evaluateRulesIfActive)
        {
            RuleEvaluationResult evaluation = _ruleEngine.Evaluate(entries, _settings);
            bool settingsDirty = false;

            if (evaluation.NewlyObservedSubKeys.Count > 0)
            {
                foreach (string subKey in evaluation.NewlyObservedSubKeys)
                {
                    _settings.KnownSubKeys.Add(subKey);
                }
                settingsDirty = true;
            }

            bool registryMutated = false;

            if (evaluation.StaleSubKeysToDelete.Count > 0)
            {
                await Task.Run(() =>
                {
                    TraySnapshot backup = _snapshotService.CreateSnapshot(_registryStore, _pathResolver, "AutoClean");
                    _snapshotService.SaveAutoBackup(backup, _settingsStore.GetBackupDirectory());

                    _registryWatcher.SuppressNotifications(TimeSpan.FromMilliseconds(900));
                    foreach (string subKey in evaluation.StaleSubKeysToDelete)
                    {
                        _registryStore.DeleteEntry(subKey);
                    }
                });

                RefreshAutoBackupCount();
                registryMutated = true;
            }

            if (evaluation.VisibilityChanges.Count > 0)
            {
                await Task.Run(() =>
                {
                    _registryWatcher.SuppressNotifications(TimeSpan.FromMilliseconds(900));
                    foreach (VisibilityChangeAction change in evaluation.VisibilityChanges)
                    {
                        _registryStore.SetIsPromoted(change.SubKeyName, change.TargetIsPromoted);
                    }
                });

                registryMutated = true;
            }

            if (settingsDirty)
            {
                _settingsStore.Save(_settings);
            }

            if (registryMutated)
            {
                entries = await Task.Run(() => _catalogService.BuildCatalog(_settings));
            }
        }

        _allEntries = entries.ToList();
        SavedRuleCount = _settings.VisibilityRules.Count;
        SyncItemViewModels(_allEntries, clearIconCache);
        UpdateCounts();
        ApplyFilterAndSort();
    }

    private async Task SetFilteredVisibilityAsync(bool targetIsPromoted)
    {
        List<TrayIconItemViewModel> targets = FilteredItems
            .Where(i => i.IsPromoted != targetIsPromoted)
            .ToList();

        if (targets.Count == 0)
        {
            SetStatus(
                targetIsPromoted ? "All filtered icons are already shown." : "All filtered icons are already hidden.",
                isError: false);
            return;
        }

        await _operationLock.WaitAsync();
        try
        {
            IsBusy = true;

            await Task.Run(() =>
            {
                _registryWatcher.SuppressNotifications(TimeSpan.FromMilliseconds(900));
                foreach (TrayIconItemViewModel item in targets)
                {
                    _registryStore.SetIsPromoted(item.SubKeyName, targetIsPromoted);
                }
            });

            foreach (TrayIconItemViewModel item in targets)
            {
                item.SetIsPromotedSilently(targetIsPromoted);

                if (PinHidePersistenceEnabled && !string.IsNullOrWhiteSpace(item.NormalizedExeKey))
                {
                    _settings.VisibilityRules[item.NormalizedExeKey] = new VisibilityRule
                    {
                        NormalizedExeKey = item.NormalizedExeKey,
                        IsPromoted = targetIsPromoted,
                        UpdatedAtUtc = DateTimeOffset.UtcNow,
                        DisplayHint = item.AppName
                    };
                    item.PinnedRuleIsPromoted = targetIsPromoted;
                }
            }

            if (PinHidePersistenceEnabled)
            {
                _settingsStore.Save(_settings);
                SavedRuleCount = _settings.VisibilityRules.Count;
            }

            UpdateCounts();
            ApplyFilterAndSort();
            SetStatus(
                targetIsPromoted
                    ? $"Shown {targets.Count} tray {(targets.Count == 1 ? "icon" : "icons")} on taskbar."
                    : $"Hidden {targets.Count} tray {(targets.Count == 1 ? "icon" : "icons")} in overflow.",
                isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Batch update failed: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            _operationLock.Release();
        }
    }

    private void SyncItemViewModels(IReadOnlyList<TrayIconEntry> entries, bool resetIcons)
    {
        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (TrayIconEntry entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.SubKeyName))
            {
                continue;
            }

            activeKeys.Add(entry.SubKeyName);

            if (_itemViewModelsBySubKey.TryGetValue(entry.SubKeyName, out TrayIconItemViewModel? existing))
            {
                existing.UpdateFromEntry(entry);
                if (resetIcons)
                {
                    existing.IconSource = null;
                }
            }
            else
            {
                var vm = new TrayIconItemViewModel(entry);
                vm.VisibilityToggledByUser += OnItemVisibilityToggledByUserAsync;
                _itemViewModelsBySubKey[entry.SubKeyName] = vm;
            }
        }

        List<string> staleKeys = _itemViewModelsBySubKey.Keys
            .Where(k => !activeKeys.Contains(k))
            .ToList();

        foreach (string key in staleKeys)
        {
            if (_itemViewModelsBySubKey.TryGetValue(key, out TrayIconItemViewModel? removed))
            {
                removed.VisibilityToggledByUser -= OnItemVisibilityToggledByUserAsync;
                _itemViewModelsBySubKey.Remove(key);
            }
        }
    }

    private Task OnItemVisibilityToggledByUserAsync(TrayIconItemViewModel item, bool newIsPromoted)
    {
        return HandleUserToggleAsync(item, newIsPromoted);
    }

    private void ApplyFilterAndSort()
    {
        IReadOnlyList<TrayIconEntry> filtered = _filterEngine.FilterAndSort(
            _allEntries,
            SearchQuery,
            SelectedFilter,
            SelectedSort);

        FilteredItems.Clear();
        foreach (TrayIconEntry entry in filtered)
        {
            if (_itemViewModelsBySubKey.TryGetValue(entry.SubKeyName, out TrayIconItemViewModel? vm))
            {
                FilteredItems.Add(vm);
            }
        }

        IsEmpty = FilteredItems.Count == 0;
        EmptyStateMessage = BuildEmptyStateMessage();
        OnPropertyChanged(nameof(HasFilteredEntries));
        StartIconLoadingForFilteredItems();
    }

    private void StartIconLoadingForFilteredItems()
    {
        if (_dispatcherQueue is null)
        {
            return;
        }

        _iconLoadCts?.Cancel();
        _iconLoadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _iconLoadCts = cts;

        List<TrayIconItemViewModel> pending = FilteredItems
            .Where(item => item.IconSource is null)
            .ToList();

        if (pending.Count == 0)
        {
            return;
        }

        _ = LoadIconsAsync(pending, cts.Token);
    }

    private async Task LoadIconsAsync(List<TrayIconItemViewModel> items, CancellationToken cancellationToken)
    {
        foreach (TrayIconItemViewModel item in items)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                ImageSource? image = await _iconLoader.LoadIconAsync(item.Entry);
                if (!cancellationToken.IsCancellationRequested && image is not null)
                {
                    item.IconSource = image;
                }
            }
            catch
            {
                // Keep fallback icon on individual decode failure.
            }
        }
    }

    private void UpdateCounts()
    {
        (int all, int shown, int hidden, int running, int stale) = _filterEngine.ComputeCounts(_allEntries);
        AllCount = all;
        ShownCount = shown;
        HiddenCount = hidden;
        RunningCount = running;
        StaleCount = stale;
    }

    private string BuildEmptyStateMessage()
    {
        if (_allEntries.Count == 0)
        {
            return "No system tray icons were found in the Windows registry.";
        }

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            return $"No tray icons match \"{SearchQuery.Trim()}\".";
        }

        return SelectedFilter switch
        {
            TrayFilterMode.Shown => "No tray icons are currently shown on the taskbar.",
            TrayFilterMode.Hidden => "No tray icons are currently hidden in overflow.",
            TrayFilterMode.Running => "No running tray icon apps were detected.",
            TrayFilterMode.Stale => "No stale tray icon entries detected.",
            _ => "No tray icons match the current filter."
        };
    }

    private void SyncPropertiesFromSettings(AppSettings settings)
    {
        _suppressFilterRefresh = true;
        try
        {
            BackgroundModeEnabled = settings.BackgroundModeEnabled;
            MinimizeToTrayOnClose = settings.MinimizeToTrayOnClose;
            RunAtStartup = settings.RunAtStartup;
            PinHidePersistenceEnabled = settings.PinHidePersistenceEnabled;
            NewIconDefaultPolicy = settings.NewIconDefaultPolicy;
            AutoCleanStaleEnabled = settings.AutoCleanStaleEnabled;
            ThemePreference = settings.Theme;
            SavedRuleCount = settings.VisibilityRules.Count;
            AutoCheckUpdatesEnabled = settings.AutoCheckUpdatesEnabled;
            LastUpdateCheckText = FormatLastUpdateCheck(settings.LastUpdateCheckUtc);
            UpdateGuardStatusText();
        }
        finally
        {
            _suppressFilterRefresh = false;
        }
    }

    private void StartScheduledUpdateCheckLoop()
    {
        if (_disposed)
        {
            return;
        }

        _updateTimerCts?.Cancel();
        _updateTimerCts?.Dispose();
        _updateTimerCts = new CancellationTokenSource();
        _ = RunScheduledUpdateCheckLoopAsync(_updateTimerCts.Token);
    }

    private async Task RunScheduledUpdateCheckLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);

            if (!cancellationToken.IsCancellationRequested &&
                GitHubReleaseParser.ShouldRunScheduledCheck(_settings, DateTimeOffset.UtcNow))
            {
                await InvokeCheckForUpdatesOnDispatcherAsync(isManual: false, cancellationToken).ConfigureAwait(false);
            }

            using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (GitHubReleaseParser.ShouldRunScheduledCheck(_settings, DateTimeOffset.UtcNow))
                {
                    await InvokeCheckForUpdatesOnDispatcherAsync(isManual: false, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when the ViewModel is disposed.
        }
        catch
        {
            // Prevent unobserved background timer exceptions.
        }
    }

    private Task InvokeCheckForUpdatesOnDispatcherAsync(bool isManual, CancellationToken cancellationToken)
    {
        if (_disposed || cancellationToken.IsCancellationRequested || _dispatcherQueue is null)
        {
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool enqueued = _dispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (!_disposed && !cancellationToken.IsCancellationRequested)
                {
                    await CheckForUpdatesCoreAsync(isManual, cancellationToken);
                }
            }
            catch
            {
                // CheckForUpdatesCoreAsync reports errors cleanly.
            }
            finally
            {
                tcs.TrySetResult();
            }
        });

        if (!enqueued)
        {
            tcs.TrySetResult();
        }

        return tcs.Task;
    }

    private static string FormatLastUpdateCheck(DateTimeOffset? lastCheckUtc)
    {
        return lastCheckUtc.HasValue
            ? lastCheckUtc.Value.ToLocalTime().ToString("g")
            : "Never";
    }

    private void UpdateGuardStatusText()
    {
        GuardStatusText = BackgroundModeEnabled ? "Guard Active" : "Guard Off";
    }

    private void RefreshAutoBackupCount()
    {
        AutoBackupCount = GetRecentAutoBackups().Count;
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsStatusError = isError;
        IsStatusOpen = !string.IsNullOrWhiteSpace(message);
    }

    private void OnRegistryChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _dispatcherQueue?.TryEnqueue(async () =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                await RefreshCoreAsync(clearIconCache: false, evaluateRulesIfActive: BackgroundModeEnabled);
            }
            catch
            {
                // Avoid unhandled async void exceptions on dispatcher callback.
            }
        });
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _registryWatcher.RegistryChanged -= OnRegistryChanged;
        _registryWatcher.Dispose();

        _iconLoadCts?.Cancel();
        _iconLoadCts?.Dispose();
        _iconLoadCts = null;

        _updateTimerCts?.Cancel();
        _updateTimerCts?.Dispose();
        _updateTimerCts = null;

        _updateService.Dispose();

        foreach (TrayIconItemViewModel vm in _itemViewModelsBySubKey.Values)
        {
            vm.VisibilityToggledByUser -= OnItemVisibilityToggledByUserAsync;
        }

        _operationLock.Dispose();
    }
}
