using StartLauncher.Core;
using StartLauncher.Core.Library;
using StartLauncher.Core.Settings;
using StartLauncher.Windows;
using StartLauncher.Windows.Regenerator;

namespace StartLauncher.App.Infrastructure;

/// <summary>
/// <c>STARTLAUNCHER.exe --regenerate</c> (§7.1 item 5): no window, no single-instance handoff.
/// Exit 0 on success, 1 on any error or an unusable library (§7.2, §8.4). Never writes the library
/// (except the silent first-run creation, §8.4) and never logs to a file.
/// </summary>
public static class HeadlessRegeneration
{
    public static int Run(AppPaths paths)
    {
        try
        {
            var settings = new SettingsStore(paths);
            var store = new LibraryStore(paths, settings);
            var load = store.Load();
            if (load is not LibraryLoadResult.Loaded loaded)
                return 1; // NotFound / Unreadable / Invalid: touch nothing (§7.2)

            // A newer-schema (read-only) library still generates what this version understands (§6.6).
            var service = new RegenerationService(new WindowsGenerationEnvironment(paths));
            var outcome = service.Regenerate(loaded.Library);
            return outcome.Result.Success ? 0 : 1;
        }
        catch (Exception)
        {
            return 1;
        }
    }
}
