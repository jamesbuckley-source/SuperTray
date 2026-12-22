using SuperTray.Core.Interfaces;
using SuperTray.Core.Models;

namespace SuperTray.Core.Services;

/// <summary>
/// Classifies tray icon entries into <see cref="TrayIconStatus"/> using Safe Mode rules
/// so system, packaged, network, and disconnected-drive entries are never marked stale.
/// </summary>
public sealed class StaleEntryClassifier
{
    private readonly KnownFolderPathResolver _pathResolver;
    private readonly IFileSystemProbe _fileSystemProbe;

    public StaleEntryClassifier(KnownFolderPathResolver pathResolver, IFileSystemProbe fileSystemProbe)
    {
        _pathResolver = pathResolver ?? throw new ArgumentNullException(nameof(pathResolver));
        _fileSystemProbe = fileSystemProbe ?? throw new ArgumentNullException(nameof(fileSystemProbe));
    }

    /// <summary>
    /// Classifies an entry and determines whether Safe Mode protects it from auto-clean deletion.
    /// </summary>
    public (TrayIconStatus Status, bool IsProtectedFromAutoClean) Classify(
        string? rawExecutablePath,
        string? resolvedExecutablePath,
        string? exeName,
        IReadOnlySet<string> runningProcesses)
    {
        ArgumentNullException.ThrowIfNull(runningProcesses);

        string resolved = resolvedExecutablePath?.Trim() ?? string.Empty;
        string raw = rawExecutablePath?.Trim() ?? string.Empty;
        string exe = exeName?.Trim() ?? string.Empty;

        bool isEmptyResolved = string.IsNullOrWhiteSpace(resolved);
        bool isSystem = !isEmptyResolved && _pathResolver.IsWindowsSystemPath(resolved);
        bool isPackaged = _pathResolver.IsPackagedOrAumidPath(raw, resolved);
        bool isSystemOrPackaged = isEmptyResolved || isSystem || isPackaged;
        bool isUnc = !isEmptyResolved && _pathResolver.IsNetworkUncPath(resolved);
        bool fixedDriveReady = !isEmptyResolved && !isUnc && !isSystemOrPackaged && _fileSystemProbe.IsFixedLocalDriveReady(resolved);

        bool fileExists = !isEmptyResolved && !isUnc && fixedDriveReady && _fileSystemProbe.FileExists(resolved);
        if (!fileExists && !isEmptyResolved && !isUnc && isSystemOrPackaged)
        {
            fileExists = _fileSystemProbe.FileExists(resolved);
        }

        string resolvedLower = resolved.ToLowerInvariant();
        string exeLower = exe.ToLowerInvariant();

        bool matchesFullPath = !isEmptyResolved &&
            (runningProcesses.Contains(resolvedLower) || runningProcesses.Contains(resolved));

        bool matchesExeName = !string.IsNullOrEmpty(exeLower) &&
            (fileExists || isSystemOrPackaged) &&
            (runningProcesses.Contains(exeLower) || runningProcesses.Contains(exe));

        if (matchesFullPath || matchesExeName)
        {
            bool protectedWhileRunning = isSystemOrPackaged || isUnc || !fixedDriveReady;
            return (TrayIconStatus.Running, protectedWhileRunning);
        }

        if (isSystemOrPackaged)
        {
            return (TrayIconStatus.SystemOrPackaged, true);
        }

        if (isUnc || !fixedDriveReady)
        {
            return (TrayIconStatus.Installed, true);
        }

        if (fileExists)
        {
            return (TrayIconStatus.Installed, false);
        }

        return (TrayIconStatus.Stale, false);
    }
}
