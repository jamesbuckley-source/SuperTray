using SuperTray.Core.Interfaces;

namespace SuperTray.Core.Services;

/// <summary>
/// Resolves a human-friendly display name for a tray icon entry using PE metadata,
/// cleaned initial tooltip text, and executable filename fallback.
/// </summary>
public sealed class AppNameResolver
{
    private readonly IFileSystemProbe? _fileSystemProbe;

    public AppNameResolver(IFileSystemProbe? fileSystemProbe = null)
    {
        _fileSystemProbe = fileSystemProbe;
    }

    /// <summary>
    /// Resolves the application name by probing PE metadata (when available), falling back to
    /// the first non-empty line of <paramref name="initialTooltip"/>, then the <paramref name="exeName"/> stem.
    /// </summary>
    public string ResolveName(
        string? resolvedExecutablePath,
        string? initialTooltip,
        string? exeName,
        string? subKeyName = null,
        bool probePeMetadata = true)
    {
        string? peName = null;
        if (probePeMetadata &&
            _fileSystemProbe is not null &&
            !string.IsNullOrWhiteSpace(resolvedExecutablePath))
        {
            peName = _fileSystemProbe.TryGetProductOrDescriptionName(resolvedExecutablePath);
        }

        return ResolveFromMetadata(peName, initialTooltip, exeName, subKeyName);
    }

    /// <summary>
    /// Resolves the application name from pre-fetched metadata values.
    /// </summary>
    public string ResolveFromMetadata(
        string? peProductOrDescription,
        string? initialTooltip,
        string? exeName,
        string? subKeyName = null)
    {
        if (!string.IsNullOrWhiteSpace(peProductOrDescription))
        {
            string trimmedPe = peProductOrDescription.Trim();
            if (!IsGenericPlaceholder(trimmedPe))
            {
                return trimmedPe;
            }
        }

        string? cleanedTooltip = ExtractFirstNonEmptyLine(initialTooltip);
        if (!string.IsNullOrWhiteSpace(cleanedTooltip))
        {
            return cleanedTooltip;
        }

        if (!string.IsNullOrWhiteSpace(exeName))
        {
            string trimmedExe = exeName.Trim();
            string stem = trimmedExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? trimmedExe[..^4]
                : Path.GetFileNameWithoutExtension(trimmedExe);

            if (!string.IsNullOrWhiteSpace(stem))
            {
                return stem;
            }
        }

        if (!string.IsNullOrWhiteSpace(subKeyName))
        {
            return subKeyName.Trim();
        }

        return "Unknown App";
    }

    private static string? ExtractFirstNonEmptyLine(string? tooltip)
    {
        if (string.IsNullOrWhiteSpace(tooltip))
        {
            return null;
        }

        string[] lines = tooltip.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                return trimmed;
            }
        }

        return null;
    }

    private static bool IsGenericPlaceholder(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            || value.Equals("N/A", StringComparison.OrdinalIgnoreCase)
            || value.Equals("TODO", StringComparison.OrdinalIgnoreCase);
    }
}
