using System.Diagnostics;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;
using StartLauncher.Core.Templates;

namespace StartLauncher.Windows.Tests;

/// <summary>Built-in templates must be runnable as generated (§7.7 headers included).</summary>
public sealed class ScriptTemplateExecutionTests : IDisposable
{
    private readonly TempRoot _t = new();
    public void Dispose() => _t.Dispose();

    private static ScriptTemplate Get(string id) => ScriptTemplates.All.Single(t => t.Id == id);

    public static TheoryData<string> PowerShellIds()
    {
        var data = new TheoryData<string>();
        foreach (var t in ScriptTemplates.All.Where(t => t.Shell == ScriptShell.PowerShell)) data.Add(t.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(PowerShellIds))]
    public void PowerShell_template_has_no_syntax_errors(string id)
    {
        var t = Get(id);
        Directory.CreateDirectory(_t.Root);
        var file = _t.Combine(id + ".ps1");
        File.WriteAllBytes(file, ScriptFileWriter.BuildPowerShell(t.Content, @"C:\some dir", t.Environment ?? []));

        var check = "$e = $null; [void][System.Management.Automation.Language.Parser]::ParseFile('"
                    + file.Replace("'", "''") + "', [ref]$null, [ref]$e); if ($e) { $e | ForEach-Object { $_.Message }; exit 1 }";
        var (code, output) = Run(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            ["-NoProfile", "-NonInteractive", "-Command", check], _t.Root);

        Assert.True(code == 0, output);
    }

    [Fact]
    public void Git_update_template_checks_out_latest_master_and_opens_vscode()
    {
        var (clone, fakeBin, marker) = SetUpRepos();
        Git(clone, "checkout", "-q", "-b", "feature");                // we are on another branch…
        var other = _t.Combine("other");
        Git(_t.Root, "clone", "-q", _t.Combine("origin.git"), other);
        Commit(other, "second.txt");                                  // …and master moved on at origin
        Git(other, "push", "-q", "origin", "master");

        var (code, output) = RunTemplate(clone, fakeBin);

        Assert.True(code == 0, output);
        Assert.Equal("master", Git(clone, "rev-parse", "--abbrev-ref", "HEAD"));
        Assert.Equal(Git(other, "rev-parse", "HEAD"), Git(clone, "rev-parse", "HEAD"));
        Assert.Equal(clone, File.ReadAllText(marker).Trim(), ignoreCase: true); // VS Code opened in the repo
    }

    [Fact]
    public void Git_update_template_stops_and_reports_on_failure()
    {
        var (clone, fakeBin, marker) = SetUpRepos();
        var env = new[] { new KeyValuePair<string, string>("BRANCH", "no-such-branch") };

        var (code, output) = RunTemplate(clone, fakeBin, env);

        Assert.Equal(1, code);
        Assert.Contains("A git command failed", output);
        Assert.False(File.Exists(marker)); // VS Code not opened
    }

    [Fact]
    public void Git_update_template_reports_missing_vscode()
    {
        var (clone, fakeBin, marker) = SetUpRepos();
        // The real PATH minus every folder that provides "code" (git needs its own folders to fetch).
        var withoutCode = string.Join(';', (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Where(d => d.Length > 0 && !File.Exists(Path.Combine(d, "code.cmd")) && !File.Exists(Path.Combine(d, "code.exe"))
                        && !File.Exists(Path.Combine(d, "code"))));

        var (code, output) = RunTemplate(clone, fakeBin, path: withoutCode);

        Assert.Equal(1, code);
        Assert.Contains("VS Code could not be started", output);
        Assert.False(File.Exists(marker));
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Bare origin with one commit on master, a clone of it, and a stub code.cmd that records its cwd.</summary>
    private (string Clone, string FakeBin, string Marker) SetUpRepos()
    {
        Directory.CreateDirectory(_t.Root);
        Git(_t.Root, "init", "-q", "--bare", "-b", "master", _t.Combine("origin.git"));
        var seed = _t.Combine("seed");
        Git(_t.Root, "init", "-q", "-b", "master", seed);
        Commit(seed, "first.txt");
        Git(seed, "remote", "add", "origin", _t.Combine("origin.git"));
        Git(seed, "push", "-q", "origin", "master");

        var clone = _t.Combine("my repo ü");                         // spaces and Unicode (NFR-08)
        Git(_t.Root, "clone", "-q", _t.Combine("origin.git"), clone);

        var fakeBin = _t.Combine("bin");
        Directory.CreateDirectory(fakeBin);
        var marker = _t.Combine("code-called.txt");
        File.WriteAllText(Path.Combine(fakeBin, "code.cmd"), $"@echo %CD%> \"{marker}\"\r\n");
        return (clone, fakeBin, marker);
    }

    private (int Code, string Output) RunTemplate(string clone, string fakeBin,
        IEnumerable<KeyValuePair<string, string>>? env = null, string? path = null)
    {
        var t = Get("git-update-open-vscode");
        var script = _t.Combine("update.cmd");
        File.WriteAllBytes(script, ScriptFileWriter.BuildCmd(t.Content, clone, env ?? t.Environment ?? []));
        return Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/c", script], _t.Root,
            path: path ?? fakeBin + ";" + Environment.GetEnvironmentVariable("PATH"));
    }

    private void Commit(string repo, string file)
    {
        File.WriteAllText(Path.Combine(repo, file), file);
        Git(repo, "add", file);
        Git(repo, "-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", file);
    }

    private static string Git(string cwd, params string[] args)
    {
        var (code, output) = Run("git", args, cwd);
        Assert.True(code == 0, $"git {string.Join(' ', args)}: {output}");
        return output.Trim();
    }

    private static (int Code, string Output) Run(string exe, IEnumerable<string> args, string cwd, string? path = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true, // "pause" reads EOF instead of waiting
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (path is not null) psi.Environment["PATH"] = path;
        using var p = Process.Start(psi)!;
        p.StandardInput.Close();
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(60_000)) { p.Kill(true); throw new TimeoutException($"{exe} timed out"); }
        return (p.ExitCode, stdout.Result + stderr.Result);
    }
}
