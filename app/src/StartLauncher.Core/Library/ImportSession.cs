using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;
using StartLauncher.Core.Validation;

namespace StartLauncher.Core.Library;

public enum ConflictResolution { Skip, Rename, Replace }

/// <param name="ApplyToAll">Use this resolution for all remaining conflicts without asking again.</param>
public sealed record ConflictDecision(ConflictResolution Resolution, bool ApplyToAll = false);

/// <summary>An incoming shortcut whose name already exists in the library (case-insensitive).</summary>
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
    private readonly List<InvalidImportEntry> _invalid = [];

    private ImportSession(ShortcutLibrary source, IEnumerable<ShortcutReadError> readErrors, ShortcutLibrary target)
    {
        _target = target;
        foreach (var e in readErrors) _invalid.Add(new InvalidImportEntry(e.Name ?? $"Entry #{e.Index + 1}", e.Message));

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in source.Shortcuts)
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
            if (!seenNames.Add(s.Name))
            {
                _invalid.Add(new InvalidImportEntry(s.Name, "The import file contains this name more than once."));
                continue;
            }

            var sameId = target.Shortcuts.FirstOrDefault(x => x.Id == s.Id);
            if (sameId is not null && !ShortcutValidator.NamesEqual(sameId.Name, s.Name)) s.Id = Guid.NewGuid();
            _candidates.Add(s);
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

    /// <summary>Valid incoming shortcuts (after id fix-ups), in file order.</summary>
    public IReadOnlyList<Shortcut> Candidates => _candidates;

    /// <summary>Entries that will be skipped, with reasons.</summary>
    public IReadOnlyList<InvalidImportEntry> InvalidEntries => _invalid;

    /// <summary>Number of name conflicts the resolver will be asked about.</summary>
    public int ConflictCount => _candidates.Count(c => FindExisting(c) is not null);

    private Shortcut? FindExisting(Shortcut incoming)
        => _target.Shortcuts.FirstOrDefault(x => ShortcutValidator.NamesEqual(x.Name, incoming.Name));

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
        int renamed = 0, skipped = 0;

        var usedIds = _target.Shortcuts.Select(s => s.Id).ToHashSet();
        var takenNames = new HashSet<string>(
            _target.Shortcuts.Select(s => ShortcutValidator.NormalizeName(s.Name))
                .Concat(_candidates.Select(c => c.Name)),
            StringComparer.OrdinalIgnoreCase);

        var total = ConflictCount;
        var number = 0;
        ConflictDecision? sticky = null;

        foreach (var candidate in _candidates)
        {
            var s = candidate.Clone();
            var existing = FindExisting(s);
            if (existing is null)
            {
                AddWithFreeId(s);
                continue;
            }

            var renameTo = FreeName(s.Name, takenNames);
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
                    takenNames.Add(renameTo);
                    AddWithFreeId(s);
                    renamed++;
                    break;
                case ConflictResolution.Replace:
                    s.Id = existing.Id;
                    replaces.Add(s);
                    break;
            }
        }

        return new ImportOutcome(
            new LibraryEdit.ImportBatch(adds, replaces),
            Added: adds.Count - renamed, Renamed: renamed, Replaced: replaces.Count, Skipped: skipped, Invalid: _invalid);

        void AddWithFreeId(Shortcut s)
        {
            if (!usedIds.Add(s.Id))
            {
                s.Id = Guid.NewGuid();
                usedIds.Add(s.Id);
            }
            adds.Add(s);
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
