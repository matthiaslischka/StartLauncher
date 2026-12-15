using System.Globalization;
using System.Text;
using StartLauncher.Core.Model;

namespace StartLauncher.Core.Validation;

/// <summary>Field keys used in <see cref="ValidationIssue.Field"/> (the JSON property names).</summary>
public static class ShortcutFields
{
    public const string Name = "name";
    public const string Url = "url";
    public const string BrowserPath = "browserPath";
    public const string Path = "path";
    public const string Content = "content";
    public const string Environment = "environment";
}

public sealed record ValidationIssue(string Field, string Message);

/// <summary>Errors block saving; warnings are shown but allow saving.</summary>
public sealed class ValidationResult
{
    public IReadOnlyList<ValidationIssue> Errors { get; }
    public IReadOnlyList<ValidationIssue> Warnings { get; }
    public bool IsValid => Errors.Count == 0;

    public ValidationResult(IReadOnlyList<ValidationIssue> errors, IReadOnlyList<ValidationIssue> warnings)
    {
        Errors = errors;
        Warnings = warnings;
    }

    public IEnumerable<string> ErrorsFor(string field) => Errors.Where(e => e.Field == field).Select(e => e.Message);
    public IEnumerable<string> WarningsFor(string field) => Warnings.Where(e => e.Field == field).Select(e => e.Message);
}

/// <summary>
/// Name rules (§6.4) and per-type field rules (§6.5). Path existence is NOT checked here
/// (that is a generation-time warning).
/// </summary>
public static class ShortcutValidator
{
    public const int MaxNameLength = 64;
    public const string ExternalConflictWarning = "Windows Search may pick another result.";

    private static readonly char[] InvalidNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>Trim + Unicode NFC. This is the form names are compared (and should be saved) in.</summary>
    public static string NormalizeName(string? name) => (name ?? "").Trim().Normalize(NormalizationForm.FormC);

    /// <summary>Case-insensitive equality after <see cref="NormalizeName"/> (§6.4).</summary>
    public static bool NamesEqual(string? a, string? b)
        => StringComparer.OrdinalIgnoreCase.Equals(NormalizeName(a), NormalizeName(b));

    /// <summary>Validates the whole shortcut.</summary>
    /// <param name="shortcut">The edited shortcut.</param>
    /// <param name="library">All shortcuts in the library (the edited one is excluded by id).</param>
    /// <param name="startEntryNames">Display names of other Start entries (for the warning), or null.</param>
    public static ValidationResult Validate(
        Shortcut shortcut,
        IEnumerable<Shortcut> library,
        IReadOnlyCollection<string>? startEntryNames = null)
    {
        var errors = new List<ValidationIssue>();
        var warnings = new List<ValidationIssue>();
        if (shortcut is UnsupportedShortcut) return new ValidationResult(errors, warnings);

        CheckName(shortcut.Name, shortcut.Id, library, startEntryNames, errors, warnings);
        CheckFields(shortcut, errors, warnings);
        return new ValidationResult(errors, warnings);
    }

    /// <summary>Validates only the name (live validation in the editor).</summary>
    public static ValidationResult ValidateName(
        string name,
        Guid selfId,
        IEnumerable<Shortcut> library,
        IReadOnlyCollection<string>? startEntryNames = null)
    {
        var errors = new List<ValidationIssue>();
        var warnings = new List<ValidationIssue>();
        CheckName(name, selfId, library, startEntryNames, errors, warnings);
        return new ValidationResult(errors, warnings);
    }

    /// <summary>
    /// Returns the error message for the name's format rules (everything except uniqueness), or null.
    /// </summary>
    public static string? GetNameFormatError(string? rawName)
    {
        var name = NormalizeName(rawName);
        if (name.Length == 0) return "Enter a name.";
        if (new StringInfo(name).LengthInTextElements > MaxNameLength)
            return $"The name can have at most {MaxNameLength} characters.";
        foreach (var c in name)
        {
            if (char.IsControl(c)) return "The name must not contain control characters.";
            if (Array.IndexOf(InvalidNameChars, c) >= 0)
                return "The name must not contain any of these characters: \\ / : * ? \" < > |";
        }
        if (name.EndsWith('.')) return "The name must not end with a dot.";
        var stem = name.Split('.')[0].TrimEnd();
        if (ReservedNames.Contains(stem)) return $"\"{stem}\" is a reserved Windows device name.";
        if (string.Equals(name, AppPaths.AppName, StringComparison.OrdinalIgnoreCase))
            return $"The name \"{AppPaths.AppName}\" is reserved for the app itself.";
        return null;
    }

    private static void CheckName(
        string rawName, Guid selfId, IEnumerable<Shortcut> library, IReadOnlyCollection<string>? startEntryNames,
        List<ValidationIssue> errors, List<ValidationIssue> warnings)
    {
        var formatError = GetNameFormatError(rawName);
        if (formatError is not null)
        {
            errors.Add(new(ShortcutFields.Name, formatError));
            return;
        }

        var name = NormalizeName(rawName);
        var clash = library.FirstOrDefault(s => s.Id != selfId && NamesEqual(s.Name, name));
        if (clash is not null)
            errors.Add(new(ShortcutFields.Name, $"A shortcut named \"{NormalizeName(clash.Name)}\" already exists."));

        if (startEntryNames is not null && HasExternalConflict(name, startEntryNames))
            warnings.Add(new(ShortcutFields.Name, ExternalConflictWarning));
    }

    /// <summary>
    /// True if the name equals a Start entry name, or one starts with the other (case-insensitive).
    /// </summary>
    public static bool HasExternalConflict(string name, IEnumerable<string> startEntryNames)
    {
        var n = NormalizeName(name);
        if (n.Length == 0) return false;
        foreach (var raw in startEntryNames)
        {
            var e = NormalizeName(raw);
            if (e.Length == 0) continue;
            if (n.StartsWith(e, StringComparison.OrdinalIgnoreCase) || e.StartsWith(n, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static void CheckFields(Shortcut s, List<ValidationIssue> errors, List<ValidationIssue> warnings)
    {
        switch (s)
        {
            case UrlShortcut u:
                if (string.IsNullOrWhiteSpace(u.Url) || !Uri.TryCreate(u.Url.Trim(), UriKind.Absolute, out _))
                    errors.Add(new(ShortcutFields.Url, "Enter an absolute URL, for example https://example.com."));
                if (u.BrowserPath is not null && string.IsNullOrWhiteSpace(u.BrowserPath))
                    errors.Add(new(ShortcutFields.BrowserPath, "Choose a browser or use the default browser."));
                break;
            case ApplicationShortcut a:
                RequirePath(a.Path, "Choose an application.", errors);
                break;
            case FileShortcut f:
                RequirePath(f.Path, "Choose a file.", errors);
                break;
            case FolderShortcut d:
                RequirePath(d.Path, "Choose a folder.", errors);
                break;
            case ScriptShortcut sc:
                if (string.IsNullOrWhiteSpace(sc.Content))
                    warnings.Add(new(ShortcutFields.Content, "The script is empty."));
                foreach (var message in ValidateEnvironmentKeys(sc.Environment.Keys))
                    errors.Add(new(ShortcutFields.Environment, message));
                break;
        }
    }

    private static void RequirePath(string? path, string message, List<ValidationIssue> errors)
    {
        if (string.IsNullOrWhiteSpace(path)) errors.Add(new(ShortcutFields.Path, message));
    }

    /// <summary>
    /// Validates environment entries given as a list (the editor grid may contain duplicates that a
    /// dictionary cannot hold). Returns error messages.
    /// </summary>
    public static IReadOnlyList<string> ValidateEnvironmentKeys(IEnumerable<string> keys)
    {
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys)
        {
            if (string.IsNullOrWhiteSpace(key)) errors.Add("Environment variable names must not be empty.");
            else if (key.Contains('=')) errors.Add($"Environment variable name \"{key}\" must not contain '='.");
            else if (!seen.Add(key)) errors.Add($"Environment variable \"{key}\" is defined more than once.");
        }
        return errors;
    }
}
