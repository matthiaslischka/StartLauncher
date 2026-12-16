using StartLauncher.Core.Model;
using StartLauncher.Core.Validation;

namespace StartLauncher.Core.Library;

/// <summary>Where a dragged or moved item goes (§6.7).</summary>
public abstract record LayoutTarget
{
    private LayoutTarget() { }

    /// <summary>Directly before or after a shortcut, in the same container (its group or the top level).</summary>
    public sealed record NextToShortcut(Guid ShortcutId, bool After) : LayoutTarget;

    /// <summary>Directly before or after a group, at the top level.</summary>
    public sealed record NextToGroup(Guid GroupId, bool After) : LayoutTarget;

    /// <summary>Into a group: at its start or its end.</summary>
    public sealed record IntoGroup(Guid GroupId, bool AtStart = false) : LayoutTarget;

    /// <summary>The end of the top level.</summary>
    public sealed record End : LayoutTarget;
}

/// <summary>
/// Pure functions over a layout (§6.7). Each returns a new list and never changes its input.
/// The result is saved with <see cref="LibraryEdit.SetLayout"/>.
/// </summary>
public static class LayoutOperations
{
    public static List<LayoutNode> Clone(IEnumerable<LayoutNode> layout) => layout.Select(n => n.Clone()).ToList();

    private static GroupNode? FindGroup(List<LayoutNode> layout, Guid groupId)
        => layout.OfType<GroupNode>().FirstOrDefault(g => g.Id == groupId);

    private static GroupNode? GroupContaining(List<LayoutNode> layout, Guid shortcutId)
        => layout.OfType<GroupNode>().FirstOrDefault(g => g.ShortcutIds.Contains(shortcutId));

    private static int TopIndexOfShortcut(List<LayoutNode> layout, Guid shortcutId)
        => layout.FindIndex(n => n is ShortcutNode s && s.ShortcutId == shortcutId);

    private static int TopIndexOfGroup(List<LayoutNode> layout, Guid groupId)
        => layout.FindIndex(n => n is GroupNode g && g.Id == groupId);

    /// <summary>Removes a shortcut from wherever it is.</summary>
    private static void RemoveShortcut(List<LayoutNode> layout, Guid shortcutId)
    {
        layout.RemoveAll(n => n is ShortcutNode s && s.ShortcutId == shortcutId);
        foreach (var g in layout.OfType<GroupNode>()) g.ShortcutIds.Remove(shortcutId);
    }

    /// <summary>Moves a shortcut to <paramref name="target"/>. A target that no longer exists means the end.</summary>
    public static List<LayoutNode> MoveShortcut(IEnumerable<LayoutNode> layout, Guid shortcutId, LayoutTarget target)
    {
        var result = Clone(layout);
        if (target is LayoutTarget.NextToShortcut { ShortcutId: var a } && a == shortcutId) return result;
        RemoveShortcut(result, shortcutId);
        switch (target)
        {
            case LayoutTarget.NextToShortcut t:
                if (GroupContaining(result, t.ShortcutId) is { } g)
                {
                    g.ShortcutIds.Insert(g.ShortcutIds.IndexOf(t.ShortcutId) + (t.After ? 1 : 0), shortcutId);
                    return result;
                }
                var i = TopIndexOfShortcut(result, t.ShortcutId);
                if (i >= 0)
                {
                    result.Insert(i + (t.After ? 1 : 0), new ShortcutNode(shortcutId));
                    return result;
                }
                break;
            case LayoutTarget.NextToGroup t:
                var gi = TopIndexOfGroup(result, t.GroupId);
                if (gi >= 0)
                {
                    result.Insert(gi + (t.After ? 1 : 0), new ShortcutNode(shortcutId));
                    return result;
                }
                break;
            case LayoutTarget.IntoGroup t:
                if (FindGroup(result, t.GroupId) is { } into)
                {
                    if (t.AtStart) into.ShortcutIds.Insert(0, shortcutId);
                    else into.ShortcutIds.Add(shortcutId);
                    return result;
                }
                break;
        }
        result.Add(new ShortcutNode(shortcutId));
        return result;
    }

    /// <summary>
    /// Moves a group to <paramref name="target"/> at the top level (groups never nest). A target inside a group
    /// means next to that group.
    /// </summary>
    public static List<LayoutNode> MoveGroup(IEnumerable<LayoutNode> layout, Guid groupId, LayoutTarget target)
    {
        var result = Clone(layout);
        var index = TopIndexOfGroup(result, groupId);
        if (index < 0) return result;
        var group = result[index];

        // Resolve the target to (anchor node, after) at the top level.
        LayoutNode? anchor = null;
        var after = false;
        switch (target)
        {
            case LayoutTarget.NextToShortcut t:
                anchor = (LayoutNode?)GroupContaining(result, t.ShortcutId)
                         ?? result.FirstOrDefault(n => n is ShortcutNode s && s.ShortcutId == t.ShortcutId);
                after = t.After;
                break;
            case LayoutTarget.NextToGroup t:
                anchor = FindGroup(result, t.GroupId);
                after = t.After;
                break;
            case LayoutTarget.IntoGroup t:
                anchor = FindGroup(result, t.GroupId);
                after = !t.AtStart;
                break;
        }
        if (ReferenceEquals(anchor, group)) return result;
        result.RemoveAt(index);
        if (anchor is null)
        {
            result.Add(group);
            return result;
        }
        var ai = result.IndexOf(anchor);
        result.Insert(ai + (after ? 1 : 0), group);
        return result;
    }

    /// <summary>
    /// Alt+↑ / Alt+↓ on a shortcut (§10.1). Inside a group it moves within the group and leaves it at the edges.
    /// At the top level it swaps with its neighbour, enters an expanded group next to it at the near edge, and
    /// skips over a collapsed one.
    /// </summary>
    public static List<LayoutNode> StepShortcut(IEnumerable<LayoutNode> layout, Guid shortcutId, bool down,
        IReadOnlySet<Guid> collapsedGroups)
    {
        var result = Clone(layout);
        if (GroupContaining(result, shortcutId) is { } g)
        {
            var i = g.ShortcutIds.IndexOf(shortcutId);
            var j = down ? i + 1 : i - 1;
            if (j >= 0 && j < g.ShortcutIds.Count)
            {
                (g.ShortcutIds[i], g.ShortcutIds[j]) = (g.ShortcutIds[j], g.ShortcutIds[i]);
                return result;
            }
            return MoveShortcut(result, shortcutId, new LayoutTarget.NextToGroup(g.Id, After: down));
        }

        var t = TopIndexOfShortcut(result, shortcutId);
        if (t < 0) return result;
        var n = down ? t + 1 : t - 1;
        if (n < 0 || n >= result.Count) return result;
        switch (result[n])
        {
            case ShortcutNode:
                (result[t], result[n]) = (result[n], result[t]);
                return result;
            case GroupNode neighbour when collapsedGroups.Contains(neighbour.Id):
                return MoveShortcut(result, shortcutId, new LayoutTarget.NextToGroup(neighbour.Id, After: down));
            case GroupNode neighbour:
                return MoveShortcut(result, shortcutId, new LayoutTarget.IntoGroup(neighbour.Id, AtStart: down));
        }
        return result;
    }

    /// <summary>Alt+↑ / Alt+↓ on a group: swaps it with its top-level neighbour.</summary>
    public static List<LayoutNode> StepGroup(IEnumerable<LayoutNode> layout, Guid groupId, bool down)
    {
        var result = Clone(layout);
        var t = TopIndexOfGroup(result, groupId);
        if (t < 0) return result;
        var n = down ? t + 1 : t - 1;
        if (n < 0 || n >= result.Count) return result;
        (result[t], result[n]) = (result[n], result[t]);
        return result;
    }

    /// <summary>Adds an empty group at the end of the top level.</summary>
    public static List<LayoutNode> AddGroup(IEnumerable<LayoutNode> layout, Guid groupId, string name)
    {
        var result = Clone(layout);
        result.Add(new GroupNode { Id = groupId, Name = ShortcutValidator.NormalizeName(name) });
        return result;
    }

    public static List<LayoutNode> RenameGroup(IEnumerable<LayoutNode> layout, Guid groupId, string name)
    {
        var result = Clone(layout);
        if (FindGroup(result, groupId) is { } g) g.Name = ShortcutValidator.NormalizeName(name);
        return result;
    }

    /// <summary>Deletes a group; its shortcuts stay where the group was, at the top level, in order.</summary>
    public static List<LayoutNode> DeleteGroup(IEnumerable<LayoutNode> layout, Guid groupId)
    {
        var result = Clone(layout);
        var index = TopIndexOfGroup(result, groupId);
        if (index < 0) return result;
        var g = (GroupNode)result[index];
        result.RemoveAt(index);
        result.InsertRange(index, g.ShortcutIds.Select(id => (LayoutNode)new ShortcutNode(id)));
        return result;
    }

    /// <summary>
    /// "Move to group": into the end of <paramref name="groupId"/>, or with null out of its group to the top
    /// level right after that group (an ungrouped shortcut stays where it is).
    /// </summary>
    public static List<LayoutNode> MoveToGroup(IEnumerable<LayoutNode> layout, Guid shortcutId, Guid? groupId)
    {
        var current = Clone(layout);
        if (groupId is { } id) return MoveShortcut(current, shortcutId, new LayoutTarget.IntoGroup(id));
        if (GroupContaining(current, shortcutId) is { } g)
            return MoveShortcut(current, shortcutId, new LayoutTarget.NextToGroup(g.Id, After: true));
        return current;
    }

    /// <summary>
    /// "Sort A–Z" for everything: the top level by name (groups by their name, mixed with ungrouped shortcuts),
    /// and the shortcuts inside every group.
    /// </summary>
    public static List<LayoutNode> SortAll(IEnumerable<LayoutNode> layout, Func<Guid, string> shortcutName)
    {
        var result = Clone(layout);
        foreach (var g in result.OfType<GroupNode>()) SortMembers(g, shortcutName);
        return result
            .OrderBy(n => n is GroupNode g ? g.Name : shortcutName(((ShortcutNode)n).ShortcutId), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(n => n is GroupNode g ? g.Id : ((ShortcutNode)n).ShortcutId)
            .ToList();
    }

    /// <summary>"Sort A–Z" for one group: only the shortcuts inside it.</summary>
    public static List<LayoutNode> SortGroup(IEnumerable<LayoutNode> layout, Guid groupId, Func<Guid, string> shortcutName)
    {
        var result = Clone(layout);
        if (FindGroup(result, groupId) is { } g) SortMembers(g, shortcutName);
        return result;
    }

    private static void SortMembers(GroupNode g, Func<Guid, string> shortcutName)
        => g.ShortcutIds = g.ShortcutIds
            .OrderBy(shortcutName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(id => id)
            .ToList();

    /// <summary>
    /// The first problem <paramref name="layout"/> would introduce into <paramref name="library"/> (a group name
    /// or Start Menu name clash), or null. Used to refuse a drop or rename before saving.
    /// </summary>
    public static string? FindNewProblem(ShortcutLibrary library, IEnumerable<LayoutNode> layout)
    {
        var before = library.DeepClone();
        before.NormalizeLayout();
        var known = ShortcutValidator.FindLayoutProblems(before).Select(p => p.Key).ToHashSet();
        var after = before.DeepClone();
        after.Layout = Clone(layout);
        after.NormalizeLayout();
        return ShortcutValidator.FindLayoutProblems(after).FirstOrDefault(p => !known.Contains(p.Key)).Message;
    }
}
