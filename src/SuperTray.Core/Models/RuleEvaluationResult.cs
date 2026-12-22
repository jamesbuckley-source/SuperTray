namespace SuperTray.Core.Models;

/// <summary>
/// Output of evaluating tray rules and auto-clean policies against a catalog of tray icon entries.
/// </summary>
public sealed class RuleEvaluationResult
{
    /// <summary>
    /// Gets or sets the visibility updates that should be written to the registry.
    /// </summary>
    public List<VisibilityChangeAction> VisibilityChanges { get; set; } = new();

    /// <summary>
    /// Gets or sets the registry subkey names eligible for safe stale deletion.
    /// </summary>
    public List<string> StaleSubKeysToDelete { get; set; } = new();

    /// <summary>
    /// Gets or sets the subkey names newly observed during this evaluation pass.
    /// </summary>
    public HashSet<string> NewlyObservedSubKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Describes a pending registry visibility update for a specific subkey.
/// </summary>
public sealed class VisibilityChangeAction
{
    public string SubKeyName { get; set; } = string.Empty;
    public bool TargetIsPromoted { get; set; }
    public string Reason { get; set; } = string.Empty;
}
