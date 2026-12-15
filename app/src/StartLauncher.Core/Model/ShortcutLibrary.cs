using System.Text.Json;

namespace StartLauncher.Core.Model;

/// <summary>The in-memory library (startlauncher.json, §6).</summary>
public sealed class ShortcutLibrary
{
    public const int CurrentSchemaVersion = 1;

    /// <summary>Version as read from disk. Greater than Current means read-only (§6.6).</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public List<Shortcut> Shortcuts { get; set; } = new();
    /// <summary>Unknown root properties, preserved verbatim.</summary>
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public bool IsNewerThanApp => SchemaVersion > CurrentSchemaVersion;

    public ShortcutLibrary DeepClone() => new()
    {
        SchemaVersion = SchemaVersion,
        Shortcuts = Shortcuts.Select(s => s.Clone()).ToList(),
        ExtensionData = ExtensionData is null ? null : new Dictionary<string, JsonElement>(ExtensionData),
    };
}
