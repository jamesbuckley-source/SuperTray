namespace SuperTray.Core.Models;

/// <summary>
/// Represents a serializable snapshot backup of all Windows tray icon registry entries.
/// </summary>
public sealed class TraySnapshot
{
    /// <summary>
    /// Gets or sets the snapshot schema version.
    /// </summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>
    /// Gets or sets the UTC timestamp when the snapshot was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the reason the snapshot was captured (for example, <c>Manual</c> or <c>AutoBackup</c>).
    /// </summary>
    public string Reason { get; set; } = "Manual";

    /// <summary>
    /// Gets or sets the captured tray icon entries.
    /// </summary>
    public List<TraySnapshotEntry> Entries { get; set; } = new();
}

/// <summary>
/// Represents a single tray icon entry captured inside a <see cref="TraySnapshot"/>.
/// </summary>
public sealed class TraySnapshotEntry
{
    public string SubKeyName { get; set; } = string.Empty;
    public string? RawExecutablePath { get; set; }
    public string ResolvedExecutablePath { get; set; } = string.Empty;
    public string ExeName { get; set; } = string.Empty;
    public string NormalizedExeKey { get; set; } = string.Empty;
    public string? InitialTooltip { get; set; }
    public bool IsPromoted { get; set; }
    public bool HasIsPromotedValue { get; set; }
    public string? IconGuid { get; set; }
    public uint? Uid { get; set; }
    public long? LastNotificationAddedTime { get; set; }
    public string? IconSnapshotBase64 { get; set; }
}
