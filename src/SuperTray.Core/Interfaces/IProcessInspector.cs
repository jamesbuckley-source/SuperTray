namespace SuperTray.Core.Interfaces;

/// <summary>
/// Inspects currently running OS processes to identify active tray icon hosts.
/// </summary>
public interface IProcessInspector
{
    /// <summary>
    /// Returns a set containing normalized lowercase full executable paths and lowercase executable filenames
    /// (for example, <c>discord.exe</c>) of all accessible running processes.
    /// </summary>
    IReadOnlySet<string> GetRunningExecutablePathsAndNames();
}
