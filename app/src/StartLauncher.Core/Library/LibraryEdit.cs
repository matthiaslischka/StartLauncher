using StartLauncher.Core.Model;

namespace StartLauncher.Core.Library;

/// <summary>
/// One user action, saved atomically and re-applied by id when the file changed underneath (§8.2).
/// Enable/disable and edits are <see cref="Update"/>; duplicate is <see cref="Create"/>.
/// </summary>
public abstract record LibraryEdit
{
    private LibraryEdit() { }

    /// <summary>
    /// Add a new shortcut. Fails with a validation error if its Start Menu name conflicts.
    /// It is placed directly after <paramref name="After"/> (in the same group) when that shortcut still exists,
    /// otherwise at the end of the top level (§6.7).
    /// </summary>
    public sealed record Create(Shortcut Shortcut, Guid? After = null) : LibraryEdit;

    /// <summary>
    /// Replace the order and groups (§6.7): reorder, move into or out of a group, create, rename or delete a group,
    /// sort. Shortcuts the layout does not mention (added on another device meanwhile) go to the end.
    /// Last save wins; a notice says so when the layout was also changed on another device.
    /// </summary>
    public sealed record SetLayout(IReadOnlyList<LayoutNode> Layout) : LibraryEdit;

    /// <summary>Replace the shortcut with the same id. Local wins on concurrent changes.</summary>
    public sealed record Update(Shortcut Shortcut) : LibraryEdit;

    /// <summary>Remove the shortcut with this id, if still present.</summary>
    public sealed record Delete(Guid Id) : LibraryEdit;

    /// <summary>
    /// A whole import as one edit (§9.2). <paramref name="Adds"/> are created; <paramref name="Replaces"/>
    /// overwrite existing shortcuts by id (the existing id is already set on them) and keep their position.
    /// <paramref name="AddGroups"/> maps an added shortcut's id to the group it goes into: an existing group with
    /// that name (case-insensitive), or a new group at the end. Added shortcuts without a group go to the end.
    /// </summary>
    public sealed record ImportBatch(
        IReadOnlyList<Shortcut> Adds,
        IReadOnlyList<Shortcut> Replaces,
        IReadOnlyDictionary<Guid, string>? AddGroups = null) : LibraryEdit
    {
        public bool IsEmpty => Adds.Count == 0 && Replaces.Count == 0;
    }

    /// <summary>
    /// Several edits saved as one: a single re-read/merge, one backup, one atomic write, one regeneration.
    /// Used for bulk Delete/Enable/Disable on a multi-selection. All or nothing: if any part fails
    /// validation, nothing is written. Nested batches are not allowed.
    /// </summary>
    public sealed record Batch(IReadOnlyList<LibraryEdit> Edits) : LibraryEdit;

    /// <summary>Convenience: an Update that toggles enabled on a copy.</summary>
    public static Update SetEnabled(Shortcut shortcut, bool enabled)
    {
        var copy = shortcut.Clone();
        copy.Enabled = enabled;
        return new Update(copy);
    }
}
