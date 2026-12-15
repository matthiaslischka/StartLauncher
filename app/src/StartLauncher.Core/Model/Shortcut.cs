using System.Text.Json;

namespace StartLauncher.Core.Model;

/// <summary>Icon stored in the library: a 256x256 PNG, base64 in JSON (§6.3).</summary>
public sealed record IconData(byte[] Png)
{
    public bool Equals(IconData? other) => other is not null && Png.AsSpan().SequenceEqual(other.Png);
    public override int GetHashCode() => Png.Length;
}

/// <summary>
/// One library entry (§6.2/§6.3). Every field is stored explicitly (D14).
/// Unknown JSON properties are kept in <see cref="ExtensionData"/> and written back unchanged (§6.6).
/// Treat shortcuts as values: edits work on copies made with Clone().
/// </summary>
public abstract class Shortcut
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public IconData? Icon { get; set; }
    public abstract ShortcutType Type { get; }

    /// <summary>Unknown properties, preserved verbatim for round-trip.</summary>
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public Shortcut Clone()
    {
        var c = (Shortcut)MemberwiseClone();
        c.ExtensionData = ExtensionData is null ? null : new Dictionary<string, JsonElement>(ExtensionData);
        CloneMutableMembers(c);
        return c;
    }

    protected virtual void CloneMutableMembers(Shortcut clone) { }
}

public sealed class UrlShortcut : Shortcut
{
    public override ShortcutType Type => ShortcutType.Url;
    public string Url { get; set; } = "";
    /// <summary>null = default browser.</summary>
    public string? BrowserPath { get; set; }
    /// <summary>Used only when BrowserPath is set; inserted before the URL.</summary>
    public string BrowserArguments { get; set; } = "";
}

public sealed class ApplicationShortcut : Shortcut
{
    public override ShortcutType Type => ShortcutType.Application;
    public string Path { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string? WorkingDirectory { get; set; }
    public WindowStyle WindowStyle { get; set; } = WindowStyle.Normal;
    public bool RunAsAdmin { get; set; }
}

public sealed class FileShortcut : Shortcut
{
    public override ShortcutType Type => ShortcutType.File;
    public string Path { get; set; } = "";
}

public sealed class FolderShortcut : Shortcut
{
    public override ShortcutType Type => ShortcutType.Folder;
    public string Path { get; set; } = "";
}

public sealed class ScriptShortcut : Shortcut
{
    public override ShortcutType Type => ShortcutType.Script;
    public ScriptShell Shell { get; set; } = ScriptShell.Cmd;
    /// <summary>Null when Shell = Cmd.</summary>
    public PowerShellEdition? PowerShellEdition { get; set; }
    /// <summary>Written verbatim (line endings normalized to CRLF at generation).</summary>
    public string Content { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string? WorkingDirectory { get; set; }
    /// <summary>Insertion-ordered; keys unique case-insensitive.</summary>
    public Dictionary<string, string> Environment { get; set; } = new();
    public WindowStyle WindowStyle { get; set; } = WindowStyle.Normal;
    public bool KeepOpen { get; set; }
    public bool RunAsAdmin { get; set; }
    /// <summary>PowerShell only; false for cmd.</summary>
    public bool LoadProfile { get; set; }

    protected override void CloneMutableMembers(Shortcut clone)
        => ((ScriptShortcut)clone).Environment = new Dictionary<string, string>(Environment);
}

/// <summary>
/// A shortcut whose "type" this version does not understand.
/// Kept as raw JSON, written back unchanged, never generated, shown as "unsupported type" (§6.6).
/// Id/Name are best-effort reads from the raw element (Id may be Guid.Empty).
/// </summary>
public sealed class UnsupportedShortcut : Shortcut
{
    public override ShortcutType Type => ShortcutType.Unsupported;
    public string RawType { get; set; } = "";
    public JsonElement Raw { get; set; }
}
