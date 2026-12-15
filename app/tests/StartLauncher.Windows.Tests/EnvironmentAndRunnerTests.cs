using System.Diagnostics;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;
using StartLauncher.Windows.AppsFolder;
using StartLauncher.Windows.Launching;
using Xunit.Abstractions;

namespace StartLauncher.Windows.Tests;

public class WindowsGenerationEnvironmentTests
{
    private readonly WindowsGenerationEnvironment _env = new(new StartLauncher.Core.AppPaths(@"C:\x\local", @"C:\x\sm"));

    [Fact]
    public void Machine_facts_are_real()
    {
        Assert.True(File.Exists(Path.Combine(_env.SystemRoot, "explorer.exe")));
        Assert.True(Directory.Exists(_env.UserProfile));
        Assert.Equal(Environment.ExpandEnvironmentVariables("%USERPROFILE%\\x"), _env.Expand("%USERPROFILE%\\x"));
        Assert.Equal("%NOT_A_REAL_VAR_123%", _env.Expand("%NOT_A_REAL_VAR_123%"));
        Assert.True(_env.PathExists(_env.SystemRoot));
        Assert.True(_env.PathExists(Path.Combine(_env.SystemRoot, "explorer.exe")));
        Assert.False(_env.PathExists(@"C:\definitely\not\here.exe"));
        Assert.False(_env.PathExists(""));
    }

    [Fact]
    public void PowerShell_resolution_follows_7_6()
    {
        var windows = _env.ResolvePowerShell(PowerShellEdition.Windows);
        Assert.Equal(Path.Combine(_env.SystemRoot, "System32", "WindowsPowerShell", "v1.0", "powershell.exe"), windows.ExePath);
        Assert.False(windows.PwshMissingFallback);

        var pwsh = WindowsGenerationEnvironment.FindPwsh();
        var auto = _env.ResolvePowerShell(PowerShellEdition.Auto);
        var explicitPwsh = _env.ResolvePowerShell(PowerShellEdition.Pwsh);
        Assert.False(auto.PwshMissingFallback);
        if (pwsh is null)
        {
            Assert.Equal(windows.ExePath, auto.ExePath);
            Assert.True(explicitPwsh.PwshMissingFallback);
        }
        else
        {
            Assert.Equal(pwsh, auto.ExePath);
            Assert.Equal(pwsh, explicitPwsh.ExePath);
            Assert.False(explicitPwsh.PwshMissingFallback);
        }
        Assert.Same(auto, _env.ResolvePowerShell(PowerShellEdition.Auto)); // cached
    }

    [Fact]
    public void PngToIco_is_cached_and_deterministic()
    {
        var png = Samples.Png();
        var a = _env.PngToIco(png);
        Assert.Same(a, _env.PngToIco((byte[])png.Clone()));
        Assert.True(a.AsSpan().SequenceEqual(new WindowsGenerationEnvironment(_env.Paths).PngToIco(png)));
    }
}

public class TestRunnerTests : IDisposable
{
    private readonly RegenFixture _f = new();
    public void Dispose() => _f.Dispose();

    private async Task<TestRunResult> Run(Shortcut s)
    {
        _f.Library.Shortcuts.Add(s);
        var outcome = _f.Regenerate();
        Assert.True(outcome.Result.Success);
        return await TestRunner.RunAsync(s, outcome.Plan);
    }

    [Fact]
    public async Task Cmd_script_exit_code_zero_is_finished()
    {
        var r = await Run(new ScriptShortcut { Id = Guid.NewGuid(), Name = "ok", Content = "exit /b 0", WindowStyle = WindowStyle.Minimized });
        Assert.Equal(TestRunOutcome.Finished, r.Outcome);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal("Finished (exit code 0)", r.Message);
    }

    [Fact]
    public async Task Cmd_script_nonzero_exit_code_is_failed_and_env_and_wd_apply()
    {
        var wd = Directory.CreateDirectory(Path.Combine(_f.Temp.Root, "wörk dir")).FullName;
        var r = await Run(new ScriptShortcut
        {
            Id = Guid.NewGuid(), Name = "fail", WindowStyle = WindowStyle.Minimized, WorkingDirectory = wd,
            Environment = new() { ["SL_CODE"] = "7" },
            Content = "echo %CD%> out.txt\r\necho Grüße ✓ 日本> uni.txt\r\nexit /b %SL_CODE%",
        });
        Assert.Equal(TestRunOutcome.Failed, r.Outcome);
        Assert.Equal(7, r.ExitCode);
        Assert.Equal("Failed (exit code 7)", r.Message);
        Assert.Equal(wd, File.ReadAllText(Path.Combine(wd, "out.txt")).Trim());
        // §16 spike 3: chcp 65001 + UTF-8 .cmd handles non-ASCII paths and output.
        Assert.Equal("Grüße ✓ 日本", File.ReadAllText(Path.Combine(wd, "uni.txt")).Trim());
    }

    [Fact]
    public async Task PowerShell_script_reports_exit_code_and_unicode_works()
    {
        var wd = Directory.CreateDirectory(Path.Combine(_f.Temp.Root, "ps dir ✓")).FullName;
        var r = await Run(new ScriptShortcut
        {
            Id = Guid.NewGuid(), Name = "ps", Shell = ScriptShell.PowerShell, PowerShellEdition = PowerShellEdition.Windows,
            WindowStyle = WindowStyle.Minimized, WorkingDirectory = wd, Environment = new() { ["GREETING"] = "Grüße" },
            Content = "Set-Content -LiteralPath (Join-Path (Get-Location) 'out.txt') -Value $env:GREETING -Encoding UTF8\nexit 3",
        });
        Assert.Equal(TestRunOutcome.Failed, r.Outcome);
        Assert.Equal(3, r.ExitCode);
        Assert.Equal("Grüße", File.ReadAllText(Path.Combine(wd, "out.txt")).Trim());
    }

    [Fact]
    public async Task Launching_the_generated_lnk_runs_the_script_with_quoted_paths_and_arguments()
    {
        // The scripts folder lives under "Local Data" (with a space); arguments contain quotes.
        var wd = Directory.CreateDirectory(Path.Combine(_f.Temp.Root, "lnk wd ✓")).FullName;
        var s = new ScriptShortcut
        {
            Id = Guid.NewGuid(), Name = "lnk launch", WindowStyle = WindowStyle.Minimized, WorkingDirectory = wd,
            Arguments = "\"arg one\" two", Content = "echo %~1^|%2> args.txt",
        };
        _f.Library.Shortcuts.Add(s);
        Assert.True(_f.Regenerate().Result.Success);

        using (Process.Start(new ProcessStartInfo(_f.Lnk("lnk launch")) { UseShellExecute = true })) { }
        var file = Path.Combine(wd, "args.txt");
        for (int i = 0; i < 100 && !File.Exists(file); i++) await Task.Delay(100);
        await Task.Delay(200);
        Assert.Equal("arg one|two", File.ReadAllText(file).Trim());
    }

    [Fact]
    public async Task Missing_script_file_is_a_start_error()
    {
        var s = new ScriptShortcut { Id = Guid.NewGuid(), Name = "x", Content = "exit /b 0" };
        _f.Library.Shortcuts.Add(s);
        var plan = _f.Service.BuildPlan(_f.Library); // not applied: no script on disk
        var r = await TestRunner.RunAsync(s, plan);
        Assert.Equal(TestRunOutcome.StartError, r.Outcome);
        Assert.Contains("Script file not found", r.Message);
    }

    [Fact]
    public async Task Missing_path_is_a_start_error()
    {
        var r = await Run(new FileShortcut { Id = Guid.NewGuid(), Name = "nope", Path = @"C:\definitely\not\here.txt" });
        Assert.Equal(TestRunOutcome.StartError, r.Outcome);
        Assert.Contains("not found", r.Message);
    }

    [Fact]
    public async Task Disabled_shortcut_cannot_be_tested()
    {
        var s = new FolderShortcut { Id = Guid.NewGuid(), Name = "off", Path = "%TEMP%", Enabled = false };
        var r = await Run(s);
        Assert.Equal(TestRunOutcome.StartError, r.Outcome);
    }
}

public class AppsFolderTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Enumerates_start_entries_in_background()
    {
        using var temp = new TempRoot();
        var sw = Stopwatch.StartNew();
        var names = await new AppsFolderEnumerator(temp.Paths).EnumerateAsync();
        sw.Stop();
        var msg = $"shell:AppsFolder: {names.Count} names in {sw.ElapsedMilliseconds} ms";
        output.WriteLine(msg);
        Console.WriteLine(msg);
        Assert.NotEmpty(names);
        Assert.DoesNotContain(names, n => string.Equals(n, "STARTLAUNCHER", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
