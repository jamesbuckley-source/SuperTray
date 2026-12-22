namespace SuperTray.Core.Models;

/// <summary>
/// Represents the classification status of a Windows system tray icon entry.
/// </summary>
public enum TrayIconStatus
{
    /// <summary>
    /// The associated application process is currently running.
    /// </summary>
    Running,

    /// <summary>
    /// The executable exists or resides on a protected/non-fixed location, but is not currently running.
    /// </summary>
    Installed,

    /// <summary>
    /// The entry belongs to Windows itself, a packaged MSIX/Store app, or an AUMID without a standalone file path.
    /// </summary>
    SystemOrPackaged,

    /// <summary>
    /// The entry points to a missing executable on a ready fixed local drive and can be safely cleaned.
    /// </summary>
    Stale
}
