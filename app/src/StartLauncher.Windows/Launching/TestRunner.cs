using System.ComponentModel;
using System.Diagnostics;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;

namespace StartLauncher.Windows.Launching;

public enum TestRunOutcome
{
    /// <summary>Non-script shortcut was started via ShellExecute (no exit code is awaited).</summary>
    Started,
    /// <summary>Script finished with exit code 0.</summary>
    Finished,
    /// <summary>Script finished with a non-zero exit code.</summary>
    Failed,
    /// <summary>The process could not be started (missing file, UAC cancelled, ...).</summary>
    StartError,
}

public sealed record TestRunResult(TestRunOutcome Outcome, int? ExitCode, string Message)
{
    public static TestRunResult StartFailed(string message) => new(TestRunOutcome.StartError, null, message);
}

/// <summary>
/// Test-run (§10.3). Uses the same executable and arguments as the generated .lnk, i.e. the
/// <see cref="LinkDescriptor"/> from the plan. Script shortcuts need their script file on disk, so regenerate
/// (save) before testing; the runner reports a StartError otherwise.
/// </summary>
public static class TestRunner
{
    /// <summary>Looks up the shortcut's link in <paramref name="plan"/> and runs it.</summary>
    public static Task<TestRunResult> RunAsync(Shortcut shortcut, GenerationPlan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        ArgumentNullException.ThrowIfNull(plan);
        var link = plan.Links.FirstOrDefault(l => l.ShortcutId == shortcut.Id);
        if (link is null)
            return Task.FromResult(TestRunResult.StartFailed(shortcut.Enabled
                ? "This shortcut is not generated (unsupported type or invalid)."
                : "This shortcut is disabled and has no generated launcher."));
        var script = shortcut is ScriptShortcut
            ? plan.Scripts.FirstOrDefault(s => s.ShortcutId == shortcut.Id)?.FullPath
            : null;
        return RunAsync(shortcut, link.Descriptor, script, cancellationToken);
    }

    /// <summary>
    /// Scripts: start the process, await exit, report Finished/Failed with the exit code.
    /// Other types: ShellExecute the target and return Started.
    /// </summary>
    /// <param name="scriptFile">For scripts, the generated script path that must exist.</param>
    public static async Task<TestRunResult> RunAsync(Shortcut shortcut, LinkDescriptor descriptor, string? scriptFile = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        ArgumentNullException.ThrowIfNull(descriptor);

        var psi = new ProcessStartInfo
        {
            FileName = descriptor.TargetPath,
            // Launching a .lnk expands %VAR% in its arguments (verified on Windows 11); ShellExecute of the
            // target does not, so expand here to behave like the Start Menu entry.
            Arguments = Environment.ExpandEnvironmentVariables(descriptor.Arguments ?? ""),
            UseShellExecute = true,
            WindowStyle = descriptor.ShowCmd == ShowCmd.MinNoActive ? ProcessWindowStyle.Minimized : ProcessWindowStyle.Normal,
        };
        if (!string.IsNullOrEmpty(descriptor.WorkingDirectory))
            psi.WorkingDirectory = descriptor.WorkingDirectory;
        if (descriptor.RunAsAdmin)
            psi.Verb = "runas";

        if (shortcut is ScriptShortcut)
        {
            if (!File.Exists(descriptor.TargetPath))
                return TestRunResult.StartFailed($"Shell not found: {descriptor.TargetPath}");
            if (scriptFile is not null && !File.Exists(scriptFile))
                return TestRunResult.StartFailed($"Script file not found: {scriptFile}. Save (regenerate) before testing.");
            if (!string.IsNullOrEmpty(psi.WorkingDirectory) && !Directory.Exists(psi.WorkingDirectory))
                return TestRunResult.StartFailed($"Working directory not found: {psi.WorkingDirectory}");

            Process? process;
            try { process = Process.Start(psi); }
            catch (Exception ex) { return TestRunResult.StartFailed(Describe(ex)); }
            if (process is null) return TestRunResult.StartFailed("The process could not be started.");
            using (process)
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                var code = process.ExitCode;
                return code == 0
                    ? new TestRunResult(TestRunOutcome.Finished, 0, "Finished (exit code 0)")
                    : new TestRunResult(TestRunOutcome.Failed, code, $"Failed (exit code {code})");
            }
        }

        // url / application / file / folder: ShellExecute like the .lnk would. Report missing paths up front,
        // because ShellExecute of a missing target can otherwise surface as a shell dialog.
        if (shortcut is ApplicationShortcut or FileShortcut or FolderShortcut || (shortcut is UrlShortcut u && !string.IsNullOrWhiteSpace(u.BrowserPath)))
        {
            if (!File.Exists(descriptor.TargetPath) && !Directory.Exists(descriptor.TargetPath))
                return TestRunResult.StartFailed($"Path not found: {descriptor.TargetPath}");
        }
        if (!string.IsNullOrEmpty(psi.WorkingDirectory) && !Directory.Exists(psi.WorkingDirectory))
            return TestRunResult.StartFailed($"Working directory not found: {psi.WorkingDirectory}");
        try
        {
            using var p = Process.Start(psi);
            return new TestRunResult(TestRunOutcome.Started, null, "Started");
        }
        catch (Exception ex)
        {
            return TestRunResult.StartFailed(Describe(ex));
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        Win32Exception { NativeErrorCode: 1223 } => "Cancelled (the elevation prompt was dismissed).",
        Win32Exception w => w.Message,
        _ => ex.Message,
    };
}
