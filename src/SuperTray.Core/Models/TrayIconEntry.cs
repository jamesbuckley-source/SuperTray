namespace SuperTray.Core.Models;

/// <summary>
/// Enriched domain model representing a Windows 11 system tray icon entry.
/// </summary>
public sealed class TrayIconEntry
{
    /// <summary>
    /// Gets or sets the registry subkey name under <c>NotifyIconSettings</c>.
    /// </summary>
    public string SubKeyName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the human-friendly application display name.
    /// </summary>
    public string AppName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the executable filename (for example, <c>Discord.exe</c>), or empty if not an executable path.
    /// </summary>
    public string ExeName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase executable key (e.g. <c>discord.exe</c>),
    /// or lowercase AUMID/path/subkey fallback when no <c>.exe</c> filename exists.
    /// </summary>
    public string NormalizedExeKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the raw executable path or identifier read from the registry.
    /// </summary>
    public string RawExecutablePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the executable path after expanding Known Folder GUIDs and environment variables.
    /// </summary>
    public string ResolvedExecutablePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the initial tooltip text associated with the tray icon.
    /// </summary>
    public string InitialTooltip { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the icon is currently shown on the taskbar.
    /// </summary>
    public bool IsPromoted { get; set; }

    /// <summary>
    /// Gets or sets the classified status of this entry.
    /// </summary>
    public TrayIconStatus Status { get; set; }

    /// <summary>
    /// Gets or sets the cached PNG icon snapshot bytes, if available.
    /// </summary>
    public byte[]? IconSnapshotPng { get; set; }

    /// <summary>
    /// Gets or sets the icon GUID from the registry, if present.
    /// </summary>
    public string? IconGuid { get; set; }

    /// <summary>
    /// Gets or sets the icon UID from the registry, if present.
    /// </summary>
    public uint? Uid { get; set; }

    /// <summary>
    /// Gets or sets the pinned visibility rule target if an active rule exists for <see cref="NormalizedExeKey"/>; otherwise <c>null</c>.
    /// </summary>
    public bool? PinnedRuleIsPromoted { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Safe Mode protects this entry from automatic stale cleanup.
    /// </summary>
    public bool IsProtectedFromAutoClean { get; set; }
}
