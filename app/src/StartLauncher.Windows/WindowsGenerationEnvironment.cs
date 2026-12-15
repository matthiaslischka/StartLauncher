using System.Collections.Concurrent;
using System.Security.Cryptography;
using StartLauncher.Core;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;
using StartLauncher.Windows.Icons;

namespace StartLauncher.Windows;

/// <summary>
/// The real machine facts for <see cref="PlanBuilder"/> (§7.4–§7.6).
/// PowerShell resolution and PNG→ICO conversions are cached per instance; keep one instance per
/// app session so repeated regenerations stay fast. Thread-safe.
/// </summary>
public sealed class WindowsGenerationEnvironment : IGenerationEnvironment
{
    private const string UrlIconResourceName = "StartLauncher.Windows.Resources.url.ico";
    private static readonly Lazy<byte[]> UrlIcon = new(LoadUrlIcon);

    private readonly ConcurrentDictionary<PowerShellEdition, PowerShellResolution> _psCache = new();
    private readonly ConcurrentDictionary<string, byte[]> _icoCache = new(StringComparer.Ordinal);

    public WindowsGenerationEnvironment(AppPaths paths)
    {
        Paths = paths ?? throw new ArgumentNullException(nameof(paths));
        SystemRoot = Environment.GetEnvironmentVariable("SystemRoot") is { Length: > 0 } sr
            ? sr
            : Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public static WindowsGenerationEnvironment ForCurrentUser() => new(AppPaths.ForCurrentUser());

    public AppPaths Paths { get; }
    public string SystemRoot { get; }
    public string UserProfile { get; }

    /// <summary>
    /// Expands environment variables and turns 8.3 short names (C:\Users\RUNNER~1\...) into long
    /// names. Windows stores the long form when it writes a .lnk, so a planned short path would never
    /// match what is read back and the shortcut would be rewritten on every run.
    /// </summary>
    public string Expand(string value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? "";
        var expanded = Environment.ExpandEnvironmentVariables(value);
        return expanded.Contains('~') ? LongPath(expanded) : expanded;
    }

    /// <summary>Long form of <paramref name="path"/>. Converts the longest existing prefix, so a
    /// path whose last parts don't exist yet is still normalized. Returns the input on failure.</summary>
    internal static string LongPath(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path)) return path;
            var existing = path.TrimEnd('\\', '/');
            var rest = "";
            while (existing.Length > 0 && !File.Exists(existing) && !Directory.Exists(existing))
            {
                var parent = Path.GetDirectoryName(existing);
                if (string.IsNullOrEmpty(parent)) return path;
                rest = Path.Combine(Path.GetFileName(existing), rest);
                existing = parent;
            }
            var buffer = new char[1024];
            var length = GetLongPathNameW(existing, buffer, (uint)buffer.Length);
            if (length == 0 || length >= buffer.Length) return path;
            var result = new string(buffer, 0, (int)length);
            if (rest.Length > 0) result = Path.Combine(result, rest.TrimEnd('\\'));
            if (path.EndsWith('\\') && !result.EndsWith('\\')) result += '\\';
            return result;
        }
        catch (Exception)
        {
            return path;
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathNameW(string shortPath, char[] longPath, uint bufferLength);

    public bool PathExists(string expandedPath)
    {
        if (string.IsNullOrWhiteSpace(expandedPath)) return false;
        try { return File.Exists(expandedPath) || Directory.Exists(expandedPath); }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// §7.6. <c>PwshMissingFallback</c> is true only for an explicit <see cref="PowerShellEdition.Pwsh"/> request
    /// that fell back to Windows PowerShell (for Auto the fallback is by design and not a warning).
    /// </summary>
    public PowerShellResolution ResolvePowerShell(PowerShellEdition edition)
        => _psCache.GetOrAdd(edition, e =>
        {
            var windowsPs = Path.Combine(SystemRoot, "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
            if (e == PowerShellEdition.Windows) return new PowerShellResolution(windowsPs, false);
            var pwsh = FindPwsh();
            if (pwsh is not null) return new PowerShellResolution(pwsh, false);
            return new PowerShellResolution(windowsPs, e == PowerShellEdition.Pwsh);
        });

    /// <summary>Finds pwsh.exe: %ProgramFiles%\PowerShell\7\ first, then PATH. Null if not found.</summary>
    public static string? FindPwsh()
    {
        var programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
        if (string.IsNullOrEmpty(programFiles))
            programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var candidate = Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe");
        if (File.Exists(candidate)) return candidate;

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var raw in pathVar.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var dir = Environment.ExpandEnvironmentVariables(raw.Trim('"'));
                var exe = Path.Combine(dir, "pwsh.exe");
                if (File.Exists(exe)) return Path.GetFullPath(exe);
            }
            catch (Exception) { /* malformed PATH entry */ }
        }
        return null;
    }

    public byte[] PngToIco(byte[] png)
    {
        var key = Convert.ToHexString(SHA256.HashData(png));
        return _icoCache.GetOrAdd(key, _ => IconConverter.PngToIco(png));
    }

    public byte[] DefaultUrlIcon => UrlIcon.Value;

    private static byte[] LoadUrlIcon()
    {
        using var s = typeof(WindowsGenerationEnvironment).Assembly.GetManifestResourceStream(UrlIconResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{UrlIconResourceName}' is missing.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}
