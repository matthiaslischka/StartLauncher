using System.Diagnostics;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;
using StartLauncher.Windows.Regenerator;
using StartLauncher.Windows.ShellLink;
using Xunit.Abstractions;

namespace StartLauncher.Windows.Tests;

public class RegeneratorTests : IDisposable
{
    private readonly RegenFixture _f = new();
    private readonly ITestOutputHelper _out;

    public RegeneratorTests(ITestOutputHelper output) => _out = output;
    public void Dispose() => _f.Dispose();

    private static readonly Guid UrlId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid CmdId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid PsId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid AppId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid FolderId = Guid.Parse("55555555-5555-4555-8555-555555555555");

    private void AddSampleShortcuts()
    {
        _f.Library.Shortcuts.AddRange(
        [
            new UrlShortcut { Id = UrlId, Name = "Taskboard", Url = "https://example.com/board" },
            new ScriptShortcut { Id = CmdId, Name = "pull repo", Content = "git pull\ngit status", WorkingDirectory = "%TEMP%",
                Environment = new() { ["GIT_TERMINAL_PROMPT"] = "0" }, KeepOpen = true },
            new ScriptShortcut { Id = PsId, Name = "Grüße PS ✓", Shell = ScriptShell.PowerShell, PowerShellEdition = PowerShellEdition.Auto,
                Content = "Write-Host 'Hällo'", Icon = new IconData(Samples.Png()) },
            new ApplicationShortcut { Id = AppId, Name = "Notepad Admin", Path = @"%SystemRoot%\System32\notepad.exe",
                Arguments = "\"C:\\some file.txt\"", RunAsAdmin = true, WindowStyle = WindowStyle.Minimized },
            new FolderShortcut { Id = FolderId, Name = "Temp Folder", Path = "%TEMP%" },
        ]);
    }

    private T Get<T>(Guid id) where T : Shortcut => (T)_f.Library.Shortcuts.Single(s => s.Id == id);

    [Fact]
    public void First_run_creates_all_artifacts()
    {
        AddSampleShortcuts();
        var outcome = _f.Regenerate();
        Assert.True(outcome.Result.Success, string.Join("\n", outcome.Result.Errors));

        var expected = new SortedSet<string>(StringComparer.Ordinal)
        {
            Rel(_f.Lnk("Taskboard")), Rel(_f.Lnk("pull repo")), Rel(_f.Lnk("Grüße PS ✓")), Rel(_f.Lnk("Notepad Admin")),
            Rel(_f.Lnk("Temp Folder")),
            Rel(_f.Script(CmdId, ".cmd")), Rel(_f.Script(PsId, ".ps1")),
            Rel(_f.Icon(PsId)), Rel(Path.Combine(_f.Temp.Paths.IconsDir, "_url.ico")),
        };
        Assert.Equal(expected, _f.Snapshot());
        Assert.Equal(9, outcome.Result.Written);

        // Every .lnk on disk matches its planned descriptor.
        foreach (var link in outcome.Plan.Links)
            Assert.True(link.Descriptor.Matches(ShellLinkFile.Read(link.FullPath)), link.FullPath);
        Assert.True(ShellLinkFile.Read(_f.Lnk("Notepad Admin")).RunAsAdmin);
    }

    private string Rel(string full) => Path.GetRelativePath(_f.Temp.Root, full);

    [Fact]
    public void Second_run_writes_nothing_and_keeps_timestamps()
    {
        AddSampleShortcuts();
        _f.Regenerate();
        var before = _f.Timestamps();
        Thread.Sleep(50);

        var outcome = _f.Regenerate();

        Assert.True(outcome.Result.Success);
        Assert.Equal(0, outcome.Result.Written);
        Assert.Equal(0, outcome.Result.Deleted);
        Assert.Equal(0, outcome.Result.Renamed);
        Assert.Equal(9, outcome.Result.Unchanged);
        Assert.Equal(before, _f.Timestamps());
    }

    [Fact]
    public void Editing_one_shortcut_rewrites_only_its_artifacts()
    {
        AddSampleShortcuts();
        _f.Regenerate();
        var before = _f.Timestamps();
        Thread.Sleep(50);

        Get<ScriptShortcut>(CmdId).Content = "git fetch";
        var outcome = _f.Regenerate();

        Assert.Equal(1, outcome.Result.Written); // the .cmd only; the .lnk descriptor is unchanged
        var after = _f.Timestamps();
        foreach (var (file, ts) in before)
        {
            if (file == _f.Script(CmdId, ".cmd")) Assert.NotEqual(ts, after[file]);
            else Assert.Equal(ts, after[file]);
        }
    }

    [Fact]
    public void Rename_leaves_no_orphaned_lnk()
    {
        AddSampleShortcuts();
        _f.Regenerate();
        Get<UrlShortcut>(UrlId).Name = "Team Board";
        var outcome = _f.Regenerate();
        Assert.True(outcome.Result.Success);
        Assert.False(File.Exists(_f.Lnk("Taskboard")));
        Assert.True(File.Exists(_f.Lnk("Team Board")));
        Assert.Equal(1, outcome.Result.Deleted);
        Assert.Equal(5, Directory.GetFiles(_f.Temp.Paths.StartMenuOwnedDir).Length);
    }

    [Fact]
    public void Case_only_rename_changes_on_disk_case()
    {
        _f.Library.Shortcuts.Add(new UrlShortcut { Id = UrlId, Name = "taskboard", Url = "https://example.com" });
        _f.Regenerate();
        Assert.Equal(["taskboard.lnk"], Directory.GetFiles(_f.Temp.Paths.StartMenuOwnedDir).Select(Path.GetFileName));

        Get<UrlShortcut>(UrlId).Name = "Taskboard";
        var outcome = _f.Regenerate();

        Assert.True(outcome.Result.Success, string.Join("\n", outcome.Result.Errors));
        Assert.Equal(1, outcome.Result.Renamed);
        Assert.Equal(0, outcome.Result.Deleted);
        Assert.Equal(["Taskboard.lnk"], Directory.GetFiles(_f.Temp.Paths.StartMenuOwnedDir).Select(Path.GetFileName));
        Assert.Equal(0, _f.Regenerate().Result.Renamed);
    }

    [Fact]
    public void Deleted_lnk_is_restored_edited_script_reset_foreign_file_and_folder_removed()
    {
        AddSampleShortcuts();
        _f.Regenerate();
        var cmd = _f.Script(CmdId, ".cmd");
        var original = File.ReadAllBytes(cmd);

        File.Delete(_f.Lnk("Taskboard"));
        File.WriteAllText(cmd, "echo hacked");
        File.WriteAllText(Path.Combine(_f.Temp.Paths.StartMenuOwnedDir, "foreign.lnk"), "x");
        File.WriteAllText(Path.Combine(_f.Temp.Paths.IconsDir, "foreign.txt"), "x");
        var sub = Directory.CreateDirectory(Path.Combine(_f.Temp.Paths.ScriptsDir, "subfolder", "deeper"));
        File.WriteAllText(Path.Combine(sub.FullName, "f.txt"), "x");
        var ro = Path.Combine(_f.Temp.Paths.ScriptsDir, "readonly.cmd");
        File.WriteAllText(ro, "x");
        File.SetAttributes(ro, FileAttributes.ReadOnly);

        var outcome = _f.Regenerate();

        Assert.True(outcome.Result.Success, string.Join("\n", outcome.Result.Errors));
        Assert.True(File.Exists(_f.Lnk("Taskboard")));
        Assert.Equal(original, File.ReadAllBytes(cmd));
        Assert.False(File.Exists(Path.Combine(_f.Temp.Paths.StartMenuOwnedDir, "foreign.lnk")));
        Assert.False(File.Exists(Path.Combine(_f.Temp.Paths.IconsDir, "foreign.txt")));
        Assert.False(Directory.Exists(Path.Combine(_f.Temp.Paths.ScriptsDir, "subfolder")));
        Assert.False(File.Exists(ro));
        Assert.Equal(2, outcome.Result.Written);
        Assert.Equal(4, outcome.Result.Deleted);
    }

    [Fact]
    public void Externally_modified_lnk_is_rewritten()
    {
        AddSampleShortcuts();
        _f.Regenerate();
        var path = _f.Lnk("Notepad Admin");
        var d = ShellLinkFile.Read(path);
        ShellLinkFile.Write(path, d with { RunAsAdmin = false, Arguments = "other" });

        var outcome = _f.Regenerate();
        Assert.Equal(1, outcome.Result.Written);
        var read = ShellLinkFile.Read(path);
        Assert.True(read.RunAsAdmin);
        Assert.Equal("\"C:\\some file.txt\"", read.Arguments);
    }

    [Fact]
    public void Corrupt_lnk_is_rewritten()
    {
        AddSampleShortcuts();
        _f.Regenerate();
        File.WriteAllText(_f.Lnk("Taskboard"), "not a shell link");
        var outcome = _f.Regenerate();
        Assert.True(outcome.Result.Success);
        Assert.Equal(1, outcome.Result.Written);
        Assert.Equal(@"https://example.com/board", ShellLinkFile.Read(_f.Lnk("Taskboard")).Arguments.Trim('"'));
    }

    [Fact]
    public void Disabling_removes_only_that_shortcuts_artifacts()
    {
        AddSampleShortcuts();
        _f.Regenerate();
        var before = _f.Snapshot();
        var stamps = _f.Timestamps();

        Get<ScriptShortcut>(PsId).Enabled = false;
        var outcome = _f.Regenerate();

        var removed = before.Except(_f.Snapshot()).ToList();
        Assert.Equal(new[] { Rel(_f.Lnk("Grüße PS ✓")), Rel(_f.Script(PsId, ".ps1")), Rel(_f.Icon(PsId)) }.Order(),
            removed.Order());
        Assert.Equal(3, outcome.Result.Deleted);
        Assert.Equal(0, outcome.Result.Written);
        foreach (var (file, ts) in _f.Timestamps()) Assert.Equal(stamps[file], ts);
    }

    [Fact]
    public void Deleting_last_url_shortcut_removes_default_url_icon_and_empty_library_empties_folders()
    {
        AddSampleShortcuts();
        _f.Regenerate();
        _f.Library.Shortcuts.RemoveAll(s => s.Id == UrlId);
        _f.Regenerate();
        Assert.False(File.Exists(Path.Combine(_f.Temp.Paths.IconsDir, "_url.ico")));

        _f.Library.Shortcuts.Clear();
        var outcome = _f.Regenerate();
        Assert.True(outcome.Result.Success);
        Assert.Empty(_f.Snapshot());
        Assert.All(_f.Temp.Paths.OwnedDirs, d => Assert.True(Directory.Exists(d)));
    }

    [Fact]
    public void Locked_file_is_reported_and_others_continue()
    {
        AddSampleShortcuts();
        _f.Regenerate();
        var cmd = _f.Script(CmdId, ".cmd");
        var foreign = Path.Combine(_f.Temp.Paths.IconsDir, "locked-foreign.bin");
        File.WriteAllText(foreign, "x");

        Get<ScriptShortcut>(CmdId).Content = "changed";
        Get<ScriptShortcut>(PsId).Content = "changed too";
        Get<UrlShortcut>(UrlId).Name = "Renamed Board";

        RegenerationOutcome outcome;
        using (new FileStream(cmd, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (new FileStream(foreign, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            outcome = _f.Regenerate();
        }

        _out.WriteLine(string.Join("\n", outcome.Result.Errors));
        Assert.Equal(2, outcome.Result.Errors.Count);
        Assert.Contains(outcome.Result.Errors, e => e.Path == cmd);
        Assert.Contains(outcome.Result.Errors, e => e.Path == foreign);
        Assert.Contains("changed too", File.ReadAllText(_f.Script(PsId, ".ps1")));
        Assert.True(File.Exists(_f.Lnk("Renamed Board")));
        Assert.False(File.Exists(_f.Lnk("Taskboard")));
        // No temp files are left behind.
        Assert.DoesNotContain(Directory.GetFiles(_f.Temp.Paths.ScriptsDir), p => p.EndsWith(".tmp"));

        // Once unlocked, the next run converges.
        var next = _f.Regenerate();
        Assert.True(next.Result.Success);
        Assert.Contains("changed", File.ReadAllText(cmd));
        Assert.False(File.Exists(foreign));
    }

    [Fact]
    public void Script_lnk_runs_cmd_with_quoted_script_path()
    {
        AddSampleShortcuts();
        var outcome = _f.Regenerate();
        var d = ShellLinkFile.Read(_f.Lnk("pull repo"));
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "cmd.exe"), d.TargetPath, ignoreCase: true);
        Assert.Equal($"/d /k \"\"{_f.Script(CmdId, ".cmd")}\"\"", d.Arguments);
        Assert.Equal(Path.GetTempPath().TrimEnd('\\'), d.WorkingDirectory!.TrimEnd('\\'), ignoreCase: true);
        Assert.DoesNotContain(outcome.Warnings, w => w.ShortcutId == CmdId);
    }

    [Fact]
    public void Performance_200_unchanged_shortcuts()
    {
        for (int i = 0; i < 200; i++)
        {
            var id = Guid.NewGuid();
            _f.Library.Shortcuts.Add((i % 4) switch
            {
                0 => new UrlShortcut { Id = id, Name = $"Url {i:000}", Url = $"https://example.com/{i}" },
                1 => new ScriptShortcut { Id = id, Name = $"Script {i:000}", Content = $"echo {i}", WorkingDirectory = "%TEMP%" },
                2 => new ApplicationShortcut { Id = id, Name = $"App {i:000}", Path = @"%SystemRoot%\System32\notepad.exe", Arguments = $"{i}.txt" },
                _ => new FolderShortcut { Id = id, Name = $"Folder {i:000}", Path = "%TEMP%", Icon = i % 20 == 3 ? new IconData(Samples.Png(64, (byte)i)) : null },
            });
        }
        var first = _f.Regenerate();
        Assert.True(first.Result.Success);

        _f.Regenerate(); // warm-up (JIT, COM, caches)
        var timings = new List<double>();
        for (int run = 0; run < 3; run++)
        {
            var sw = Stopwatch.StartNew();
            var outcome = _f.Regenerate();
            sw.Stop();
            Assert.Equal(0, outcome.Result.Written);
            Assert.Equal(0, outcome.Result.Deleted);
            timings.Add(sw.Elapsed.TotalMilliseconds);
        }

        var plan = _f.Service.BuildPlan(_f.Library);
        var swApply = Stopwatch.StartNew();
        Regenerator.Regenerator.Apply(plan, _f.Temp.Paths);
        swApply.Stop();

        var msg = $"200 unchanged shortcuts: full regenerate {string.Join(" / ", timings.Select(t => $"{t:F0} ms"))}; apply only {swApply.Elapsed.TotalMilliseconds:F0} ms (target ≤ 300 ms)";
        _out.WriteLine(msg);
        Console.WriteLine(msg);
        Assert.True(timings.Min() < 1000, msg);
    }
}
