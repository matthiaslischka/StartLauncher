using StartLauncher.App.Infrastructure;
using StartLauncher.App.ViewModels;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;

namespace StartLauncher.App.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly AppFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public async Task Startup_loads_list_in_library_order_and_regenerates()
    {
        _f.Seed(Make.Url("zeta"), Make.Url("Alpha"), Make.Folder("Missing", @"C:\does\not\exist-sl"));

        var vm = await _f.StartAsync();

        Assert.Equal(MainViewState.Ready, vm.State);
        // Manual order (§6.7): the library's order, not sorted by name.
        Assert.Equal(new[] { "zeta", "Alpha", "Missing" }, vm.Items.Select(i => i.Name));
        Assert.True(File.Exists(_f.LinkPath("Alpha")));
        Assert.True(File.Exists(_f.LinkPath("zeta")));
        Assert.Contains("⚠ path not found", vm.Items.Single(i => i.Name == "Missing").Markers);
        Assert.Equal(_f.Paths.DefaultLibraryPath, _f.Watcher.Watched);
    }

    [Fact]
    public async Task First_run_creates_empty_library_silently()
    {
        var vm = await _f.StartAsync(); // no settings.json, no library

        Assert.Equal(MainViewState.Ready, vm.State);
        Assert.True(File.Exists(_f.Paths.DefaultLibraryPath));
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public async Task Missing_library_shows_blocking_state_and_touches_nothing()
    {
        _f.Settings.Save(new Core.Settings.LocalSettings { LibraryPath = Path.Combine(_f.Root, "gone", "startlauncher.json") });
        Directory.CreateDirectory(_f.Paths.StartMenuOwnedDir);
        var foreign = Path.Combine(_f.Paths.StartMenuOwnedDir, "Existing.lnk");
        File.WriteAllText(foreign, "x");

        var vm = await _f.StartAsync();

        Assert.Equal(MainViewState.Unavailable, vm.State);
        Assert.Equal("Library not found", vm.UnavailableTitle);
        Assert.True(File.Exists(foreign)); // §7.2: owned folders untouched
        Assert.False(vm.NewCommand.CanExecute(null));
    }

    [Fact]
    public async Task Invalid_library_shows_blocking_state_and_touches_nothing()
    {
        _f.Settings.Save(new Core.Settings.LocalSettings());
        File.WriteAllText(_f.Paths.DefaultLibraryPath, "{ not json");
        Directory.CreateDirectory(_f.Paths.StartMenuOwnedDir);
        var foreign = Path.Combine(_f.Paths.StartMenuOwnedDir, "Existing.lnk");
        File.WriteAllText(foreign, "x");

        var vm = await _f.StartAsync();

        Assert.Equal(MainViewState.Unavailable, vm.State);
        Assert.Equal("Library invalid", vm.UnavailableTitle);
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public async Task Create_empty_library_recovers_from_invalid_state()
    {
        _f.Settings.Save(new Core.Settings.LocalSettings());
        File.WriteAllText(_f.Paths.DefaultLibraryPath, "{ not json");
        var vm = await _f.StartAsync();

        await vm.CreateEmptyLibraryCommand.ExecuteAsync(null);
        await vm.WhenRegenerated();

        Assert.Equal(MainViewState.Ready, vm.State);
        Assert.Empty(_f.ReadDisk().Shortcuts);
        Assert.NotEmpty(Directory.GetFiles(_f.Paths.BackupsDir)); // the invalid file was backed up
    }

    [Fact]
    public async Task Newer_schema_is_read_only_but_still_regenerated()
    {
        _f.SeedNewerSchema(99, "Taskboard");
        var before = File.ReadAllBytes(_f.Paths.DefaultLibraryPath);

        var vm = await _f.StartAsync();

        Assert.True(vm.IsReadOnly);
        Assert.False(vm.CanEdit);
        Assert.False(vm.NewCommand.CanExecute(null));
        vm.SelectedItem = vm.Items.Single();
        Assert.False(vm.EditCommand.CanExecute(null));
        Assert.False(vm.DeleteCommand.CanExecute(null));
        Assert.True(vm.TestCommand.CanExecute(null)); // Test is still allowed
        Assert.True(File.Exists(_f.LinkPath("Taskboard")));
        Assert.Equal(before, File.ReadAllBytes(_f.Paths.DefaultLibraryPath));
    }

    [Fact]
    public async Task Toggle_enabled_saves_and_removes_the_link()
    {
        _f.Seed(Make.Url("Taskboard"));
        var vm = await _f.StartAsync();
        Assert.True(File.Exists(_f.LinkPath("Taskboard")));

        await vm.ToggleEnabledCommand.ExecuteAsync(vm.Items.Single());
        await vm.WhenRegenerated();

        Assert.False(_f.ReadDisk().Shortcuts.Single().Enabled);
        Assert.False(File.Exists(_f.LinkPath("Taskboard")));
        Assert.Contains("disabled", vm.Items.Single().Markers);
    }

    [Fact]
    public async Task Delete_asks_and_removes()
    {
        _f.Seed(Make.Url("A"), Make.Url("B"));
        var vm = await _f.StartAsync();
        vm.SelectedItem = vm.Items.First(i => i.Name == "A");

        _f.Ui.ConfirmAnswer = false;
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(2, _f.ReadDisk().Shortcuts.Count);

        _f.Ui.ConfirmAnswer = true;
        await vm.DeleteCommand.ExecuteAsync(null);
        await vm.WhenRegenerated();
        Assert.Equal(new[] { "B" }, _f.ReadDisk().Shortcuts.Select(s => s.Name));
        Assert.False(File.Exists(_f.LinkPath("A")));
        Assert.True(File.Exists(_f.LinkPath("B")));
    }

    [Fact]
    public async Task Duplicate_creates_copy_name()
    {
        _f.Seed(Make.Url("Taskboard"));
        var vm = await _f.StartAsync();
        vm.SelectedItem = vm.Items.Single();

        await vm.DuplicateCommand.ExecuteAsync(null);
        await vm.WhenRegenerated();

        Assert.Contains(_f.ReadDisk().Shortcuts, s => s.Name == "Taskboard (copy)");
        Assert.True(File.Exists(_f.LinkPath("Taskboard (copy)")));
        Assert.Equal("Taskboard (copy)", vm.SelectedItem?.Name);
    }

    [Fact]
    public async Task Save_merges_external_change_and_shows_notice()
    {
        var x = Make.Url("X");
        var y = Make.Url("Y");
        _f.Seed(x, y);
        var vm = await _f.StartAsync();

        // Another device changes X and Y on disk.
        var disk = _f.ReadDisk();
        ((UrlShortcut)disk.Shortcuts.Single(s => s.Id == x.Id)).Url = "https://other.example/";
        ((UrlShortcut)disk.Shortcuts.Single(s => s.Id == y.Id)).Url = "https://other.example/y";
        File.WriteAllBytes(_f.Paths.DefaultLibraryPath, LibrarySerializer.Serialize(disk));

        var edited = (UrlShortcut)vm.Library!.Shortcuts.Single(s => s.Id == y.Id).Clone();
        edited.Url = "https://local.example/";
        var result = await vm.SaveAsync(new LibraryEdit.Update(edited), "Saved 'Y'.");
        await vm.WhenRegenerated();

        Assert.True(result.Success);
        var after = _f.ReadDisk();
        Assert.Equal("https://other.example/", ((UrlShortcut)after.Shortcuts.Single(s => s.Id == x.Id)).Url);
        Assert.Equal("https://local.example/", ((UrlShortcut)after.Shortcuts.Single(s => s.Id == y.Id)).Url);
        Assert.Contains("'Y' was also changed on another device; your version was kept.", vm.StatusText);
    }

    [Fact]
    public async Task External_change_reloads_and_regenerates()
    {
        _f.Seed(Make.Url("A"));
        var vm = await _f.StartAsync();

        var disk = _f.ReadDisk();
        disk.Shortcuts.Add(Make.Url("B"));
        File.WriteAllBytes(_f.Paths.DefaultLibraryPath, LibrarySerializer.Serialize(disk));
        await vm.OnLibraryFileChangedAsync();
        await vm.WhenRegenerated();

        Assert.Equal(new[] { "A", "B" }, vm.Items.Select(i => i.Name));
        Assert.True(File.Exists(_f.LinkPath("B")));
        Assert.Null(vm.ExternalError);
    }

    [Fact]
    public async Task External_invalid_change_shows_banner_and_does_not_regenerate()
    {
        _f.Seed(Make.Url("A"));
        var vm = await _f.StartAsync();

        File.WriteAllText(_f.Paths.DefaultLibraryPath, "{ broken");
        await vm.OnLibraryFileChangedAsync();
        await vm.WhenRegenerated();

        Assert.NotNull(vm.ExternalError);
        Assert.Equal(MainViewState.Ready, vm.State);
        Assert.Equal(new[] { "A" }, vm.Items.Select(i => i.Name));
        Assert.True(File.Exists(_f.LinkPath("A")));
    }

    [Fact]
    public async Task Own_save_is_not_treated_as_external_change()
    {
        _f.Seed(Make.Url("A"));
        var vm = await _f.StartAsync();
        await vm.ToggleEnabledCommand.ExecuteAsync(vm.Items.Single());
        await vm.WhenRegenerated();
        vm.DismissStatusCommand.Execute(null);

        await vm.OnLibraryFileChangedAsync();

        Assert.False(vm.HasStatus); // no "changed on disk" reload
    }

    [Fact]
    public async Task Import_resolves_conflicts_through_the_dialog()
    {
        _f.Seed(Make.Url("Taskboard", "https://old/"), Make.Url("Keep"));
        var vm = await _f.StartAsync();

        var import = new ShortcutLibrary { Shortcuts = [Make.Url("Taskboard", "https://new/"), Make.Url("keep"), Make.Url("Fresh")] };
        var file = Path.Combine(_f.Root, "import.json");
        File.WriteAllBytes(file, LibrarySerializer.Serialize(import));
        _f.Ui.OpenFile = file;
        _f.Ui.Conflict = c => c.Existing.Name == "Taskboard"
            ? new ConflictDecision(ConflictResolution.Replace)
            : new ConflictDecision(ConflictResolution.Rename);

        await vm.ImportCommand.ExecuteAsync(null);
        await vm.WhenRegenerated();

        var names = _f.ReadDisk().Shortcuts.Select(s => s.Name).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "Fresh", "Keep", "keep (2)", "Taskboard" }, names);
        Assert.Equal("https://new/", ((UrlShortcut)_f.ReadDisk().Shortcuts.Single(s => s.Name == "Taskboard")).Url);
        Assert.True(File.Exists(_f.LinkPath("Fresh")));
        Assert.Contains(_f.Ui.Messages, m => m.Message.Contains("1 added, 1 renamed, 1 replaced"));
    }

    [Fact]
    public async Task Multi_selection_disables_single_item_actions()
    {
        _f.Seed(Make.Url("A"), Make.Url("B"));
        var vm = await _f.StartAsync();
        vm.SelectedItem = vm.Items.First();
        Assert.True(vm.EditCommand.CanExecute(null));

        vm.SetSelection(vm.Items);

        Assert.False(vm.EditCommand.CanExecute(null));
        Assert.False(vm.DuplicateCommand.CanExecute(null));
        Assert.False(vm.TestCommand.CanExecute(null));
        Assert.True(vm.DeleteCommand.CanExecute(null));
        Assert.True(vm.ToggleEnabledCommand.CanExecute(null));
    }

    [Fact]
    public async Task Bulk_delete_removes_all_selected_in_one_save()
    {
        _f.Seed(Make.Url("A"), Make.Url("B"), Make.Url("C"));
        var vm = await _f.StartAsync();
        vm.SelectedItem = vm.Items.First(i => i.Name == "A");
        vm.SetSelection(vm.Items.Where(i => i.Name != "B"));
        _f.Ui.ConfirmAnswer = true;

        await vm.DeleteCommand.ExecuteAsync(null);
        await vm.WhenRegenerated();

        Assert.Equal(new[] { "B" }, _f.ReadDisk().Shortcuts.Select(s => s.Name));
        Assert.False(File.Exists(_f.LinkPath("A")));
        Assert.False(File.Exists(_f.LinkPath("C")));
        Assert.True(File.Exists(_f.LinkPath("B")));
        Assert.Single(Directory.GetFiles(_f.Paths.BackupsDir));
        Assert.Contains("Deleted 2 shortcuts", vm.StatusText);
    }

    [Fact]
    public async Task Bulk_toggle_disables_all_then_mixed_enables_all()
    {
        _f.Seed(Make.Url("A"), Make.Url("B"));
        var vm = await _f.StartAsync();
        vm.SelectedItem = vm.Items.First();
        vm.SetSelection(vm.Items);
        Assert.Equal("Disa_ble", vm.ToggleText);

        await vm.ToggleEnabledCommand.ExecuteAsync(null);
        await vm.WhenRegenerated();
        Assert.All(_f.ReadDisk().Shortcuts, s => Assert.False(s.Enabled));
        Assert.Equal(2, vm.Selection.Count); // selection survives the rebuild

        // Mixed selection: re-enable A via its row toggle, then the bulk action enables the rest.
        await vm.ToggleEnabledCommand.ExecuteAsync(vm.Items.First(i => i.Name == "A"));
        vm.SetSelection(vm.Items);
        Assert.Equal("Ena_ble", vm.ToggleText);
        await vm.ToggleEnabledCommand.ExecuteAsync(null);
        await vm.WhenRegenerated();

        Assert.All(_f.ReadDisk().Shortcuts, s => Assert.True(s.Enabled));
        Assert.True(File.Exists(_f.LinkPath("A")));
        Assert.True(File.Exists(_f.LinkPath("B")));
    }

    [Fact]
    public async Task Row_toggle_with_multi_selection_changes_only_that_row()
    {
        _f.Seed(Make.Url("A"), Make.Url("B"));
        var vm = await _f.StartAsync();
        vm.SetSelection(vm.Items);

        await vm.ToggleEnabledCommand.ExecuteAsync(vm.Items.First(i => i.Name == "B"));

        var disk = _f.ReadDisk().Shortcuts;
        Assert.True(disk.Single(s => s.Name == "A").Enabled);
        Assert.False(disk.Single(s => s.Name == "B").Enabled);
    }

    [Fact]
    public async Task New_from_template_opens_prefilled_editor_with_a_free_name()
    {
        _f.Seed(Make.Url("update my-repo"));
        var vm = await _f.StartAsync();
        _f.Ui.TemplateToPick = Core.Templates.ScriptTemplates.All.Single(t => t.Id == "git-update-open-vscode");
        EditorViewModel? shown = null;
        _f.Ui.Editor = e => { shown = e; return false; };

        vm.NewFromTemplateCommand.Execute(null);

        Assert.NotNull(shown);
        Assert.True(shown!.IsNew);
        Assert.Equal("update my-repo (2)", shown.Name);
        Assert.Equal(ShortcutType.Script, shown.SelectedType);
        Assert.Contains("git pull --ff-only", shown.Content);
    }

    [Fact]
    public async Task Export_selected_only()
    {
        _f.Seed(Make.Url("A"), Make.Url("B"));
        var vm = await _f.StartAsync();
        vm.SetSelection(vm.Items.Where(i => i.Name == "B"));
        var file = Path.Combine(_f.Root, "export.json");
        _f.Ui.SaveFile = file;
        _f.Ui.ChooseAnswer = _ => 1; // "Selected shortcuts"

        await vm.ExportCommand.ExecuteAsync(null);

        var exported = LibrarySerializer.Deserialize(File.ReadAllBytes(file));
        Assert.Equal(new[] { "B" }, exported.Shortcuts.Select(s => s.Name));
    }

    [Fact]
    public async Task Change_location_moves_library_and_rewatches()
    {
        _f.Seed(Make.Url("A"));
        var vm = await _f.StartAsync();
        var target = Path.Combine(_f.Root, "synced");
        Directory.CreateDirectory(target);

        await vm.ChangeLocationAsync(target);

        var newPath = Path.Combine(target, "startlauncher.json");
        Assert.True(File.Exists(newPath));
        Assert.False(File.Exists(_f.Paths.DefaultLibraryPath));
        Assert.Equal(newPath, vm.LibraryPath);
        Assert.Equal(newPath, _f.Watcher.Watched);
        Assert.Equal(new[] { "A" }, vm.Items.Select(i => i.Name));
    }

    [Fact]
    public async Task Change_location_merge_runs_import()
    {
        _f.Seed(Make.Url("Local"));
        var vm = await _f.StartAsync();
        var target = Path.Combine(_f.Root, "synced");
        Directory.CreateDirectory(target);
        File.WriteAllBytes(Path.Combine(target, "startlauncher.json"),
            LibrarySerializer.Serialize(new ShortcutLibrary { Shortcuts = [Make.Url("Remote")] }));
        _f.Ui.ChooseAnswer = _ => 1; // Merge

        await vm.ChangeLocationAsync(target);
        await vm.WhenRegenerated();

        var lib = LibrarySerializer.Deserialize(File.ReadAllBytes(Path.Combine(target, "startlauncher.json")));
        Assert.Equal(new[] { "Local", "Remote" }, lib.Shortcuts.Select(s => s.Name).OrderBy(n => n));
        Assert.True(File.Exists(_f.LinkPath("Local")));
        Assert.True(File.Exists(_f.LinkPath("Remote")));
    }

    [Fact]
    public async Task Search_filters_by_name_and_target()
    {
        _f.Seed(Make.Url("Board", "https://example.com/kanban"), Make.Url("Mail", "mailto:x@example.com"));
        var vm = await _f.StartAsync();

        vm.SearchText = "kanban";
        Assert.Equal(new[] { "Board" }, vm.Items.Select(i => i.Name));
        vm.SearchText = "MAIL";
        Assert.Equal(new[] { "Mail" }, vm.Items.Select(i => i.Name));
        vm.SearchText = "nothing";
        Assert.True(vm.NoMatches);
    }

    [Fact]
    public async Task Test_run_of_script_reports_exit_code()
    {
        _f.Seed(Make.Script("ok", "exit /b 0"), Make.Script("bad", "exit /b 3"));
        var vm = await _f.StartAsync();

        vm.SelectedItem = vm.Items.Single(i => i.Name == "bad");
        await vm.TestCommand.ExecuteAsync(null);
        Assert.Equal("Test 'bad': Failed (exit code 3)", vm.StatusText);

        vm.SelectedItem = vm.Items.Single(i => i.Name == "ok");
        await vm.TestCommand.ExecuteAsync(null);
        Assert.Equal("Test 'ok': Finished (exit code 0)", vm.StatusText);
    }
}

public sealed class HeadlessRegenerationTests : IDisposable
{
    private readonly AppFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public void Regenerates_and_returns_zero()
    {
        _f.Seed(Make.Url("Taskboard"), Make.Script("pull"));
        Assert.Equal(0, HeadlessRegeneration.Run(_f.Paths));
        Assert.True(File.Exists(_f.LinkPath("Taskboard")));
        Assert.True(File.Exists(_f.LinkPath("pull")));
    }

    [Fact]
    public void Unreachable_library_returns_one_and_touches_nothing()
    {
        _f.Settings.Save(new Core.Settings.LocalSettings { LibraryPath = Path.Combine(_f.Root, "gone", "startlauncher.json") });
        Directory.CreateDirectory(_f.Paths.StartMenuOwnedDir);
        var foreign = Path.Combine(_f.Paths.StartMenuOwnedDir, "x.lnk");
        File.WriteAllText(foreign, "x");

        Assert.Equal(1, HeadlessRegeneration.Run(_f.Paths));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public void Newer_schema_still_generates_and_never_writes_library()
    {
        _f.SeedNewerSchema(7, "Taskboard");
        var before = File.ReadAllBytes(_f.Paths.DefaultLibraryPath);

        Assert.Equal(0, HeadlessRegeneration.Run(_f.Paths));
        Assert.True(File.Exists(_f.LinkPath("Taskboard")));
        Assert.Equal(before, File.ReadAllBytes(_f.Paths.DefaultLibraryPath));
    }
}
