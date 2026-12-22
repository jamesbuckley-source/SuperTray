using SuperTray.Core.Models;

namespace SuperTray.Core.Services;

/// <summary>
/// Evaluates pinned visibility rules, new-icon default policies, and Safe Mode auto-clean
/// against a catalog of tray icon entries.
/// </summary>
public sealed class TrayRuleEngine
{
    /// <summary>
    /// Evaluates <paramref name="entries"/> against <paramref name="settings"/> and returns
    /// pending visibility updates, deletable stale subkeys, and newly observed subkeys.
    /// </summary>
    public RuleEvaluationResult Evaluate(IReadOnlyList<TrayIconEntry> entries, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(settings);

        var result = new RuleEvaluationResult();

        foreach (TrayIconEntry entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.SubKeyName))
            {
                continue;
            }

            bool isNewlyObserved = !settings.KnownSubKeys.Contains(entry.SubKeyName);
            if (isNewlyObserved)
            {
                result.NewlyObservedSubKeys.Add(entry.SubKeyName);
            }

            if (settings.AutoCleanStaleEnabled &&
                entry.Status == TrayIconStatus.Stale &&
                !entry.IsProtectedFromAutoClean)
            {
                result.StaleSubKeysToDelete.Add(entry.SubKeyName);
                continue;
            }

            bool hasPinRule = TryGetRule(settings.VisibilityRules, entry.NormalizedExeKey, out VisibilityRule? rule);

            if (settings.PinHidePersistenceEnabled && hasPinRule && rule is not null)
            {
                if (entry.IsPromoted != rule.IsPromoted)
                {
                    result.VisibilityChanges.Add(new VisibilityChangeAction
                    {
                        SubKeyName = entry.SubKeyName,
                        TargetIsPromoted = rule.IsPromoted,
                        Reason = $"Pinned visibility rule for '{entry.NormalizedExeKey}'"
                    });
                }
            }
            else if (isNewlyObserved &&
                     !hasPinRule &&
                     settings.NewIconDefaultPolicy != NewIconPolicy.WindowsDefault)
            {
                bool targetIsPromoted = settings.NewIconDefaultPolicy == NewIconPolicy.AutoShow;
                result.VisibilityChanges.Add(new VisibilityChangeAction
                {
                    SubKeyName = entry.SubKeyName,
                    TargetIsPromoted = targetIsPromoted,
                    Reason = $"New icon default policy ({settings.NewIconDefaultPolicy})"
                });
            }
        }

        return result;
    }

    private static bool TryGetRule(
        IDictionary<string, VisibilityRule> rules,
        string normalizedExeKey,
        out VisibilityRule? rule)
    {
        if (string.IsNullOrWhiteSpace(normalizedExeKey))
        {
            rule = null;
            return false;
        }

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
