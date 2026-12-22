namespace SuperTray.Core.Models;

/// <summary>
/// Represents the raw registry values read from <c>HKCU\Control Panel\NotifyIconSettings\&lt;SubKeyName&gt;</c>.
/// </summary>
public sealed class RawNotifyIconRecord
{
    /// <summary>
    /// Gets or sets the registry subkey name under <c>NotifyIconSettings</c>.
    /// </summary>
    public string SubKeyName { get; set; } = "";

    /// <summary>
    /// Gets or sets the raw <c>ExecutablePath</c> value as stored in the registry (may contain Known Folder GUIDs or environment variables).
    /// </summary>
    public string? RawExecutablePath { get; set; }

    /// <summary>
    /// Gets or sets the <c>InitialTooltip</c> registry value.
    /// </summary>
    public string? InitialTooltip { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the icon is promoted to the taskbar (<c>IsPromoted == 1</c>).
    /// </summary>
    public bool IsPromoted { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the <c>IsPromoted</c> DWORD value explicitly exists in the registry subkey.
    /// </summary>
    public bool HasIsPromotedValue { get; set; }

    /// <summary>
    /// Gets or sets the raw PNG bytes from the <c>IconSnapshot</c> registry value, if present.
    /// </summary>
    public byte[]? IconSnapshotPng { get; set; }

    /// <summary>
    /// Gets or sets the <c>IconGuid</c> string value, if present.
    /// </summary>
    public string? IconGuid { get; set; }

    /// <summary>
    /// Gets or sets the <c>UID</c> DWORD value, if present.
    /// </summary>
    public uint? Uid { get; set; }

    /// <summary>
    /// Gets or sets the <c>LastNotificationAddedTime</c> QWORD timestamp, if present.
    /// </summary>
    public long? LastNotificationAddedTime { get; set; }
}
