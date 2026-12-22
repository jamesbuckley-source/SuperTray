using System.Text.Json;
using System.Text.Json.Serialization;
using SuperTray.Core.Interfaces;
using SuperTray.Core.Models;

namespace SuperTray.Core.Services;

/// <summary>
/// Captures, serializes, stores, and restores <see cref="TraySnapshot"/> backups with
/// retention pruning and Electron/app-update subkey reconciliation.
/// </summary>
public sealed class SnapshotService
{
    private static long _backupSequence;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Captures a snapshot of all current registry tray icon entries.
    /// </summary>
    public TraySnapshot CreateSnapshot(
        ITrayRegistryStore store,
        KnownFolderPathResolver pathResolver,
        string reason = "Manual")
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(pathResolver);

        IReadOnlyList<RawNotifyIconRecord> records = store.ReadAll();
        var snapshot = new TraySnapshot
        {
            SchemaVersion = 1,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Reason = string.IsNullOrWhiteSpace(reason) ? "Manual" : reason.Trim(),
            Entries = new List<TraySnapshotEntry>(records.Count)
        };

        foreach (RawNotifyIconRecord record in records)
        {
            string rawPath = record.RawExecutablePath ?? string.Empty;
            string resolvedPath = pathResolver.ResolvePath(rawPath);
            string exeName = pathResolver.ExtractExeName(
                string.IsNullOrEmpty(resolvedPath) ? rawPath : resolvedPath);
            string normalizedExeKey = pathResolver.ComputeNormalizedExeKey(
                exeName,
                rawPath,
                resolvedPath,
                record.SubKeyName);

            snapshot.Entries.Add(new TraySnapshotEntry
            {
                SubKeyName = record.SubKeyName,
                RawExecutablePath = record.RawExecutablePath,
                ResolvedExecutablePath = resolvedPath,
                ExeName = exeName,
                NormalizedExeKey = normalizedExeKey,
                InitialTooltip = record.InitialTooltip,
                IsPromoted = record.IsPromoted,
                HasIsPromotedValue = record.HasIsPromotedValue,
                IconGuid = record.IconGuid,
                Uid = record.Uid,
                LastNotificationAddedTime = record.LastNotificationAddedTime,
                IconSnapshotBase64 = record.IconSnapshotPng is { Length: > 0 }
                    ? Convert.ToBase64String(record.IconSnapshotPng)
                    : null
            });
        }

        return snapshot;
    }

    /// <summary>
    /// Saves <paramref name="snapshot"/> as a timestamped JSON file in <paramref name="backupDir"/>
    /// and prunes the oldest backup files exceeding <paramref name="maxRetention"/>.
    /// </summary>
    public string SaveAutoBackup(TraySnapshot snapshot, string backupDir, int maxRetention = 20)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (string.IsNullOrWhiteSpace(backupDir))
        {
            throw new ArgumentException("Backup directory must be specified.", nameof(backupDir));
        }

        if (maxRetention < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRetention), "Retention count must be at least 1.");
        }

        Directory.CreateDirectory(backupDir);

        DateTimeOffset stamp = snapshot.CreatedAtUtc == default ? DateTimeOffset.UtcNow : snapshot.CreatedAtUtc;
        long seq = Interlocked.Increment(ref _backupSequence);
        string fileName = $"snapshot-{stamp.UtcDateTime:yyyyMMdd-HHmmss-fffffff}-{seq:D6}.json";
        string filePath = Path.Combine(backupDir, fileName);

        File.WriteAllText(filePath, Serialize(snapshot));

        var directory = new DirectoryInfo(backupDir);
        List<FileInfo> backupFiles = directory
            .GetFiles("*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f.LastWriteTimeUtc)
            .ThenBy(f => f.Name, StringComparer.Ordinal)
            .ToList();

        int excessCount = backupFiles.Count - maxRetention;
        for (int i = 0; i < excessCount; i++)
        {
            backupFiles[i].Delete();
        }

        return filePath;
    }

    /// <summary>
    /// Serializes a <see cref="TraySnapshot"/> to JSON using <see cref="System.Text.Json"/>.
    /// </summary>
    public string Serialize(TraySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return JsonSerializer.Serialize(snapshot, SerializerOptions);
    }

    /// <summary>
    /// Deserializes a <see cref="TraySnapshot"/> from JSON.
    /// </summary>
    public TraySnapshot Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ArgumentException("Snapshot JSON cannot be empty.", nameof(json));
        }

        TraySnapshot? snapshot = JsonSerializer.Deserialize<TraySnapshot>(json, SerializerOptions);
        return snapshot ?? throw new JsonException("Failed to deserialize TraySnapshot.");
    }

    /// <summary>
    /// Reconciles <paramref name="snapshot"/> against the current registry store:
    /// matches exact subkeys first, matches renamed/updated subkeys by <c>NormalizedExeKey</c>,
    /// and optionally restores deleted subkeys when <paramref name="restoreDeletedEntries"/> is <c>true</c>.
    /// </summary>
    public SnapshotRestoreReport RestoreSnapshot(
        TraySnapshot snapshot,
        ITrayRegistryStore store,
        KnownFolderPathResolver pathResolver,
        bool restoreDeletedEntries = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(pathResolver);

        var report = new SnapshotRestoreReport();
        IReadOnlyList<RawNotifyIconRecord> currentRecords = store.ReadAll();

        var bySubKey = new Dictionary<string, RawNotifyIconRecord>(StringComparer.OrdinalIgnoreCase);
        var byExeKey = new Dictionary<string, List<RawNotifyIconRecord>>(StringComparer.OrdinalIgnoreCase);

        foreach (RawNotifyIconRecord record in currentRecords)
        {
            if (string.IsNullOrWhiteSpace(record.SubKeyName))
            {
                continue;
            }

            bySubKey[record.SubKeyName] = record;

            string rawPath = record.RawExecutablePath ?? string.Empty;
            string resolvedPath = pathResolver.ResolvePath(rawPath);
            string exeName = pathResolver.ExtractExeName(
                string.IsNullOrEmpty(resolvedPath) ? rawPath : resolvedPath);
            string normalizedExeKey = pathResolver.ComputeNormalizedExeKey(
                exeName,
                rawPath,
                resolvedPath,
                record.SubKeyName);

            if (!byExeKey.TryGetValue(normalizedExeKey, out List<RawNotifyIconRecord>? list))
            {
                list = new List<RawNotifyIconRecord>();
                byExeKey[normalizedExeKey] = list;
            }

            list.Add(record);
        }

        var matchedCurrentSubKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unmatchedSnapshotEntries = new List<TraySnapshotEntry>();

        // Pass 1: Reconcile exact subkey matches first so they are never stolen by NormalizedExeKey fallback.
        foreach (TraySnapshotEntry entry in snapshot.Entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.SubKeyName) &&
                bySubKey.TryGetValue(entry.SubKeyName, out RawNotifyIconRecord? existing))
            {
                matchedCurrentSubKeys.Add(existing.SubKeyName);
                ApplyPromotionIfNeeded(store, existing, entry, report);
            }
            else
            {
                unmatchedSnapshotEntries.Add(entry);
            }
        }

        // Pass 2: Match updated subkeys (e.g. versioned Electron paths) by NormalizedExeKey, or restore deleted entries.
        foreach (TraySnapshotEntry entry in unmatchedSnapshotEntries)
        {
            if (string.IsNullOrWhiteSpace(entry.SubKeyName))
            {
                report.SkippedCount++;
                continue;
            }

            string exeKey = ResolveSnapshotExeKey(entry, pathResolver);
            RawNotifyIconRecord? matchedByExeKey = null;

            if (!string.IsNullOrWhiteSpace(exeKey) &&
                byExeKey.TryGetValue(exeKey, out List<RawNotifyIconRecord>? candidates))
            {
                matchedByExeKey = candidates.FirstOrDefault(c => !matchedCurrentSubKeys.Contains(c.SubKeyName));
            }

            if (matchedByExeKey is not null)
            {
                matchedCurrentSubKeys.Add(matchedByExeKey.SubKeyName);
                ApplyPromotionIfNeeded(store, matchedByExeKey, entry, report);
                continue;
            }

            if (restoreDeletedEntries)
            {
                var restoredRecord = new RawNotifyIconRecord
                {
                    SubKeyName = entry.SubKeyName,
                    RawExecutablePath = entry.RawExecutablePath,
                    InitialTooltip = entry.InitialTooltip,
                    IsPromoted = entry.IsPromoted,
                    HasIsPromotedValue = entry.HasIsPromotedValue,
                    IconGuid = entry.IconGuid,
                    Uid = entry.Uid,
                    LastNotificationAddedTime = entry.LastNotificationAddedTime,
                    IconSnapshotPng = !string.IsNullOrEmpty(entry.IconSnapshotBase64)
                        ? Convert.FromBase64String(entry.IconSnapshotBase64)
                        : null
                };

                store.RestoreEntry(restoredRecord);
                report.RestoredDeletedCount++;
            }
            else
            {
                report.SkippedCount++;
            }
        }

        return report;
    }

    private static void ApplyPromotionIfNeeded(
        ITrayRegistryStore store,
        RawNotifyIconRecord current,
        TraySnapshotEntry target,
        SnapshotRestoreReport report)
    {
        if (current.IsPromoted != target.IsPromoted ||
            (!current.HasIsPromotedValue && target.HasIsPromotedValue))
        {
            store.SetIsPromoted(current.SubKeyName, target.IsPromoted);
            report.UpdatedCount++;
        }
    }

    private static string ResolveSnapshotExeKey(TraySnapshotEntry entry, KnownFolderPathResolver pathResolver)
    {
        if (!string.IsNullOrWhiteSpace(entry.NormalizedExeKey))
        {
            return entry.NormalizedExeKey.Trim().ToLowerInvariant();
        }

        string rawPath = entry.RawExecutablePath ?? string.Empty;
        string resolvedPath = !string.IsNullOrWhiteSpace(entry.ResolvedExecutablePath)
            ? entry.ResolvedExecutablePath
            : pathResolver.ResolvePath(rawPath);
        string exeName = !string.IsNullOrWhiteSpace(entry.ExeName)
            ? entry.ExeName
            : pathResolver.ExtractExeName(string.IsNullOrEmpty(resolvedPath) ? rawPath : resolvedPath);

        return pathResolver.ComputeNormalizedExeKey(exeName, rawPath, resolvedPath, entry.SubKeyName);
    }
}
