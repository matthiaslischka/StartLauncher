using StartLauncher.App.Infrastructure;

namespace StartLauncher.App;

/// <summary>
/// Entry point. <c>--regenerate</c> runs headless without creating any WPF object (§7.1 item 5);
/// otherwise single instance (§10) and the GUI.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, AppEnvironment.RegenerateSwitch, StringComparison.OrdinalIgnoreCase)))
            return HeadlessRegeneration.Run(AppEnvironment.ResolvePaths());

        using var instance = SingleInstance.Acquire();
        if (!instance.IsFirstInstance)
        {
            instance.SignalFirstInstance();
            return 0;
        }

        var app = new App(instance);
        app.InitializeComponent();
        return app.Run();
    }
}
