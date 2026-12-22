using SuperTray.Core.Models;

namespace SuperTray.Core.Interfaces;

/// <summary>
/// Abstracts persistence of <see cref="AppSettings"/> and backup storage directory resolution.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Loads persisted application settings, or returns default settings if none exist.
    /// </summary>
    AppSettings Load();

    /// <summary>
    /// Persists the specified application settings.
    /// </summary>
    void Save(AppSettings settings);

    /// <summary>
    /// Gets the directory path used to store automatic and manual snapshot backups.
    /// </summary>
    string GetBackupDirectory();
}
