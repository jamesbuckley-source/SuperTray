namespace SuperTray.Core.Models;

/// <summary>
/// Policy applied to newly discovered tray icon entries that do not have an explicit visibility rule.
/// </summary>
public enum NewIconPolicy
{
    /// <summary>
    /// Leave the Windows default visibility unchanged.
    /// </summary>
    WindowsDefault,

    /// <summary>
    /// Automatically promote newly discovered tray icons to be shown on the taskbar.
    /// </summary>
    AutoShow,

    /// <summary>
    /// Automatically hide newly discovered tray icons in the overflow flyout.
    /// </summary>
    AutoHide
}
