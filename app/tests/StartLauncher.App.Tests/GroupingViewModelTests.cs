using StartLauncher.App.ViewModels;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;

namespace StartLauncher.App.Tests;

/// <summary>Groups and manual order in the main window (§6.7, §10.1).</summary>
public sealed class GroupingViewModelTests : IDisposable
{
    private readonly AppFixture _f = new();
    public void Dispose() => _f.Dispose();

    private static string Show(MainViewModel vm)
        => string.Join(" ", vm.Rows.Select(r => r switch
        {
            GroupRowViewModel g => $"[{g.Name}{(g.IsCollapsed ? "+" : "")}]",
            ShortcutItemViewModel s => s.IsGrouped ? "-" + s.Name : s.Name,
            _ => "?",
        }));

    private async Task<(MainViewModel Vm, GroupNode Group)> StartWithGroupAsync()
    {
        Shortcut a = Make.Url("taskboard"), b = Make.Url("mail"), c = Make.Url("wiki");
        var g = new GroupNode { Id = Guid.NewGuid(), Name = "oebb", ShortcutIds = [a.Id, b.Id] };
        _f.SeedLibrary(new ShortcutLibrary { Shortcuts = [a, b, c], Layout = [g, new ShortcutNode(c.Id)] });
        var vm = await _f.StartAsync();
        return (vm, g);
    }

    [Fact]
    public async Task Group_and_sort_buttons_are_re_enabled_after_loading()
    {
        _f.Seed(Make.Url("a"));
        var vm = _f.CreateMain();
        Assert.False(vm.NewGroupCommand.CanExecute(null)); // still loading
        var raised = new HashSet<string>();
        vm.NewGroupCommand.CanExecuteChanged += (_, _) => raised.Add("NewGroup");
        vm.SortAllCommand.CanExecuteChanged += (_, _) => raised.Add("SortAll");
        await vm.InitializeAsync();
        Assert.Contains("NewGroup", raised);
        Assert.Contains("SortAll", raised);
        Assert.True(vm.NewGroupCommand.CanExecute(null));
    }

    [Fact]
    public async Task Rows_show_group_headers_with_their_shortcuts_and_start_menu_names()
    {
        var (vm, _) = await StartWithGroupAsync();
        Assert.Equal("[oebb] -taskboard -mail wiki", Show(vm));
        Assert.Equal("2", vm.GroupRows.Single().CountText);
        Assert.Equal("taskboard oebb", vm.Items.First().StartMenuName);
        Assert.True(File.Exists(_f.LinkPath("taskboard oebb")));
        Assert.True(File.Exists(_f.LinkPath("wiki")));
        Assert.False(File.Exists(_f.LinkPath("taskboard")));
    }

    [Fact]
    public async Task Rows_know_their_place_in_the_group_box()
    {
        var (vm, g) = await StartWithGroupAsync();
        Assert.Equal([BoxPosition.Header, BoxPosition.Middle, BoxPosition.Last, BoxPosition.None], vm.Rows.Select(r => r.Box));

        vm.SetGroupCollapsed(g.Id, true);
        Assert.Equal([BoxPosition.Closed, BoxPosition.None], vm.Rows.Select(r => r.Box));

        vm.SetGroupCollapsed(g.Id, false);
        vm.SearchText = "mail"; // only one member visible: it closes the box
        Assert.Equal([BoxPosition.Header, BoxPosition.Last], vm.Rows.Select(r => r.Box));

        vm.SearchText = "";
        _f.Ui.TextAnswer = "empty";
        await vm.NewGroupCommand.ExecuteAsync(null);
        var empty = vm.GroupRows.Single(r => r.Name == "empty");
        Assert.Equal(BoxPosition.Closed, empty.Box);
        Assert.True(empty.ShowDropHere);
    }

    [Fact]
    public async Task New_group_is_created_at_the_end()
    {
        var (vm, _) = await StartWithGroupAsync();
        _f.Ui.TextAnswer = "acme";
        await vm.NewGroupCommand.ExecuteAsync(null);
        Assert.Equal("[oebb] -taskboard -mail wiki [acme]", Show(vm));
        Assert.Equal("acme", vm.SelectedGroup?.Name);
    }

    [Fact]
    public async Task New_group_with_an_existing_name_is_refused_in_the_dialog()
    {
        var (vm, _) = await StartWithGroupAsync();
        _f.Ui.TextAnswer = "OEBB";
        await vm.NewGroupCommand.ExecuteAsync(null);
        Assert.Contains("already exists", _f.Ui.LastTextError);
        Assert.Single(vm.GroupRows);
    }

    [Fact]
    public async Task Dropping_a_shortcut_on_a_group_moves_it_in_and_renames_its_start_menu_entry()
    {
        var (vm, g) = await StartWithGroupAsync();
        var wiki = vm.Items.Single(i => i.Name == "wiki");
        Assert.True(await vm.MoveAsync(wiki, new LayoutTarget.IntoGroup(g.Id)));
        await vm.WhenRegenerated();
        Assert.Equal("[oebb] -taskboard -mail -wiki", Show(vm));
        Assert.True(File.Exists(_f.LinkPath("wiki oebb")));
        Assert.False(File.Exists(_f.LinkPath("wiki")));
        Assert.Contains("wiki oebb", vm.StatusText);
    }

    [Fact]
    public async Task A_drop_that_would_clash_is_refused_with_the_reason()
    {
        Shortcut a = Make.Url("taskboard"), clash = Make.Url("taskboard oebb");
        var g = new GroupNode { Id = Guid.NewGuid(), Name = "oebb" };
        _f.SeedLibrary(new ShortcutLibrary { Shortcuts = [a, clash], Layout = [g, new ShortcutNode(a.Id), new ShortcutNode(clash.Id)] });
        var vm = await _f.StartAsync();
        Assert.False(await vm.MoveAsync(vm.Items.First(i => i.Name == "taskboard"), new LayoutTarget.IntoGroup(g.Id)));
        Assert.Equal(StatusKind.Error, vm.StatusKind);
        Assert.Contains("taskboard oebb", vm.StatusText);
        Assert.Equal("[oebb] taskboard taskboard oebb", Show(vm));
    }

    [Fact]
    public async Task Alt_arrows_move_items_and_cross_group_edges()
    {
        var (vm, _) = await StartWithGroupAsync();
        vm.SelectedItem = vm.Items.Single(i => i.Name == "wiki");
        await vm.MoveUpCommand.ExecuteAsync(null);
        Assert.Equal("[oebb] -taskboard -mail -wiki", Show(vm));
        Assert.Equal("wiki", vm.SelectedItem?.Name);
        vm.SelectedItem = vm.Items.Single(i => i.Name == "taskboard");
        await vm.MoveUpCommand.ExecuteAsync(null);
        Assert.Equal("taskboard [oebb] -mail -wiki", Show(vm));
    }

    [Fact]
    public async Task Collapsing_hides_members_and_is_remembered_per_machine()
    {
        var (vm, g) = await StartWithGroupAsync();
        vm.ToggleGroupCommand.Execute(vm.GroupRows.Single());
        Assert.Equal("[oebb+] wiki", Show(vm));
        Assert.Contains(g.Id, _f.Settings.Load().CollapsedGroups);

        var again = await _f.StartAsync();
        Assert.Equal("[oebb+] wiki", Show(again));
    }

    [Fact]
    public async Task Search_shows_matching_shortcuts_with_their_group_and_disables_reordering()
    {
        var (vm, _) = await StartWithGroupAsync();
        vm.ToggleGroupCommand.Execute(vm.GroupRows.Single()); // collapsed groups still show matches
        vm.SearchText = "mail";
        Assert.Equal("[oebb] -mail", Show(vm));
        Assert.False(vm.CanReorder);
        vm.SearchText = "oebb";
        Assert.Equal("[oebb] -taskboard -mail", Show(vm)); // the group name matches: all its shortcuts
        vm.SearchText = "wik";
        Assert.Equal("wiki", Show(vm));
    }

    [Fact]
    public async Task New_shortcuts_go_to_the_end_and_duplicates_next_to_the_original()
    {
        var (vm, _) = await StartWithGroupAsync();
        vm.SelectedItem = vm.Items.Single(i => i.Name == "taskboard");
        await vm.DuplicateCommand.ExecuteAsync(null);
        Assert.Equal("[oebb] -taskboard -taskboard (copy) -mail wiki", Show(vm));

        _f.Ui.Editor = editor =>
        {
            editor.Name = "brand new";
            editor.Url = "https://example.com/";
            editor.SaveCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            return editor.SavedId is not null;
        };
        vm.SelectedItem = vm.Items.Single(i => i.Name == "mail"); // a grouped row is selected: still goes to the end
        vm.NewCommand.Execute(null);
        Assert.EndsWith("wiki brand new", Show(vm));
    }

    [Fact]
    public async Task Deleting_a_group_keeps_its_shortcuts_without_asking()
    {
        var (vm, _) = await StartWithGroupAsync();
        _f.Ui.ConfirmAnswer = false; // must not be asked
        vm.SelectedRow = vm.GroupRows.Single();
        await vm.DeleteCommand.ExecuteAsync(null);
        await vm.WhenRegenerated();
        Assert.Equal("taskboard mail wiki", Show(vm));
        Assert.True(File.Exists(_f.LinkPath("taskboard")));
        Assert.False(File.Exists(_f.LinkPath("taskboard oebb")));
    }

    [Fact]
    public async Task Renaming_a_group_renames_the_start_menu_entries()
    {
        var (vm, _) = await StartWithGroupAsync();
        _f.Ui.TextAnswer = "sbb";
        await vm.RenameGroupCommand.ExecuteAsync(vm.GroupRows.Single());
        await vm.WhenRegenerated();
        Assert.True(File.Exists(_f.LinkPath("taskboard sbb")));
        Assert.False(File.Exists(_f.LinkPath("taskboard oebb")));
    }

    [Fact]
    public async Task Edit_on_a_group_header_renames_it()
    {
        var (vm, _) = await StartWithGroupAsync();
        vm.SelectedRow = vm.GroupRows.Single();
        Assert.True(vm.EditCommand.CanExecute(null));
        _f.Ui.TextAnswer = "sbb";
        vm.EditCommand.Execute(null);
        await (vm.RenameGroupCommand.ExecutionTask ?? Task.CompletedTask);
        Assert.Equal("sbb", vm.GroupRows.Single().Name);
    }

    [Fact]
    public async Task Move_to_group_menu_lists_groups_and_none()
    {
        var (vm, _) = await StartWithGroupAsync();
        Assert.Equal(new[] { "oebb", "(none)" }, vm.MoveTargets.Select(t => t.Label));
        vm.SelectedItem = vm.Items.Single(i => i.Name == "taskboard");
        await vm.MoveToGroupCommand.ExecuteAsync(vm.MoveTargets.Last());
        Assert.Equal("[oebb] -mail taskboard wiki", Show(vm));
    }

    [Fact]
    public async Task Sort_all_asks_first()
    {
        var (vm, _) = await StartWithGroupAsync();
        _f.Ui.ConfirmAnswer = false;
        await vm.SortAllCommand.ExecuteAsync(null);
        Assert.Equal("[oebb] -taskboard -mail wiki", Show(vm));
        _f.Ui.ConfirmAnswer = true;
        await vm.SortAllCommand.ExecuteAsync(null);
        Assert.Equal("[oebb] -mail -taskboard wiki", Show(vm));
    }

    [Fact]
    public async Task Editor_shows_the_start_menu_name_of_a_grouped_shortcut()
    {
        var (vm, _) = await StartWithGroupAsync();
        EditorViewModel? seen = null;
        _f.Ui.Editor = e => { seen = e; return false; };
        vm.SelectedItem = vm.Items.Single(i => i.Name == "taskboard");
        vm.EditCommand.Execute(null);
        Assert.NotNull(seen);
        Assert.Equal("taskboard oebb", seen!.StartMenuName);
        seen.Name = "mail";
        Assert.NotNull(seen.NameError); // "mail oebb" already exists
    }
}
