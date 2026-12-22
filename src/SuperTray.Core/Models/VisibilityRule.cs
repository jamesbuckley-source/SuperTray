namespace SuperTray.Core.Models;

/// <summary>
/// Represents a pinned visibility rule keyed by normalized executable key so visibility persists across app updates.
/// </summary>
public sealed class VisibilityRule
{
    /// <summary>
    /// Gets or sets the normalized lowercase executable key (or AUMID/subkey fallback).
    /// </summary>
    public string NormalizedExeKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the desired <c>IsPromoted</c> visibility state (<c>true</c> = shown, <c>false</c> = hidden).
    /// </summary>
    public bool IsPromoted { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this rule was created or last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets an optional human-readable display name hint for UI presentation.
    /// </summary>
    public string? DisplayHint { get; set; }
}
