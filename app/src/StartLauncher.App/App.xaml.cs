using System.Windows;
using System.Windows.Threading;
using StartLauncher.App.Infrastructure;
using StartLauncher.App.Services;
using StartLauncher.App.ViewModels;
using StartLauncher.App.Views;
using StartLauncher.Core.Library;
using StartLauncher.Core.Settings;
using StartLauncher.Windows;
using StartLauncher.Windows.AppsFolder;
using StartLauncher.Windows.Regenerator;

namespace StartLauncher.App;

/// <summary>
/// GUI composition (D1): services, theme, main window. The window appears immediately; loading, regeneration
/// (§7.1 item 1) and the AppsFolder enumeration (§6.4) run in the background.
/// </summary>
public partial class App : Application
{
    private MainViewModel? _main;

    /// <summary>Only used for the startup update check (§10.6).</summary>
    private static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Set by <see cref="Program"/> before <see cref="Application.Run()"/>.</summary>
    public SingleInstance? Instance { get; init; }

    public App() { }

    internal App(SingleInstance instance) : this() => Instance = instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var paths = AppEnvironment.ResolvePaths();
        var settings = new SettingsStore(paths);
        var store = new LibraryStore(paths, settings);
        var regeneration = new RegenerationService(new WindowsGenerationEnvironment(paths)); // one per session
        var startEntries = new AppsFolderEnumerator(paths).EnumerateAsync();               // cached for the session

        var ui = new WpfUiServices(this);
        ui.ApplyTheme(settings.Load().Theme);

        _main = new MainViewModel(paths, settings, store, regeneration, ui, new LibraryWatcher(), startEntries);
        var window = new MainWindow(_main);
        MainWindow = window;
        window.Show();

        Instance?.ListenForActivation(() => Dispatcher.BeginInvoke(ActivateMainWindow));
        _ = _main.InitializeAsync();
        _ = _main.CheckForUpdatesAsync(new Core.Updates.UpdateChecker(Http), AppEnvironment.Version);
    }

    /// <summary>A second launch (§10): bring the existing window to the front.</summary>
    private void ActivateMainWindow()
    {
        if (MainWindow is not { } w) return;
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Show();
        w.Activate();
        // Activate() alone may only flash the taskbar button when another app has the foreground.
        w.Topmost = true;
        w.Topmost = false;
        w.Focus();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Keep the app alive; nothing here may corrupt the library (saves are atomic).
        MessageBox.Show(MainWindow, e.Exception.Message, "STARTLAUNCHER — unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _main?.Dispose();
        base.OnExit(e);
    }

    internal static void ApplyThemeMode(Theme theme)
    {
        if (Current is null) return;
        Current.ThemeMode = theme switch
        {
            Theme.Light => ThemeMode.Light,
            Theme.Dark => ThemeMode.Dark,
            _ => ThemeMode.System, // follows the Windows app theme (AppsUseLightTheme)
        };
        Infrastructure.BrandPalette.Apply(theme); // after the Fluent dictionaries, so the brand colors win
    }
}
