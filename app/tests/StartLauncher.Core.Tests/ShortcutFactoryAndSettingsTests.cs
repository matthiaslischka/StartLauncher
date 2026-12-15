using System.Text;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;
using StartLauncher.Core.Settings;

namespace StartLauncher.Core.Tests;

public class ShortcutFactoryTests
{
    [Theory]
    [InlineData(ShortcutType.Url)]
    [InlineData(ShortcutType.Application)]
    [InlineData(ShortcutType.File)]
    [InlineData(ShortcutType.Folder)]
    [InlineData(ShortcutType.Script)]
    public void Create_sets_new_id_and_explicit_values(ShortcutType type)
    {
        var s = ShortcutFactory.Create(type, "N");
        Assert.NotEqual(Guid.Empty, s.Id);
        Assert.Equal(type, s.Type);
        Assert.True(s.Enabled);
        Assert.Null(s.Icon);
        Assert.NotEqual(s.Id, ShortcutFactory.Create(type).Id);
    }

    [Fact]
    public void Script_initial_values()
    {
        var cmd = ShortcutFactory.CreateScript(ScriptShell.Cmd);
        Assert.Null(cmd.PowerShellEdition);
        Assert.False(cmd.LoadProfile);
        Assert.Equal(WindowStyle.Normal, cmd.WindowStyle);

        var ps = ShortcutFactory.CreateScript(ScriptShell.PowerShell);
        Assert.Equal(PowerShellEdition.Auto, ps.PowerShellEdition);
        Assert.False(ps.LoadProfile);

        ps.LoadProfile = true;
        ShortcutFactory.SetShell(ps, ScriptShell.Cmd);
        Assert.Null(ps.PowerShellEdition);
        Assert.False(ps.LoadProfile);
        ShortcutFactory.SetShell(ps, ScriptShell.PowerShell);
        Assert.Equal(PowerShellEdition.Auto, ps.PowerShellEdition);
    }

    [Fact]
    public void Explicit_fields_are_written_for_new_shortcut()
    {
        var text = Encoding.UTF8.GetString(LibrarySerializer.Serialize(
            new ShortcutLibrary { Shortcuts = [ShortcutFactory.CreateScript(ScriptShell.PowerShell, "p")] }));
        foreach (var field in new[] { "shell", "powershellEdition", "content", "arguments", "workingDirectory", "environment", "windowStyle", "keepOpen", "runAsAdmin", "loadProfile" })
            Assert.Contains($"\"{field}\":", text);
        Assert.Contains("\"powershellEdition\": \"auto\"", text);
    }

    [Fact]
    public void DuplicateName_sequence()
    {
        Assert.Equal("Repo (copy)", ShortcutFactory.DuplicateName("Repo", ["Repo"]));
        Assert.Equal("Repo (copy 2)", ShortcutFactory.DuplicateName("Repo", ["Repo", "repo (COPY)"]));
        Assert.Equal("Repo (copy 3)", ShortcutFactory.DuplicateName("Repo", ["Repo", "Repo (copy)", "Repo (copy 2)"]));
    }

    [Fact]
    public void DuplicateName_fits_64_chars()
    {
        var name = new string('x', 64);
        var dup = ShortcutFactory.DuplicateName(name, [name]);
        Assert.Equal(64, dup.Length);
        Assert.EndsWith(" (copy)", dup);
    }

    [Fact]
    public void Duplicate_has_new_id_and_same_content()
    {
        var s = Make.Script("pull", "git pull");
        s.Environment["A"] = "1";
        var copy = (ScriptShortcut)ShortcutFactory.Duplicate(s, [s]);
        Assert.NotEqual(s.Id, copy.Id);
        Assert.Equal("pull (copy)", copy.Name);
        Assert.Equal("git pull", copy.Content);
        copy.Environment["B"] = "2";
        Assert.False(s.Environment.ContainsKey("B")); // deep copy
    }

    [Fact]
    public void ChangeType_keeps_identity_and_shared_fields()
    {
        var app = new ApplicationShortcut { Id = Guid.NewGuid(), Name = "A", Path = @"C:\x.exe", Arguments = "-v", Enabled = false };
        var file = (FileShortcut)ShortcutFactory.ChangeType(app, ShortcutType.File);
        Assert.Equal(app.Id, file.Id);
        Assert.Equal("A", file.Name);
        Assert.False(file.Enabled);
        Assert.Equal(@"C:\x.exe", file.Path);
        var script = (ScriptShortcut)ShortcutFactory.ChangeType(app, ShortcutType.Script);
        Assert.Equal("-v", script.Arguments);
    }
}

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var store = new SettingsStore(new AppPaths(_t.Path, _t.Combine("sm")));
        var s = store.Load();
        Assert.Equal(1, s.SchemaVersion);
        Assert.Null(s.LibraryPath);
        Assert.Equal(Theme.System, s.Theme);
        Assert.False(store.Exists);
    }

    [Fact]
    public void Save_and_load_round_trip_in_spec_format()
    {
        var paths = new AppPaths(_t.Combine("local"), _t.Combine("sm"));
        var store = new SettingsStore(paths);
        store.Save(new LocalSettings { LibraryPath = @"C:\Users\me\Dropbox\STARTLAUNCHER\startlauncher.json", Theme = Theme.Dark });

        var text = File.ReadAllText(paths.SettingsFile);
        Assert.Contains("\"schemaVersion\": 1", text);
        Assert.Contains("\"theme\": \"dark\"", text);
        Assert.Contains("\"libraryPath\": \"C:\\\\Users", text);
        Assert.False(File.Exists(paths.SettingsFile + ".tmp"));

        var loaded = store.Load();
        Assert.Equal(Theme.Dark, loaded.Theme);
        Assert.Equal(@"C:\Users\me\Dropbox\STARTLAUNCHER\startlauncher.json", store.ResolveLibraryPath(loaded));

        store.Save(loaded with { LibraryPath = null });
        Assert.Contains("\"libraryPath\": null", File.ReadAllText(paths.SettingsFile));
        Assert.Equal(paths.DefaultLibraryPath, store.ResolveLibraryPath(store.Load()));
    }

    [Fact]
    public void Corrupt_file_gives_defaults()
    {
        var paths = new AppPaths(_t.Path, _t.Combine("sm"));
        File.WriteAllText(paths.SettingsFile, "{ nope");
        Assert.Equal(new LocalSettings(), new SettingsStore(paths).Load());
    }
}
