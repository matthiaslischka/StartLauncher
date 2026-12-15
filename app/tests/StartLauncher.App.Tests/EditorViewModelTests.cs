using StartLauncher.App.ViewModels;
using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Templates;

namespace StartLauncher.App.Tests;

public sealed class EditorViewModelTests
{
    private readonly FakeUi _ui = new();
    private readonly List<Shortcut> _library = new();
    private readonly List<(Shortcut Shortcut, bool Create)> _saved = new();
    private LibrarySaveResult _saveResult = new(SaveStatus.Saved, new ShortcutLibrary(), [], [], false);

    private EditorViewModel Create(Shortcut s, bool isNew, IReadOnlyList<string>? startEntries = null)
        => new(s, isNew, () => _library, Task.FromResult(startEntries ?? (IReadOnlyList<string>)Array.Empty<string>()), _ui,
            (shortcut, create) =>
            {
                _saved.Add((shortcut, create));
                return Task.FromResult(_saveResult);
            });

    [Fact]
    public void New_shortcut_hides_errors_until_touched_but_cannot_save()
    {
        var vm = Create(ShortcutFactory.Create(ShortcutType.Url), isNew: true);

        Assert.True(vm.HasErrors);
        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Null(vm.NameError);
        Assert.NotNull(vm.HiddenErrorsHint);

        vm.Name = "Taskboard";
        vm.Url = "not a url";
        Assert.NotNull(vm.UrlError);
        vm.Url = "https://example.com";
        Assert.False(vm.HasErrors);
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void Duplicate_name_is_an_error_and_external_conflict_a_warning()
    {
        _library.Add(Make.Url("Taskboard"));
        var vm = Create(ShortcutFactory.Create(ShortcutType.Url), isNew: true, startEntries: new[] { "Notepad" });

        vm.Name = "TASKBOARD";
        Assert.Equal("A shortcut named \"Taskboard\" already exists.", vm.NameError);

        vm.Name = "Notepad++ portable";
        Assert.Null(vm.NameError);
        Assert.Equal("Windows Search may pick another result.", vm.NameWarning);
    }

    [Fact]
    public void Switching_type_keeps_name_and_shared_fields()
    {
        var app = (ApplicationShortcut)ShortcutFactory.Create(ShortcutType.Application, "Tool");
        app.Path = @"C:\tool.exe";
        app.Arguments = "--x";
        app.WorkingDirectory = @"C:\work";
        var vm = Create(app, isNew: false);

        vm.SelectedType = ShortcutType.Script;
        Assert.True(vm.IsScript);
        Assert.Equal("Tool", vm.Name);
        Assert.Equal("--x", vm.Arguments);
        Assert.Equal(@"C:\work", vm.WorkingDirectory);
        Assert.Equal(EditorViewModel.CmdHint, vm.ScriptHint);

        vm.Shell = ScriptShell.PowerShell;
        Assert.True(vm.IsPowerShell);
        Assert.Equal(EditorViewModel.PowerShellHint, vm.ScriptHint);

        var built = (ScriptShortcut)vm.BuildShortcut();
        Assert.Equal(app.Id, built.Id);
        Assert.Equal(PowerShellEdition.Auto, built.PowerShellEdition);

        vm.SelectedType = ShortcutType.Folder;
        Assert.IsType<FolderShortcut>(vm.BuildShortcut());
    }

    [Fact]
    public void Cmd_script_has_no_edition_and_no_profile()
    {
        var vm = Create(ShortcutFactory.CreateScript(ScriptShell.PowerShell, "ps"), isNew: false);
        vm.LoadProfile = true;
        vm.Shell = ScriptShell.Cmd;

        var built = (ScriptShortcut)vm.BuildShortcut();
        Assert.Null(built.PowerShellEdition);
        Assert.False(built.LoadProfile);
    }

    [Fact]
    public void Environment_keys_are_validated()
    {
        var vm = Create(Make.Script("s"), isNew: false);
        vm.AddEnvironmentVariableCommand.Execute(null);
        vm.Environment[0].Key = "A";
        vm.AddEnvironmentVariableCommand.Execute(null);
        vm.Environment[1].Key = "a";

        Assert.NotNull(vm.EnvironmentError);
        Assert.True(vm.HasErrors);

        vm.Environment[1].Key = "B=C";
        Assert.Contains("must not contain '='", vm.EnvironmentError);

        vm.RemoveEnvironmentVariableCommand.Execute(vm.Environment[1]);
        Assert.Null(vm.EnvironmentError);
        Assert.False(vm.HasErrors);
        vm.Environment[0].Value = "1";
        Assert.Equal("1", ((ScriptShortcut)vm.BuildShortcut()).Environment["A"]);
    }

    [Fact]
    public void Url_browser_path_is_null_for_default_browser()
    {
        var url = Make.Url("u");
        url.BrowserPath = @"C:\b.exe";
        url.BrowserArguments = "--new-window";
        var vm = Create(url, isNew: false);
        Assert.True(vm.UseCustomBrowser);

        vm.UseCustomBrowser = false;
        Assert.Null(((UrlShortcut)vm.BuildShortcut()).BrowserPath);

        vm.UseCustomBrowser = true;
        vm.BrowserPath = "";
        Assert.NotNull(vm.BrowserPathError);
    }

    [Fact]
    public async Task Save_creates_and_closes_or_shows_error()
    {
        var vm = Create(ShortcutFactory.Create(ShortcutType.Url), isNew: true);
        vm.Name = "  Board  ";
        vm.Url = "https://example.com";
        bool? closed = null;
        vm.CloseRequested += saved => closed = saved;

        _saveResult = new LibrarySaveResult(SaveStatus.ValidationFailed, null, [], ["'Board': A shortcut named \"Board\" already exists."], true);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Null(closed);
        Assert.Contains("already exists", vm.SaveError);

        _saveResult = new LibrarySaveResult(SaveStatus.Saved, new ShortcutLibrary(), [], [], false);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(closed);
        Assert.True(_saved[^1].Create);
        Assert.Equal("Board", _saved[^1].Shortcut.Name);
        Assert.Equal(_saved[^1].Shortcut.Id, vm.SavedId);
    }

    [Fact]
    public void Unknown_json_properties_survive_an_edit()
    {
        var url = Make.Url("u");
        using var doc = System.Text.Json.JsonDocument.Parse("{\"x\":1}");
        url.ExtensionData = new() { ["futureField"] = doc.RootElement.Clone() };
        var vm = Create(url, isNew: false);
        vm.Url = "https://changed.example";

        Assert.True(vm.BuildShortcut().ExtensionData!.ContainsKey("futureField"));
    }

    [Fact]
    public void Path_variables_are_contracted()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(@"%USERPROFILE%\src\x", PathVariables.Contract(Path.Combine(profile, "src", "x")));
        Assert.Equal(@"D:\other", PathVariables.Contract(@"D:\other"));
    }

    private static ScriptTemplate GitTemplate => ScriptTemplates.All.Single(t => t.Id == "git-update-open-vscode");

    [Fact]
    public void Insert_template_switches_to_script_and_fills_fields()
    {
        var vm = Create(ShortcutFactory.Create(ShortcutType.Url), isNew: true);
        _ui.TemplateToPick = GitTemplate;

        vm.InsertTemplateCommand.Execute(null);

        Assert.Equal(ShortcutType.Script, vm.SelectedType);
        Assert.Equal(ScriptShell.Cmd, vm.Shell);
        Assert.Equal(GitTemplate.Content, vm.Content);
        Assert.Equal(GitTemplate.WorkingDirectory, vm.WorkingDirectory);
        Assert.Equal("update my-repo", vm.Name);                 // empty name gets the suggestion
        Assert.Equal(("BRANCH", "master"), (vm.Environment.Single().Key, vm.Environment.Single().Value));
        var built = Assert.IsType<ScriptShortcut>(vm.BuildShortcut());
        Assert.Equal("master", built.Environment["BRANCH"]);
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void Insert_template_keeps_a_typed_name_and_asks_before_replacing_a_script()
    {
        var s = ShortcutFactory.CreateScript(ScriptShell.PowerShell, "mine");
        s.Content = "Write-Host hi";
        var vm = Create(s, isNew: false);
        _ui.TemplateToPick = GitTemplate;

        _ui.ConfirmAnswer = false;
        vm.InsertTemplateCommand.Execute(null);
        Assert.Equal("Write-Host hi", vm.Content);              // declined: nothing changes

        _ui.ConfirmAnswer = true;
        vm.InsertTemplateCommand.Execute(null);
        Assert.Equal(GitTemplate.Content, vm.Content);
        Assert.Equal("mine", vm.Name);
        Assert.Equal(s.Id, vm.BuildShortcut().Id);
    }
}
