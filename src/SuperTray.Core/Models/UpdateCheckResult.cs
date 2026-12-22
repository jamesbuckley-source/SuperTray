namespace SuperTray.Core.Models;

/// <summary>
/// Represents the outcome of checking GitHub Releases for a newer version of SuperTray.
/// </summary>
public sealed class UpdateCheckResult
{
    /// <summary>
    /// Gets a value indicating whether a newer release with a matching downloadable asset is available.
    /// </summary>
    public bool IsUpdateAvailable { get; init; }

    /// <summary>
    /// Gets the currently installed application version.
    /// </summary>
    public Version CurrentVersion { get; init; } = new(1, 0, 0);

    /// <summary>
    /// Gets the latest published release version, if available and parsed.
    /// </summary>
    public Version? LatestVersion { get; init; }

    /// <summary>
    /// Gets the Git tag name of the latest release.
    /// </summary>
    public string LatestTag { get; init; } = string.Empty;

    /// <summary>
    /// Gets the markdown release notes body for the latest release.
    /// </summary>
    public string ReleaseNotes { get; init; } = string.Empty;

    /// <summary>
    /// Gets the web URL of the GitHub release page.
    /// </summary>
    public string ReleasePageUrl { get; init; } = string.Empty;

    /// <summary>
    /// Gets the direct download URL for the matching release asset, if found.
    /// </summary>
    public string? AssetDownloadUrl { get; init; }

    /// <summary>
    /// Gets the filename of the matching release asset, if found.
    /// </summary>
    public string? AssetFileName { get; init; }

    /// <summary>
    /// Gets the size in bytes of the matching release asset.
    /// </summary>
    public long AssetSizeBytes { get; init; }

    /// <summary>
    /// Gets the direct download URL for the release's <c>SHA256SUMS.txt</c> asset, if present.
    /// </summary>
    public string? ChecksumsAssetUrl { get; init; }

    /// <summary>
    /// Gets an error message if the update check failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Gets a value indicating whether no eligible published releases exist.
    /// </summary>
    public bool NoReleasesPublished { get; init; }

    /// <summary>
    /// Creates a result indicating the application is already up to date.
    /// </summary>
    public static UpdateCheckResult UpToDate(Version current, Version? latest, string tag, string releaseUrl)
    {
        ArgumentNullException.ThrowIfNull(current);

        return new UpdateCheckResult
        {
            IsUpdateAvailable = false,
            CurrentVersion = current,
            LatestVersion = latest,
            LatestTag = tag ?? string.Empty,
            ReleasePageUrl = releaseUrl ?? string.Empty,
        };
    }

    /// <summary>
    /// Creates a result indicating no published releases were found.
    /// </summary>
    public static UpdateCheckResult NoReleases(Version current)
    {
        ArgumentNullException.ThrowIfNull(current);

        return new UpdateCheckResult
        {
            IsUpdateAvailable = false,
            CurrentVersion = current,
            NoReleasesPublished = true,
        };
    }

    /// <summary>
    /// Creates a result indicating the update check failed with an error.
    /// </summary>
    public static UpdateCheckResult Error(Version current, string message)
    {
        ArgumentNullException.ThrowIfNull(current);

        return new UpdateCheckResult
        {
            IsUpdateAvailable = false,
            CurrentVersion = current,
            ErrorMessage = message,
        };
    }
}
