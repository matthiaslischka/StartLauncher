namespace StartLauncher.Core;

/// <summary>
/// All filesystem roots (§5). Injectable so tests can run against temp directories (§4).
/// </summary>
public sealed record AppPaths(string LocalDataDir, string StartMenuOwnedDir)
{
    public const string LibraryFileName = "startlauncher.json";
    public const string AppName = "STARTLAUNCHER";

    public string ScriptsDir => Path.Combine(LocalDataDir, "scripts");
    public string IconsDir => Path.Combine(LocalDataDir, "icons");
    public string BackupsDir => Path.Combine(LocalDataDir, "backups");
    public string SettingsFile => Path.Combine(LocalDataDir, "settings.json");
    public string LicenseFile => Path.Combine(LocalDataDir, "license.json");
    public string DefaultLibraryPath => Path.Combine(LocalDataDir, LibraryFileName);

    /// <summary>The three owned folders (§5.2).</summary>
    public IReadOnlyList<string> OwnedDirs => new[] { StartMenuOwnedDir, ScriptsDir, IconsDir };

    /// <summary>Real per-user locations.</summary>
    public static AppPaths ForCurrentUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName));
}
