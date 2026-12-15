using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;

namespace StartLauncher.App.ViewModels;

/// <summary>One row of the main list (§10.1). Immutable: rebuilt whenever the library or markers change.</summary>
public sealed class ShortcutItemViewModel
{
    public ShortcutItemViewModel(Shortcut shortcut, IReadOnlyList<PlanWarning> warnings)
    {
        Shortcut = shortcut;
        Markers = BuildMarkers(shortcut, warnings);
    }

    /// <summary>A private copy of the library entry.</summary>
    public Shortcut Shortcut { get; }

    public Guid Id => Shortcut.Id;
    public string Name => Shortcut.Name;
    public bool IsEnabled => Shortcut.Enabled;
    public bool IsSupported => Shortcut is not UnsupportedShortcut;
    public bool CanToggle => IsSupported && Shortcut.Id != Guid.Empty;
    public byte[]? IconPng => Shortcut.Icon?.Png;
    public string Glyph => TypeGlyphs.For(Shortcut.Type);
    public string TypeText => TypeText_(Shortcut);

    /// <summary>Palette key for the type color (see BrandPalette: Type{Key}Brush / Type{Key}TileBrush).</summary>
    public string ColorKey => Shortcut switch
    {
        UrlShortcut => "Url",
        ApplicationShortcut => "App",
        FileShortcut => "File",
        FolderShortcut => "Folder",
        ScriptShortcut { Shell: ScriptShell.PowerShell } => "PowerShell",
        ScriptShortcut => "Cmd",
        _ => "Other",
    };
    public string Target => TargetSummary(Shortcut);

    public IReadOnlyList<string> Markers { get; }
    public bool HasWarning => Markers.Any(m => m.StartsWith('⚠'));
    public string MarkerText => string.Join("  ·  ", Markers);

    /// <summary>Screen-reader text for the row.</summary>
    public string AutomationName
        => $"{Name}, {TypeText}, {Target}{(Markers.Count > 0 ? ", " + string.Join(", ", Markers) : "")}";

    public bool Matches(string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        var q = search.Trim();
        return Name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || Target.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private static string TypeText_(Shortcut s) => s switch
    {
        UrlShortcut => "URL",
        ApplicationShortcut => "Application",
        FileShortcut => "File",
        FolderShortcut => "Folder",
        ScriptShortcut { Shell: ScriptShell.PowerShell } => "PowerShell",
        ScriptShortcut => "CMD script",
        UnsupportedShortcut u => string.IsNullOrEmpty(u.RawType) ? "Unknown" : u.RawType,
        _ => s.Type.ToString(),
    };

    public static string TargetSummary(Shortcut s) => s switch
    {
        UrlShortcut u => u.Url,
        ApplicationShortcut a => string.IsNullOrEmpty(a.Arguments) ? a.Path : $"{a.Path} {a.Arguments}",
        FileShortcut f => f.Path,
        FolderShortcut d => d.Path,
        ScriptShortcut sc => FirstLine(sc.Content),
        _ => "",
    };

    private static string FirstLine(string content)
    {
        foreach (var line in content.Replace("\r\n", "\n").Split('\n'))
            if (!string.IsNullOrWhiteSpace(line)) return line.Trim();
        return "";
    }

    private static IReadOnlyList<string> BuildMarkers(Shortcut s, IReadOnlyList<PlanWarning> warnings)
    {
        var markers = new List<string>();
        if (s is UnsupportedShortcut) markers.Add("unsupported type");
        if (!s.Enabled) markers.Add("disabled");
        foreach (var w in warnings)
        {
            markers.Add(w.Kind switch
            {
                PlanWarningKind.PathNotFound => "⚠ path not found",
                PlanWarningKind.PwshNotFound => "⚠ pwsh missing",
                PlanWarningKind.EmptyScript => "⚠ script is empty",
                _ => "⚠ " + w.Message,
            });
        }
        return markers.Distinct().ToList();
    }
}

/// <summary>Default icons: Segoe Fluent Icons (Windows 11) / Segoe MDL2 Assets (Windows 10) glyphs.</summary>
public static class TypeGlyphs
{
    public static string For(ShortcutType type) => type switch
    {
        ShortcutType.Url => "",          // Globe
        ShortcutType.Application => "",  // AllApps
        ShortcutType.File => "",         // Document
        ShortcutType.Folder => "",       // Folder
        ShortcutType.Script => "",       // CommandPrompt
        _ => "",                         // Unknown
    };
}
