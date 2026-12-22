using SuperTray.Core.Interfaces;
using SuperTray.Core.Models;

namespace SuperTray.Core.Services;

/// <summary>
/// Builds enriched <see cref="TrayIconEntry"/> catalog items from raw registry records,
/// process inspection, path resolution, Safe Mode classification, and active visibility rules.
/// </summary>
public sealed class TrayCatalogService
{
    private readonly ITrayRegistryStore _registryStore;
    private readonly KnownFolderPathResolver _pathResolver;
    private readonly StaleEntryClassifier _classifier;
    private readonly AppNameResolver _appNameResolver;
    private readonly IProcessInspector _processInspector;
    private readonly IFileSystemProbe _fileSystemProbe;

    public TrayCatalogService(
        ITrayRegistryStore registryStore,
        KnownFolderPathResolver pathResolver,
        StaleEntryClassifier classifier,
        AppNameResolver appNameResolver,
        IProcessInspector processInspector,
        IFileSystemProbe fileSystemProbe)
    {
        _registryStore = registryStore ?? throw new ArgumentNullException(nameof(registryStore));
        _pathResolver = pathResolver ?? throw new ArgumentNullException(nameof(pathResolver));
        _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
        _appNameResolver = appNameResolver ?? throw new ArgumentNullException(nameof(appNameResolver));
        _processInspector = processInspector ?? throw new ArgumentNullException(nameof(processInspector));
        _fileSystemProbe = fileSystemProbe ?? throw new ArgumentNullException(nameof(fileSystemProbe));
    }

    /// <summary>
    /// Reads all registry records and returns enriched <see cref="TrayIconEntry"/> models
    /// annotated with matching <see cref="AppSettings.VisibilityRules"/>.
    /// </summary>
    public IReadOnlyList<TrayIconEntry> BuildCatalog(AppSettings? settings = null)
    {
        IReadOnlyList<RawNotifyIconRecord> records = _registryStore.ReadAll();
        IReadOnlySet<string> runningProcesses = _processInspector.GetRunningExecutablePathsAndNames();
        var entries = new List<TrayIconEntry>(records.Count);

        foreach (RawNotifyIconRecord record in records)
        {
            string rawPath = record.RawExecutablePath ?? string.Empty;
            string resolvedPath = _pathResolver.ResolvePath(rawPath);
            string exeName = _pathResolver.ExtractExeName(
                string.IsNullOrEmpty(resolvedPath) ? rawPath : resolvedPath);
            string normalizedExeKey = _pathResolver.ComputeNormalizedExeKey(
                exeName,
                rawPath,
                resolvedPath,
                record.SubKeyName);

            (TrayIconStatus status, bool isProtected) = _classifier.Classify(
                rawPath,
                resolvedPath,
                exeName,
                runningProcesses);

            bool shouldProbePe = status != TrayIconStatus.Stale
                && !string.IsNullOrWhiteSpace(resolvedPath)
                && !_pathResolver.IsNetworkUncPath(resolvedPath)
                && _fileSystemProbe.FileExists(resolvedPath);

            string appName = _appNameResolver.ResolveName(
                resolvedPath,
                record.InitialTooltip,
                exeName,
                record.SubKeyName,
                probePeMetadata: shouldProbePe);

            bool? pinnedRuleIsPromoted = null;
            if (settings?.VisibilityRules is not null &&
                TryGetVisibilityRule(settings.VisibilityRules, normalizedExeKey, out VisibilityRule? rule) &&
                rule is not null)
            {
                pinnedRuleIsPromoted = rule.IsPromoted;
            }

            entries.Add(new TrayIconEntry
            {
                SubKeyName = record.SubKeyName,
                AppName = appName,
                ExeName = exeName,
                NormalizedExeKey = normalizedExeKey,
                RawExecutablePath = rawPath,
                ResolvedExecutablePath = resolvedPath,
                InitialTooltip = record.InitialTooltip?.Trim() ?? string.Empty,
                IsPromoted = record.IsPromoted,
                Status = status,
                IconSnapshotPng = record.IconSnapshotPng,
                IconGuid = record.IconGuid,
                Uid = record.Uid,
                PinnedRuleIsPromoted = pinnedRuleIsPromoted,
                IsProtectedFromAutoClean = isProtected
            });
        }

        return entries;
    }

    private static bool TryGetVisibilityRule(
        IDictionary<string, VisibilityRule> rules,
        string normalizedExeKey,
        out VisibilityRule? rule)
    {
        if (rules.TryGetValue(normalizedExeKey, out rule))
        {
            return true;
        }

        foreach (KeyValuePair<string, VisibilityRule> kvp in rules)
        {
            if (string.Equals(kvp.Key, normalizedExeKey, StringComparison.OrdinalIgnoreCase))
            {
                rule = kvp.Value;
                return true;
            }
        }

        rule = null;
        return false;
    }
}
