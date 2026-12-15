using StartLauncher.Core.Model;

namespace StartLauncher.Core.Generation;

/// <summary>ShowCmd values (§7.4).</summary>
public static class ShowCmd
{
    public const int Normal = 1;          // SW_SHOWNORMAL
    public const int MinNoActive = 7;     // SW_SHOWMINNOACTIVE
}

/// <summary>
/// The fields of a .lnk that regeneration compares (§7.3).
/// Paths compare case-insensitively, arguments ordinally; null and "" are equivalent.
/// </summary>
public sealed record LinkDescriptor(
    string TargetPath,
    string Arguments,
    string? WorkingDirectory,
    string? IconLocation,
    int IconIndex,
    int ShowCmd,
    bool RunAsAdmin)
{
    public bool Matches(LinkDescriptor other) =>
        string.Equals(TargetPath, other.TargetPath, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Arguments ?? "", other.Arguments ?? "", StringComparison.Ordinal)
        && string.Equals(WorkingDirectory ?? "", other.WorkingDirectory ?? "", StringComparison.OrdinalIgnoreCase)
        && string.Equals(IconLocation ?? "", other.IconLocation ?? "", StringComparison.OrdinalIgnoreCase)
        && (string.IsNullOrEmpty(IconLocation) || IconIndex == other.IconIndex)
        && ShowCmd == other.ShowCmd
        && RunAsAdmin == other.RunAsAdmin;
}

/// <summary>A desired .lnk at FullPath (the file name carries the exact desired case).</summary>
public sealed record LinkArtifact(string FullPath, LinkDescriptor Descriptor, Guid ShortcutId);

/// <summary>A desired file (script or icon) with exact bytes.</summary>
public sealed record FileArtifact(string FullPath, byte[] Content, Guid? ShortcutId);

public enum PlanWarningKind { PathNotFound, PwshNotFound, EmptyScript }

public sealed record PlanWarning(Guid ShortcutId, PlanWarningKind Kind, string Message);

/// <summary>The desired state of the owned folders (§7.3 step 1). Pure data.</summary>
public sealed class GenerationPlan
{
    public List<FileArtifact> Scripts { get; } = new();
    public List<FileArtifact> Icons { get; } = new();
    public List<LinkArtifact> Links { get; } = new();
    public List<PlanWarning> Warnings { get; } = new();
}

/// <summary>Result of resolving a PowerShell executable on this machine (§7.6).</summary>
public sealed record PowerShellResolution(string ExePath, bool PwshMissingFallback);

/// <summary>
/// Machine facts the pure plan builder needs. Implemented for real in StartLauncher.Windows,
/// faked in tests.
/// </summary>
public interface IGenerationEnvironment
{
    AppPaths Paths { get; }
    /// <summary>Environment.ExpandEnvironmentVariables semantics.</summary>
    string Expand(string value);
    /// <summary>Expanded %SystemRoot%, e.g. C:\Windows.</summary>
    string SystemRoot { get; }
    /// <summary>Expanded %USERPROFILE%.</summary>
    string UserProfile { get; }
    bool PathExists(string expandedPath);
    PowerShellResolution ResolvePowerShell(PowerShellEdition edition);
    /// <summary>Deterministic PNG(256x256) to multi-resolution ICO conversion (§7.5).</summary>
    byte[] PngToIco(byte[] png);
    /// <summary>Bytes of the bundled default globe icon written to icons\_url.ico.</summary>
    byte[] DefaultUrlIcon { get; }
}
