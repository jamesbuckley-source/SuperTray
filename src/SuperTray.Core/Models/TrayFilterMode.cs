namespace SuperTray.Core.Models;

/// <summary>
/// Filter modes for querying tray icon entries in the UI.
/// </summary>
public enum TrayFilterMode
{
    All,
    Shown,
    Hidden,
    Running,
    Stale
}
