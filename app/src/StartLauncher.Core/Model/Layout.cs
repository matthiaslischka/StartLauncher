namespace StartLauncher.Core.Model;

/// <summary>
/// One top-level entry of the library layout (§6.7): either an ungrouped shortcut or a group.
/// The layout defines the order shown in the app and which group each shortcut belongs to.
/// </summary>
public abstract class LayoutNode
{
    private protected LayoutNode() { }

    public abstract LayoutNode Clone();
}

/// <summary>An ungrouped shortcut at the top level, referenced by id.</summary>
public sealed class ShortcutNode : LayoutNode
{
    public ShortcutNode(Guid shortcutId) => ShortcutId = shortcutId;

    public Guid ShortcutId { get; }

    public override LayoutNode Clone() => new ShortcutNode(ShortcutId);
}

/// <summary>
/// A group (one level only). Its name is appended to the Start Menu name of every shortcut in it:
/// "taskboard" in group "oebb" appears as "taskboard oebb".
/// </summary>
public sealed class GroupNode : LayoutNode
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Member shortcut ids, in display order.</summary>
    public List<Guid> ShortcutIds { get; set; } = new();

    public override LayoutNode Clone() => new GroupNode { Id = Id, Name = Name, ShortcutIds = new List<Guid>(ShortcutIds) };
}
