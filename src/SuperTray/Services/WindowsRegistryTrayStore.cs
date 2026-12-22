using Microsoft.Win32;
using SuperTray.Core.Interfaces;
using SuperTray.Core.Models;

namespace SuperTray.Services;

/// <summary>
/// Reads, updates, deletes, and restores Windows 11 tray icon entries under <c>HKCU\Control Panel\NotifyIconSettings</c>.
/// </summary>
public sealed class WindowsRegistryTrayStore : ITrayRegistryStore
{
    public const string NotifyIconSettingsSubKey = @"Control Panel\NotifyIconSettings";

    /// <inheritdoc />
    public IReadOnlyList<RawNotifyIconRecord> ReadAll()
    {
        using RegistryKey? rootKey = Registry.CurrentUser.OpenSubKey(NotifyIconSettingsSubKey, writable: false);
        if (rootKey is null)
        {
            return Array.Empty<RawNotifyIconRecord>();
        }

        string[] subKeyNames = rootKey.GetSubKeyNames();
        var records = new List<RawNotifyIconRecord>(subKeyNames.Length);

        foreach (string subKeyName in subKeyNames)
        {
            if (string.IsNullOrWhiteSpace(subKeyName))
            {
                continue;
            }

            try
            {
                using RegistryKey? subKey = rootKey.OpenSubKey(subKeyName, writable: false);
                if (subKey is null)
                {
                    continue;
                }

                object? exeObj = subKey.GetValue("ExecutablePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                object? tooltipObj = subKey.GetValue("InitialTooltip", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                object? promotedObj = subKey.GetValue("IsPromoted", null);
                object? snapshotObj = subKey.GetValue("IconSnapshot", null);
                object? iconGuidObj = subKey.GetValue("IconGuid", null);
                object? uidObj = subKey.GetValue("UID", null);
                object? lastTimeObj = subKey.GetValue("LastNotificationAddedTime", null);

                (bool hasIsPromoted, bool isPromoted) = ParseIsPromoted(promotedObj);

                records.Add(new RawNotifyIconRecord
                {
                    SubKeyName = subKeyName,
                    RawExecutablePath = exeObj as string,
                    InitialTooltip = tooltipObj as string,
                    IsPromoted = isPromoted,
                    HasIsPromotedValue = hasIsPromoted,
                    IconSnapshotPng = snapshotObj as byte[],
                    IconGuid = ParseIconGuid(iconGuidObj),
                    Uid = ParseUid(uidObj),
                    LastNotificationAddedTime = ParseQword(lastTimeObj)
                });
            }
            catch
            {
                // Skip unreadable subkey while preserving remaining entries.
            }
        }

        return records;
    }

    /// <inheritdoc />
    public void SetIsPromoted(string subKeyName, bool isPromoted)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subKeyName);

        using RegistryKey? rootKey = Registry.CurrentUser.OpenSubKey(NotifyIconSettingsSubKey, writable: true)
            ?? throw new InvalidOperationException($@"Registry key HKCU\{NotifyIconSettingsSubKey} could not be opened for writing.");

        using RegistryKey? subKey = rootKey.OpenSubKey(subKeyName, writable: true)
            ?? throw new KeyNotFoundException($@"Tray icon subkey '{subKeyName}' was not found.");

        subKey.SetValue("IsPromoted", isPromoted ? 1 : 0, RegistryValueKind.DWord);
    }

    /// <inheritdoc />
    public void DeleteEntry(string subKeyName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subKeyName);

        using RegistryKey? rootKey = Registry.CurrentUser.OpenSubKey(NotifyIconSettingsSubKey, writable: true);
        rootKey?.DeleteSubKeyTree(subKeyName, throwOnMissingSubKey: false);
    }

    /// <inheritdoc />
    public void RestoreEntry(RawNotifyIconRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.SubKeyName);

        using RegistryKey rootKey = Registry.CurrentUser.CreateSubKey(NotifyIconSettingsSubKey, writable: true)
            ?? throw new InvalidOperationException($@"Registry key HKCU\{NotifyIconSettingsSubKey} could not be opened or created.");

        using RegistryKey subKey = rootKey.CreateSubKey(record.SubKeyName, writable: true)
            ?? throw new InvalidOperationException($@"Tray icon subkey '{record.SubKeyName}' could not be created.");

        if (record.RawExecutablePath is not null)
        {
            subKey.SetValue("ExecutablePath", record.RawExecutablePath, RegistryValueKind.String);
        }

        if (record.InitialTooltip is not null)
        {
            subKey.SetValue("InitialTooltip", record.InitialTooltip, RegistryValueKind.String);
        }

        if (record.HasIsPromotedValue)
        {
            subKey.SetValue("IsPromoted", record.IsPromoted ? 1 : 0, RegistryValueKind.DWord);
        }

        if (record.IconSnapshotPng is { Length: > 0 })
        {
            subKey.SetValue("IconSnapshot", record.IconSnapshotPng, RegistryValueKind.Binary);
        }

        if (!string.IsNullOrWhiteSpace(record.IconGuid))
        {
            subKey.SetValue("IconGuid", record.IconGuid, RegistryValueKind.String);
        }

        if (record.Uid.HasValue)
        {
            subKey.SetValue("UID", unchecked((int)record.Uid.Value), RegistryValueKind.DWord);
        }

        if (record.LastNotificationAddedTime.HasValue)
        {
            subKey.SetValue("LastNotificationAddedTime", record.LastNotificationAddedTime.Value, RegistryValueKind.QWord);
        }
    }

    private static (bool HasValue, bool IsPromoted) ParseIsPromoted(object? value)
    {
        return value switch
        {
            int intVal => (true, intVal != 0),
            long longVal => (true, longVal != 0),
            _ => (false, false)
        };
    }

    private static string? ParseIconGuid(object? value)
    {
        return value switch
        {
            string s when !string.IsNullOrWhiteSpace(s) => s.Trim(),
            byte[] bytes when bytes.Length == 16 => new Guid(bytes).ToString("B"),
            _ => null
        };
    }

    private static uint? ParseUid(object? value)
    {
        return value switch
        {
            int intVal => unchecked((uint)intVal),
            long longVal => unchecked((uint)longVal),
            _ => null
        };
    }

    private static long? ParseQword(object? value)
    {
        return value switch
        {
            long longVal => longVal,
            int intVal => intVal,
            _ => null
        };
    }
}
