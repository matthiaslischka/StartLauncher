using System.Text;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;

namespace StartLauncher.Core.Tests;

public sealed class ImportExportTests : IDisposable
{
    private readonly StoreFixture _f = new();
    public void Dispose() => _f.Dispose();

    private static byte[] FileOf(params Shortcut[] shortcuts)
        => LibrarySerializer.Serialize(new ShortcutLibrary { Shortcuts = [.. shortcuts] });

    private LibraryStore LoadedStore(params Shortcut[] shortcuts)
    {
        _f.Seed(shortcuts);
        var store = _f.NewStore();
        Assert.IsType<LibraryLoadResult.Loaded>(store.Load());
        return store;
    }

    [Fact]
    public void Criterion20_skip_rename_replace_each_behave_as_specified()
    {
        var existingA = Make.Url("Alpha", "https://a-old/");
        var existingB = Make.Url("Beta", "https://b-old/");
        var existingC = Make.Url("Gamma", "https://c-old/");
        var store = LoadedStore(existingA, existingB, existingC, Make.Url("Beta (2)"));

        var incoming = FileOf(
            Make.Url("alpha", "https://a-new/"),   // conflict → Skip
            Make.Url("BETA", "https://b-new/"),    // conflict → Rename → "BETA (3)" ((2) is taken)
            Make.Url("Gamma", "https://c-new/"),   // conflict → Replace (keeps existing id)
            Make.Url("Delta", "https://d/"));      // no conflict → added

        var session = ImportSession.FromBytes(incoming, store.GetSnapshot()!);
        Assert.Equal(3, session.ConflictCount);

        var asked = new List<ImportConflict>();
        var outcome = session.Resolve(c =>
        {
            asked.Add(c);
            return c.Existing.Name switch
            {
                "Alpha" => new ConflictDecision(ConflictResolution.Skip),
                "Beta" => new ConflictDecision(ConflictResolution.Rename),
                _ => new ConflictDecision(ConflictResolution.Replace),
            };
        });

        Assert.Equal(3, asked.Count);
        Assert.Equal("BETA (3)", asked[1].RenameTo);
        Assert.Equal((1, 3), (asked[0].Number, asked[0].Total));
        Assert.Equal((1, 1, 1, 1), (outcome.Added, outcome.Renamed, outcome.Replaced, outcome.Skipped));

        var r = store.Save(outcome.Edit);
        Assert.True(r.Success, string.Join("; ", r.Errors));

        var disk = _f.ReadDisk();
        Assert.Equal(6, disk.Shortcuts.Count);
        Assert.Equal("https://a-old/", ((UrlShortcut)disk.Find("Alpha")).Url);
        Assert.Equal("https://b-old/", ((UrlShortcut)disk.Find("Beta")).Url);
        Assert.Equal("https://b-new/", ((UrlShortcut)disk.Find("BETA (3)")).Url);
        var gamma = (UrlShortcut)disk.Find("Gamma");
        Assert.Equal("https://c-new/", gamma.Url);
        Assert.Equal(existingC.Id, gamma.Id);
        Assert.True(disk.Find("Delta").Enabled); // active immediately
    }

    [Fact]
    public void Apply_to_all_stops_asking()
    {
        var store = LoadedStore(Make.Url("A"), Make.Url("B"), Make.Url("C"));
        var session = ImportSession.FromBytes(FileOf(Make.Url("a"), Make.Url("b"), Make.Url("c")), store.GetSnapshot()!);
        var calls = 0;
        var outcome = session.Resolve(_ => { calls++; return new ConflictDecision(ConflictResolution.Rename, ApplyToAll: true); });
        Assert.Equal(1, calls);
        Assert.Equal(3, outcome.Renamed);
        Assert.True(store.Save(outcome.Edit).Success);
        Assert.Equal(6, _f.ReadDisk().Shortcuts.Count);
    }

    [Fact]
    public void Id_existing_under_different_name_gets_new_id()
    {
        var existing = Make.Url("Original");
        var store = LoadedStore(existing);
        var clash = Make.Url("Different");
        clash.Id = existing.Id;

        var outcome = ImportSession.FromBytes(FileOf(clash), store.GetSnapshot()!).Resolve(ConflictResolution.Skip);
        var added = Assert.Single(outcome.Edit.Adds);
        Assert.NotEqual(existing.Id, added.Id);
        Assert.True(store.Save(outcome.Edit).Success);
        Assert.Equal(2, _f.ReadDisk().Shortcuts.Count);
    }

    [Fact]
    public void Reimporting_own_export_with_rename_gets_new_ids()
    {
        var a = Make.Url("A");
        var store = LoadedStore(a);
        var outcome = ImportSession.FromBytes(Exporter.Export(store.GetSnapshot()!), store.GetSnapshot()!)
            .Resolve(ConflictResolution.Rename);
        Assert.NotEqual(a.Id, Assert.Single(outcome.Edit.Adds).Id);
        Assert.True(store.Save(outcome.Edit).Success);
    }

    [Fact]
    public void Invalid_entries_are_listed_and_skipped()
    {
        var store = LoadedStore();
        var json = $$"""
            { "schemaVersion": 1, "shortcuts": [
              { "id": "{{Guid.NewGuid()}}", "name": "Good", "type": "url", "enabled": true, "icon": null, "url": "https://x/" },
              { "id": "{{Guid.NewGuid()}}", "name": "NoPath", "type": "folder", "enabled": true, "icon": null },
              { "id": "{{Guid.NewGuid()}}", "name": "CON", "type": "url", "enabled": true, "icon": null, "url": "https://x/" },
              { "id": "{{Guid.NewGuid()}}", "name": "Relative", "type": "url", "enabled": true, "icon": null, "url": "x/y" },
              { "id": "{{Guid.NewGuid()}}", "name": "good", "type": "url", "enabled": true, "icon": null, "url": "https://x/" },
              { "id": "{{Guid.NewGuid()}}", "name": "Teleport", "type": "teleport", "enabled": true } ] }
            """;
        var session = ImportSession.FromBytes(Encoding.UTF8.GetBytes(json), store.GetSnapshot()!);
        // A v1 file is read in the order 2.1 showed it (A–Z), so "Good" wins over "good".
        Assert.Equal(["NoPath", "CON", "good", "Relative", "Teleport"], session.InvalidEntries.Select(e => e.Name).ToArray());
        var outcome = session.Resolve(ConflictResolution.Skip);
        Assert.Equal(5, outcome.Invalid.Count);
        Assert.True(store.Save(outcome.Edit).Success);
        Assert.Equal("Good", Assert.Single(_f.ReadDisk().Shortcuts).Name);
    }

    [Fact]
    public void Newer_schema_import_is_rejected()
    {
        var json = """{ "schemaVersion": 3, "shortcuts": [] }""";
        var ex = Assert.Throws<LibraryFormatException>(() => ImportSession.FromBytes(Encoding.UTF8.GetBytes(json), new ShortcutLibrary()));
        Assert.Equal("Update STARTLAUNCHER to import this file.", ex.Message);
    }

    [Fact]
    public void Broken_import_file_is_rejected()
        => Assert.Throws<LibraryFormatException>(() => ImportSession.FromBytes(Encoding.UTF8.GetBytes("{"), new ShortcutLibrary()));

    [Fact]
    public void Criterion21_export_then_import_on_clean_install_reproduces_shortcuts_with_icons()
    {
        var png = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        var withIcon = Make.Url("Board");
        withIcon.Icon = new IconData(png);
        var script = Make.Script("pull", "git pull\r\necho ü");
        script.Environment["GIT_TERMINAL_PROMPT"] = "0";
        var disabled = Make.Folder("Downloads");
        disabled.Enabled = false;

        // Device 1: export everything.
        var exportFile = _f.Temp.Combine("export", "my-shortcuts.json");
        using (var device1 = new StoreFixture())
        {
            device1.Seed(withIcon, script, disabled);
            var s1 = device1.NewStore();
            s1.Load();
            Exporter.ExportToFile(s1.GetSnapshot()!, exportFile);
        }

        // Device 2: clean install (first run), import.
        var store = _f.NewStore();
        Assert.True(((LibraryLoadResult.Loaded)store.Load()).CreatedOnFirstRun);
        var outcome = ImportSession.FromFile(exportFile, store.GetSnapshot()!).Resolve(ConflictResolution.Skip);
        Assert.True(store.Save(outcome.Edit).Success);

        var disk = _f.ReadDisk();
        Assert.Equal(3, disk.Shortcuts.Count);
        Assert.Equal(png, disk.Find("Board").Icon!.Png);
        Assert.Equal(withIcon.Id, disk.Find("Board").Id);
        Assert.True(LibrarySerializer.ContentEquals(script, disk.Find("pull")));
        Assert.False(disk.Find("Downloads").Enabled);
    }

    [Fact]
    public void Export_selected_only_at_current_schema()
    {
        var a = Make.Url("A");
        var b = Make.Url("B");
        var lib = LibrarySerializer.Deserialize(Exporter.Export(new ShortcutLibrary { Shortcuts = [a, b] }, [b.Id]));
        Assert.Equal(ShortcutLibrary.CurrentSchemaVersion, lib.SchemaVersion);
        Assert.Equal("B", Assert.Single(lib.Shortcuts).Name);
    }

    [Fact]
    public void FreeName_picks_first_free_number()
    {
        var taken = new HashSet<string>(["X", "x (2)", "X (3)"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal("X (4)", ImportSession.FreeName("X", taken));
    }
}
