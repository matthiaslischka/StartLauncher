using System.Text;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;

namespace StartLauncher.Core.Tests.Generation;

public class PlanBuilderTests
{
    private static readonly Guid Id1 = Guid.Parse("6F1C2A0E-4B7D-4A52-9D4E-0C1F9A7B3E21");
    private static readonly Guid Id2 = Guid.Parse("B2D0AAAA-0000-4000-8000-000000000002");
    private const string Id1Text = "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21";

    private readonly FakeGenerationEnvironment _env = new();
    private string Lnk(string name) => Path.Combine(_env.Paths.StartMenuOwnedDir, name + ".lnk");
    private string Scripts => _env.Paths.ScriptsDir;
    private string Icons => _env.Paths.IconsDir;

    private GenerationPlan Build(params Shortcut[] shortcuts) =>
        PlanBuilder.Build(new ShortcutLibrary { Shortcuts = shortcuts.ToList() }, _env);

    private static string Utf8(byte[] b) => new UTF8Encoding(false).GetString(b);

    // ---------- url ----------

    [Fact]
    public void Url_default_browser_uses_explorer_and_bundled_icon()
    {
        var plan = Build(new UrlShortcut { Id = Id1, Name = "Taskboard", Url = "https://example.com/board" });

        var link = Assert.Single(plan.Links);
        Assert.Equal(Lnk("Taskboard"), link.FullPath);
        Assert.Equal(Id1, link.ShortcutId);
        Assert.Equal(new LinkDescriptor(@"C:\Windows\explorer.exe", "\"https://example.com/board\"", null,
            Path.Combine(Icons, "_url.ico"), 0, ShowCmd.Normal, false), link.Descriptor);
        var icon = Assert.Single(plan.Icons);
        Assert.Equal(Path.Combine(Icons, "_url.ico"), icon.FullPath);
        Assert.Equal(_env.DefaultUrlIcon, icon.Content);
        Assert.Null(icon.ShortcutId);
        Assert.Empty(plan.Scripts);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void Url_default_icon_is_added_once_for_several_url_shortcuts()
    {
        var plan = Build(
            new UrlShortcut { Id = Id1, Name = "A", Url = "https://a.example" },
            new UrlShortcut { Id = Id2, Name = "B", Url = "mailto:x@example.com" });
        Assert.Equal(2, plan.Links.Count);
        Assert.Single(plan.Icons, i => i.FullPath.EndsWith("_url.ico"));
    }

    [Fact]
    public void Url_with_custom_icon_does_not_need_default_icon()
    {
        var plan = Build(new UrlShortcut { Id = Id1, Name = "A", Url = "https://a.example", Icon = new IconData([1, 2, 3]) });
        var icon = Assert.Single(plan.Icons);
        Assert.Equal(Path.Combine(Icons, Id1Text + ".ico"), icon.FullPath);
        Assert.Equal(Id1, icon.ShortcutId);
        Assert.Equal(_env.PngToIco([1, 2, 3]), icon.Content);
        Assert.Equal(icon.FullPath, plan.Links[0].Descriptor.IconLocation);
        Assert.Equal(0, plan.Links[0].Descriptor.IconIndex);
    }

    [Fact]
    public void Url_default_icon_not_added_when_no_url_uses_it()
    {
        var plan = Build(
            new UrlShortcut { Id = Id1, Name = "A", Url = "https://a.example", BrowserPath = @"C:\b\firefox.exe" },
            new FolderShortcut { Id = Id2, Name = "B", Path = @"C:\x" });
        Assert.Empty(plan.Icons);
    }

    [Fact]
    public void Url_with_browser_uses_expanded_browser_and_arguments_before_url()
    {
        _env.ExistingPaths.Add(@"C:\Program Files\Mozilla Firefox\firefox.exe");
        var plan = Build(new UrlShortcut
        {
            Id = Id1, Name = "Board", Url = "https://example.com/?a=1&b=2",
            BrowserPath = @"%ProgramFiles%\Mozilla Firefox\firefox.exe", BrowserArguments = "-private-window",
        });
        Assert.Equal(new LinkDescriptor(@"C:\Program Files\Mozilla Firefox\firefox.exe",
            "-private-window \"https://example.com/?a=1&b=2\"", null, null, 0, ShowCmd.Normal, false), plan.Links[0].Descriptor);
        Assert.Empty(plan.Icons);
        Assert.Empty(plan.Warnings);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Url_with_browser_and_empty_arguments_has_only_quoted_url(string browserArgs)
    {
        var plan = Build(new UrlShortcut { Id = Id1, Name = "Board", Url = "https://e.example", BrowserPath = @"C:\b.exe", BrowserArguments = browserArgs });
        Assert.Equal("\"https://e.example\"", plan.Links[0].Descriptor.Arguments);
    }

    [Fact]
    public void Url_with_missing_browser_warns_path_not_found()
    {
        var plan = Build(new UrlShortcut { Id = Id1, Name = "Board", Url = "https://e.example", BrowserPath = @"C:\nope.exe" });
        var w = Assert.Single(plan.Warnings);
        Assert.Equal(PlanWarningKind.PathNotFound, w.Kind);
        Assert.Equal(Id1, w.ShortcutId);
        Assert.Equal("path not found on this device", w.Message);
    }

    // ---------- application ----------

    [Fact]
    public void Application_maps_expanded_path_arguments_working_dir_showcmd_and_runas()
    {
        _env.ExistingPaths.Add(@"C:\Users\me\AppData\Local\Programs\Microsoft VS Code\Code.exe");
        _env.ExistingPaths.Add(@"C:\Users\me\src\repo");
        var plan = Build(new ApplicationShortcut
        {
            Id = Id1, Name = "Code Repo",
            Path = @"%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe",
            Arguments = "\"%USERPROFILE%\\src\\repo\" --new-window",
            WorkingDirectory = @"%USERPROFILE%\src\repo",
            WindowStyle = WindowStyle.Minimized,
            RunAsAdmin = true,
        });
        Assert.Equal(Lnk("Code Repo"), plan.Links[0].FullPath);
        Assert.Equal(new LinkDescriptor(@"C:\Users\me\AppData\Local\Programs\Microsoft VS Code\Code.exe",
            "\"%USERPROFILE%\\src\\repo\" --new-window", @"C:\Users\me\src\repo", null, 0, ShowCmd.MinNoActive, true),
            plan.Links[0].Descriptor);
        Assert.Empty(plan.Warnings);
        Assert.Empty(plan.Icons);
    }

    [Fact]
    public void Application_without_working_dir_has_none_and_normal_showcmd()
    {
        _env.ExistingPaths.Add(@"C:\app.exe");
        var plan = Build(new ApplicationShortcut { Id = Id1, Name = "App", Path = @"C:\app.exe", WorkingDirectory = null });
        var d = plan.Links[0].Descriptor;
        Assert.Null(d.WorkingDirectory);
        Assert.Equal(ShowCmd.Normal, d.ShowCmd);
        Assert.False(d.RunAsAdmin);
        Assert.Equal("", d.Arguments);
    }

    [Fact]
    public void Application_warns_for_missing_path_and_missing_working_dir()
    {
        var plan = Build(new ApplicationShortcut { Id = Id1, Name = "App", Path = @"C:\missing.exe", WorkingDirectory = @"C:\missingdir" });
        Assert.Equal(2, plan.Warnings.Count);
        Assert.All(plan.Warnings, w => Assert.Equal(PlanWarningKind.PathNotFound, w.Kind));
    }

    [Fact]
    public void Custom_icon_overrides_default_for_application()
    {
        _env.ExistingPaths.Add(@"C:\app.exe");
        var plan = Build(new ApplicationShortcut { Id = Id1, Name = "App", Path = @"C:\app.exe", Icon = new IconData([9]) });
        Assert.Equal(Path.Combine(Icons, Id1Text + ".ico"), plan.Links[0].Descriptor.IconLocation);
        Assert.Single(plan.Icons);
    }

    // ---------- file / folder ----------

    [Fact]
    public void File_uses_parent_folder_as_working_dir()
    {
        _env.ExistingPaths.Add(@"C:\Users\me\Documents\budget.xlsx");
        var plan = Build(new FileShortcut { Id = Id1, Name = "Budget", Path = @"%USERPROFILE%\Documents\budget.xlsx" });
        Assert.Equal(new LinkDescriptor(@"C:\Users\me\Documents\budget.xlsx", "", @"C:\Users\me\Documents", null, 0, ShowCmd.Normal, false),
            plan.Links[0].Descriptor);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void Folder_targets_the_folder_without_working_dir()
    {
        var plan = Build(new FolderShortcut { Id = Id1, Name = "Downloads", Path = @"%USERPROFILE%\Downloads" });
        Assert.Equal(new LinkDescriptor(@"C:\Users\me\Downloads", "", null, null, 0, ShowCmd.Normal, false), plan.Links[0].Descriptor);
        Assert.Equal(PlanWarningKind.PathNotFound, Assert.Single(plan.Warnings).Kind);
    }

    // ---------- cmd scripts ----------

    [Fact]
    public void Cmd_script_link_without_arguments_has_no_trailing_space()
    {
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "pull", Shell = ScriptShell.Cmd, Content = "git pull" });
        var script = Path.Combine(Scripts, Id1Text + ".cmd");
        Assert.Equal(new LinkDescriptor(@"C:\Windows\System32\cmd.exe", $"/d /c \"\"{script}\"\"", @"C:\Users\me", null, 0, ShowCmd.Normal, false),
            plan.Links[0].Descriptor);
        Assert.Equal(script, Assert.Single(plan.Scripts).FullPath);
        Assert.Equal(Id1, plan.Scripts[0].ShortcutId);
    }

    [Fact]
    public void Cmd_script_link_with_arguments_keepOpen_working_dir_and_runas()
    {
        _env.ExistingPaths.Add(@"C:\Users\me\src\my repo");
        var plan = Build(new ScriptShortcut
        {
            Id = Id1, Name = "pull repo", Shell = ScriptShell.Cmd, Content = "git pull",
            Arguments = "origin \"main branch\"", WorkingDirectory = @"%USERPROFILE%\src\my repo",
            KeepOpen = true, RunAsAdmin = true, WindowStyle = WindowStyle.Minimized,
        });
        var script = Path.Combine(Scripts, Id1Text + ".cmd");
        Assert.Equal(new LinkDescriptor(@"C:\Windows\System32\cmd.exe", $"/d /k \"\"{script}\" origin \"main branch\"\"",
            @"C:\Users\me\src\my repo", null, 0, ShowCmd.MinNoActive, true), plan.Links[0].Descriptor);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void Cmd_file_has_header_env_escaping_crlf_and_no_bom()
    {
        _env.ExistingPaths.Add(@"C:\Users\me\src\100% repo");
        var plan = Build(new ScriptShortcut
        {
            Id = Id1, Name = "s", Shell = ScriptShell.Cmd,
            Content = "echo %PATH%\nfor %%i in (*) do echo %%i\r\n:label\recho Grüße ✓",
            WorkingDirectory = @"%USERPROFILE%\src\100% repo",
            Environment = new() { ["GIT_TERMINAL_PROMPT"] = "0", ["PCT"] = "50%off", ["U"] = "Ünï" },
        });
        var bytes = plan.Scripts[0].Content;
        Assert.False(bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.Equal(
            "@echo off\r\n" +
            "chcp 65001 >nul\r\n" +
            "cd /d \"C:\\Users\\me\\src\\100%% repo\"\r\n" +
            "set \"GIT_TERMINAL_PROMPT=0\"\r\n" +
            "set \"PCT=50%%off\"\r\n" +
            "set \"U=Ünï\"\r\n" +
            "echo %PATH%\r\nfor %%i in (*) do echo %%i\r\n:label\r\necho Grüße ✓",
            Utf8(bytes));
    }

    [Fact]
    public void Cmd_file_without_working_dir_or_env_has_only_two_header_lines()
    {
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "s", Shell = ScriptShell.Cmd, Content = "dir" });
        Assert.Equal("@echo off\r\nchcp 65001 >nul\r\ndir", Utf8(plan.Scripts[0].Content));
    }

    [Fact]
    public void Script_content_is_never_env_expanded()
    {
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "s", Shell = ScriptShell.Cmd, Content = "echo %USERPROFILE%" });
        Assert.EndsWith("echo %USERPROFILE%", Utf8(plan.Scripts[0].Content));
    }

    [Fact]
    public void Lone_lf_and_cr_in_content_are_normalized_to_crlf()
    {
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "s", Shell = ScriptShell.Cmd, Content = "a\nb\rc\r\nd\n" });
        var text = Utf8(plan.Scripts[0].Content);
        Assert.EndsWith("a\r\nb\r\nc\r\nd\r\n", text);
        Assert.DoesNotContain("\r\r", text);
        Assert.Equal(text.Split("\r\n").Length - 1, text.Count(c => c == '\n'));
    }

    // ---------- PowerShell scripts ----------

    [Fact]
    public void PowerShell_link_default_flags()
    {
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "ps", Shell = ScriptShell.PowerShell, PowerShellEdition = PowerShellEdition.Auto, Content = "Get-Date" });
        var script = Path.Combine(Scripts, Id1Text + ".ps1");
        Assert.Equal(new LinkDescriptor(FakeGenerationEnvironment.Pwsh,
            $"-NoLogo -NoProfile -ExecutionPolicy Bypass -File \"{script}\"", @"C:\Users\me", null, 0, ShowCmd.Normal, false),
            plan.Links[0].Descriptor);
        Assert.Equal(script, plan.Scripts[0].FullPath);
    }

    [Fact]
    public void PowerShell_link_with_profile_keepOpen_and_arguments()
    {
        var plan = Build(new ScriptShortcut
        {
            Id = Id1, Name = "ps", Shell = ScriptShell.PowerShell, PowerShellEdition = PowerShellEdition.Windows,
            Content = "x", LoadProfile = true, KeepOpen = true, Arguments = "-Name 'a b'",
        });
        var script = Path.Combine(Scripts, Id1Text + ".ps1");
        Assert.Equal($"-NoLogo -ExecutionPolicy Bypass -NoExit -File \"{script}\" -Name 'a b'", plan.Links[0].Descriptor.Arguments);
        Assert.Equal(FakeGenerationEnvironment.WinPs, plan.Links[0].Descriptor.TargetPath);
    }

    [Fact]
    public void PowerShell_null_edition_resolves_as_auto()
    {
        Build(new ScriptShortcut { Id = Id1, Name = "ps", Shell = ScriptShell.PowerShell, PowerShellEdition = null, Content = "x" });
        Assert.Equal([PowerShellEdition.Auto], _env.ResolvedEditions);
    }

    [Fact]
    public void Pwsh_missing_falls_back_with_warning()
    {
        _env.PwshInstalled = false;
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "ps", Shell = ScriptShell.PowerShell, PowerShellEdition = PowerShellEdition.Pwsh, Content = "x" });
        Assert.Equal(FakeGenerationEnvironment.WinPs, plan.Links[0].Descriptor.TargetPath);
        var w = Assert.Single(plan.Warnings);
        Assert.Equal(PlanWarningKind.PwshNotFound, w.Kind);
        Assert.Equal("pwsh not found, using Windows PowerShell", w.Message);
    }

    [Fact]
    public void Auto_without_pwsh_uses_windows_powershell_without_warning()
    {
        _env.PwshInstalled = false;
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "ps", Shell = ScriptShell.PowerShell, PowerShellEdition = PowerShellEdition.Auto, Content = "x" });
        Assert.Equal(FakeGenerationEnvironment.WinPs, plan.Links[0].Descriptor.TargetPath);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void Ps1_file_has_bom_crlf_quoted_header_and_verbatim_content()
    {
        _env.ExistingPaths.Add(@"C:\Users\me\O'Brien dir");
        var plan = Build(new ScriptShortcut
        {
            Id = Id1, Name = "ps", Shell = ScriptShell.PowerShell, PowerShellEdition = PowerShellEdition.Auto,
            Content = "Write-Host \"Hällo $env:GREETING\"\n'it''s'",
            WorkingDirectory = @"%USERPROFILE%\O'Brien dir",
            Environment = new() { ["GREETING"] = "it's 100%", ["MY-VAR"] = "x" },
        });
        var bytes = plan.Scripts[0].Content;
        Assert.True(bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.Equal(
            "Set-Location -LiteralPath 'C:\\Users\\me\\O''Brien dir'\r\n" +
            "$env:GREETING = 'it''s 100%'\r\n" +
            "${env:MY-VAR} = 'x'\r\n" +
            "Write-Host \"Hällo $env:GREETING\"\r\n'it''s'",
            Utf8(bytes[3..]));
    }

    [Fact]
    public void Ps1_without_working_dir_has_no_set_location()
    {
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "ps", Shell = ScriptShell.PowerShell, Content = "x" });
        Assert.Equal("x", Utf8(plan.Scripts[0].Content[3..]));
    }

    [Fact]
    public void Empty_script_warns_and_still_generates()
    {
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "s", Shell = ScriptShell.Cmd, Content = "" });
        Assert.Equal(PlanWarningKind.EmptyScript, Assert.Single(plan.Warnings).Kind);
        Assert.Single(plan.Links);
        Assert.Equal("@echo off\r\nchcp 65001 >nul\r\n", Utf8(plan.Scripts[0].Content));
    }

    [Fact]
    public void Script_with_missing_working_dir_warns()
    {
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "s", Shell = ScriptShell.Cmd, Content = "x", WorkingDirectory = @"C:\nope" });
        Assert.Equal(PlanWarningKind.PathNotFound, Assert.Single(plan.Warnings).Kind);
        Assert.Equal(@"C:\nope", plan.Links[0].Descriptor.WorkingDirectory);
    }

    // ---------- general ----------

    [Fact]
    public void Disabled_and_unsupported_shortcuts_generate_nothing()
    {
        var plan = Build(
            new UrlShortcut { Id = Id1, Name = "Off", Url = "https://x.example", Enabled = false, Icon = new IconData([1]) },
            new ScriptShortcut { Id = Id2, Name = "OffScript", Content = "x", Enabled = false },
            new UnsupportedShortcut { Id = Guid.NewGuid(), Name = "Future", RawType = "workflow", Enabled = true });
        Assert.Empty(plan.Links);
        Assert.Empty(plan.Scripts);
        Assert.Empty(plan.Icons);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void Name_is_trimmed_and_keeps_case_and_unicode()
    {
        var plan = Build(new FolderShortcut { Id = Id1, Name = "  Grüße Ordner ✓ ", Path = @"C:\x" });
        Assert.Equal(Lnk("Grüße Ordner ✓"), plan.Links[0].FullPath);
    }

    [Fact]
    public void Ids_in_file_names_are_lowercase_D_format()
    {
        var plan = Build(new ScriptShortcut { Id = Id1, Name = "s", Content = "x", Icon = new IconData([1]) });
        Assert.EndsWith(Id1Text + ".cmd", plan.Scripts[0].FullPath, StringComparison.Ordinal);
        Assert.EndsWith(Id1Text + ".ico", plan.Icons[0].FullPath, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_names_first_wins()
    {
        var plan = Build(
            new FolderShortcut { Id = Id1, Name = "Same", Path = @"C:\a" },
            new FolderShortcut { Id = Id2, Name = "SAME", Path = @"C:\b" });
        Assert.Equal(Id1, Assert.Single(plan.Links).ShortcutId);
    }

    [Fact]
    public void Build_is_deterministic()
    {
        var lib = new ShortcutLibrary
        {
            Shortcuts =
            [
                new ScriptShortcut { Id = Id1, Name = "s", Shell = ScriptShell.PowerShell, Content = "x", Environment = new() { ["A"] = "1" } },
                new UrlShortcut { Id = Id2, Name = "u", Url = "https://e.example" },
            ],
        };
        var a = PlanBuilder.Build(lib, _env);
        var b = PlanBuilder.Build(lib, _env);
        Assert.Equal(a.Links, b.Links);
        Assert.Equal(a.Scripts.Select(s => Convert.ToHexString(s.Content)), b.Scripts.Select(s => Convert.ToHexString(s.Content)));
    }
}
