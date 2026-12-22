using System.Text.RegularExpressions;
using SuperTray.Core.Interfaces;

namespace SuperTray.Core.Services;

/// <summary>
/// Resolves Windows Known Folder GUID prefixes and environment variables in tray executable paths,
/// extracts executable names, and classifies system, packaged/AUMID, and network UNC paths.
/// </summary>
public sealed partial class KnownFolderPathResolver
{
    private static readonly IReadOnlyDictionary<Guid, string> FallbackFolderTemplates = new Dictionary<Guid, string>
    {
        [Guid.Parse("1AC14E77-02E7-4E5D-B744-2EB1AE5198B7")] = @"%SystemRoot%\System32",
        [Guid.Parse("D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27")] = @"%SystemRoot%\SysWOW64",
        [Guid.Parse("F38BF404-1D43-42F2-9305-67DE0B28FC23")] = @"%SystemRoot%",
        [Guid.Parse("6D809377-6AF0-444B-8957-A3773F02200E")] = @"%ProgramFiles%",
        [Guid.Parse("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E")] = @"%ProgramFiles(x86)%",
        [Guid.Parse("905E63B6-C1BF-494E-B29C-65B732D3D21A")] = @"%ProgramFiles%",
        [Guid.Parse("6365D5A7-0F0D-45E5-87F6-0DA56B6A4F7D")] = @"%CommonProgramFiles%",
        [Guid.Parse("DE974D24-D9C6-4D3E-BF91-F4455120B917")] = @"%CommonProgramFiles(x86)%",
        [Guid.Parse("F7F1ED05-9F6D-47A2-AAAE-29D317C6F066")] = @"%CommonProgramFiles%",
        [Guid.Parse("F1B32785-6FBA-4FCF-9D55-7B8E7F157091")] = @"%LOCALAPPDATA%",
        [Guid.Parse("A520A1A4-1780-4FF6-BD18-167343C5AF16")] = @"%USERPROFILE%\AppData\LocalLow",
        [Guid.Parse("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D")] = @"%APPDATA%",
        [Guid.Parse("62AB5D82-FDC1-4DC3-A9DD-070D1D495D97")] = @"%ProgramData%",
        [Guid.Parse("5E6C858F-0E22-4760-9AFE-EA3317B67173")] = @"%USERPROFILE%",
        [Guid.Parse("5CD7AEE2-2219-4A67-B85D-6C9CE15660CB")] = @"%LOCALAPPDATA%\Programs",
        [Guid.Parse("BCBD3057-CA5C-4622-B42D-BC56DB0AE516")] = @"%LOCALAPPDATA%\Programs\Common",
        [Guid.Parse("A77F5D77-2E2B-44C3-A6A2-ABA601054A51")] = @"%APPDATA%\Microsoft\Windows\Start Menu\Programs",
        [Guid.Parse("0139D44E-6AFE-49F2-8690-3DAFCAE6FFB8")] = @"%ProgramData%\Microsoft\Windows\Start Menu\Programs",
        [Guid.Parse("B97D20BB-F46A-4C97-BA10-5E3608430854")] = @"%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup",
        [Guid.Parse("82A5EA35-D9CD-47C5-9629-E15D2F714E6E")] = @"%ProgramData%\Microsoft\Windows\Start Menu\Programs\Startup"
    };

    private readonly IKnownFolderResolver? _knownFolderResolver;
    private readonly Dictionary<string, string>? _environmentVariables;

    public KnownFolderPathResolver(
        IKnownFolderResolver? knownFolderResolver = null,
        IReadOnlyDictionary<string, string>? environmentVariables = null)
    {
        _knownFolderResolver = knownFolderResolver;
        if (environmentVariables is not null)
        {
            _environmentVariables = new Dictionary<string, string>(environmentVariables, StringComparer.OrdinalIgnoreCase);
        }
    }

    [GeneratedRegex("%([^%]+)%", RegexOptions.CultureInvariant)]
    private static partial Regex EnvVarRegex();

    /// <summary>
    /// Expands leading Known Folder GUID prefixes and <c>%ENV%</c> variables in <paramref name="rawPath"/>.
    /// </summary>
    public string ResolvePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return string.Empty;
        }

        string path = TrimOuterQuotes(rawPath.Trim());
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        if (path.StartsWith('{'))
        {
            int closingBraceIndex = path.IndexOf('}');
            if (closingBraceIndex > 1 && Guid.TryParse(path.AsSpan(0, closingBraceIndex + 1), out Guid folderId))
            {
                string? folderBase = _knownFolderResolver?.ResolveKnownFolder(folderId);
                if (string.IsNullOrWhiteSpace(folderBase) &&
                    FallbackFolderTemplates.TryGetValue(folderId, out string? fallbackTemplate))
                {
                    folderBase = fallbackTemplate;
                }

                if (!string.IsNullOrWhiteSpace(folderBase))
                {
                    string remainder = path[(closingBraceIndex + 1)..].TrimStart('\\', '/');
                    string cleanBase = folderBase.Trim().TrimEnd('\\', '/');
                    path = string.IsNullOrEmpty(remainder)
                        ? cleanBase
                        : $"{cleanBase}\\{remainder}";
                }
            }
        }

        path = ExpandEnvironmentVariables(path);
        return path;
    }

    /// <summary>
    /// Extracts the executable filename (e.g. <c>Discord.exe</c>) from a path using either <c>\</c> or <c>/</c> separators.
    /// Returns an empty string when no <c>.exe</c> filename is present (such as packaged AUMIDs).
    /// </summary>
    public string ExtractExeName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string trimmed = TrimOuterQuotes(path.Trim());
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return string.Empty;
        }

        int lastSeparator = trimmed.LastIndexOfAny(['\\', '/']);
        string candidate = lastSeparator >= 0 ? trimmed[(lastSeparator + 1)..] : trimmed;

        return candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? candidate
            : string.Empty;
    }

    /// <summary>
    /// Computes the normalized lowercase executable key for matching visibility rules across app updates,
    /// falling back to normalized resolved path, raw path, or subkey name when no <c>.exe</c> filename exists.
    /// </summary>
    public string ComputeNormalizedExeKey(string? exeName, string? rawPath, string? resolvedPath, string subKeyName)
    {
        if (!string.IsNullOrWhiteSpace(exeName) &&
            exeName.Trim().EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return exeName.Trim().ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(resolvedPath))
        {
            return TrimOuterQuotes(resolvedPath.Trim()).ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(rawPath))
        {
            return TrimOuterQuotes(rawPath.Trim()).ToLowerInvariant();
        }

        return (subKeyName ?? string.Empty).Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="path"/> points to a Windows system or WindowsApps location.
    /// </summary>
    public bool IsWindowsSystemPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = TrimOuterQuotes(path.Trim()).Replace('/', '\\');

        return normalized.Contains(@"\windows\", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(@"\windows", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains(@"\windows\system32\", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(@"\windows\system32", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains(@"\windows\syswow64\", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(@"\windows\syswow64", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(@"\windows\explorer.exe", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains(@"\windowsapps\", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("%systemroot%", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("%windir%", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith(@"systemroot\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns <c>true</c> if either <paramref name="rawPath"/> or <paramref name="resolvedPath"/> represents
    /// an MSIX/Store packaged app, <c>ms-appx://</c> URI, <c>shell:AppsFolder</c>, AUMID, or non-rooted package identifier.
    /// </summary>
    public bool IsPackagedOrAumidPath(string? rawPath, string? resolvedPath)
    {
        return IsSinglePackagedOrAumid(rawPath) || IsSinglePackagedOrAumid(resolvedPath);
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="path"/> is a network UNC path starting with <c>\\</c>.
    /// </summary>
    public bool IsNetworkUncPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string trimmed = TrimOuterQuotes(path.Trim());
        if (!trimmed.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return trimmed.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private string ExpandEnvironmentVariables(string input)
    {
        string current = input;
        for (int depth = 0; depth < 5; depth++)
        {
            bool changed = false;
            string next = EnvVarRegex().Replace(current, match =>
            {
                string varName = match.Groups[1].Value;
                string? value = LookupEnvVar(varName);
                if (value is not null)
                {
                    changed = true;
                    return value;
                }

                return match.Value;
            });

            current = next;
            if (!changed)
            {
                break;
            }
        }

        return current;
    }

    private string? LookupEnvVar(string name)
    {
        if (_environmentVariables is not null && _environmentVariables.TryGetValue(name, out string? customValue))
        {
            return customValue;
        }

        string? envValue = Environment.GetEnvironmentVariable(name);
        if (envValue is not null)
        {
            return envValue;
        }

        if (string.Equals(name, "SystemRoot", StringComparison.OrdinalIgnoreCase))
        {
            return LookupDirect("WINDIR");
        }

        if (string.Equals(name, "ProgramFiles", StringComparison.OrdinalIgnoreCase))
        {
            return LookupDirect("ProgramW6432");
        }

        return null;
    }

    private string? LookupDirect(string name)
    {
        if (_environmentVariables is not null && _environmentVariables.TryGetValue(name, out string? customValue))
        {
            return customValue;
        }

        return Environment.GetEnvironmentVariable(name);
    }

    private static bool IsSinglePackagedOrAumid(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string trimmed = TrimOuterQuotes(path.Trim());
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return false;
        }

        if (trimmed.StartsWith("ms-appx://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("ms-appx:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("shell:AppsFolder", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains('!'))
        {
            return true;
        }

        string normalized = trimmed.Replace('/', '\\');
        if (normalized.Contains(@"\Program Files\WindowsApps\", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        bool isRooted = (trimmed.Length >= 3 && char.IsLetter(trimmed[0]) && trimmed[1] == ':' && (trimmed[2] == '\\' || trimmed[2] == '/'))
            || trimmed.StartsWith(@"\\", StringComparison.Ordinal)
            || trimmed.StartsWith('/')
            || trimmed.StartsWith('{')
            || trimmed.StartsWith('%');

        if (!isRooted &&
            !trimmed.Contains('\\') &&
            !trimmed.Contains('/') &&
            !trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static string TrimOuterQuotes(string value)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            return value[1..^1].Trim();
        }

        return value;
    }
}
