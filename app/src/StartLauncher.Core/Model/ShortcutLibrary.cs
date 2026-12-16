using System.Text.Json;

namespace StartLauncher.Core.Model;

/// <summary>The in-memory library (startlauncher.json, §6).</summary>
public sealed class ShortcutLibrary
{
    /// <summary>2 = adds the layout (manual order and groups, §6.7).</summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>Version as read from disk. Greater than Current means read-only (§6.6).</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public List<Shortcut> Shortcuts { get; set; } = new();
    /// <summary>Order and groups (§6.7). Call <see cref="NormalizeLayout"/> after changing shortcuts or layout.</summary>
    public List<LayoutNode> Layout { get; set; } = new();
    /// <summary>Unknown root properties, preserved verbatim.</summary>
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public bool IsNewerThanApp => SchemaVersion > CurrentSchemaVersion;

    public ShortcutLibrary DeepClone() => new()
    {
        SchemaVersion = SchemaVersion,
        Shortcuts = Shortcuts.Select(s => s.Clone()).ToList(),
        Layout = Layout.Select(n => n.Clone()).ToList(),
        ExtensionData = ExtensionData is null ? null : new Dictionary<string, JsonElement>(ExtensionData),
    };

    public IEnumerable<GroupNode> Groups => Layout.OfType<GroupNode>();

    /// <summary>
    /// Makes the layout consistent with <see cref="Shortcuts"/>: drops references to shortcuts that no longer
    /// exist and repeated references (the first one wins), drops repeated group ids, and appends every shortcut
    /// the layout does not mention to the end of the top level, in <see cref="Shortcuts"/> order.
    /// Shortcuts without an id (unreadable entries) are never part of the layout.
    /// </summary>
    public void NormalizeLayout()
    {
        var existing = Shortcuts.Where(s => s.Id != Guid.Empty).Select(s => s.Id).ToHashSet();
        var seen = new HashSet<Guid>();
        var groupIds = new HashSet<Guid>();
        var result = new List<LayoutNode>();
        foreach (var node in Layout)
        {
            switch (node)
            {
                case ShortcutNode sn when existing.Contains(sn.ShortcutId) && seen.Add(sn.ShortcutId):
                    result.Add(sn);
                    break;
                case GroupNode g:
                    if (g.Id == Guid.Empty || !groupIds.Add(g.Id)) g.Id = NewGroupId(groupIds);
                    g.ShortcutIds = g.ShortcutIds.Where(id => existing.Contains(id) && seen.Add(id)).ToList();
                    result.Add(g);
                    break;
            }
        }
        foreach (var s in Shortcuts)
            if (s.Id != Guid.Empty && seen.Add(s.Id)) result.Add(new ShortcutNode(s.Id));
        Layout = result;
    }

    private static Guid NewGroupId(HashSet<Guid> taken)
    {
        Guid id;
        do id = Guid.NewGuid(); while (!taken.Add(id));
        return id;
    }

    /// <summary>The group each grouped shortcut belongs to, by shortcut id.</summary>
    public Dictionary<Guid, GroupNode> GroupIndex()
    {
        var map = new Dictionary<Guid, GroupNode>();
        foreach (var g in Groups)
            foreach (var id in g.ShortcutIds)
                map.TryAdd(id, g);
        return map;
    }

    /// <summary>The group <paramref name="shortcutId"/> belongs to, or null if it is ungrouped.</summary>
    public GroupNode? GroupOf(Guid shortcutId) => Groups.FirstOrDefault(g => g.ShortcutIds.Contains(shortcutId));

    /// <summary>The name shown in the Start Menu: "&lt;name&gt; &lt;group&gt;", or just the name when ungrouped.</summary>
    public static string StartMenuName(string name, string? groupName)
        => string.IsNullOrWhiteSpace(groupName) ? name.Trim() : name.Trim() + " " + groupName.Trim();

    /// <inheritdoc cref="StartMenuName(string, string?)"/>
    public string StartMenuNameOf(Shortcut shortcut) => StartMenuName(shortcut.Name, GroupOf(shortcut.Id)?.Name);

    /// <summary>Shortcut ids in display order (top level, groups expanded in place).</summary>
    public IEnumerable<Guid> OrderedIds()
    {
        foreach (var node in Layout)
        {
            if (node is ShortcutNode sn) yield return sn.ShortcutId;
            else if (node is GroupNode g)
                foreach (var id in g.ShortcutIds) yield return id;
        }
    }

    /// <summary>True if both layouts have the same order, groups, group names and members.</summary>
    public static bool LayoutEquals(IReadOnlyList<LayoutNode> a, IReadOnlyList<LayoutNode> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            switch (a[i], b[i])
            {
                case (ShortcutNode x, ShortcutNode y) when x.ShortcutId == y.ShortcutId:
                    continue;
                case (GroupNode x, GroupNode y) when x.Id == y.Id && x.Name == y.Name && x.ShortcutIds.SequenceEqual(y.ShortcutIds):
                    continue;
                default:
                    return false;
            }
        }
        return true;
    }
}
