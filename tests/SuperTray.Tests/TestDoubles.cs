using SuperTray.Core.Interfaces;
using SuperTray.Core.Models;

namespace SuperTray.Tests;

internal sealed class FakeKnownFolderResolver : IKnownFolderResolver
{
    private readonly Dictionary<Guid, string> _folders = new();

    public FakeKnownFolderResolver WithFolder(Guid id, string path)
    {
        _folders[id] = path;
        return this;
    }

    public string? ResolveKnownFolder(Guid folderId) =>
        _folders.TryGetValue(folderId, out string? path) ? path : null;
}

internal sealed class FakeFileSystemProbe : IFileSystemProbe
{
    private readonly HashSet<string> _existingFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _readyFixedDrives = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _peNames = new(StringComparer.OrdinalIgnoreCase);

    public FakeFileSystemProbe WithFixedDrive(string drivePrefix)
    {
        _readyFixedDrives.Add(drivePrefix.TrimEnd('\\', '/') + "\\");
        return this;
    }

    public FakeFileSystemProbe WithExistingFile(string path, string? peProductOrDescription = null)
    {
        _existingFiles.Add(path);
        if (peProductOrDescription is not null)
        {
            _peNames[path] = peProductOrDescription;
        }

        return this;
    }

    public FakeFileSystemProbe WithPeName(string path, string name)
    {
        _peNames[path] = name;
        return this;
    }

    public bool FileExists(string path) => _existingFiles.Contains(path);

    public bool IsFixedLocalDriveReady(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length < 3 || path[1] != ':')
        {
            return false;
        }

        string root = string.Concat(path.AsSpan(0, 2), "\\");
        return _readyFixedDrives.Contains(root);
    }

    public string? TryGetProductOrDescriptionName(string exePath) =>
        _peNames.TryGetValue(exePath, out string? name) ? name : null;
}

internal sealed class FakeProcessInspector : IProcessInspector
{
    private readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);

    public FakeProcessInspector WithRunning(params string[] pathsOrExeNames)
    {
        foreach (string item in pathsOrExeNames)
        {
            _running.Add(item.ToLowerInvariant());
        }

        return this;
    }

    public IReadOnlySet<string> GetRunningExecutablePathsAndNames() => _running;
}

internal sealed class InMemoryTrayRegistryStore : ITrayRegistryStore
{
    private readonly Dictionary<string, RawNotifyIconRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    public List<(string SubKeyName, bool IsPromoted)> SetIsPromotedCalls { get; } = new();
    public List<string> DeletedSubKeys { get; } = new();
    public List<RawNotifyIconRecord> RestoredRecords { get; } = new();

    public InMemoryTrayRegistryStore WithRecord(RawNotifyIconRecord record)
    {
        _records[record.SubKeyName] = Clone(record);
        return this;
    }

    public IReadOnlyList<RawNotifyIconRecord> ReadAll() =>
        _records.Values.Select(Clone).ToList();

    public void SetIsPromoted(string subKeyName, bool isPromoted)
    {
        SetIsPromotedCalls.Add((subKeyName, isPromoted));
        if (_records.TryGetValue(subKeyName, out RawNotifyIconRecord? existing))
        {
            existing.IsPromoted = isPromoted;
            existing.HasIsPromotedValue = true;
        }
    }

    public void DeleteEntry(string subKeyName)
    {
        DeletedSubKeys.Add(subKeyName);
        _records.Remove(subKeyName);
    }

    public void RestoreEntry(RawNotifyIconRecord record)
    {
        RestoredRecords.Add(Clone(record));
        _records[record.SubKeyName] = Clone(record);
    }

    private static RawNotifyIconRecord Clone(RawNotifyIconRecord r) => new()
    {
        SubKeyName = r.SubKeyName,
        RawExecutablePath = r.RawExecutablePath,
        InitialTooltip = r.InitialTooltip,
        IsPromoted = r.IsPromoted,
        HasIsPromotedValue = r.HasIsPromotedValue,
        IconSnapshotPng = r.IconSnapshotPng is null ? null : (byte[])r.IconSnapshotPng.Clone(),
        IconGuid = r.IconGuid,
        Uid = r.Uid,
        LastNotificationAddedTime = r.LastNotificationAddedTime
    };
}
