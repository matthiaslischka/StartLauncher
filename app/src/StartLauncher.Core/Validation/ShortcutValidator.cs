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
    public const int MaxGroupNameLength = 32;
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

        CheckName(shortcut.Name, shortcut.Id, null, Plain(library), startEntryNames, errors, warnings);
        CheckFields(shortcut, errors, warnings);
        return new ValidationResult(errors, warnings);
    }

    /// <summary>
    /// Validates the whole shortcut as a member of <paramref name="groupName"/> (null = ungrouped) in
    /// <paramref name="library"/>: uniqueness is checked on the Start Menu name ("&lt;name&gt; &lt;group&gt;", §6.7).
    /// </summary>
    public static ValidationResult Validate(
        Shortcut shortcut,
        ShortcutLibrary library,
        string? groupName,
        IReadOnlyCollection<string>? startEntryNames = null)
    {
        var errors = new List<ValidationIssue>();
        var warnings = new List<ValidationIssue>();
        if (shortcut is UnsupportedShortcut) return new ValidationResult(errors, warnings);

        CheckName(shortcut.Name, shortcut.Id, groupName, StartMenuNames(library), startEntryNames, errors, warnings);
        CheckFields(shortcut, errors, warnings);
        return new ValidationResult(errors, warnings);
    }

    private static IEnumerable<(Guid Id, string Name)> Plain(IEnumerable<Shortcut> library)
        => library.Select(s => (s.Id, s.Name));

    private static IEnumerable<(Guid Id, string Name)> StartMenuNames(ShortcutLibrary library)
    {
        var groups = library.GroupIndex();
        return library.Shortcuts
            .Where(s => s is not UnsupportedShortcut)
            .Select(s => (s.Id, ShortcutLibrary.StartMenuName(s.Name, groups.TryGetValue(s.Id, out var g) ? g.Name : null)));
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
        CheckName(name, selfId, null, Plain(library), startEntryNames, errors, warnings);
        return new ValidationResult(errors, warnings);
    }

    /// <summary>
    /// Validates the format of a group name (§6.7): like a shortcut name, at most
    /// <see cref="MaxGroupNameLength"/> characters. Returns the error message or null.
    /// </summary>
    public static string? GetGroupNameFormatError(string? rawName)
    {
        var name = NormalizeName(rawName);
        if (name.Length == 0) return "Enter a group name.";
        if (new StringInfo(name).LengthInTextElements > MaxGroupNameLength)
            return $"A group name can have at most {MaxGroupNameLength} characters.";
        foreach (var c in name)
        {
            if (char.IsControl(c)) return "The group name must not contain control characters.";
            if (Array.IndexOf(InvalidNameChars, c) >= 0)
                return "The group name must not contain any of these characters: \\ / : * ? \" < > |";
        }
        if (name.EndsWith('.')) return "The group name must not end with a dot.";
        return null;
    }

    /// <summary>
    /// Validates a group name for <paramref name="groupId"/> (empty for a new group): format and uniqueness
    /// among the library's groups (case-insensitive). Does not check the Start Menu names it produces.
    /// </summary>
    public static string? ValidateGroupName(string? rawName, Guid groupId, ShortcutLibrary library)
    {
        var format = GetGroupNameFormatError(rawName);
        if (format is not null) return format;
        var clash = library.Groups.FirstOrDefault(g => g.Id != groupId && NamesEqual(g.Name, rawName));
        return clash is null ? null : $"A group named \"{NormalizeName(clash.Name)}\" already exists.";
    }

    /// <summary>
    /// Library-wide rules that depend on the layout (§6.7): group names (format, unique) and Start Menu names
    /// (reserved names, unique among all shortcuts, disabled ones included). Each problem has a stable key so a
    /// save can reject only problems it introduces.
    /// </summary>
    public static IReadOnlyList<(string Key, string Message)> FindLayoutProblems(ShortcutLibrary library)
    {
        var problems = new List<(string, string)>();
        var groupNames = new Dictionary<string, GroupNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in library.Groups)
        {
            var name = NormalizeName(g.Name);
            if (GetGroupNameFormatError(name) is { } err)
                problems.Add(($"group-format:{g.Id}:{name}", $"Group '{name}': {err}"));
            else if (!groupNames.TryAdd(name, g))
                problems.Add(($"group-dup:{name.ToUpperInvariant()}", $"A group named \"{name}\" already exists."));
        }

        var groups = library.GroupIndex();
        var seen = new Dictionary<string, Shortcut>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in library.Shortcuts)
        {
            if (s is UnsupportedShortcut) continue;
            var group = groups.TryGetValue(s.Id, out var gn) ? NormalizeName(gn.Name) : null;
            var full = NormalizeName(ShortcutLibrary.StartMenuName(NormalizeName(s.Name), group));
            if (group is not null && GetStartMenuNameError(full) is { } err)
                problems.Add(($"name-format:{s.Id}:{full}", $"'{full}': {err}"));
            if (!seen.TryAdd(full, s))
            {
                var other = seen[full];
                var first = other.Id.CompareTo(s.Id) < 0 ? other.Id : s.Id;
                var second = first == s.Id ? other.Id : s.Id;
                var bothUngrouped = group is null && !groups.ContainsKey(other.Id);
                problems.Add(($"name-dup:{full.ToUpperInvariant()}:{first}:{second}", bothUngrouped
                    ? $"A shortcut named \"{full}\" already exists."
                    : $"The Start Menu name \"{full}\" would be used twice: by {Describe(other)} and by {Describe(s)}."));
            }
        }
        return problems;

        string Describe(Shortcut x) => groups.TryGetValue(x.Id, out var xg)
            ? $"'{NormalizeName(x.Name)}' in group '{NormalizeName(xg.Name)}'"
            : $"'{NormalizeName(x.Name)}'";
    }

    /// <summary>Rules for the combined Start Menu name of a grouped shortcut (reserved names).</summary>
    private static string? GetStartMenuNameError(string fullName)
    {
        var stem = fullName.Split('.')[0].TrimEnd();
        if (ReservedNames.Contains(stem)) return $"\"{stem}\" is a reserved Windows device name.";
        if (string.Equals(fullName, AppPaths.AppName, StringComparison.OrdinalIgnoreCase))
            return $"The name \"{AppPaths.AppName}\" is reserved for the app itself.";
        return null;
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
        string rawName, Guid selfId, string? groupName, IEnumerable<(Guid Id, string Name)> others,
        IReadOnlyCollection<string>? startEntryNames, List<ValidationIssue> errors, List<ValidationIssue> warnings)
    {
        var formatError = GetNameFormatError(rawName);
        if (formatError is not null)
        {
            errors.Add(new(ShortcutFields.Name, formatError));
            return;
        }

        var name = NormalizeName(rawName);
        var grouped = !string.IsNullOrWhiteSpace(groupName);
        var full = grouped ? NormalizeName(ShortcutLibrary.StartMenuName(name, NormalizeName(groupName))) : name;
        if (grouped && GetStartMenuNameError(full) is { } fullError)
        {
            errors.Add(new(ShortcutFields.Name, fullError));
            return;
        }

        var clash = others.FirstOrDefault(o => o.Id != selfId && NamesEqual(o.Name, full));
        if (clash.Name is not null)
            errors.Add(new(ShortcutFields.Name, grouped
                ? $"The Start Menu name \"{full}\" is already used by another shortcut."
                : $"A shortcut named \"{NormalizeName(clash.Name)}\" already exists."));

        if (startEntryNames is not null && HasExternalConflict(full, startEntryNames))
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
