namespace SuperTray.Core.Interfaces;

/// <summary>
/// Abstracts filesystem checks and PE metadata probing for Safe Mode stale detection and app naming.
/// </summary>
public interface IFileSystemProbe
{
    /// <summary>
    /// Returns <c>true</c> if the specified file exists on disk.
    /// </summary>
    bool FileExists(string path);

    /// <summary>
    /// Returns <c>true</c> if the drive hosting <paramref name="path"/> is a fixed local drive that is ready.
    /// Returns <c>false</c> for removable, network, optical, or unready drives.
    /// </summary>
    bool IsFixedLocalDriveReady(string path);

    /// <summary>
    /// Attempts to read the PE <c>ProductName</c> or <c>FileDescription</c> string from <paramref name="exePath"/>.
    /// </summary>
    string? TryGetProductOrDescriptionName(string exePath);
}
