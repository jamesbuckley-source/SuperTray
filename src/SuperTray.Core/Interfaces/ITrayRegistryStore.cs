using SuperTray.Core.Models;

namespace SuperTray.Core.Interfaces;

/// <summary>
/// Abstracts reading and writing Windows <c>HKCU\Control Panel\NotifyIconSettings</c> entries.
/// </summary>
public interface ITrayRegistryStore
{
    /// <summary>
    /// Reads all raw tray icon records from the registry store.
    /// </summary>
    IReadOnlyList<RawNotifyIconRecord> ReadAll();

    /// <summary>
    /// Sets the <c>IsPromoted</c> visibility flag for the specified subkey.
    /// </summary>
    void SetIsPromoted(string subKeyName, bool isPromoted);

    /// <summary>
    /// Deletes the specified tray icon subkey from the registry store.
    /// </summary>
    void DeleteEntry(string subKeyName);

    /// <summary>
    /// Restores a previously deleted tray icon subkey and its values from a raw record.
    /// </summary>
    void RestoreEntry(RawNotifyIconRecord record);
}
