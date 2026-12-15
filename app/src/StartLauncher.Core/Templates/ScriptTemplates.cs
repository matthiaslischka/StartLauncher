using StartLauncher.Core.Model;

namespace StartLauncher.Core.Templates;

/// <summary>
/// A built-in starting point for a script shortcut. Applying a template only fills in the editor's
/// fields; nothing about the template is stored in the library (every value is still explicit, D14).
/// </summary>
public sealed record ScriptTemplate(
    string Id,
    string Category,
    string Title,
    string Description,
    ScriptShell Shell,
    string SuggestedName,
    string Content,
    string? WorkingDirectory = null,
    IReadOnlyList<KeyValuePair<string, string>>? Environment = null,
    bool KeepOpen = false,
    WindowStyle WindowStyle = WindowStyle.Normal,
    bool RunAsAdmin = false)
{
    public string ShellLabel => Shell == ScriptShell.PowerShell ? "PowerShell" : "CMD";

    /// <summary>Copies the template's values onto <paramref name="target"/> (id, name, enabled and icon are kept).</summary>
    public void ApplyTo(ScriptShortcut target)
    {
        target.Shell = Shell;
        target.PowerShellEdition = Shell == ScriptShell.PowerShell ? PowerShellEdition.Auto : null;
        target.Content = Content;
        target.Arguments = "";
        target.WorkingDirectory = WorkingDirectory;
        target.Environment = (Environment ?? []).ToDictionary(kv => kv.Key, kv => kv.Value);
        target.WindowStyle = WindowStyle;
        target.KeepOpen = KeepOpen;
        target.RunAsAdmin = RunAsAdmin;
        target.LoadProfile = false;
    }
}

/// <summary>The built-in template catalog (FR-08, pulled forward from 1.1).</summary>
public static class ScriptTemplates
{
    private const string RepoPlaceholder = @"%USERPROFILE%\source\repos\my-repo";

    private static string Lines(string text) => text.ReplaceLineEndings("\r\n");

    private static KeyValuePair<string, string> Env(string key, string value) => new(key, value);

    public static IReadOnlyList<ScriptTemplate> All { get; } =
    [
        new(
            Id: "git-update-open-vscode",
            Category: "Git",
            Title: "Update to latest branch and open VS Code",
            Description: "Fetches, checks out the branch in BRANCH (master), fast-forwards it to origin and opens the "
                + "folder in VS Code. Set the working directory to your repository; change BRANCH to main if needed. "
                + "If a git step fails, the window stays open so you can read why.",
            Shell: ScriptShell.Cmd,
            SuggestedName: "update my-repo",
            WorkingDirectory: RepoPlaceholder,
            Environment: [Env("BRANCH", "master")],
            Content: Lines("""
                git fetch --prune origin || goto :fail
                git checkout %BRANCH% || goto :fail
                git pull --ff-only origin %BRANCH% || goto :fail
                rem "call" is required: code is itself a .cmd file and would not return otherwise.
                rem The redirects stop VS Code from inheriting this console, so the window closes right away.
                call code . <nul >nul 2>&1 || goto :nocode
                exit /b 0

                :fail
                echo.
                echo A git command failed - uncommitted changes or a diverged branch? See the output above.
                pause
                exit /b 1

                :nocode
                echo.
                echo VS Code could not be started. Is "code" on the PATH?
                pause
                exit /b 1
                """)),

        new(
            Id: "git-status",
            Category: "Git",
            Title: "Status and recent commits",
            Description: "Shows git status and the last 15 commits of the repository in the working directory. "
                + "The window stays open.",
            Shell: ScriptShell.Cmd,
            SuggestedName: "status my-repo",
            WorkingDirectory: RepoPlaceholder,
            KeepOpen: true,
            Content: Lines("""
                git status
                echo.
                git log --oneline --graph --decorate -15
                """)),

        new(
            Id: "git-fetch-open-gitextensions",
            Category: "Git",
            Title: "Fetch and prune all, then open Git Extensions",
            Description: "Fetches every remote of the repository in the working directory, removes remote-tracking "
                + "branches that no longer exist, and opens the repository in Git Extensions. "
                + "If a step fails, the window stays open so you can read why.",
            Shell: ScriptShell.Cmd,
            SuggestedName: "gitex my-repo",
            WorkingDirectory: RepoPlaceholder,
            WindowStyle: WindowStyle.Minimized,
            Content: Lines("""
                git fetch --all --prune --progress || goto :fail
                start "" gitextensions browse "%CD%" || goto :nogitext
                exit /b 0

                :fail
                echo.
                echo git fetch failed. See the output above.
                pause
                exit /b 1

                :nogitext
                echo.
                echo Git Extensions could not be started. Is it installed?
                pause
                exit /b 1
                """)),

        new(
            Id: "git-pull-all",
            Category: "Git",
            Title: "Pull every repository in a folder",
            Description: "Fast-forwards every Git repository directly inside the working directory and lists the "
                + "ones that failed. The window stays open.",
            Shell: ScriptShell.PowerShell,
            SuggestedName: "pull all repos",
            WorkingDirectory: @"%USERPROFILE%\source\repos",
            KeepOpen: true,
            Content: Lines("""
                $failed = @()
                Get-ChildItem -Directory | Where-Object { Test-Path (Join-Path $_.FullName '.git') } | ForEach-Object {
                    Write-Host "==> $($_.Name)" -ForegroundColor Cyan
                    git -C $_.FullName pull --ff-only
                    if ($LASTEXITCODE -ne 0) { $failed += $_.Name }
                }
                Write-Host ''
                if ($failed.Count -gt 0) {
                    Write-Host "Failed: $($failed -join ', ')" -ForegroundColor Red
                } else {
                    Write-Host 'All repositories are up to date.' -ForegroundColor Green
                }
                """)),

        new(
            Id: "dev-server",
            Category: "Development",
            Title: "Start dev server and open the browser",
            Description: "Opens http://localhost:PORT in your browser and runs \"npm run dev\" in this window "
                + "(Ctrl+C stops it). Refresh the browser if the server needs a moment to start.",
            Shell: ScriptShell.PowerShell,
            SuggestedName: "dev my-web-app",
            WorkingDirectory: @"%USERPROFILE%\source\repos\my-web-app",
            Environment: [Env("PORT", "3000")],
            Content: Lines("""
                Start-Process "http://localhost:$env:PORT"
                npm run dev
                """)),

        new(
            Id: "docker-compose-up",
            Category: "Development",
            Title: "Start a Docker Compose project",
            Description: "Runs \"docker compose up -d\" in the working directory and shows the containers. "
                + "The window stays open.",
            Shell: ScriptShell.Cmd,
            SuggestedName: "compose up my-project",
            WorkingDirectory: RepoPlaceholder,
            KeepOpen: true,
            Content: Lines("""
                docker compose up -d || goto :fail
                docker compose ps
                exit /b 0

                :fail
                echo.
                echo docker compose failed. Is Docker Desktop running?
                exit /b 1
                """)),

        new(
            Id: "workday",
            Category: "Productivity",
            Title: "Start my workday (open sites and apps)",
            Description: "Opens a list of websites in your default browser and starts a list of programs. "
                + "Edit the two lists at the top of the script.",
            Shell: ScriptShell.PowerShell,
            SuggestedName: "workday",
            Content: Lines("""
                $sites = @(
                    'https://example.com/mail'
                    'https://example.com/calendar'
                )
                $apps = @(
                    "$env:LOCALAPPDATA\Programs\Microsoft VS Code\Code.exe"
                )

                foreach ($site in $sites) { Start-Process $site }
                foreach ($app in $apps) {
                    if (Test-Path -LiteralPath $app) { Start-Process -FilePath $app }
                    else { Write-Warning "Not found: $app"; Start-Sleep -Seconds 3 }
                }
                """)),

        new(
            Id: "backup-zip",
            Category: "Productivity",
            Title: "Back up a folder to a timestamped zip",
            Description: "Zips the folder in SOURCE into TARGET\\<folder>-<date>-<time>.zip. "
                + "%VARIABLES% in SOURCE and TARGET are expanded. The window stays open.",
            Shell: ScriptShell.PowerShell,
            SuggestedName: "backup notes",
            Environment: [Env("SOURCE", @"%USERPROFILE%\Documents\Notes"), Env("TARGET", @"%USERPROFILE%\Backups")],
            KeepOpen: true,
            Content: Lines("""
                $source = [Environment]::ExpandEnvironmentVariables($env:SOURCE)
                $target = [Environment]::ExpandEnvironmentVariables($env:TARGET)
                New-Item -ItemType Directory -Force -Path $target | Out-Null
                $zip = Join-Path $target ('{0}-{1:yyyyMMdd-HHmmss}.zip' -f (Split-Path $source -Leaf), (Get-Date))
                Compress-Archive -Path (Join-Path $source '*') -DestinationPath $zip
                Write-Host "Saved $zip" -ForegroundColor Green
                """)),

        new(
            Id: "network-reset",
            Category: "System",
            Title: "Flush DNS and show IP addresses",
            Description: "Clears the DNS cache and lists this PC's IP addresses and gateways. The window stays open.",
            Shell: ScriptShell.Cmd,
            SuggestedName: "flush dns",
            KeepOpen: true,
            Content: Lines("""
                ipconfig /flushdns
                ipconfig | findstr /i "IPv4 IPv6 Gateway"
                """)),

        new(
            Id: "restart-explorer",
            Category: "System",
            Title: "Restart Windows Explorer",
            Description: "Restarts the taskbar, Start and desktop when they hang. Open Explorer windows are closed.",
            Shell: ScriptShell.PowerShell,
            SuggestedName: "restart explorer",
            WindowStyle: WindowStyle.Minimized,
            Content: Lines("""
                Stop-Process -Name explorer -Force
                Start-Sleep -Seconds 2
                if (-not (Get-Process -Name explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
                """)),
    ];
}
