using System.Text;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;
using StartLauncher.Core.Settings;

namespace StartLauncher.Core.Tests;

public sealed class LibraryStoreTests : IDisposable
{
    private readonly StoreFixture _f = new();
    public void Dispose() => _f.Dispose();

    private static LibraryLoadResult.Loaded AssertLoaded(LibraryLoadResult r) => Assert.IsType<LibraryLoadResult.Loaded>(r);

    /// <summary>Simulates another device writing the file.</summary>
    private void ExternalWrite(Action<ShortcutLibrary> change, string? path = null)
    {
        path ??= _f.Paths.DefaultLibraryPath;
        var lib = _f.ReadDisk(path);
        change(lib);
        File.WriteAllBytes(path, LibrarySerializer.Serialize(lib));
    }

    // ------------------------------------------------------------ load

    [Fact]
    public void First_run_creates_empty_library_at_default_location()
    {
        var store = _f.NewStore();
        var r = AssertLoaded(store.Load());
        Assert.True(r.CreatedOnFirstRun);
        Assert.Empty(r.Library.Shortcuts);
        Assert.True(File.Exists(_f.Paths.DefaultLibraryPath));
        Assert.Equal(store.BaseHash, r.Hash);
        Assert.True(_f.Settings.Exists);

        // Second load is not a first run.
        Assert.False(AssertLoaded(_f.NewStore().Load()).CreatedOnFirstRun);
    }

    [Fact]
    public void Missing_library_with_existing_settings_is_NotFound_and_not_created()
    {
        _f.Settings.Save(new LocalSettings());
        var r = _f.NewStore().Load();
        Assert.IsType<LibraryLoadResult.NotFound>(r);
        Assert.False(File.Exists(_f.Paths.DefaultLibraryPath));
    }

    [Fact]
    public void Configured_location_missing_is_NotFound_even_without_creation()
    {
        var elsewhere = _f.Temp.Combine("dropbox", "startlauncher.json");
        _f.Settings.Save(new LocalSettings { LibraryPath = elsewhere });
        var store = _f.NewStore();
        var r = Assert.IsType<LibraryLoadResult.NotFound>(store.Load());
        Assert.Equal(elsewhere, r.LibraryPath);
        Assert.False(File.Exists(_f.Paths.DefaultLibraryPath));
        Assert.False(File.Exists(elsewhere));
    }

    [Fact]
    public void Invalid_json_is_Invalid_with_message()
    {
        _f.Settings.Save(new LocalSettings());
        File.WriteAllText(_f.Paths.DefaultLibraryPath, "{ broken");
        var r = Assert.IsType<LibraryLoadResult.Invalid>(_f.NewStore().Load());
        Assert.Contains("not valid JSON", r.Message);
    }

    [Fact]
    public void Locked_file_is_Unreadable_after_retries()
    {
        _f.Seed(Make.Url("A"));
        using var lockHandle = new FileStream(_f.Paths.DefaultLibraryPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.IsType<LibraryLoadResult.Unreadable>(_f.NewStore().Load());
    }

    [Fact]
    public void Newer_schema_loads_read_only_and_save_never_writes()
    {
        _f.Settings.Save(new LocalSettings());
        var json = $$"""
            { "schemaVersion": 99, "shortcuts": [
              { "id": "{{Guid.NewGuid()}}", "name": "Known", "type": "url", "enabled": true, "icon": null, "url": "https://x/" },
              { "id": "{{Guid.NewGuid()}}", "name": "Future", "type": "teleport", "enabled": true } ] }
            """;
        File.WriteAllText(_f.Paths.DefaultLibraryPath, json);
        var before = File.ReadAllBytes(_f.Paths.DefaultLibraryPath);

        var store = _f.NewStore();
        var r = AssertLoaded(store.Load());
        Assert.True(r.IsReadOnly);
        Assert.True(store.IsReadOnly);
        Assert.IsType<UrlShortcut>(r.Library.Shortcuts[0]);
        Assert.IsType<UnsupportedShortcut>(r.Library.Shortcuts[1]);

        var save = store.Save(new LibraryEdit.Create(Make.Url("New")));
        Assert.Equal(SaveStatus.ReadOnly, save.Status);
        Assert.Equal(before, File.ReadAllBytes(_f.Paths.DefaultLibraryPath));
        Assert.False(Directory.Exists(_f.Paths.BackupsDir) && Directory.EnumerateFiles(_f.Paths.BackupsDir).Any());
    }

    [Fact]
    public void Only_exact_file_name_is_the_library()
    {
        Assert.True(LibraryStore.IsLibraryFileName("startlauncher.json"));
        Assert.False(LibraryStore.IsLibraryFileName("startlauncher (conflicted copy 2026-11-16).json"));
        Assert.False(LibraryStore.IsLibraryFileName("startlauncher-LAPTOP.json"));
        Assert.False(LibraryStore.IsLibraryFileName("startlauncher.json.tmp"));
    }

    // ------------------------------------------------------------ save

    [Fact]
    public void Create_update_delete_round_trip()
    {
        _f.Seed();
        var store = _f.NewStore();
        store.Load();

        var a = Make.Url("A");
        Assert.True(store.Save(new LibraryEdit.Create(a)).Success);

        var edited = (UrlShortcut)a.Clone();
        edited.Url = "https://changed/";
        Assert.True(store.Save(new LibraryEdit.Update(edited)).Success);
        Assert.Equal("https://changed/", ((UrlShortcut)_f.ReadDisk().Find("A")).Url);

        Assert.True(store.Save(LibraryEdit.SetEnabled(edited, false)).Success);
        Assert.False(_f.ReadDisk().Find("A").Enabled);

        Assert.True(store.Save(new LibraryEdit.Delete(a.Id)).Success);
        Assert.Empty(_f.ReadDisk().Shortcuts);
    }

    [Fact]
    public void Saved_names_are_trimmed()
    {
        _f.Seed();
        var store = _f.NewStore();
        store.Load();
        Assert.True(store.Save(new LibraryEdit.Create(Make.Url("  Spaced  "))).Success);
        Assert.Equal("Spaced", _f.ReadDisk().Shortcuts[0].Name);
    }

    [Fact]
    public void Criterion10_duplicate_name_is_rejected_and_data_unchanged()
    {
        _f.Seed(Make.Url("Taskboard"));
        var store = _f.NewStore();
        store.Load();
        var before = File.ReadAllBytes(_f.Paths.DefaultLibraryPath);

        var r = store.Save(new LibraryEdit.Create(Make.Folder("TASKBOARD")));
        Assert.Equal(SaveStatus.ValidationFailed, r.Status);
        Assert.Contains(r.Errors, e => e.Contains("already exists"));
        Assert.Equal(before, File.ReadAllBytes(_f.Paths.DefaultLibraryPath));

        // Renaming another shortcut onto an existing name is rejected too.
        var other = Make.Url("Other");
        Assert.True(store.Save(new LibraryEdit.Create(other)).Success);
        var renamed = other.Clone();
        renamed.Name = "taskboard";
        Assert.Equal(SaveStatus.ValidationFailed, store.Save(new LibraryEdit.Update(renamed)).Status);
        Assert.Equal("Other", _f.ReadDisk().Find("Other").Name);
    }

    [Fact]
    public void Criterion18_external_change_to_X_and_local_save_of_Y_keeps_both()
    {
        var x = Make.Url("X", "https://x-old/");
        var y = Make.Url("Y", "https://y-old/");
        _f.Seed(x, y);
        var store = _f.NewStore();
        store.Load();

        ExternalWrite(lib => ((UrlShortcut)lib.Find("X")).Url = "https://x-external/");

        var localY = (UrlShortcut)y.Clone();
        localY.Url = "https://y-local/";
        var r = store.Save(new LibraryEdit.Update(localY));

        Assert.True(r.Success);
        Assert.True(r.Merged);
        Assert.Empty(r.Notices);
        var disk = _f.ReadDisk();
        Assert.Equal("https://x-external/", ((UrlShortcut)disk.Find("X")).Url);
        Assert.Equal("https://y-local/", ((UrlShortcut)disk.Find("Y")).Url);
        Assert.Equal(AtomicFileHash(), store.BaseHash);
    }

    private string AtomicFileHash() => AtomicFile.Hash(File.ReadAllBytes(_f.Paths.DefaultLibraryPath));

    [Fact]
    public void Concurrent_update_of_same_shortcut_local_wins_with_notice()
    {
        var x = Make.Url("X", "https://old/");
        _f.Seed(x);
        var store = _f.NewStore();
        store.Load();

        ExternalWrite(lib => ((UrlShortcut)lib.Find("X")).Url = "https://external/");
        var local = (UrlShortcut)x.Clone();
        local.Url = "https://local/";
        var r = store.Save(new LibraryEdit.Update(local));

        Assert.True(r.Success);
        Assert.Equal("'X' was also changed on another device; your version was kept.", Assert.Single(r.Notices));
        Assert.Equal("https://local/", ((UrlShortcut)_f.ReadDisk().Find("X")).Url);
    }

    [Fact]
    public void Merge_create_with_name_now_conflicting_is_rejected_without_write()
    {
        _f.Seed();
        var store = _f.NewStore();
        store.Load();
        ExternalWrite(lib => lib.Shortcuts.Add(Make.Url("Board")));
        var before = File.ReadAllBytes(_f.Paths.DefaultLibraryPath);

        var r = store.Save(new LibraryEdit.Create(Make.Folder("board")));
        Assert.Equal(SaveStatus.ValidationFailed, r.Status);
        Assert.True(r.Merged);
        Assert.Equal(before, File.ReadAllBytes(_f.Paths.DefaultLibraryPath));
    }

    [Fact]
    public void Merge_create_and_delete_apply_onto_disk_version()
    {
        var a = Make.Url("A");
        var b = Make.Url("B");
        _f.Seed(a, b);
        var store = _f.NewStore();
        store.Load();
        ExternalWrite(lib => lib.Shortcuts.Add(Make.Url("FromOtherDevice")));

        Assert.True(store.Save(new LibraryEdit.Create(Make.Url("Local"))).Success);
        Assert.True(store.Save(new LibraryEdit.Delete(a.Id)).Success);

        ExternalWrite(lib => lib.Shortcuts.RemoveAll(s => s.Name == "B"));
        Assert.True(store.Save(new LibraryEdit.Delete(b.Id)).Success); // already gone: fine

        var names = _f.ReadDisk().Shortcuts.Select(s => s.Name).Order().ToArray();
        Assert.Equal(["FromOtherDevice", "Local"], names);
    }

    [Fact]
    public void Update_of_shortcut_deleted_elsewhere_restores_it_with_notice()
    {
        var a = Make.Url("A");
        _f.Seed(a);
        var store = _f.NewStore();
        store.Load();
        ExternalWrite(lib => lib.Shortcuts.Clear());

        var r = store.Save(new LibraryEdit.Update(a));
        Assert.True(r.Success);
        Assert.Contains("deleted on another device", Assert.Single(r.Notices));
        Assert.Single(_f.ReadDisk().Shortcuts);
    }

    [Fact]
    public void Unknown_fields_and_types_survive_a_save()
    {
        _f.Settings.Save(new LocalSettings());
        var id = Guid.NewGuid();
        File.WriteAllText(_f.Paths.DefaultLibraryPath, $$"""
            { "schemaVersion": 1, "extra": true, "shortcuts": [
              { "id": "{{id}}", "name": "A", "type": "url", "enabled": true, "icon": null, "url": "https://x/", "future": 42 },
              { "id": "{{Guid.NewGuid()}}", "name": "W", "type": "workflow", "enabled": true, "steps": [] } ] }
            """);
        var store = _f.NewStore();
        store.Load();
        Assert.True(store.Save(new LibraryEdit.Create(Make.Url("B"))).Success);

        var text = File.ReadAllText(_f.Paths.DefaultLibraryPath);
        Assert.Contains("\"extra\": true", text);
        Assert.Contains("\"future\": 42", text);
        Assert.Contains("\"workflow\"", text);
    }

    [Fact]
    public void Save_when_file_missing_fails_without_creating_it()
    {
        _f.Seed();
        var store = _f.NewStore();
        store.Load();
        File.Delete(_f.Paths.DefaultLibraryPath);
        Assert.Equal(SaveStatus.LibraryUnavailable, store.Save(new LibraryEdit.Create(Make.Url("A"))).Status);
        Assert.False(File.Exists(_f.Paths.DefaultLibraryPath));
    }

    [Fact]
    public void Save_before_load_is_refused()
        => Assert.Equal(SaveStatus.NotLoaded, _f.NewStore().Save(new LibraryEdit.Create(Make.Url("A"))).Status);

    // ------------------------------------------------------------ atomicity

    [Fact]
    public void Failed_temp_write_leaves_original_intact()
    {
        _f.Seed(Make.Url("A"));
        var store = _f.NewStore();
        store.Load();
        var before = File.ReadAllBytes(_f.Paths.DefaultLibraryPath);
        Directory.CreateDirectory(_f.Paths.DefaultLibraryPath + ".tmp"); // the temp file cannot be created

        var r = store.Save(new LibraryEdit.Create(Make.Url("B")));
        Assert.Equal(SaveStatus.WriteFailed, r.Status);
        Assert.Equal(before, File.ReadAllBytes(_f.Paths.DefaultLibraryPath));
        Assert.Equal(AtomicFile.Hash(before), store.BaseHash);
    }

    [Fact]
    public void Failed_replace_leaves_original_intact_and_removes_temp()
    {
        _f.Seed(Make.Url("A"));
        var store = _f.NewStore();
        store.Load();
        var before = File.ReadAllBytes(_f.Paths.DefaultLibraryPath);

        // Another process holds the file open for reading without delete sharing: reading works, replacing fails.
        using (new FileStream(_f.Paths.DefaultLibraryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var r = store.Save(new LibraryEdit.Create(Make.Url("B")));
            Assert.Equal(SaveStatus.WriteFailed, r.Status);
        }
        Assert.Equal(before, File.ReadAllBytes(_f.Paths.DefaultLibraryPath));
        Assert.False(File.Exists(_f.Paths.DefaultLibraryPath + ".tmp"));

        Assert.True(store.Save(new LibraryEdit.Create(Make.Url("B"))).Success); // works again afterwards
    }

    // ------------------------------------------------------------ backups

    [Fact]
    public void Each_save_backs_up_previous_file_and_keeps_newest_20()
    {
        _f.Seed();
        var store = _f.NewStore();
        store.Load();
        var firstBytes = File.ReadAllBytes(_f.Paths.DefaultLibraryPath);

        for (var i = 0; i < 25; i++)
        {
            _f.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.True(store.Save(new LibraryEdit.Create(Make.Url($"S{i}"))).Success);
        }

        var backups = store.ListBackups();
        Assert.Equal(20, backups.Count);
        Assert.Equal("startlauncher-20261116-100025-000.json", backups[0].FileName);
        Assert.Equal("startlauncher-20261116-100006-000.json", backups[^1].FileName);
        Assert.Equal(new DateTime(2026, 11, 16, 10, 0, 25), backups[0].Timestamp);

        // newest backup = the file as it was before the last save (24 shortcuts)
        Assert.Equal(24, LibrarySerializer.Deserialize(File.ReadAllBytes(backups[0].FullPath)).Shortcuts.Count);
        Assert.DoesNotContain(backups, b => File.ReadAllBytes(b.FullPath).SequenceEqual(firstBytes));
    }

    [Fact]
    public void Backups_in_same_millisecond_get_distinct_names()
    {
        _f.Seed();
        var store = _f.NewStore();
        store.Load();
        store.Save(new LibraryEdit.Create(Make.Url("A")));
        store.Save(new LibraryEdit.Create(Make.Url("B")));
        Assert.Equal(2, store.ListBackups().Select(b => b.FileName).Distinct().Count());
    }

    [Fact]
    public void Restore_from_backup()
    {
        _f.Seed();
        var store = _f.NewStore();
        store.Load();
        store.Save(new LibraryEdit.Create(Make.Url("A")));
        _f.Clock.Advance(TimeSpan.FromSeconds(1));
        store.Save(new LibraryEdit.Create(Make.Url("B")));
        File.WriteAllText(_f.Paths.DefaultLibraryPath, "garbage");
        Assert.IsType<LibraryLoadResult.Invalid>(store.Load());

        var newest = store.ListBackups()[0]; // state with only A
        var r = AssertLoaded(store.RestoreFromBackup(newest.FullPath));
        Assert.Equal("A", Assert.Single(r.Library.Shortcuts).Name);
        Assert.True(store.Save(new LibraryEdit.Create(Make.Url("C"))).Success);
    }

    [Fact]
    public void Restore_rejects_invalid_backup()
    {
        _f.Seed(Make.Url("A"));
        var store = _f.NewStore();
        store.Load();
        var bad = _f.Temp.Combine("bad.json");
        File.WriteAllText(bad, "nope");
        Assert.IsType<LibraryLoadResult.Invalid>(store.RestoreFromBackup(bad));
        Assert.Equal("A", _f.ReadDisk().Shortcuts[0].Name);
    }

    // ------------------------------------------------------------ watcher support

    [Fact]
    public void Own_save_is_recognized_and_external_change_reloads()
    {
        _f.Seed();
        var store = _f.NewStore();
        store.Load();
        store.Save(new LibraryEdit.Create(Make.Url("A")));
        Assert.True(store.IsOwnHash(File.ReadAllBytes(_f.Paths.DefaultLibraryPath)));
        Assert.Null(store.ReloadIfChanged());

        ExternalWrite(lib => lib.Shortcuts.Add(Make.Url("B")));
        Assert.False(store.IsOwnHash(File.ReadAllBytes(_f.Paths.DefaultLibraryPath)));
        var r = AssertLoaded(store.ReloadIfChanged()!);
        Assert.Equal(2, r.Library.Shortcuts.Count);

        File.WriteAllText(_f.Paths.DefaultLibraryPath, "broken");
        Assert.IsType<LibraryLoadResult.Invalid>(store.ReloadIfChanged());
        Assert.Equal(2, store.GetSnapshot()!.Shortcuts.Count); // previous state kept
    }

    // ------------------------------------------------------------ location

    [Fact]
    public void Change_location_to_empty_folder_moves_the_library()
    {
        _f.Seed(Make.Url("A"));
        var store = _f.NewStore();
        store.Load();
        var target = _f.Temp.Combine("Dropbox", "STARTLAUNCHER");

        Assert.False(LibraryStore.FolderHasLibrary(target));
        var r = store.ChangeLocation(target);
        Assert.True(r.Success, r.Error);
        var loaded = AssertLoaded(r.Load!);
        Assert.Equal("A", loaded.Library.Shortcuts[0].Name);

        var newFile = Path.Combine(target, "startlauncher.json");
        Assert.True(File.Exists(newFile));
        Assert.False(File.Exists(_f.Paths.DefaultLibraryPath));
        Assert.Equal(newFile, _f.Settings.Load().LibraryPath);
        Assert.Equal(newFile, store.LibraryPath);

        // A new store (next app start) uses the new location; saves go there.
        var store2 = _f.NewStore();
        AssertLoaded(store2.Load());
        Assert.True(store2.Save(new LibraryEdit.Create(Make.Url("B"))).Success);
        Assert.Equal(2, _f.ReadDisk(newFile).Shortcuts.Count);

        // Moving back to the default folder stores null in settings.
        Assert.True(store2.ChangeLocation(_f.Paths.LocalDataDir).Success);
        Assert.Null(_f.Settings.Load().LibraryPath);
    }

    [Fact]
    public void Change_location_use_existing_backs_up_current_and_switches()
    {
        _f.Seed(Make.Url("Local"));
        var store = _f.NewStore();
        store.Load();
        var target = _f.Temp.Combine("Dropbox");
        Directory.CreateDirectory(target);
        File.WriteAllBytes(Path.Combine(target, "startlauncher.json"),
            LibrarySerializer.Serialize(new ShortcutLibrary { Shortcuts = [Make.Url("Shared")] }));

        Assert.True(LibraryStore.FolderHasLibrary(target));
        var r = store.ChangeLocation(target, ExistingLibraryChoice.UseExisting);
        Assert.True(r.Success);
        Assert.Null(r.LibraryToMerge);
        Assert.Equal("Shared", AssertLoaded(r.Load!).Library.Shortcuts[0].Name);
        var backup = Assert.Single(store.ListBackups());
        Assert.Equal("Local", LibrarySerializer.Deserialize(File.ReadAllBytes(backup.FullPath)).Shortcuts[0].Name);
    }

    [Fact]
    public void Change_location_merge_returns_previous_library_for_import()
    {
        _f.Seed(Make.Url("Local"), Make.Url("Both"));
        var store = _f.NewStore();
        store.Load();
        var target = _f.Temp.Combine("Dropbox");
        Directory.CreateDirectory(target);
        File.WriteAllBytes(Path.Combine(target, "startlauncher.json"),
            LibrarySerializer.Serialize(new ShortcutLibrary { Shortcuts = [Make.Url("Shared"), Make.Url("Both")] }));

        var r = store.ChangeLocation(target, ExistingLibraryChoice.Merge);
        Assert.True(r.Success);
        Assert.NotNull(r.LibraryToMerge);

        var session = ImportSession.FromLibrary(r.LibraryToMerge!, store.GetSnapshot()!);
        var outcome = session.Resolve(ConflictResolution.Skip);
        Assert.True(store.Save(outcome.Edit).Success);
        var names = _f.ReadDisk(Path.Combine(target, "startlauncher.json")).Shortcuts.Select(s => s.Name).Order();
        Assert.Equal(["Both", "Local", "Shared"], names);
    }

    [Fact]
    public void Create_empty_library_explicitly()
    {
        var elsewhere = _f.Temp.Combine("gone");
        _f.Settings.Save(new LocalSettings { LibraryPath = Path.Combine(elsewhere, "startlauncher.json") });
        var store = _f.NewStore();
        Assert.IsType<LibraryLoadResult.NotFound>(store.Load());

        var r = AssertLoaded(store.CreateEmptyLibraryAt(elsewhere));
        Assert.Empty(r.Library.Shortcuts);
        Assert.True(File.Exists(Path.Combine(elsewhere, "startlauncher.json")));
    }
}
