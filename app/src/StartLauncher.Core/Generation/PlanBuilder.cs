using StartLauncher.Core.Model;

namespace StartLauncher.Core.Generation;

/// <summary>
/// Pure plan builder (§7.3 step 1): library → desired set of artifacts.
/// Only enabled, supported shortcuts produce artifacts. The mapping follows §7.4,
/// script bytes follow §7.7. Machine facts come from <see cref="IGenerationEnvironment"/>.
/// </summary>
public static class PlanBuilder
{
    public const string DefaultUrlIconFileName = "_url.ico";
    public const string PathNotFoundMessage = "path not found on this device";
    public const string PwshNotFoundMessage = "pwsh not found, using Windows PowerShell";
    public const string EmptyScriptMessage = "script is empty";

    public static GenerationPlan Build(ShortcutLibrary library, IGenerationEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(env);

        var plan = new GenerationPlan();
        var paths = env.Paths;
        var usedLinkPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool needsDefaultUrlIcon = false;

        var groups = library.GroupIndex();
        foreach (var shortcut in library.Shortcuts)
        {
            if (shortcut is null || !shortcut.Enabled || shortcut is UnsupportedShortcut)
                continue;

            if ((shortcut.Name ?? "").Trim().Length == 0)
                continue; // never valid; nothing sensible to generate
            // Grouped shortcuts carry the group name: "taskboard" in "oebb" → "taskboard oebb.lnk" (§6.7).
            var name = ShortcutLibrary.StartMenuName(shortcut.Name!, groups.TryGetValue(shortcut.Id, out var g) ? g.Name : null);

            var linkPath = Path.Combine(paths.StartMenuOwnedDir, name + ".lnk");
            // Defensive: a valid library has unique names. If not, first one wins so regeneration stays idempotent.
            if (!usedLinkPaths.Add(linkPath))
                continue;

            var id = shortcut.Id;
            var idText = IdText(id);

            // Custom icon (§7.4 last paragraph / §7.5).
            string? customIconPath = null;
            if (shortcut.Icon is { Png.Length: > 0 } icon)
            {
                byte[]? ico = null;
                try { ico = env.PngToIco(icon.Png); }
                catch (Exception) { ico = null; } // corrupt PNG: fall back to the default icon
                if (ico is { Length: > 0 })
                {
                    customIconPath = Path.Combine(paths.IconsDir, idText + ".ico");
                    plan.Icons.Add(new FileArtifact(customIconPath, ico, id));
                }
            }

            LinkDescriptor descriptor;
            switch (shortcut)
            {
                case UrlShortcut url:
                {
                    var quotedUrl = Quote(url.Url ?? "");
                    if (string.IsNullOrWhiteSpace(url.BrowserPath))
                    {
                        string iconLocation;
                        if (customIconPath is not null)
                            iconLocation = customIconPath;
                        else
                        {
                            iconLocation = Path.Combine(paths.IconsDir, DefaultUrlIconFileName);
                            needsDefaultUrlIcon = true;
                        }
                        descriptor = new LinkDescriptor(
                            Path.Combine(env.SystemRoot, "explorer.exe"), quotedUrl, null,
                            iconLocation, 0, ShowCmd.Normal, false);
                    }
                    else
                    {
                        var browser = env.Expand(url.BrowserPath);
                        CheckPath(plan, env, id, browser);
                        var args = string.IsNullOrWhiteSpace(url.BrowserArguments)
                            ? quotedUrl
                            : url.BrowserArguments.Trim() + " " + quotedUrl;
                        descriptor = new LinkDescriptor(browser, args, null, customIconPath, 0, ShowCmd.Normal, false);
                    }
                    break;
                }
                case ApplicationShortcut app:
                {
                    var target = env.Expand(app.Path ?? "");
                    CheckPath(plan, env, id, target);
                    var wd = ExpandOptional(env, app.WorkingDirectory);
                    if (wd is not null) CheckPath(plan, env, id, wd);
                    descriptor = new LinkDescriptor(target, app.Arguments ?? "", wd, customIconPath, 0,
                        MapShowCmd(app.WindowStyle), app.RunAsAdmin);
                    break;
                }
                case FileShortcut file:
                {
                    var target = env.Expand(file.Path ?? "");
                    CheckPath(plan, env, id, target);
                    string? wd = null;
                    try { wd = Path.GetDirectoryName(target); } catch (ArgumentException) { }
                    descriptor = new LinkDescriptor(target, "", string.IsNullOrEmpty(wd) ? null : wd,
                        customIconPath, 0, ShowCmd.Normal, false);
                    break;
                }
                case FolderShortcut folder:
                {
                    var target = env.Expand(folder.Path ?? "");
                    CheckPath(plan, env, id, target);
                    descriptor = new LinkDescriptor(target, "", null, customIconPath, 0, ShowCmd.Normal, false);
                    break;
                }
                case ScriptShortcut script:
                    descriptor = BuildScript(plan, env, script, idText, customIconPath);
                    break;
                default:
                    continue;
            }

            plan.Links.Add(new LinkArtifact(linkPath, descriptor, id));
        }

        if (needsDefaultUrlIcon)
            plan.Icons.Add(new FileArtifact(Path.Combine(paths.IconsDir, DefaultUrlIconFileName), env.DefaultUrlIcon, null));

        return plan;
    }

    /// <summary>The file-name form of a shortcut id: lowercase "D" format.</summary>
    public static string IdText(Guid id) => id.ToString("D").ToLowerInvariant();

    private static LinkDescriptor BuildScript(GenerationPlan plan, IGenerationEnvironment env, ScriptShortcut script,
        string idText, string? customIconPath)
    {
        var id = script.Id;
        var wd = ExpandOptional(env, script.WorkingDirectory);
        if (wd is not null) CheckPath(plan, env, id, wd);
        var linkWd = wd ?? env.UserProfile;
        var content = script.Content ?? "";
        if (string.IsNullOrWhiteSpace(content))
            plan.Warnings.Add(new PlanWarning(id, PlanWarningKind.EmptyScript, EmptyScriptMessage));
        var environment = (IEnumerable<KeyValuePair<string, string>>?)script.Environment ?? [];
        var arguments = (script.Arguments ?? "").Trim();
        var showCmd = MapShowCmd(script.WindowStyle);

        if (script.Shell == ScriptShell.Cmd)
        {
            var scriptPath = Path.Combine(env.Paths.ScriptsDir, idText + ".cmd");
            plan.Scripts.Add(new FileArtifact(scriptPath, ScriptFileWriter.BuildCmd(content, wd, environment), id));
            // cmd /c strips the outermost quotes: ""<script>" args" → "<script>" args
            var inner = arguments.Length == 0 ? Quote(scriptPath) : Quote(scriptPath) + " " + arguments;
            var args = (script.KeepOpen ? "/d /k " : "/d /c ") + Quote(inner);
            return new LinkDescriptor(Path.Combine(env.SystemRoot, "System32", "cmd.exe"), args, linkWd,
                customIconPath, 0, showCmd, script.RunAsAdmin);
        }
        else
        {
            var scriptPath = Path.Combine(env.Paths.ScriptsDir, idText + ".ps1");
            plan.Scripts.Add(new FileArtifact(scriptPath, ScriptFileWriter.BuildPowerShell(content, wd, environment), id));
            var resolution = env.ResolvePowerShell(script.PowerShellEdition ?? PowerShellEdition.Auto);
            if (resolution.PwshMissingFallback)
                plan.Warnings.Add(new PlanWarning(id, PlanWarningKind.PwshNotFound, PwshNotFoundMessage));
            var parts = new List<string> { "-NoLogo" };
            if (!script.LoadProfile) parts.Add("-NoProfile");
            parts.Add("-ExecutionPolicy Bypass");
            if (script.KeepOpen) parts.Add("-NoExit");
            parts.Add("-File " + Quote(scriptPath));
            if (arguments.Length > 0) parts.Add(arguments);
            return new LinkDescriptor(resolution.ExePath, string.Join(' ', parts), linkWd,
                customIconPath, 0, showCmd, script.RunAsAdmin);
        }
    }

    private static int MapShowCmd(WindowStyle style) => style == WindowStyle.Minimized ? ShowCmd.MinNoActive : ShowCmd.Normal;

    private static string Quote(string s) => "\"" + s + "\"";

    private static string? ExpandOptional(IGenerationEnvironment env, string? value)
        => string.IsNullOrWhiteSpace(value) ? null : env.Expand(value.Trim());

    private static void CheckPath(GenerationPlan plan, IGenerationEnvironment env, Guid id, string expandedPath)
    {
        bool exists;
        try { exists = !string.IsNullOrWhiteSpace(expandedPath) && env.PathExists(expandedPath); }
        catch (Exception) { exists = false; }
        if (!exists)
            plan.Warnings.Add(new PlanWarning(id, PlanWarningKind.PathNotFound, PathNotFoundMessage));
    }
}
