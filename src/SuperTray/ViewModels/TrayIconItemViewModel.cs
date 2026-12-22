using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using SuperTray.Core.Models;

namespace SuperTray.ViewModels;

/// <summary>
/// ViewModel wrapper around <see cref="TrayIconEntry"/> for WinUI 3 <c>x:Bind</c> presentation and user visibility toggling.
/// </summary>
public partial class TrayIconItemViewModel : ObservableObject
{
    private bool _suppressToggleNotification;
    private bool _canOpenFileLocation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibilityBadgeText))]
    private bool _isPromoted;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIcon))]
    [NotifyPropertyChangedFor(nameof(ShowFallbackIcon))]
    private ImageSource? _iconSource;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPinnedRule))]
    [NotifyPropertyChangedFor(nameof(PinnedRuleLabel))]
    private bool? _pinnedRuleIsPromoted;

    public TrayIconItemViewModel(TrayIconEntry entry)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        _isPromoted = entry.IsPromoted;
        _pinnedRuleIsPromoted = entry.PinnedRuleIsPromoted;
        _canOpenFileLocation = ComputeCanOpenFileLocation(entry);
    }

    /// <summary>
    /// Raised when the user toggles <see cref="IsPromoted"/> through the UI.
    /// </summary>
    public event Func<TrayIconItemViewModel, bool, Task>? VisibilityToggledByUser;

    /// <summary>
    /// Gets the underlying domain model.
    /// </summary>
    public TrayIconEntry Entry { get; private set; }

    public string SubKeyName => Entry.SubKeyName;
    public string AppName => Entry.AppName;
    public string ExeName => Entry.ExeName;
    public string NormalizedExeKey => Entry.NormalizedExeKey;
    public string ResolvedExecutablePath => Entry.ResolvedExecutablePath;
    public string RawExecutablePath => Entry.RawExecutablePath;
    public string InitialTooltip => Entry.InitialTooltip;
    public string? IconGuid => Entry.IconGuid;
    public string UidText => Entry.Uid.HasValue ? $"{Entry.Uid.Value} (0x{Entry.Uid.Value:X8})" : "—";
    public TrayIconStatus Status => Entry.Status;
    public bool IsProtectedFromAutoClean => Entry.IsProtectedFromAutoClean;

    public bool HasIcon => IconSource is not null;
    public bool ShowFallbackIcon => IconSource is null;

    public string StatusLabel => Status switch
    {
        TrayIconStatus.Running => "Running",
        TrayIconStatus.Installed => "Installed",
        TrayIconStatus.SystemOrPackaged => "System",
        TrayIconStatus.Stale => "Stale",
        _ => "Unknown"
    };

    public string StatusTooltip => Status switch
    {
        TrayIconStatus.Running => "Process is currently running.",
        TrayIconStatus.Installed when IsProtectedFromAutoClean => "Path is on a network or unready drive and is protected by Safe Mode.",
        TrayIconStatus.Installed => "Executable exists on disk and is not currently running.",
        TrayIconStatus.SystemOrPackaged => "Windows system or packaged app entry (protected by Safe Mode).",
        TrayIconStatus.Stale => "Executable was not found on a ready fixed local drive and can be safely cleaned.",
        _ => string.Empty
    };

    public bool HasPinnedRule => PinnedRuleIsPromoted.HasValue;

    public string PinnedRuleLabel => PinnedRuleIsPromoted switch
    {
        true => "Pinned Shown",
        false => "Pinned Hidden",
        null => "No rule"
    };

    public bool CanOpenFileLocation => _canOpenFileLocation;
    public bool HasTooltip => !string.IsNullOrWhiteSpace(InitialTooltip);
    public string DisplayPath => !string.IsNullOrWhiteSpace(ResolvedExecutablePath)
        ? ResolvedExecutablePath
        : RawExecutablePath;

    public string VisibilityBadgeText => IsPromoted ? "Shown" : "Hidden";

    /// <summary>
    /// Updates <see cref="IsPromoted"/> without triggering <see cref="VisibilityToggledByUser"/>.
    /// </summary>
    public void SetIsPromotedSilently(bool value)
    {
        _suppressToggleNotification = true;
        try
        {
            Entry.IsPromoted = value;
            IsPromoted = value;
        }
        finally
        {
            _suppressToggleNotification = false;
        }
    }

    /// <summary>
    /// Refreshes this ViewModel in-place from a newly built <see cref="TrayIconEntry"/>.
    /// </summary>
    public void UpdateFromEntry(TrayIconEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        Entry = entry;
        _canOpenFileLocation = ComputeCanOpenFileLocation(entry);

        SetIsPromotedSilently(entry.IsPromoted);
        PinnedRuleIsPromoted = entry.PinnedRuleIsPromoted;

        OnPropertyChanged(nameof(SubKeyName));
        OnPropertyChanged(nameof(AppName));
        OnPropertyChanged(nameof(ExeName));
        OnPropertyChanged(nameof(NormalizedExeKey));
        OnPropertyChanged(nameof(ResolvedExecutablePath));
        OnPropertyChanged(nameof(RawExecutablePath));
        OnPropertyChanged(nameof(InitialTooltip));
        OnPropertyChanged(nameof(IconGuid));
        OnPropertyChanged(nameof(UidText));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsProtectedFromAutoClean));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusTooltip));
        OnPropertyChanged(nameof(CanOpenFileLocation));
        OnPropertyChanged(nameof(HasTooltip));
        OnPropertyChanged(nameof(DisplayPath));
    }

    partial void OnIsPromotedChanged(bool value)
    {
        Entry.IsPromoted = value;

        if (!_suppressToggleNotification && VisibilityToggledByUser is not null)
        {
            _ = NotifyUserToggleAsync(value);
        }
    }

    partial void OnPinnedRuleIsPromotedChanged(bool? value)
    {
        Entry.PinnedRuleIsPromoted = value;
    }

    private async Task NotifyUserToggleAsync(bool value)
    {
        Func<TrayIconItemViewModel, bool, Task>? handler = VisibilityToggledByUser;
        if (handler is null)
        {
            return;
        }

        try
        {
            await handler(this, value);
        }
        catch
        {
            // ViewModel caller handles errors and reverts state when necessary.
        }
    }

    private static bool ComputeCanOpenFileLocation(TrayIconEntry entry)
    {
        if (entry.Status == TrayIconStatus.Stale || string.IsNullOrWhiteSpace(entry.ResolvedExecutablePath))
        {
            return false;
        }

        try
        {
            return Path.IsPathFullyQualified(entry.ResolvedExecutablePath) && File.Exists(entry.ResolvedExecutablePath);
        }
        catch
        {
            return false;
        }
    }
}
