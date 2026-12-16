using System.Globalization;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;
using StartLauncher.Core.Settings;
using StartLauncher.Core.Validation;

namespace StartLauncher.Core.Library;

/// <summary>
/// Owns the library file: load with classification (§8.4), save with hash check and merge by id (§8.2),
/// backups, atomic writes, location changes (§8.1) and recovery. Thread-safe (one lock).
/// </summary>
public sealed class LibraryStore
{
    public const int BackupsToKeep = 20;
    private const string BackupPrefix = "startlauncher-";
    private const string BackupTimeFormat = "yyyyMMdd-HHmmss-fff";

    private readonly AppPaths _paths;
    private readonly SettingsStore _settings;
    private readonly TimeProvider _time;
    private readonly object _gate = new();

    private string _libraryPath;
    private ShortcutLibrary? _base;
    private string? _baseHash;

    public LibraryStore(AppPaths paths, SettingsStore settings, TimeProvider? time = null)
    {
        _paths = paths;
        _settings = settings;
        _time = time ?? TimeProvider.System;
        _libraryPath = settings.ResolveLibraryPath(settings.Load());
    }

    /// <summary>Full path of the library file currently in use.</summary>
    public string LibraryPath { get { lock (_gate) return _libraryPath; } }

    /// <summary>SHA-256 of the last loaded/saved bytes, or null if nothing is loaded.</summary>
    public string? BaseHash { get { lock (_gate) return _baseHash; } }

    public bool IsLoaded { get { lock (_gate) return _base is not null; } }

    /// <summary>The loaded library has a newer schema; saving is refused (§6.6).</summary>
    public bool IsReadOnly { get { lock (_gate) return _base?.IsNewerThanApp ?? false; } }

    /// <summary>A private copy of the last loaded/saved library, or null.</summary>
    public ShortcutLibrary? GetSnapshot() { lock (_gate) return _base?.DeepClone(); }

    /// <summary>True if these bytes hash to <see cref="BaseHash"/> (e.g. the watcher saw our own save).</summary>
    public bool IsOwnHash(ReadOnlySpan<byte> bytes)
    {
        var hash = AtomicFile.Hash(bytes);
        lock (_gate) return hash == _baseHash;
    }

    /// <summary>Only the exact file name <c>startlauncher.json</c> is the library (§8.2.3).</summary>
    public static bool IsLibraryFileName(string? fileName)
        => string.Equals(fileName, AppPaths.LibraryFileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="folder"/> already contains a <c>startlauncher.json</c>.</summary>
    public static bool FolderHasLibrary(string folder) => File.Exists(Path.Combine(folder, AppPaths.LibraryFileName));

    // ---------------------------------------------------------------- load

    /// <summary>
    /// Loads the library from the configured location. On first run (no settings.json and no default
    /// library) an empty library is created at the default location. On failure the previous in-memory
    /// state is kept if the location did not change.
    /// </summary>
    public LibraryLoadResult Load()
    {
        lock (_gate)
        {
            var created = false;
            var path = _settings.ResolveLibraryPath(_settings.Load());
            if (!_settings.Exists && PathsEqual(path, _paths.DefaultLibraryPath) && !File.Exists(path))
            {
                try
                {
                    AtomicFile.Write(path, LibrarySerializer.Serialize(new ShortcutLibrary()));
                    created = true;
                    try { _settings.Save(new LocalSettings()); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return Fail(path, new LibraryLoadResult.Unreadable(path, $"Could not create the library: {ex.Message}"));
                }
            }
            return LoadFrom(path, created);
        }
    }

    /// <summary>
    /// For the file watcher (§8.3): reads the file (with retries) and reloads only if its hash differs from
    /// <see cref="BaseHash"/>. Returns null when unchanged (including our own saves).
    /// </summary>
    public LibraryLoadResult? ReloadIfChanged()
    {
        lock (_gate)
        {
            var path = _libraryPath;
            var read = TryRead(path, out var bytes);
            if (read is not null) return Fail(path, read);
            if (AtomicFile.Hash(bytes!) == _baseHash) return null;
            return Parse(path, bytes!, created: false);
        }
    }

    private LibraryLoadResult LoadFrom(string path, bool created)
    {
        var read = TryRead(path, out var bytes);
        if (read is not null) return Fail(path, read);
        return Parse(path, bytes!, created);
    }

    private LibraryLoadResult Parse(string path, byte[] bytes, bool created)
    {
        ShortcutLibrary lib;
        try
        {
            lib = LibrarySerializer.Deserialize(bytes);
        }
        catch (LibraryFormatException ex)
        {
            return Fail(path, new LibraryLoadResult.Invalid(path, ex.Message));
        }

        _libraryPath = path;
        _base = lib;
        _baseHash = AtomicFile.Hash(bytes);
        return new LibraryLoadResult.Loaded(path, lib.DeepClone(), _baseHash, lib.IsNewerThanApp, created);
    }

    private LibraryLoadResult Fail(string path, LibraryLoadResult result)
    {
        if (!PathsEqual(path, _libraryPath))
        {
            _base = null;
            _baseHash = null;
        }
        _libraryPath = path;
        return result;
    }

    /// <summary>Reads with retry; returns null on success or a NotFound/Unreadable result.</summary>
    private static LibraryLoadResult? TryRead(string path, out byte[]? bytes)
    {
        bytes = null;
        try
        {
            if (!File.Exists(path)) return new LibraryLoadResult.NotFound(path);
            bytes = AtomicFile.ReadWithRetry(path);
            return null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new LibraryLoadResult.NotFound(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new LibraryLoadResult.Unreadable(path, ex.Message);
        }
    }

    // ---------------------------------------------------------------- save

    /// <summary>
    /// Saves one edit (§8.2): re-read, compare hash, merge by id if changed, validate, back up, write atomically.
    /// Nothing is written unless the result is <see cref="SaveStatus.Saved"/>.
    /// </summary>
    public LibrarySaveResult Save(LibraryEdit edit)
    {
        lock (_gate)
        {
            if (_base is null) return Failed(SaveStatus.NotLoaded, "The library is not loaded.");
            if (_base.IsNewerThanApp)
                return Failed(SaveStatus.ReadOnly, "This library was created by a newer STARTLAUNCHER. Update to edit.");

            var path = _libraryPath;
            var read = TryRead(path, out var diskBytes);
            switch (read)
            {
                case LibraryLoadResult.NotFound:
                    return Failed(SaveStatus.LibraryUnavailable, $"The library was not found at {path}.");
                case LibraryLoadResult.Unreadable u:
                    return Failed(SaveStatus.LibraryUnavailable, $"The library could not be read: {u.Message}");
            }

            var merged = AtomicFile.Hash(diskBytes!) != _baseHash;
            ShortcutLibrary target;
            if (!merged)
            {
                target = _base.DeepClone();
            }
            else
            {
                try
                {
                    target = LibrarySerializer.Deserialize(diskBytes!);
                }
                catch (LibraryFormatException ex)
                {
                    return Failed(SaveStatus.LibraryUnavailable, $"The library on disk was changed and is now invalid: {ex.Message}");
                }
                if (target.IsNewerThanApp)
                    return Failed(SaveStatus.ReadOnly,
                        "The library was updated by a newer STARTLAUNCHER on another device. Update to edit.");
            }

            var notices = new List<string>();
            var errors = new List<string>();
            ApplyEditChecked(target, edit, merged ? _base : null, notices, errors);
            if (errors.Count > 0)
                return new LibrarySaveResult(SaveStatus.ValidationFailed, null, notices, errors, merged);

            byte[] newBytes;
            try
            {
                newBytes = LibrarySerializer.Serialize(target);
                Backup(diskBytes!);
                AtomicFile.Write(path, newBytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new LibrarySaveResult(SaveStatus.WriteFailed, null, notices,
                    [$"The library could not be saved: {ex.Message}"], merged);
            }

            _base = target;
            _baseHash = AtomicFile.Hash(newBytes);
            return new LibrarySaveResult(SaveStatus.Saved, target.DeepClone(), notices, [], merged);
        }
    }

    private static LibrarySaveResult Failed(SaveStatus status, string error) => new(status, null, [], [error], false);

    /// <summary>
    /// <see cref="ApplyEdit"/>, then normalizes the layout and rejects the edit if it introduced a layout problem
    /// (a Start Menu name or group name clash, §6.7). Problems that existed before are tolerated.
    /// </summary>
    internal static void ApplyEditChecked(
        ShortcutLibrary target, LibraryEdit edit, ShortcutLibrary? mergeBase, List<string> notices, List<string> errors)
    {
        target.NormalizeLayout();
        var before = ShortcutValidator.FindLayoutProblems(target).Select(p => p.Key).ToHashSet();
        ApplyEdit(target, edit, mergeBase, notices, errors);
        target.NormalizeLayout();
        if (errors.Count > 0) return;
        foreach (var (key, message) in ShortcutValidator.FindLayoutProblems(target))
            if (!before.Contains(key)) errors.Add(message);
    }

    /// <summary>
    /// Applies <paramref name="edit"/> to <paramref name="target"/> by id. <paramref name="mergeBase"/> is the
    /// previously loaded library when the file changed on disk (used for the "also changed" notice).
    /// </summary>
    internal static void ApplyEdit(
        ShortcutLibrary target, LibraryEdit edit, ShortcutLibrary? mergeBase, List<string> notices, List<string> errors)
    {
        switch (edit)
        {
            case LibraryEdit.Create c:
                if (ApplyCreate(target, c.Shortcut, errors, c.After is { } after ? target.GroupOf(after)?.Name : null) is { } created)
                    PlaceAfter(target, created.Id, c.After);
                break;
            case LibraryEdit.SetLayout l:
                if (mergeBase is not null)
                {
                    var disk = target.DeepClone();
                    var baseCopy = mergeBase.DeepClone();
                    disk.NormalizeLayout();
                    baseCopy.NormalizeLayout();
                    if (!ShortcutLibrary.LayoutEquals(disk.Layout, baseCopy.Layout))
                        notices.Add("The order or groups were also changed on another device; your order was kept.");
                }
                target.Layout = l.Layout.Select(n => n.Clone()).ToList();
                break;
            case LibraryEdit.Update u:
                ApplyUpdate(target, u.Shortcut, mergeBase, notices, errors);
                break;
            case LibraryEdit.Delete d:
                target.Shortcuts.RemoveAll(s => s.Id == d.Id);
                break;
            case LibraryEdit.ImportBatch b:
                foreach (var s in b.Replaces) ApplyUpdate(target, s, mergeBase, notices, errors);
                foreach (var s in b.Adds)
                {
                    string? groupName = null;
                    if (b.AddGroups is not null && b.AddGroups.TryGetValue(s.Id, out var g)
                        && ShortcutValidator.GetGroupNameFormatError(g) is null)
                        groupName = ShortcutValidator.NormalizeName(g);
                    var existingGroup = groupName is null ? null
                        : target.Groups.FirstOrDefault(x => ShortcutValidator.NamesEqual(x.Name, groupName));
                    if (ApplyCreate(target, s, errors, existingGroup?.Name ?? groupName) is not { } added) continue;
                    if (groupName is null) continue; // NormalizeLayout appends it to the end of the top level
                    if (existingGroup is null)
                    {
                        existingGroup = new GroupNode { Id = Guid.NewGuid(), Name = groupName };
                        target.Layout.Add(existingGroup);
                    }
                    existingGroup.ShortcutIds.Add(added.Id);
                }
                break;
            case LibraryEdit.Batch batch:
                foreach (var part in batch.Edits)
                {
                    if (part is LibraryEdit.Batch)
                        throw new ArgumentException("Nested batches are not supported.", nameof(edit));
                    ApplyEdit(target, part, mergeBase, notices, errors);
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(edit));
        }
    }

    private static Shortcut? Prepare(Shortcut incoming, List<string> errors)
    {
        if (incoming is UnsupportedShortcut)
        {
            errors.Add($"'{incoming.Name}' has an unsupported type and cannot be edited.");
            return null;
        }
        if (incoming.Id == Guid.Empty)
        {
            errors.Add($"'{incoming.Name}' has no id.");
            return null;
        }
        var s = incoming.Clone();
        s.Name = ShortcutValidator.NormalizeName(s.Name);
        return s;
    }

    private static bool Validate(ShortcutLibrary target, Shortcut s, string? groupName, List<string> errors)
    {
        var result = ShortcutValidator.Validate(s, target, groupName);
        foreach (var e in result.Errors)
            errors.Add(s.Name.Length > 0 ? $"'{s.Name}': {e.Message}" : e.Message);
        return result.IsValid;
    }

    /// <summary>Adds the shortcut (validated as a member of <paramref name="groupName"/>). Returns it, or null on error.</summary>
    private static Shortcut? ApplyCreate(ShortcutLibrary target, Shortcut incoming, List<string> errors, string? groupName)
    {
        var s = Prepare(incoming, errors);
        if (s is null) return null;
        if (target.Shortcuts.Any(x => x.Id == s.Id))
        {
            errors.Add($"'{s.Name}': a shortcut with the same id already exists.");
            return null;
        }
        if (!Validate(target, s, groupName, errors)) return null;
        target.Shortcuts.Add(s);
        return s;
    }

    /// <summary>Puts <paramref name="id"/> right after <paramref name="after"/> (same group); otherwise at the end.</summary>
    private static void PlaceAfter(ShortcutLibrary target, Guid id, Guid? after)
    {
        target.NormalizeLayout(); // the new id is now the last top-level node
        if (after is not { } anchor || anchor == id) return;
        var node = target.Layout.OfType<ShortcutNode>().LastOrDefault(n => n.ShortcutId == id);
        if (node is null) return;
        if (target.GroupOf(anchor) is { } group)
        {
            target.Layout.Remove(node);
            group.ShortcutIds.Insert(group.ShortcutIds.IndexOf(anchor) + 1, id);
            return;
        }
        var index = target.Layout.FindIndex(n => n is ShortcutNode sn && sn.ShortcutId == anchor);
        if (index < 0) return;
        target.Layout.Remove(node);
        target.Layout.Insert(index + 1, node);
    }

    private static void ApplyUpdate(
        ShortcutLibrary target, Shortcut incoming, ShortcutLibrary? mergeBase, List<string> notices, List<string> errors)
    {
        var s = Prepare(incoming, errors);
        if (s is null) return;
        if (!Validate(target, s, target.GroupOf(s.Id)?.Name, errors)) return;

        var index = target.Shortcuts.FindIndex(x => x.Id == s.Id);
        var baseCopy = mergeBase?.Shortcuts.FirstOrDefault(x => x.Id == s.Id);
        if (index >= 0)
        {
            if (mergeBase is not null && baseCopy is not null && !LibrarySerializer.ContentEquals(target.Shortcuts[index], baseCopy))
                notices.Add($"'{s.Name}' was also changed on another device; your version was kept.");
            target.Shortcuts[index] = s;
        }
        else if (mergeBase is not null)
        {
            // Deleted on another device while edited here: local wins.
            if (baseCopy is not null)
                notices.Add($"'{s.Name}' was deleted on another device; your version was kept.");
            target.Shortcuts.Add(s);
        }
        else
        {
            errors.Add($"'{s.Name}' no longer exists in the library.");
        }
    }

    // ---------------------------------------------------------------- backups

    /// <summary>Copies bytes to backups\startlauncher-yyyyMMdd-HHmmss-fff.json and keeps the newest 20.</summary>
    private string Backup(byte[] bytes)
    {
        Directory.CreateDirectory(_paths.BackupsDir);
        var now = _time.GetLocalNow();
        string file;
        while (true)
        {
            file = Path.Combine(_paths.BackupsDir, BackupPrefix + now.ToString(BackupTimeFormat, CultureInfo.InvariantCulture) + ".json");
            if (!File.Exists(file)) break;
            now = now.AddMilliseconds(1);
        }
        File.WriteAllBytes(file, bytes);
        PruneBackups();
        return file;
    }

    private void PruneBackups()
    {
        foreach (var old in ListBackupsCore().Skip(BackupsToKeep))
        {
            try { File.Delete(old.FullPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Backups, newest first (§8.4 "Restore from backup…").</summary>
    public IReadOnlyList<BackupInfo> ListBackups() { lock (_gate) return ListBackupsCore(); }

    private List<BackupInfo> ListBackupsCore()
    {
        if (!Directory.Exists(_paths.BackupsDir)) return [];
        return new DirectoryInfo(_paths.BackupsDir)
            .EnumerateFiles(BackupPrefix + "*.json")
            .Select(f =>
            {
                var stamp = f.Name[BackupPrefix.Length..^".json".Length];
                DateTime? ts = DateTime.TryParseExact(stamp, BackupTimeFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeLocal, out var t) ? t : null;
                return new BackupInfo(f.FullName, f.Name, ts, f.Length);
            })
            .OrderByDescending(b => b.FileName, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Validates <paramref name="backupFile"/>, backs up the current file (if any), writes the backup's bytes
    /// atomically to the current library path and loads it.
    /// </summary>
    public LibraryLoadResult RestoreFromBackup(string backupFile)
    {
        lock (_gate)
        {
            var path = _libraryPath;
            byte[] bytes;
            try
            {
                bytes = AtomicFile.ReadWithRetry(backupFile);
                LibrarySerializer.Deserialize(bytes);
            }
            catch (LibraryFormatException ex)
            {
                return new LibraryLoadResult.Invalid(backupFile, ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new LibraryLoadResult.Unreadable(backupFile, ex.Message);
            }

            try
            {
                BackupCurrentIfPresent(path);
                AtomicFile.Write(path, bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new LibraryLoadResult.Unreadable(path, $"The backup could not be restored: {ex.Message}");
            }
            return LoadFrom(path, created: false);
        }
    }

    private void BackupCurrentIfPresent(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            Backup(AtomicFile.ReadWithRetry(path));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // vanished meanwhile: nothing to back up
        }
    }

    // ---------------------------------------------------------------- location

    /// <summary>
    /// "Create a new empty library here" (§8.4, explicit only). <paramref name="folderOrFile"/> is a folder or a path
    /// ending in startlauncher.json. An existing file there is backed up first. Switches settings to it and loads it.
    /// </summary>
    public LibraryLoadResult CreateEmptyLibraryAt(string folderOrFile)
    {
        lock (_gate)
        {
            var path = ToLibraryFile(folderOrFile);
            try
            {
                BackupCurrentIfPresent(path);
                AtomicFile.Write(path, LibrarySerializer.Serialize(new ShortcutLibrary()));
                SetLibraryPathSetting(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new LibraryLoadResult.Unreadable(path, $"Could not create the library: {ex.Message}");
            }
            return LoadFrom(path, created: false);
        }
    }

    /// <summary>
    /// Changes the library location to <paramref name="targetFolder"/> (§8.1). Ask the user first with
    /// <see cref="FolderHasLibrary"/>; <paramref name="choiceIfExists"/> is used only if a library exists there.
    /// <list type="bullet">
    /// <item>No library there: copy atomically, verify hash, update settings, delete the old file.</item>
    /// <item><see cref="ExistingLibraryChoice.UseExisting"/>: back up the current library, switch.</item>
    /// <item><see cref="ExistingLibraryChoice.Merge"/>: back up, switch, return the previous library as
    /// <see cref="ChangeLocationResult.LibraryToMerge"/> for the import flow.</item>
    /// </list>
    /// The caller regenerates if <see cref="ChangeLocationResult.Load"/> is Loaded.
    /// </summary>
    public ChangeLocationResult ChangeLocation(string targetFolder, ExistingLibraryChoice choiceIfExists = ExistingLibraryChoice.UseExisting)
    {
        lock (_gate)
        {
            var current = _libraryPath;
            var target = ToLibraryFile(targetFolder);
            if (PathsEqual(current, target))
                return new ChangeLocationResult(true, null, LoadFrom(target, false), null);

            try
            {
                if (!File.Exists(target))
                {
                    if (!File.Exists(current))
                        return new ChangeLocationResult(false,
                            $"There is no library at {current} to move, and none at {target}.", null, null);

                    var bytes = AtomicFile.ReadWithRetry(current);
                    AtomicFile.Write(target, bytes);
                    var verify = AtomicFile.ReadWithRetry(target);
                    if (AtomicFile.Hash(verify) != AtomicFile.Hash(bytes))
                    {
                        TryDelete(target);
                        return new ChangeLocationResult(false, $"Verification of the copied library at {target} failed.", null, null);
                    }
                    SetLibraryPathSetting(target);
                    TryDelete(current);
                    return new ChangeLocationResult(true, null, LoadFrom(target, false), null);
                }

                ShortcutLibrary? previous = null;
                if (choiceIfExists == ExistingLibraryChoice.Merge)
                {
                    previous = _base?.DeepClone();
                    if (previous is null && File.Exists(current))
                    {
                        try { previous = LibrarySerializer.Deserialize(AtomicFile.ReadWithRetry(current)); }
                        catch (LibraryFormatException) { }
                    }
                }
                BackupCurrentIfPresent(current);
                SetLibraryPathSetting(target);
                var load = LoadFrom(target, false);
                return new ChangeLocationResult(true, null, load, load is LibraryLoadResult.Loaded ? previous : null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new ChangeLocationResult(false, $"Could not change the library location: {ex.Message}", null, null);
            }
        }
    }

    private void SetLibraryPathSetting(string libraryFile)
    {
        var settings = _settings.Load();
        var value = PathsEqual(libraryFile, _paths.DefaultLibraryPath) ? null : libraryFile;
        _settings.Save(settings with { LibraryPath = value });
    }

    private static string ToLibraryFile(string folderOrFile)
    {
        var full = Path.GetFullPath(folderOrFile);
        return IsLibraryFileName(Path.GetFileName(full)) ? full : Path.Combine(full, AppPaths.LibraryFileName);
    }

    private static bool PathsEqual(string a, string b)
        => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
