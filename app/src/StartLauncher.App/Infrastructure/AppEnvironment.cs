using StartLauncher.Core;

namespace StartLauncher.App.Infrastructure;

/// <summary>Process-wide constants and the resolution of filesystem roots.</summary>
public static class AppEnvironment
{
    /// <summary>
    /// Single-instance mutex (§10). The installer's <c>AppMutex</c> depends on this exact name.
    /// </summary>
    public const string SingleInstanceMutexName = @"Local\STARTLAUNCHER-SingleInstance";

    /// <summary>Signalled by a second instance to ask the first one to show its window.</summary>
    public const string ActivateEventName = @"Local\STARTLAUNCHER-Activate";

    /// <summary>
    /// DEV ONLY: when set, LocalDataDir and the owned Start Menu folder are rooted under this folder,
    /// so the app can run without touching the real Start Menu or %LOCALAPPDATA%.
    /// </summary>
    public const string DataRootVariable = "STARTLAUNCHER_DATA_ROOT";

    public const string RegenerateSwitch = "--regenerate";

    /// <summary>The value of <see cref="DataRootVariable"/>, or null.</summary>
    public static string? DevDataRoot
        => Environment.GetEnvironmentVariable(DataRootVariable) is { Length: > 0 } root ? Path.GetFullPath(root) : null;

    /// <summary>Real per-user paths, or the dev override.</summary>
    public static AppPaths ResolvePaths()
    {
        var root = DevDataRoot;
        if (root is null) return AppPaths.ForCurrentUser();
        return new AppPaths(
            Path.Combine(root, "LocalAppData", AppPaths.AppName),
            Path.Combine(root, "StartMenu", "Programs", AppPaths.AppName));
    }

    /// <summary>
    /// The production name, or with the dev override a name derived from the root, so a dev instance never
    /// activates (or is blocked by) a real installed instance.
    /// </summary>
    public static string InstanceName(string baseName)
    {
        var root = DevDataRoot;
        if (root is null) return baseName;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(root.ToUpperInvariant())))[..12];
        return baseName + "-dev-" + hash;
    }

    public static string Version
    {
        get
        {
            var asm = typeof(AppEnvironment).Assembly;
            var info = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(
                asm, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
            var v = info?.InformationalVersion ?? asm.GetName().Version?.ToString() ?? "1.0.0";
            var plus = v.IndexOf('+');
            return plus > 0 ? v[..plus] : v;
        }
    }
}

/// <summary>
/// Configurable external links (§10.4, §12). Opened through the shell only on user request (NFR-06).
/// Website and license page: GitHub Pages (website/, deployed by .github/workflows/pages.yml).
/// </summary>
public static class AppLinks
{
    public const string BuyCommercialLicense = "https://matthiaslischka.github.io/startlauncher/license.html";
    public const string Website = "https://matthiaslischka.github.io/startlauncher/";
    public const string Documentation = "https://github.com/matthiaslischka/startlauncher/blob/main/app/docs/USER-GUIDE.md";
    public const string ReleaseNotes = "https://github.com/matthiaslischka/startlauncher/releases";
}
