using System.Text.Json;
using System.Text.Json.Serialization;
using SuperTray.Core.Interfaces;
using SuperTray.Core.Models;

namespace SuperTray.Services;

/// <summary>
/// Persists <see cref="AppSettings"/> as JSON in <c>%LOCALAPPDATA%\SuperTray\settings.json</c>
/// and manages the <c>backups</c> folder path.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new();
    private readonly string _baseDirectory;
    private readonly string _settingsFilePath;
    private readonly string _backupDirectory;

    public JsonSettingsStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SuperTray"))
    {
    }

    public JsonSettingsStore(string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            throw new ArgumentException("Base directory must be specified.", nameof(baseDirectory));
        }

        _baseDirectory = baseDirectory;
        _settingsFilePath = Path.Combine(_baseDirectory, "settings.json");
        _backupDirectory = Path.Combine(_baseDirectory, "backups");
    }

    /// <inheritdoc />
    public AppSettings Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_settingsFilePath))
            {
                return new AppSettings();
            }

            try
            {
                string json = File.ReadAllText(_settingsFilePath);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new AppSettings();
                }

                AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
                if (loaded is null)
                {
                    return new AppSettings();
                }

                NormalizeCollections(loaded);
                return loaded;
            }
            catch
            {
                return new AppSettings();
            }
        }
    }

    /// <inheritdoc />
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_gate)
        {
            NormalizeCollections(settings);
            Directory.CreateDirectory(_baseDirectory);

            string json = JsonSerializer.Serialize(settings, SerializerOptions);
            string tempPath = Path.Combine(_baseDirectory, $"settings.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, _settingsFilePath, overwrite: true);
            }
            catch
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                        // Ignore cleanup failure.
                    }
                }

                File.WriteAllText(_settingsFilePath, json);
            }
        }
    }

    /// <inheritdoc />
    public string GetBackupDirectory()
    {
        Directory.CreateDirectory(_backupDirectory);
        return _backupDirectory;
    }

    private static void NormalizeCollections(AppSettings settings)
    {
        var normalizedRules = new Dictionary<string, VisibilityRule>(StringComparer.OrdinalIgnoreCase);
        if (settings.VisibilityRules is not null)
        {
            foreach (KeyValuePair<string, VisibilityRule> kvp in settings.VisibilityRules)
            {
                if (string.IsNullOrWhiteSpace(kvp.Key) || kvp.Value is null)
                {
                    continue;
                }

                string normalizedKey = kvp.Key.Trim().ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(kvp.Value.NormalizedExeKey))
                {
                    kvp.Value.NormalizedExeKey = normalizedKey;
                }
                else
                {
                    kvp.Value.NormalizedExeKey = kvp.Value.NormalizedExeKey.Trim().ToLowerInvariant();
                }

                normalizedRules[normalizedKey] = kvp.Value;
            }
        }

        settings.VisibilityRules = normalizedRules;

        var normalizedKnown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (settings.KnownSubKeys is not null)
        {
            foreach (string subKey in settings.KnownSubKeys)
            {
                if (!string.IsNullOrWhiteSpace(subKey))
                {
                    normalizedKnown.Add(subKey.Trim());
                }
            }
        }

        settings.KnownSubKeys = normalizedKnown;
    }
}
