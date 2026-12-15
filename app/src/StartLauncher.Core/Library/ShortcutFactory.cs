using StartLauncher.Core.Model;
using StartLauncher.Core.Validation;

namespace StartLauncher.Core.Library;

/// <summary>
/// Creates shortcuts with explicit initial values (D14), duplicates (§10.1) and switches types in the editor.
/// </summary>
public static class ShortcutFactory
{
    /// <summary>A new shortcut of <paramref name="type"/> with a new id and all fields set explicitly.</summary>
    public static Shortcut Create(ShortcutType type, string name = "") => type switch
    {
        ShortcutType.Url => new UrlShortcut { Id = Guid.NewGuid(), Name = name, Enabled = true, Url = "", BrowserPath = null, BrowserArguments = "" },
        ShortcutType.Application => new ApplicationShortcut
        {
            Id = Guid.NewGuid(), Name = name, Enabled = true,
            Path = "", Arguments = "", WorkingDirectory = null, WindowStyle = WindowStyle.Normal, RunAsAdmin = false,
        },
        ShortcutType.File => new FileShortcut { Id = Guid.NewGuid(), Name = name, Enabled = true, Path = "" },
        ShortcutType.Folder => new FolderShortcut { Id = Guid.NewGuid(), Name = name, Enabled = true, Path = "" },
        ShortcutType.Script => CreateScript(ScriptShell.Cmd, name),
        _ => throw new ArgumentOutOfRangeException(nameof(type), "Cannot create an unsupported shortcut."),
    };

    /// <summary>A new script shortcut. PowerShell starts with edition <c>auto</c>; cmd has edition null.</summary>
    public static ScriptShortcut CreateScript(ScriptShell shell, string name = "") => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Enabled = true,
        Shell = shell,
        PowerShellEdition = shell == ScriptShell.PowerShell ? PowerShellEdition.Auto : null,
        Content = "",
        Arguments = "",
        WorkingDirectory = null,
        Environment = new Dictionary<string, string>(),
        WindowStyle = WindowStyle.Normal,
        KeepOpen = false,
        RunAsAdmin = false,
        LoadProfile = false,
    };

    /// <summary>Switches a script's shell keeping its content; fixes edition/loadProfile per §6.3.</summary>
    public static void SetShell(ScriptShortcut script, ScriptShell shell)
    {
        script.Shell = shell;
        if (shell == ScriptShell.Cmd)
        {
            script.PowerShellEdition = null;
            script.LoadProfile = false;
        }
        else
        {
            script.PowerShellEdition ??= PowerShellEdition.Auto;
        }
    }

    /// <summary>
    /// Editor type switch: a new shortcut of <paramref name="newType"/> that keeps id, name, enabled, icon
    /// and the fields both types share (path, arguments, working directory, window style, run as admin).
    /// </summary>
    public static Shortcut ChangeType(Shortcut source, ShortcutType newType)
    {
        if (source.Type == newType) return source.Clone();
        var target = Create(newType, source.Name);
        target.Id = source.Id;
        target.Enabled = source.Enabled;
        target.Icon = source.Icon;

        string? path = source switch
        {
            ApplicationShortcut a => a.Path,
            FileShortcut f => f.Path,
            FolderShortcut d => d.Path,
            _ => null,
        };
        var (args, wd, style, admin) = source switch
        {
            ApplicationShortcut a => (a.Arguments, a.WorkingDirectory, a.WindowStyle, a.RunAsAdmin),
            ScriptShortcut s => (s.Arguments, s.WorkingDirectory, s.WindowStyle, s.RunAsAdmin),
            _ => ("", null, WindowStyle.Normal, false),
        };

        switch (target)
        {
            case ApplicationShortcut a:
                a.Path = path ?? ""; a.Arguments = args; a.WorkingDirectory = wd; a.WindowStyle = style; a.RunAsAdmin = admin;
                break;
            case FileShortcut f: f.Path = path ?? ""; break;
            case FolderShortcut d: d.Path = path ?? ""; break;
            case ScriptShortcut s:
                s.Arguments = args; s.WorkingDirectory = wd; s.WindowStyle = style; s.RunAsAdmin = admin;
                break;
        }
        return target;
    }

    /// <summary>
    /// "&lt;Name&gt; (copy)", "&lt;Name&gt; (copy 2)", … the first one not used (case-insensitive, §6.4).
    /// The base name is shortened if needed so the result fits 64 characters.
    /// </summary>
    public static string DuplicateName(string name, IEnumerable<string> existingNames)
    {
        var taken = new HashSet<string>(existingNames.Select(ShortcutValidator.NormalizeName), StringComparer.OrdinalIgnoreCase);
        var baseName = ShortcutValidator.NormalizeName(name);
        for (var n = 1; ; n++)
        {
            var suffix = n == 1 ? " (copy)" : $" (copy {n})";
            var candidate = Fit(baseName, suffix);
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    /// <summary>A copy with a new id and the next free "(copy N)" name. Enabled state and all fields are kept.</summary>
    public static Shortcut Duplicate(Shortcut shortcut, IEnumerable<Shortcut> existing)
    {
        if (shortcut is UnsupportedShortcut) throw new InvalidOperationException("Unsupported shortcuts cannot be duplicated.");
        var copy = shortcut.Clone();
        copy.Id = Guid.NewGuid();
        copy.Name = DuplicateName(shortcut.Name, existing.Select(s => s.Name));
        return copy;
    }

    /// <summary>Appends <paramref name="suffix"/>, shortening <paramref name="baseName"/> to stay within 64 chars.</summary>
    internal static string Fit(string baseName, string suffix)
    {
        var max = ShortcutValidator.MaxNameLength - suffix.Length;
        if (baseName.Length > max)
        {
            if (max > 0 && char.IsHighSurrogate(baseName[max - 1])) max--;
            baseName = baseName[..Math.Max(0, max)].TrimEnd(' ', '.');
        }
        return baseName + suffix;
    }
}
