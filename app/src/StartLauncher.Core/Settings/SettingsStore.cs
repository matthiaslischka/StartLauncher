using System.Text.Json;
using System.Text.Json.Serialization;
using StartLauncher.Core.Library;

namespace StartLauncher.Core.Settings;

public enum Theme { System, Light, Dark }

/// <summary>Local, never-synced settings (§5.4). Deliberately nothing else (D14).</summary>
public sealed record LocalSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    /// <summary>Absolute path to the library file; null = default location.</summary>
    public string? LibraryPath { get; init; }
    public Theme Theme { get; init; } = Theme.System;
    /// <summary>Check GitHub for a newer release at startup (§10.6). Missing in older files = on.</summary>
    public bool CheckForUpdates { get; init; } = true;
    /// <summary>Groups collapsed in the main list on this machine (§6.7). A view preference, never synced.</summary>
    public IReadOnlyList<Guid> CollapsedGroups { get; init; } = [];
}

/// <summary>Loads and atomically saves <c>settings.json</c> in the local data folder.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private readonly AppPaths _paths;

    public SettingsStore(AppPaths paths) => _paths = paths;

    public string FilePath => _paths.SettingsFile;
    public bool Exists => File.Exists(_paths.SettingsFile);

    /// <summary>Missing or unreadable/corrupt file → defaults.</summary>
    public LocalSettings Load()
    {
        try
        {
            if (!File.Exists(_paths.SettingsFile)) return new LocalSettings();
            var bytes = File.ReadAllBytes(_paths.SettingsFile);
            return JsonSerializer.Deserialize<LocalSettings>(bytes, Options) ?? new LocalSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new LocalSettings();
        }
    }

    /// <summary>Writes settings.json via temp file + replace.</summary>
    public void Save(LocalSettings settings)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(settings with { SchemaVersion = LocalSettings.CurrentSchemaVersion }, Options);
        AtomicFile.Write(_paths.SettingsFile, bytes);
    }

    /// <summary>The effective library path: <see cref="LocalSettings.LibraryPath"/> or the default.</summary>
    public string ResolveLibraryPath(LocalSettings settings)
        => string.IsNullOrWhiteSpace(settings.LibraryPath) ? _paths.DefaultLibraryPath : Path.GetFullPath(settings.LibraryPath);
}
