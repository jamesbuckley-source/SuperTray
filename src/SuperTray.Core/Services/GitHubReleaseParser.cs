using System.Text.Json;
using SuperTray.Core.Models;

namespace SuperTray.Core.Services;

/// <summary>
/// Parses GitHub Releases payloads, compares semantic/4-part versions, enforces the 24-hour
/// update check schedule, and extracts expected SHA-256 checksums.
/// </summary>
public static class GitHubReleaseParser
{
    public const string DefaultRepositoryOwner = "jamesbuckley-source";
    public const string DefaultRepositoryName = "SuperTray";
    public static readonly TimeSpan DefaultCheckInterval = TimeSpan.FromHours(24);

    public static string LatestReleaseApiUrl =>
        $"https://api.github.com/repos/{DefaultRepositoryOwner}/{DefaultRepositoryName}/releases/latest";

    /// <summary>
    /// Normalizes a <see cref="Version"/> so undefined Build/Revision components (<c>-1</c>) become <c>0</c>.
    /// </summary>
    public static Version NormalizeVersion(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);

        return new Version(
            version.Major,
            version.Minor,
            Math.Max(0, version.Build),
            Math.Max(0, version.Revision));
    }

    /// <summary>
    /// Parses a release tag (e.g., <c>v1.1.0</c>, <c>V2.0</c>, <c>v1.2.0-rc1</c>) into a normalized 4-part <see cref="Version"/>.
    /// </summary>
    public static bool TryParseTagVersion(string? tagName, out Version version)
    {
        version = new Version(0, 0, 0, 0);

        if (string.IsNullOrWhiteSpace(tagName))
        {
            return false;
        }

        string candidate = tagName.Trim();
        if (candidate.StartsWith('v') || candidate.StartsWith('V'))
        {
            candidate = candidate[1..];
        }

        int suffixIndex = candidate.IndexOfAny(['-', '+']);
        if (suffixIndex >= 0)
        {
            candidate = candidate[..suffixIndex];
        }

        if (string.IsNullOrWhiteSpace(candidate) ||
            char.IsWhiteSpace(candidate[0]) ||
            char.IsWhiteSpace(candidate[^1]))
        {
            return false;
        }

        if (!Version.TryParse(candidate, out Version? parsed))
        {
            return false;
        }

        version = NormalizeVersion(parsed);
        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="candidate"/> is strictly newer than <paramref name="current"/>.
    /// </summary>
    public static bool IsNewerVersion(Version current, Version candidate)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(candidate);

        return NormalizeVersion(candidate) > NormalizeVersion(current);
    }

    /// <summary>
    /// Determines whether an automatic scheduled update check should run at <paramref name="nowUtc"/>.
    /// </summary>
    public static bool ShouldRunScheduledCheck(
        AppSettings settings,
        DateTimeOffset nowUtc,
        TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.AutoCheckUpdatesEnabled)
        {
            return false;
        }

        if (settings.LastUpdateCheckUtc is null)
        {
            return true;
        }

        TimeSpan effectiveInterval = interval ?? DefaultCheckInterval;
        return (nowUtc - settings.LastUpdateCheckUtc.Value) >= effectiveInterval;
    }

    /// <summary>
    /// Returns the expected GitHub release zip filename for the installation packaging and CPU architecture.
    /// </summary>
    public static string GetExpectedAssetName(bool isPackaged, string architecture)
    {
        string normalizedArch = NormalizeArchitecture(architecture);
        return isPackaged
            ? $"SuperTray-MSIX-{normalizedArch}.zip"
            : $"SuperTray-Portable-{normalizedArch}.zip";
    }

    /// <summary>
    /// Parses a GitHub REST API <c>/releases/latest</c> JSON payload and matches the appropriate release asset.
    /// </summary>
    public static UpdateCheckResult ParseLatestReleaseJson(
        string json,
        Version currentVersion,
        bool isPackaged,
        string architecture)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);

        if (string.IsNullOrWhiteSpace(json))
        {
            return UpdateCheckResult.Error(currentVersion, "Release JSON payload is empty.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return UpdateCheckResult.Error(currentVersion, $"Invalid release JSON: {ex.Message}");
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return UpdateCheckResult.Error(currentVersion, "Release JSON root element must be an object.");
            }

            bool isDraft = GetBooleanProperty(root, "draft");
            bool isPrerelease = GetBooleanProperty(root, "prerelease");
            if (isDraft || isPrerelease)
            {
                return UpdateCheckResult.NoReleases(currentVersion);
            }

            string tagName = GetStringProperty(root, "tag_name");
            if (!TryParseTagVersion(tagName, out Version latestVersion))
            {
                return UpdateCheckResult.Error(
                    currentVersion,
                    $"Release tag '{tagName}' is not a valid version.");
            }

            string releasePageUrl = GetStringProperty(root, "html_url");
            string releaseNotes = GetStringProperty(root, "body");

            string normalizedArch = NormalizeArchitecture(architecture);
            string expectedAssetName = GetExpectedAssetName(isPackaged, normalizedArch);
            string packageToken = isPackaged ? "MSIX" : "Portable";

            string? exactAssetUrl = null;
            string? exactAssetName = null;
            long exactAssetSize = 0;

            string? fallbackAssetUrl = null;
            string? fallbackAssetName = null;
            long fallbackAssetSize = 0;

            string? checksumsUrl = null;

            if (root.TryGetProperty("assets", out JsonElement assetsElement) &&
                assetsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assetsElement.EnumerateArray())
                {
                    if (asset.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string name = GetStringProperty(asset, "name");
                    string downloadUrl = GetStringProperty(asset, "browser_download_url");
                    long size = GetInt64Property(asset, "size");

                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(downloadUrl))
                    {
                        continue;
                    }

                    if (checksumsUrl is null &&
                        string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumsUrl = downloadUrl;
                    }

                    if (exactAssetUrl is null &&
                        string.Equals(name, expectedAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        exactAssetUrl = downloadUrl;
                        exactAssetName = name;
                        exactAssetSize = size;
                        continue;
                    }

                    if (fallbackAssetUrl is null &&
                        name.Contains("SuperTray", StringComparison.OrdinalIgnoreCase) &&
                        name.Contains(packageToken, StringComparison.OrdinalIgnoreCase) &&
                        name.Contains(normalizedArch, StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        fallbackAssetUrl = downloadUrl;
                        fallbackAssetName = name;
                        fallbackAssetSize = size;
                    }
                }
            }

            string? selectedAssetUrl = exactAssetUrl ?? fallbackAssetUrl;
            string? selectedAssetName = exactAssetName ?? fallbackAssetName;
            long selectedAssetSize = exactAssetUrl is not null ? exactAssetSize : fallbackAssetSize;

            bool isUpdateAvailable = IsNewerVersion(currentVersion, latestVersion) &&
                                     !string.IsNullOrWhiteSpace(selectedAssetUrl);

            return new UpdateCheckResult
            {
                IsUpdateAvailable = isUpdateAvailable,
                CurrentVersion = currentVersion,
                LatestVersion = latestVersion,
                LatestTag = tagName,
                ReleaseNotes = releaseNotes,
                ReleasePageUrl = releasePageUrl,
                AssetDownloadUrl = selectedAssetUrl,
                AssetFileName = selectedAssetName,
                AssetSizeBytes = selectedAssetSize,
                ChecksumsAssetUrl = checksumsUrl,
            };
        }
    }

    /// <summary>
    /// Parses standard <c>sha256sum</c> manifest lines and returns the lowercase 64-character hex digest
    /// for <paramref name="assetFileName"/>, or <see langword="null"/> if not found or invalid.
    /// </summary>
    public static string? ParseExpectedSha256(string sha256SumsContent, string assetFileName)
    {
        if (string.IsNullOrWhiteSpace(sha256SumsContent) || string.IsNullOrWhiteSpace(assetFileName))
        {
            return null;
        }

        string trimmedTarget = assetFileName.Trim();
        string targetBasename = GetCrossPlatformFileName(trimmedTarget);

        string[] lines = sha256SumsContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
            {
                continue;
            }

            int separatorIndex = line.IndexOfAny([' ', '\t']);
            if (separatorIndex <= 0)
            {
                continue;
            }

            string hashPart = line[..separatorIndex];
            if (!IsValidSha256Hex(hashPart))
            {
                continue;
            }

            string filePart = line[(separatorIndex + 1)..].TrimStart();
            if (filePart.StartsWith('*'))
            {
                filePart = filePart[1..].TrimStart();
            }

            if (string.IsNullOrWhiteSpace(filePart))
            {
                continue;
            }

            string candidateBasename = GetCrossPlatformFileName(filePart);
            if (string.Equals(filePart, trimmedTarget, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(candidateBasename, targetBasename, StringComparison.OrdinalIgnoreCase))
            {
                return hashPart.ToLowerInvariant();
            }
        }

        return null;
    }

    private static string NormalizeArchitecture(string? architecture)
    {
        return string.Equals(architecture?.Trim(), "arm64", StringComparison.OrdinalIgnoreCase)
            ? "ARM64"
            : "x64";
    }

    private static bool IsValidSha256Hex(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static string GetCrossPlatformFileName(string path)
    {
        int lastSeparator = path.LastIndexOfAny(['/', '\\']);
        return lastSeparator >= 0 ? path[(lastSeparator + 1)..] : path;
    }

    private static bool GetBooleanProperty(JsonElement obj, string propertyName)
    {
        return obj.TryGetProperty(propertyName, out JsonElement prop) &&
               prop.ValueKind == JsonValueKind.True;
    }

    private static string GetStringProperty(JsonElement obj, string propertyName)
    {
        return obj.TryGetProperty(propertyName, out JsonElement prop) &&
               prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? string.Empty
            : string.Empty;
    }

    private static long GetInt64Property(JsonElement obj, string propertyName)
    {
        return obj.TryGetProperty(propertyName, out JsonElement prop) &&
               prop.ValueKind == JsonValueKind.Number &&
               prop.TryGetInt64(out long value)
            ? value
            : 0L;
    }
}
