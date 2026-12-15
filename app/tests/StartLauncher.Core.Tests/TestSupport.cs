using StartLauncher.Core;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;
using StartLauncher.Core.Settings;

namespace StartLauncher.Core.Tests;

/// <summary>A temp directory deleted on dispose.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sl-tests-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { /* best effort */ }
    }
}

/// <summary>Manually advanced clock in UTC.</summary>
public sealed class FakeTime(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>A local data folder + store wired together.</summary>
public sealed class StoreFixture : IDisposable
{
    public TempDir Temp { get; } = new();
    public AppPaths Paths { get; }
    public SettingsStore Settings { get; }
    public FakeTime Clock { get; } = new(new DateTimeOffset(2026, 11, 16, 10, 0, 0, TimeSpan.Zero));

    public StoreFixture()
    {
        Paths = new AppPaths(Temp.Combine("local"), Temp.Combine("startmenu"));
        Directory.CreateDirectory(Paths.LocalDataDir);
        Settings = new SettingsStore(Paths);
    }

    public LibraryStore NewStore() => new(Paths, Settings, Clock);

    /// <summary>Writes a library to the default location and a settings.json (so it is not a first run).</summary>
    public void Seed(params Shortcut[] shortcuts)
    {
        Settings.Save(new LocalSettings());
        File.WriteAllBytes(Paths.DefaultLibraryPath, LibrarySerializer.Serialize(new ShortcutLibrary { Shortcuts = [.. shortcuts] }));
    }

    public ShortcutLibrary ReadDisk(string? path = null)
        => LibrarySerializer.Deserialize(File.ReadAllBytes(path ?? Paths.DefaultLibraryPath));

    public void Dispose() => Temp.Dispose();
}

public static class Make
{
    public static UrlShortcut Url(string name, string url = "https://example.com/")
        => new() { Id = Guid.NewGuid(), Name = name, Url = url };

    public static FolderShortcut Folder(string name, string path = @"%USERPROFILE%\Downloads")
        => new() { Id = Guid.NewGuid(), Name = name, Path = path };

    public static ScriptShortcut Script(string name, string content = "echo hi")
    {
        var s = ShortcutFactory.CreateScript(ScriptShell.Cmd, name);
        s.Content = content;
        return s;
    }

    public static Shortcut Find(this ShortcutLibrary lib, string name)
        => lib.Shortcuts.Single(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
}
