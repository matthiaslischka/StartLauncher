namespace StartLauncher.Core.Serialization;

/// <summary>
/// The library (or import) file is not valid JSON or violates the schema (§8.4 "invalid").
/// The message is meant to be shown to the user.
/// </summary>
public sealed class LibraryFormatException : Exception
{
    public LibraryFormatException(string message) : base(message) { }
    public LibraryFormatException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>A shortcut entry that could not be read and was skipped (lenient/import reading only).</summary>
/// <param name="Index">Zero-based position in the "shortcuts" array.</param>
/// <param name="Name">The entry's name if it could be read.</param>
/// <param name="Message">Why it was skipped.</param>
public sealed record ShortcutReadError(int Index, string? Name, string Message);
