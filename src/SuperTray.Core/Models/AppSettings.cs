namespace SuperTray.Core.Models;

/// <summary>
/// Persisted application settings and visibility persistence state for SuperTray.
/// </summary>
public sealed class AppSettings
{
    private Dictionary<string, VisibilityRule> _visibilityRules = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _knownSubKeys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets a value indicating whether background monitoring and rule enforcement is enabled.
    /// </summary>
    public bool BackgroundModeEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether closing the main window minimizes SuperTray to the system tray.
    /// </summary>
    public bool MinimizeToTrayOnClose { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether SuperTray is configured to start at user sign-in.
    /// </summary>
    public bool RunAtStartup { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether pinned show/hide rules are automatically re-applied across app updates.
    /// </summary>
    public bool PinHidePersistenceEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the default visibility policy applied to newly observed tray icons without a pinned rule.
    /// </summary>
    public NewIconPolicy NewIconDefaultPolicy { get; set; } = NewIconPolicy.WindowsDefault;

    /// <summary>
    /// Gets or sets a value indicating whether Safe Mode auto-clean deletes unprotected stale entries automatically.
    /// </summary>
    public bool AutoCleanStaleEnabled { get; set; }

    /// <summary>
    /// Gets or sets the preferred visual theme.
    /// </summary>
    public AppThemePreference Theme { get; set; } = AppThemePreference.System;

    /// <summary>
    /// Gets or sets a value indicating whether automatic background update checks are enabled.
    /// </summary>
    public bool AutoCheckUpdatesEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp of the last completed update check.
    /// </summary>
    public DateTimeOffset? LastUpdateCheckUtc { get; set; }

    /// <summary>
    /// Gets or sets a release tag or version string the user chose to skip.
    /// </summary>
    public string? SkippedUpdateVersion { get; set; }

    /// <summary>
    /// Gets or sets the pinned visibility rules keyed by normalized executable key (case-insensitive).
    /// </summary>
    public Dictionary<string, VisibilityRule> VisibilityRules
    {
        get => _visibilityRules;
        set
        {
            if (value is null)
            {
                _visibilityRules = new Dictionary<string, VisibilityRule>(StringComparer.OrdinalIgnoreCase);
                return;
            }

            var normalized = new Dictionary<string, VisibilityRule>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in value)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value is not null)
                {
                    normalized[kvp.Key.Trim().ToLowerInvariant()] = kvp.Value;
                }
            }

            _visibilityRules = normalized;
        }
    }

    /// <summary>
    /// Gets or sets the set of registry subkeys already observed by SuperTray (case-insensitive).
    /// </summary>
    public HashSet<string> KnownSubKeys
    {
        get => _knownSubKeys;
        set => _knownSubKeys = value is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(value, StringComparer.OrdinalIgnoreCase);
    }
}
