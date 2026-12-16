using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;

namespace StartLauncher.App.ViewModels;

/// <summary>A row of the main list: a shortcut or a group header (§10.1).</summary>
public abstract class ListRowViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private BoxPosition _box;

    /// <summary>Where the row sits in its group's box (drawn as one tinted panel); set by the list.</summary>
    public BoxPosition Box
    {
        get => _box;
        set => SetProperty(ref _box, value);
    }

    /// <summary>The shortcut id or the group id; used to keep the selection across rebuilds.</summary>
    public abstract Guid Key { get; }
    public abstract string AutomationName { get; }
    /// <summary>How to work with the row (tooltip / screen-reader help).</summary>
    public abstract string HelpText { get; }
}

/// <summary>How a row joins its group's box (§10.1).</summary>
public enum BoxPosition
{
    /// <summary>Top level, outside any group.</summary>
    None,
    /// <summary>Header of an expanded group with members: top of the box.</summary>
    Header,
    /// <summary>Header of a collapsed or empty group: the whole box.</summary>
    Closed,
    /// <summary>A member with more members below.</summary>
    Middle,
    /// <summary>The last visible member: bottom of the box.</summary>
    Last,
}

/// <summary>A group header row (§6.7): chevron, name and count. Immutable: rebuilt with the list.</summary>
public sealed class GroupRowViewModel : ListRowViewModel
{
    public GroupRowViewModel(Guid id, string name, int count, int disabledCount, bool isCollapsed)
    {
        Id = id;
        Name = name;
        Count = count;
        DisabledCount = disabledCount;
        IsCollapsed = isCollapsed;
    }

    public Guid Id { get; }
    public override Guid Key => Id;
    public string Name { get; }
    public int Count { get; }
    public int DisabledCount { get; }
    public bool IsCollapsed { get; }
    /// <summary>Segoe glyph: ChevronRight when collapsed, ChevronDown when expanded.</summary>
    public string Chevron => IsCollapsed ? "\uE76C" : "\uE70D";
    /// <summary>Expanded and empty: the box shows a "Drag shortcuts here" drop area.</summary>
    public bool ShowDropHere => Count == 0 && !IsCollapsed;
    public string CountText => DisabledCount > 0 ? $"{Count} ({DisabledCount} disabled)" : Count.ToString();
    /// <summary>Explains the naming rule right on the header; for an empty group, how to fill it.</summary>
    public string HintText => $"Start Menu: \u2039name\u203A {Name}";

    public override string HelpText
        => "Group. Drag shortcuts onto this header to add them. Edit or F2 or double-click renames; Space collapses; "
           + "Delete removes the group and keeps its shortcuts. Right-click for more.";

    public override string AutomationName
        => $"Group {Name}, {(Count == 1 ? "1 shortcut" : $"{Count} shortcuts")}"
           + (DisabledCount > 0 ? $", {DisabledCount} disabled" : "") + (IsCollapsed ? ", collapsed" : ", expanded");
}

/// <summary>One shortcut row of the main list (§10.1). Immutable: rebuilt whenever the library or markers change.</summary>
public sealed class ShortcutItemViewModel : ListRowViewModel
{
    public ShortcutItemViewModel(Shortcut shortcut, IReadOnlyList<PlanWarning> warnings, string? groupName = null, Guid? groupId = null)
    {
        Shortcut = shortcut;
        Markers = BuildMarkers(shortcut, warnings);
        GroupName = groupName;
        GroupId = groupId;
    }

    public override Guid Key => Id;

    public override string HelpText
        => "Drag to reorder or onto a group header. Alt+Up/Down moves. Move to group (toolbar or right-click) groups and ungroups.";

    /// <summary>The group this shortcut is in, or null.</summary>
    public string? GroupName { get; }
    public Guid? GroupId { get; }
    public bool IsGrouped => GroupId is not null;

    /// <summary>The name in the Start Menu: "&lt;name&gt; &lt;group&gt;" for grouped shortcuts (§6.7).</summary>
    public string StartMenuName => ShortcutLibrary.StartMenuName(Name, GroupName);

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
    public override string AutomationName
        => $"{Name}{(IsGrouped ? $" in group {GroupName}" : "")}, {TypeText}, {Target}{(Markers.Count > 0 ? ", " + string.Join(", ", Markers) : "")}";

    public bool Matches(string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        var q = search.Trim();
        return Name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || StartMenuName.Contains(q, StringComparison.OrdinalIgnoreCase)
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
