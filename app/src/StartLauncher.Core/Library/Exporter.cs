using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;

namespace StartLauncher.Core.Library;

/// <summary>
/// Export (§9.1): the library format itself, all or selected shortcuts, icons included, current schema.
/// The layout (order and groups, §6.7) is exported too; a selection keeps the groups its shortcuts are in.
/// </summary>
public static class Exporter
{
    /// <param name="selectedIds">Shortcut ids to export, or null for all shortcuts.</param>
    /// <param name="selectedGroupIds">Groups to export even if empty (a selected group header).</param>
    /// <exception cref="InvalidOperationException">The library has a newer schema (read-only mode).</exception>
    public static byte[] Export(ShortcutLibrary library, IEnumerable<Guid>? selectedIds = null, IEnumerable<Guid>? selectedGroupIds = null)
    {
        if (library.IsNewerThanApp)
            throw new InvalidOperationException("This library was created by a newer STARTLAUNCHER. Update to export it.");

        var copy = library.DeepClone();
        copy.SchemaVersion = ShortcutLibrary.CurrentSchemaVersion;
        if (selectedIds is not null)
        {
            var ids = selectedIds.ToHashSet();
            copy.Shortcuts.RemoveAll(s => !ids.Contains(s.Id));
            copy.NormalizeLayout();
            var keepGroups = selectedGroupIds?.ToHashSet() ?? new HashSet<Guid>();
            copy.Layout.RemoveAll(n => n is GroupNode g && g.ShortcutIds.Count == 0 && !keepGroups.Contains(g.Id));
        }
        return LibrarySerializer.Serialize(copy);
    }

    /// <summary>Writes the export to any user-chosen file name, atomically.</summary>
    public static void ExportToFile(ShortcutLibrary library, string path, IEnumerable<Guid>? selectedIds = null,
        IEnumerable<Guid>? selectedGroupIds = null)
        => AtomicFile.Write(path, Export(library, selectedIds, selectedGroupIds));
}
