using System.Text;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;
using StartLauncher.Core.Settings;
using StartLauncher.Core.Tests.Generation;
using StartLauncher.Core.Validation;

namespace StartLauncher.Core.Tests;

/// <summary>Manual order and groups (§6.7).</summary>
public sealed class GroupingTests : IDisposable
{
    private readonly StoreFixture _f = new();
    public void Dispose() => _f.Dispose();

    private static GroupNode Group(string name, params Shortcut[] members)
        => new() { Id = Guid.NewGuid(), Name = name, ShortcutIds = members.Select(m => m.Id).ToList() };

    private static ShortcutLibrary Lib(Shortcut[] shortcuts, params LayoutNode[] layout)
    {
        var lib = new ShortcutLibrary { Shortcuts = shortcuts.ToList(), Layout = layout.ToList() };
        lib.NormalizeLayout();
        return lib;
    }

    private LibraryStore Seeded(ShortcutLibrary lib)
    {
        _f.Settings.Save(new LocalSettings());
        File.WriteAllBytes(_f.Paths.DefaultLibraryPath, LibrarySerializer.Serialize(lib));
        var store = _f.NewStore();
        Assert.IsType<LibraryLoadResult.Loaded>(store.Load());
        return store;
    }

    private static string[] Order(ShortcutLibrary lib)
        => lib.Layout.Select(n => n switch
        {
            ShortcutNode s => lib.Shortcuts.Single(x => x.Id == s.ShortcutId).Name,
            GroupNode g => $"[{g.Name}: {string.Join(", ", g.ShortcutIds.Select(id => lib.Shortcuts.Single(x => x.Id == id).Name))}]",
            _ => "?",
        }).ToArray();

    // ------------------------------------------------------------ serialization

    [Fact]
    public void Layout_round_trips_with_groups_and_order()
    {
        Shortcut a = Make.Url("a"), b = Make.Url("b"), c = Make.Url("c");
        var lib = Lib([a, b, c], new ShortcutNode(c.Id), Group("oebb", a), new ShortcutNode(b.Id));
        var back = LibrarySerializer.Deserialize(LibrarySerializer.Serialize(lib));
        Assert.Equal(2, back.SchemaVersion);
        Assert.Equal(["c", "[oebb: a]", "b"], Order(back));
    }

    [Fact]
    public void V1_library_is_migrated_to_an_alphabetical_ungrouped_layout()
    {
        var json = $$"""
            { "schemaVersion": 1, "shortcuts": [
              { "id": "{{Guid.NewGuid()}}", "name": "zeta", "type": "url", "enabled": true, "icon": null, "url": "https://x/" },
              { "id": "{{Guid.NewGuid()}}", "name": "Alpha", "type": "url", "enabled": true, "icon": null, "url": "https://x/" },
              { "id": "{{Guid.NewGuid()}}", "name": "mid", "type": "url", "enabled": true, "icon": null, "url": "https://x/" } ] }
            """;
        var lib = LibrarySerializer.Deserialize(Encoding.UTF8.GetBytes(json));
        Assert.Equal(["Alpha", "mid", "zeta"], Order(lib));
        Assert.Contains("\"layout\"", Encoding.UTF8.GetString(LibrarySerializer.Serialize(lib)));
    }

    [Fact]
    public void Missing_and_stale_layout_entries_are_repaired()
    {
        Shortcut a = Make.Url("a"), b = Make.Url("b");
        var lib = Lib([a, b], new ShortcutNode(Guid.NewGuid()), Group("g", a, a), new ShortcutNode(a.Id));
        Assert.Equal(["[g: a]", "b"], Order(lib)); // unknown id dropped, duplicate dropped, b appended
    }

    [Fact]
    public void Invalid_layout_makes_the_library_invalid()
    {
        var json = """{ "schemaVersion": 2, "shortcuts": [], "layout": [ { "group": "nope", "name": "x" } ] }""";
        Assert.Throws<LibraryFormatException>(() => LibrarySerializer.Deserialize(Encoding.UTF8.GetBytes(json)));
    }

    // ------------------------------------------------------------ start menu names

    [Fact]
    public void Grouped_shortcuts_get_the_group_name_appended_in_the_start_menu()
    {
        Shortcut a = Make.Url("taskboard"), b = Make.Url("taskboard"), c = Make.Url("mail");
        var lib = Lib([a, b, c], Group("oebb", a), Group("acme", b), new ShortcutNode(c.Id));
        var env = new FakeGenerationEnvironment();
        var plan = PlanBuilder.Build(lib, env);
        Assert.Equal(
            new[] { "taskboard oebb.lnk", "taskboard acme.lnk", "mail.lnk" }.Order(),
            plan.Links.Select(l => Path.GetFileName(l.FullPath)).Order());
    }

    [Fact]
    public void Same_name_is_allowed_in_different_groups_but_full_names_must_be_unique()
    {
        Shortcut a = Make.Url("taskboard"), b = Make.Url("taskboard oebb");
        var lib = Lib([a, b], Group("oebb", a), new ShortcutNode(b.Id));
        var problems = ShortcutValidator.FindLayoutProblems(lib);
        var p = Assert.Single(problems);
        Assert.Contains("\"taskboard oebb\"", p.Message);
        Assert.Contains("'taskboard' in group 'oebb'", p.Message);
    }

    [Fact]
    public void Editor_validation_checks_the_full_start_menu_name()
    {
        Shortcut a = Make.Url("taskboard"), b = Make.Url("x");
        var lib = Lib([a, b], Group("oebb", a), new ShortcutNode(b.Id));
        var clash = Make.Url("taskboard oebb");
        Assert.False(ShortcutValidator.Validate(clash, lib, null).IsValid);
        var sameShortName = Make.Url("taskboard");
        Assert.True(ShortcutValidator.Validate(sameShortName, lib, null).IsValid); // ungrouped "taskboard" is free
        Assert.False(ShortcutValidator.Validate(sameShortName, lib, "oebb").IsValid);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("oebb", true)]
    [InlineData("a/b", false)]
    [InlineData("ends.", false)]
    [InlineData("12345678901234567890123456789012", true)]
    [InlineData("123456789012345678901234567890123", false)]
    public void Group_name_rules(string name, bool valid)
        => Assert.Equal(valid, ShortcutValidator.GetGroupNameFormatError(name) is null);

    // ------------------------------------------------------------ store

    [Fact]
    public void New_shortcuts_go_to_the_end_of_the_top_level()
    {
        Shortcut a = Make.Url("a"), b = Make.Url("b");
        var store = Seeded(Lib([a, b], Group("g", a), new ShortcutNode(b.Id)));
        Assert.True(store.Save(new LibraryEdit.Create(Make.Url("new"))).Success);
        Assert.Equal(["[g: a]", "b", "new"], Order(_f.ReadDisk()));
    }

    [Fact]
    public void Duplicate_goes_right_after_the_original_in_its_group()
    {
        Shortcut a = Make.Url("a"), b = Make.Url("b"), c = Make.Url("c");
        var store = Seeded(Lib([a, b, c], Group("g", a, b), new ShortcutNode(c.Id)));
        var copy = ShortcutFactory.Duplicate(a, [a, b, c]);
        Assert.True(store.Save(new LibraryEdit.Create(copy, After: a.Id)).Success);
        Assert.Equal(["[g: a, a (copy), b]", "c"], Order(_f.ReadDisk()));
    }

    [Fact]
    public void Moving_into_a_group_that_creates_a_clash_is_rejected()
    {
        Shortcut a = Make.Url("taskboard"), b = Make.Url("taskboard oebb");
        var g = Group("oebb");
        var store = Seeded(Lib([a, b], g, new ShortcutNode(a.Id), new ShortcutNode(b.Id)));
        var layout = LayoutOperations.MoveShortcut(store.GetSnapshot()!.Layout, a.Id, new LayoutTarget.IntoGroup(g.Id));
        var r = store.Save(new LibraryEdit.SetLayout(layout));
        Assert.Equal(SaveStatus.ValidationFailed, r.Status);
        Assert.Contains(r.Errors, e => e.Contains("taskboard oebb"));
        Assert.Equal(["[oebb: ]", "taskboard", "taskboard oebb"], Order(_f.ReadDisk()));
    }

    [Fact]
    public void Renaming_a_group_into_a_clash_is_rejected()
    {
        Shortcut a = Make.Url("taskboard"), b = Make.Url("taskboard acme");
        var g = Group("oebb", a);
        var store = Seeded(Lib([a, b], g, new ShortcutNode(b.Id)));
        var r = store.Save(new LibraryEdit.SetLayout(LayoutOperations.RenameGroup(store.GetSnapshot()!.Layout, g.Id, "acme")));
        Assert.False(r.Success);
    }

    [Fact]
    public void Duplicate_group_names_are_rejected()
    {
        var store = Seeded(Lib([], Group("Work")));
        var r = store.Save(new LibraryEdit.SetLayout(LayoutOperations.AddGroup(store.GetSnapshot()!.Layout, Guid.NewGuid(), "work")));
        Assert.False(r.Success);
    }

    [Fact]
    public void Layout_changed_on_another_device_last_save_wins_with_notice()
    {
        Shortcut a = Make.Url("a"), b = Make.Url("b");
        var store = Seeded(Lib([a, b]));
        // Another device reorders and adds a shortcut.
        var other = _f.ReadDisk();
        var added = Make.Url("added");
        other.Shortcuts.Add(added);
        other.Layout = [new ShortcutNode(b.Id), new ShortcutNode(a.Id), new ShortcutNode(added.Id)];
        File.WriteAllBytes(_f.Paths.DefaultLibraryPath, LibrarySerializer.Serialize(other));

        var g = Guid.NewGuid();
        var mine = LayoutOperations.MoveShortcut(LayoutOperations.AddGroup(store.GetSnapshot()!.Layout, g, "g"), b.Id, new LayoutTarget.IntoGroup(g));
        var r = store.Save(new LibraryEdit.SetLayout(mine));
        Assert.True(r.Success, string.Join("; ", r.Errors));
        Assert.Contains(r.Notices, n => n.Contains("another device"));
        Assert.Equal(["a", "[g: b]", "added"], Order(_f.ReadDisk())); // mine wins; the new shortcut goes to the end
    }

    [Fact]
    public void Editing_a_grouped_shortcut_keeps_its_group()
    {
        Shortcut a = Make.Url("a");
        var store = Seeded(Lib([a], Group("g", a)));
        var edited = a.Clone();
        edited.Name = "renamed";
        Assert.True(store.Save(new LibraryEdit.Update(edited)).Success);
        Assert.Equal(["[g: renamed]"], Order(_f.ReadDisk()));
    }

    // ------------------------------------------------------------ import / export

    [Fact]
    public void Export_and_import_keep_groups_and_merge_by_group_name()
    {
        Shortcut a = Make.Url("a"), b = Make.Url("b");
        var source = Lib([a, b], Group("Work", a), new ShortcutNode(b.Id));
        var bytes = Exporter.Export(source);

        Shortcut x = Make.Url("x");
        var store = Seeded(Lib([x], Group("work", x)));
        var outcome = ImportSession.FromBytes(bytes, store.GetSnapshot()!).Resolve(ConflictResolution.Skip);
        Assert.True(store.Save(outcome.Edit).Success);
        Assert.Equal(["[work: x, a]", "b"], Order(_f.ReadDisk()));
    }

    [Fact]
    public void Import_creates_new_groups_at_the_end()
    {
        Shortcut a = Make.Url("a");
        var bytes = Exporter.Export(Lib([a], Group("New", a)));
        Shortcut x = Make.Url("x");
        var store = Seeded(Lib([x]));
        var outcome = ImportSession.FromBytes(bytes, store.GetSnapshot()!).Resolve(ConflictResolution.Skip);
        Assert.True(store.Save(outcome.Edit).Success);
        Assert.Equal(["x", "[New: a]"], Order(_f.ReadDisk()));
    }

    [Fact]
    public void Import_conflicts_are_detected_on_start_menu_names()
    {
        // Incoming "taskboard" in group "oebb" clashes with an existing ungrouped "taskboard oebb".
        Shortcut incoming = Make.Url("taskboard");
        var bytes = Exporter.Export(Lib([incoming], Group("oebb", incoming)));
        Shortcut existing = Make.Url("taskboard oebb"), plain = Make.Url("taskboard");
        var store = Seeded(Lib([existing, plain]));
        var session = ImportSession.FromBytes(bytes, store.GetSnapshot()!);
        Assert.Equal(1, session.ConflictCount);

        var outcome = session.Resolve(ConflictResolution.Rename);
        Assert.True(store.Save(outcome.Edit).Success, "rename");
        Assert.Equal(["taskboard oebb", "taskboard", "[oebb: taskboard (2)]"], Order(_f.ReadDisk()));
    }

    [Fact]
    public void Replace_keeps_the_existing_position_group_and_name()
    {
        Shortcut existing = Make.Url("taskboard", "https://old/"), other = Make.Url("z");
        var g = Group("oebb", existing);
        var store = Seeded(Lib([existing, other], new ShortcutNode(other.Id), g));
        Shortcut incoming = Make.Url("taskboard", "https://new/");
        var bytes = Exporter.Export(Lib([incoming], Group("oebb", incoming)));
        var outcome = ImportSession.FromBytes(bytes, store.GetSnapshot()!).Resolve(ConflictResolution.Replace);
        Assert.True(store.Save(outcome.Edit).Success);
        var disk = _f.ReadDisk();
        Assert.Equal(["z", "[oebb: taskboard]"], Order(disk));
        Assert.Equal("https://new/", ((UrlShortcut)disk.Find("taskboard")).Url);
    }

    [Fact]
    public void Exporting_a_selection_drops_unrelated_empty_groups_but_keeps_a_selected_group()
    {
        Shortcut a = Make.Url("a"), b = Make.Url("b");
        var work = Group("Work", a);
        var empty = Group("Empty");
        var lib = Lib([a, b], work, empty, new ShortcutNode(b.Id));
        var onlyB = LibrarySerializer.Deserialize(Exporter.Export(lib, [b.Id]));
        Assert.Equal(["b"], Order(onlyB));
        var workGroup = LibrarySerializer.Deserialize(Exporter.Export(lib, [a.Id], [work.Id]));
        Assert.Equal(["[Work: a]"], Order(workGroup));
        var emptyGroup = LibrarySerializer.Deserialize(Exporter.Export(lib, [], [empty.Id]));
        Assert.Equal(["[Empty: ]"], Order(emptyGroup));
    }
}

/// <summary>The pure layout operations behind drag and drop, Alt+↑/↓, sorting and group management.</summary>
public sealed class LayoutOperationsTests
{
    private readonly UrlShortcut _a = Make.Url("a"), _b = Make.Url("b"), _c = Make.Url("c"), _d = Make.Url("d");
    private readonly GroupNode _g;
    private readonly List<LayoutNode> _layout;

    public LayoutOperationsTests()
    {
        // a, [G: b, c], d
        _g = new GroupNode { Id = Guid.NewGuid(), Name = "G", ShortcutIds = [_b.Id, _c.Id] };
        _layout = [new ShortcutNode(_a.Id), _g, new ShortcutNode(_d.Id)];
    }

    private string Show(List<LayoutNode> layout)
    {
        string N(Guid id) => new[] { _a, _b, _c, _d }.Single(s => s.Id == id).Name;
        return string.Join(" ", layout.Select(n => n is GroupNode g ? $"[{g.Name}:{string.Join(",", g.ShortcutIds.Select(N))}]" : N(((ShortcutNode)n).ShortcutId)));
    }

    [Fact]
    public void Inputs_are_not_changed()
    {
        LayoutOperations.MoveShortcut(_layout, _a.Id, new LayoutTarget.IntoGroup(_g.Id));
        Assert.Equal("a [G:b,c] d", Show(_layout));
    }

    [Fact]
    public void Drag_into_group_end_and_next_to_a_member()
    {
        Assert.Equal("[G:b,c,a] d", Show(LayoutOperations.MoveShortcut(_layout, _a.Id, new LayoutTarget.IntoGroup(_g.Id))));
        Assert.Equal("a [G:b,d,c]", Show(LayoutOperations.MoveShortcut(_layout, _d.Id, new LayoutTarget.NextToShortcut(_c.Id, After: false))));
    }

    [Fact]
    public void Drag_out_of_a_group()
    {
        Assert.Equal("a [G:c] d b", Show(LayoutOperations.MoveShortcut(_layout, _b.Id, new LayoutTarget.End())));
        Assert.Equal("b a [G:c] d", Show(LayoutOperations.MoveShortcut(_layout, _b.Id, new LayoutTarget.NextToShortcut(_a.Id, After: false))));
        Assert.Equal("a b [G:c] d", Show(LayoutOperations.MoveShortcut(_layout, _b.Id, new LayoutTarget.NextToGroup(_g.Id, After: false))));
    }

    [Fact]
    public void Groups_move_at_the_top_level_only()
    {
        Assert.Equal("[G:b,c] a d", Show(LayoutOperations.MoveGroup(_layout, _g.Id, new LayoutTarget.NextToShortcut(_a.Id, After: false))));
        Assert.Equal("a d [G:b,c]", Show(LayoutOperations.MoveGroup(_layout, _g.Id, new LayoutTarget.End())));
    }

    [Fact]
    public void Alt_arrows_enter_expanded_groups_and_skip_collapsed_ones()
    {
        var none = new HashSet<Guid>();
        Assert.Equal("[G:a,b,c] d", Show(LayoutOperations.StepShortcut(_layout, _a.Id, down: true, none)));
        Assert.Equal("[G:b,c] a d", Show(LayoutOperations.StepShortcut(_layout, _a.Id, down: true, new HashSet<Guid> { _g.Id })));
        Assert.Equal("a [G:b,c,d]", Show(LayoutOperations.StepShortcut(_layout, _d.Id, down: false, none)));
        // Leaving at the edges
        Assert.Equal("a b [G:c] d", Show(LayoutOperations.StepShortcut(_layout, _b.Id, down: false, none)));
        Assert.Equal("a [G:b] c d", Show(LayoutOperations.StepShortcut(_layout, _c.Id, down: true, none)));
        // Within the group
        Assert.Equal("a [G:c,b] d", Show(LayoutOperations.StepShortcut(_layout, _b.Id, down: true, none)));
        // Group swaps with neighbours
        Assert.Equal("[G:b,c] a d", Show(LayoutOperations.StepGroup(_layout, _g.Id, down: false)));
    }

    [Fact]
    public void Delete_group_keeps_shortcuts_in_place()
        => Assert.Equal("a b c d", Show(LayoutOperations.DeleteGroup(_layout, _g.Id)));

    [Fact]
    public void Move_to_group_none_puts_it_after_its_group()
        => Assert.Equal("a [G:c] b d", Show(LayoutOperations.MoveToGroup(_layout, _b.Id, null)));

    [Fact]
    public void Sort_all_mixes_groups_and_shortcuts_by_name_and_sorts_inside_groups()
    {
        var g = new GroupNode { Id = Guid.NewGuid(), Name = "B-group", ShortcutIds = [_c.Id, _b.Id] };
        List<LayoutNode> layout = [new ShortcutNode(_d.Id), g, new ShortcutNode(_a.Id)];
        string Name(Guid id) => new[] { _a, _b, _c, _d }.Single(s => s.Id == id).Name;
        Assert.Equal("a [B-group:b,c] d", Show(LayoutOperations.SortAll(layout, Name)));
        Assert.Equal("d [B-group:b,c] a", Show(LayoutOperations.SortGroup(layout, g.Id, Name)));
    }
}
