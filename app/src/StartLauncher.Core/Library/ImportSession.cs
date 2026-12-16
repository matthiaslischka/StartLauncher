using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;
using StartLauncher.Core.Validation;

namespace StartLauncher.Core.Library;

public enum ConflictResolution { Skip, Rename, Replace }

/// <param name="ApplyToAll">Use this resolution for all remaining conflicts without asking again.</param>
public sealed record ConflictDecision(ConflictResolution Resolution, bool ApplyToAll = false);

/// <summary>An incoming shortcut whose Start Menu name already exists in the library (case-insensitive).</summary>
/// <param name="Incoming">The shortcut from the import file.</param>
/// <param name="Existing">The library shortcut with the same name.</param>
/// <param name="RenameTo">The name "Rename" would give it: the first free "Name (2)", "Name (3)", ….</param>
/// <param name="Number">1-based number of this conflict.</param>
/// <param name="Total">Total number of conflicts in this import.</param>
public sealed record ImportConflict(Shortcut Incoming, Shortcut Existing, string RenameTo, int Number, int Total);

/// <summary>An entry of the import file that is skipped because it is invalid.</summary>
public sealed record InvalidImportEntry(string Name, string Reason);

/// <summary>The result of resolving an import: one edit for <see cref="LibraryStore.Save"/> plus counts for the status message.</summary>
public sealed record ImportOutcome(
    LibraryEdit.ImportBatch Edit,
    int Added,
    int Renamed,
    int Replaced,
    int Skipped,
    IReadOnlyList<InvalidImportEntry> Invalid);

/// <summary>
/// Import (§9.2) in two steps:
/// <code>
/// var session = ImportSession.FromFile(path, store.GetSnapshot()!);   // throws LibraryFormatException
/// var outcome = session.Resolve(conflict => AskUser(conflict));       // or Resolve(ConflictResolution.Skip)
/// var result  = store.Save(outcome.Edit);
/// </code>
/// Invalid entries are listed in <see cref="InvalidEntries"/> and skipped. An incoming id that already exists
/// under a different name gets a new id. Replace keeps the existing id.
/// </summary>
public sealed class ImportSession
{
    public const string NewerSchemaMessage = "Update STARTLAUNCHER to import this file.";

    private readonly ShortcutLibrary _target;
    private readonly List<Shortcut> _candidates = [];
    /// <summary>The group each candidate came from in the import file (null = ungrouped), by candidate.</summary>
    private readonly Dictionary<Shortcut, string?> _groups = new(ReferenceEqualityComparer.Instance);
    private readonly List<InvalidImportEntry> _invalid = [];

    private ImportSession(ShortcutLibrary source, IEnumerable<ShortcutReadError> readErrors, ShortcutLibrary target)
    {
        _target = target;
        foreach (var e in readErrors) _invalid.Add(new InvalidImportEntry(e.Name ?? $"Entry #{e.Index + 1}", e.Message));

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sourceGroups = source.GroupIndex();
        foreach (var raw in source.OrderedIds().Select(id => source.Shortcuts.First(x => x.Id == id))
                     .Concat(source.Shortcuts.Where(x => x.Id == Guid.Empty)))
        {
            if (raw is UnsupportedShortcut u)
            {
                _invalid.Add(new InvalidImportEntry(u.Name, $"Unsupported shortcut type \"{u.RawType}\"."));
                continue;
            }

            var s = raw.Clone();
            s.Name = ShortcutValidator.NormalizeName(s.Name);
            var validation = ShortcutValidator.Validate(s, []);
            if (!validation.IsValid)
            {
                _invalid.Add(new InvalidImportEntry(s.Name, string.Join(" ", validation.Errors.Select(e => e.Message))));
                continue;
            }
            var group = sourceGroups.TryGetValue(raw.Id, out var g) && ShortcutValidator.GetGroupNameFormatError(g.Name) is null
                ? ShortcutValidator.NormalizeName(g.Name)
                : null;
            if (!seenNames.Add(ShortcutLibrary.StartMenuName(s.Name, group)))
            {
                _invalid.Add(new InvalidImportEntry(s.Name, "The import file contains this name more than once."));
                continue;
            }

            var sameId = target.Shortcuts.FirstOrDefault(x => x.Id == s.Id);
            if (sameId is not null && !ShortcutValidator.NamesEqual(sameId.Name, s.Name)) s.Id = Guid.NewGuid();
            _candidates.Add(s);
            _groups[s] = group;
        }
    }

    /// <summary>Reads and validates an import file.</summary>
    /// <exception cref="LibraryFormatException">Invalid file, or newer schema ("Update STARTLAUNCHER to import this file.").</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    public static ImportSession FromFile(string path, ShortcutLibrary target)
        => FromBytes(AtomicFile.ReadWithRetry(path), target);

    /// <inheritdoc cref="FromFile"/>
    public static ImportSession FromBytes(byte[] bytes, ShortcutLibrary target)
    {
        var source = LibrarySerializer.DeserializeLenient(bytes, out var errors);
        if (source.IsNewerThanApp) throw new LibraryFormatException(NewerSchemaMessage);
        return new ImportSession(source, errors, target);
    }

    /// <summary>Imports from an in-memory library (the "Merge" choice of §8.1).</summary>
    public static ImportSession FromLibrary(ShortcutLibrary source, ShortcutLibrary target)
    {
        if (source.IsNewerThanApp) throw new LibraryFormatException(NewerSchemaMessage);
        return new ImportSession(source, [], target);
    }

    /// <summary>Valid incoming shortcuts (after id fix-ups), in the file's display order.</summary>
    public IReadOnlyList<Shortcut> Candidates => _candidates;

    /// <summary>The group a candidate goes into (null = ungrouped).</summary>
    public string? GroupOf(Shortcut candidate) => _groups.TryGetValue(candidate, out var g) ? g : null;

    /// <summary>Entries that will be skipped, with reasons.</summary>
    public IReadOnlyList<InvalidImportEntry> InvalidEntries => _invalid;

    /// <summary>Number of name conflicts the resolver will be asked about.</summary>
    public int ConflictCount => _candidates.Count(c => FindExisting(c, GroupOf(c)) is not null);

    /// <summary>The library shortcut with the same Start Menu name as the incoming one in its group.</summary>
    private Shortcut? FindExisting(Shortcut incoming, string? group)
    {
        var full = ShortcutLibrary.StartMenuName(incoming.Name, group);
        return _target.Shortcuts.FirstOrDefault(x => x is not UnsupportedShortcut
                                                     && ShortcutValidator.NamesEqual(_target.StartMenuNameOf(x), full));
    }

    /// <summary>Resolves every conflict the same way.</summary>
    public ImportOutcome Resolve(ConflictResolution forAll) => Resolve(_ => new ConflictDecision(forAll, true));

    /// <summary>
    /// Builds the import edit, calling <paramref name="decide"/> once per conflict (in file order) until it returns
    /// a decision with <see cref="ConflictDecision.ApplyToAll"/>.
    /// </summary>
    public ImportOutcome Resolve(Func<ImportConflict, ConflictDecision> decide)
    {
        var adds = new List<Shortcut>();
        var replaces = new List<Shortcut>();
        var addGroups = new Dictionary<Guid, string>();
        int renamed = 0, skipped = 0;

        var usedIds = _target.Shortcuts.Select(s => s.Id).ToHashSet();
        var takenNames = new HashSet<string>(
            _target.Shortcuts.Select(s => ShortcutValidator.NormalizeName(_target.StartMenuNameOf(s)))
                .Concat(_candidates.Select(c => ShortcutLibrary.StartMenuName(c.Name, GroupOf(c)))),
            StringComparer.OrdinalIgnoreCase);

        var total = ConflictCount;
        var number = 0;
        ConflictDecision? sticky = null;

        foreach (var candidate in _candidates)
        {
            var s = candidate.Clone();
            var group = GroupOf(candidate);
            var existing = FindExisting(s, group);
            if (existing is null)
            {
                AddWithFreeId(s, group);
                continue;
            }

            var renameTo = FreeName(s.Name, group, takenNames);
            number++;
            var decision = sticky ?? decide(new ImportConflict(s.Clone(), existing.Clone(), renameTo, number, total));
            if (decision.ApplyToAll) sticky = decision;

            switch (decision.Resolution)
            {
                case ConflictResolution.Skip:
                    skipped++;
                    break;
                case ConflictResolution.Rename:
                    s.Name = renameTo;
                    takenNames.Add(ShortcutLibrary.StartMenuName(renameTo, group));
                    AddWithFreeId(s, group);
                    renamed++;
                    break;
                case ConflictResolution.Replace:
                    // The replaced shortcut keeps its id, name, position and group, so its Start Menu entry stays.
                    s.Id = existing.Id;
                    s.Name = existing.Name;
                    replaces.Add(s);
                    break;
            }
        }

        return new ImportOutcome(
            new LibraryEdit.ImportBatch(adds, replaces, addGroups),
            Added: adds.Count - renamed, Renamed: renamed, Replaced: replaces.Count, Skipped: skipped, Invalid: _invalid);

        void AddWithFreeId(Shortcut s, string? group)
        {
            if (!usedIds.Add(s.Id))
            {
                s.Id = Guid.NewGuid();
                usedIds.Add(s.Id);
            }
            adds.Add(s);
            if (group is not null) addGroups[s.Id] = group;
        }
    }

    /// <summary>The first "Name (2)", "Name (3)", … whose Start Menu name in <paramref name="group"/> is free.</summary>
    private static string FreeName(string name, string? group, IReadOnlySet<string> takenStartMenuNames)
    {
        for (var n = 2; ; n++)
        {
            var candidate = ShortcutFactory.Fit(ShortcutValidator.NormalizeName(name), $" ({n})");
            if (!takenStartMenuNames.Contains(ShortcutLibrary.StartMenuName(candidate, group))) return candidate;
        }
    }

    /// <summary>The first free "Name (2)", "Name (3)", … (case-insensitive, fits 64 chars).</summary>
    public static string FreeName(string name, IReadOnlySet<string> takenNames)
    {
        for (var n = 2; ; n++)
        {
            var candidate = ShortcutFactory.Fit(ShortcutValidator.NormalizeName(name), $" ({n})");
            if (!takenNames.Contains(candidate)) return candidate;
        }
    }
}
