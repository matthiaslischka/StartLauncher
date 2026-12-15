using StartLauncher.Core;
using StartLauncher.Core.Model;
using StartLauncher.Windows;
using StartLauncher.Windows.Regenerator;

namespace StartLauncher.Windows.Tests;

/// <summary>
/// AppPaths rooted in a fresh temp directory (never the real Start Menu), deleted on dispose.
/// </summary>
public sealed class TempRoot : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "slw-tests-" + Guid.NewGuid().ToString("N")[..12]);
    public AppPaths Paths { get; }

    public TempRoot()
    {
        Directory.CreateDirectory(Root);
        Paths = new AppPaths(Path.Combine(Root, "Local Data", "STARTLAUNCHER"),
            Path.Combine(Root, "Start Menu", "Programs", "STARTLAUNCHER"));
        var real = AppPaths.ForCurrentUser();
        if (string.Equals(Paths.StartMenuOwnedDir, real.StartMenuOwnedDir, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Tests must never touch the real Start Menu.");
    }

    public string Combine(params string[] parts) => Path.Combine([Root, .. parts]);

    public void Dispose()
    {
        for (int i = 0; i < 3; i++)
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); return; }
            catch { Thread.Sleep(100); }
        }
    }
}

/// <summary>Library + service wired to a temp root.</summary>
public sealed class RegenFixture : IDisposable
{
    public TempRoot Temp { get; } = new();
    public WindowsGenerationEnvironment Env { get; }
    public RegenerationService Service { get; }
    public ShortcutLibrary Library { get; } = new();

    public RegenFixture()
    {
        Env = new WindowsGenerationEnvironment(Temp.Paths);
        Service = new RegenerationService(Env);
    }

    public RegenerationOutcome Regenerate() => Service.Regenerate(Library);

    public string Lnk(string name) => Path.Combine(Temp.Paths.StartMenuOwnedDir, name + ".lnk");
    public string Script(Guid id, string ext) => Path.Combine(Temp.Paths.ScriptsDir, id.ToString("D") + ext);
    public string Icon(Guid id) => Path.Combine(Temp.Paths.IconsDir, id.ToString("D") + ".ico");

    /// <summary>All files and folders in the owned dirs, relative to Root, with exact on-disk case.</summary>
    public SortedSet<string> Snapshot()
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var dir in Temp.Paths.OwnedDirs)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var e in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories))
                set.Add(Path.GetRelativePath(Temp.Root, e));
        }
        return set;
    }

    public Dictionary<string, DateTime> Timestamps()
    {
        var d = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var dir in Temp.Paths.OwnedDirs)
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                d[f] = File.GetLastWriteTimeUtc(f);
        return d;
    }

    public void Dispose() => Temp.Dispose();
}

public static class Samples
{
    /// <summary>A small but valid RGBA PNG (solid color with a transparent corner), deterministic.</summary>
    public static byte[] Png(int size = 64, byte r = 200, byte g = 40, byte b = 90)
    {
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int o = (y * size + x) * 4;
                bool corner = x < size / 4 && y < size / 4;
                px[o] = b; px[o + 1] = g; px[o + 2] = (byte)(r ^ (x * 3)); px[o + 3] = corner ? (byte)0 : (byte)255;
            }
        return Icons.PngEncoder.Encode(new Icons.Bitmap32(size, size, px));
    }
}
