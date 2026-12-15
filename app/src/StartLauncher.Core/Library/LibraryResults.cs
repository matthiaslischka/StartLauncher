using StartLauncher.Core.Model;

namespace StartLauncher.Core.Library;

/// <summary>Outcome of <see cref="LibraryStore.Load"/> (§8.4). Only <see cref="Loaded"/> may be regenerated from.</summary>
public abstract record LibraryLoadResult(string LibraryPath)
{
    /// <param name="Library">A private copy for the caller.</param>
    /// <param name="Hash">SHA-256 (lowercase hex) of the file bytes.</param>
    /// <param name="IsReadOnly">The library has a newer schema (§6.6): show the banner, never save.</param>
    /// <param name="CreatedOnFirstRun">An empty library was just created at the default location (§8.4).</param>
    public sealed record Loaded(string LibraryPath, ShortcutLibrary Library, string Hash, bool IsReadOnly, bool CreatedOnFirstRun)
        : LibraryLoadResult(LibraryPath);

    /// <summary>The file or its folder does not exist (sync client not running, drive not mounted…).</summary>
    public sealed record NotFound(string LibraryPath) : LibraryLoadResult(LibraryPath);

    /// <summary>IO error, access denied, or still locked after retries.</summary>
    public sealed record Unreadable(string LibraryPath, string Message) : LibraryLoadResult(LibraryPath);

    /// <summary>Not valid JSON or fails schema validation. Message is user-facing.</summary>
    public sealed record Invalid(string LibraryPath, string Message) : LibraryLoadResult(LibraryPath);
}

public enum SaveStatus
{
    Saved,
    /// <summary>Name conflict or other validation error; nothing was written.</summary>
    ValidationFailed,
    /// <summary>The library has a newer schema; nothing was written.</summary>
    ReadOnly,
    /// <summary>No library has been loaded yet.</summary>
    NotLoaded,
    /// <summary>The file on disk is missing, unreadable or invalid; nothing was written.</summary>
    LibraryUnavailable,
    /// <summary>Backup or atomic write failed; the existing file is unchanged.</summary>
    WriteFailed,
}

/// <param name="Library">The saved library (a private copy) when <see cref="Success"/>.</param>
/// <param name="Notices">One-line notices, e.g. "'X' was also changed on another device; your version was kept."</param>
/// <param name="Errors">User-facing error messages when not successful.</param>
/// <param name="Merged">The file had changed on disk and the edit was re-applied onto the disk version.</param>
public sealed record LibrarySaveResult(
    SaveStatus Status,
    ShortcutLibrary? Library,
    IReadOnlyList<string> Notices,
    IReadOnlyList<string> Errors,
    bool Merged)
{
    public bool Success => Status == SaveStatus.Saved;
}

/// <summary>What to do when the chosen folder already contains a library (§8.1).</summary>
public enum ExistingLibraryChoice
{
    /// <summary>Back up the current library and switch to the one found there (default).</summary>
    UseExisting,
    /// <summary>Switch, then hand back the previous library so the UI runs the import flow with it.</summary>
    Merge,
}

/// <param name="Load">The load result for the new location (null if the switch did not happen).</param>
/// <param name="LibraryToMerge">For <see cref="ExistingLibraryChoice.Merge"/>: the previous library, to feed into <see cref="ImportSession.FromLibrary"/>.</param>
public sealed record ChangeLocationResult(bool Success, string? Error, LibraryLoadResult? Load, ShortcutLibrary? LibraryToMerge);

/// <summary>A file in <c>backups\</c>.</summary>
public sealed record BackupInfo(string FullPath, string FileName, DateTime? Timestamp, long Size);
