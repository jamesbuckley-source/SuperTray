using SuperTray.Core.Models;

namespace SuperTray.Core.Services;

/// <summary>
/// Provides searching, filtering, sorting, and summary count calculation over tray icon entries.
/// </summary>
public sealed class TrayFilterEngine
{
    /// <summary>
    /// Filters and sorts <paramref name="entries"/> according to the search query, filter mode, and sort mode.
    /// </summary>
    public IReadOnlyList<TrayIconEntry> FilterAndSort(
        IEnumerable<TrayIconEntry> entries,
        string? searchQuery,
        TrayFilterMode filterMode,
        TraySortMode sortMode)
    {
        ArgumentNullException.ThrowIfNull(entries);

        IEnumerable<TrayIconEntry> query = entries.Where(entry => MatchesFilter(entry, filterMode));

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            string trimmedQuery = searchQuery.Trim();
            query = query.Where(entry => MatchesSearch(entry, trimmedQuery));
        }

        IOrderedEnumerable<TrayIconEntry> sorted = sortMode switch
        {
            TraySortMode.ShownFirst => query
                .OrderByDescending(e => e.IsPromoted)
                .ThenBy(e => e.AppName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.ExeName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.SubKeyName, StringComparer.OrdinalIgnoreCase),

            TraySortMode.RunningFirst => query
                .OrderByDescending(e => e.Status == TrayIconStatus.Running)
                .ThenBy(e => e.AppName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.ExeName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.SubKeyName, StringComparer.OrdinalIgnoreCase),

            TraySortMode.ExeNameAsc => query
                .OrderBy(e => string.IsNullOrEmpty(e.ExeName))
                .ThenBy(e => e.ExeName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.AppName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.SubKeyName, StringComparer.OrdinalIgnoreCase),

            _ => query
                .OrderBy(e => e.AppName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.ExeName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.SubKeyName, StringComparer.OrdinalIgnoreCase)
        };

        return sorted.ToList();
    }

    /// <summary>
    /// Computes aggregate counts across all entries for filter chips and status summaries.
    /// </summary>
    public (int All, int Shown, int Hidden, int Running, int Stale) ComputeCounts(IEnumerable<TrayIconEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        int all = 0;
        int shown = 0;
        int hidden = 0;
        int running = 0;
        int stale = 0;

        foreach (TrayIconEntry entry in entries)
        {
            all++;
            if (entry.IsPromoted)
            {
                shown++;
            }
            else
            {
                hidden++;
            }

            if (entry.Status == TrayIconStatus.Running)
            {
                running++;
            }
            else if (entry.Status == TrayIconStatus.Stale)
            {
                stale++;
            }
        }

        return (all, shown, hidden, running, stale);
    }

    private static bool MatchesFilter(TrayIconEntry entry, TrayFilterMode filterMode) => filterMode switch
    {
        TrayFilterMode.Shown => entry.IsPromoted,
        TrayFilterMode.Hidden => !entry.IsPromoted,
        TrayFilterMode.Running => entry.Status == TrayIconStatus.Running,
        TrayFilterMode.Stale => entry.Status == TrayIconStatus.Stale,
        _ => true
    };

    private static bool MatchesSearch(TrayIconEntry entry, string query)
    {
        return entry.AppName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.ExeName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.ResolvedExecutablePath.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.InitialTooltip.Contains(query, StringComparison.OrdinalIgnoreCase);
    }
}
