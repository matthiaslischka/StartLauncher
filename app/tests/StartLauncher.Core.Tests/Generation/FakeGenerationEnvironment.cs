using System.Text;
using System.Text.RegularExpressions;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;

namespace StartLauncher.Core.Tests.Generation;

/// <summary>Deterministic fake machine for PlanBuilder tests.</summary>
public sealed class FakeGenerationEnvironment : IGenerationEnvironment
{
    public const string Pwsh = @"C:\Program Files\PowerShell\7\pwsh.exe";
    public const string WinPs = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe";

    public AppPaths Paths { get; } = new(@"C:\Users\me\AppData\Local\STARTLAUNCHER",
        @"C:\Users\me\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\STARTLAUNCHER");

    public Dictionary<string, string> Variables { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SystemRoot"] = @"C:\Windows",
        ["USERPROFILE"] = @"C:\Users\me",
        ["LOCALAPPDATA"] = @"C:\Users\me\AppData\Local",
        ["ProgramFiles"] = @"C:\Program Files",
    };

    public HashSet<string> ExistingPaths { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool PwshInstalled { get; set; } = true;
    public List<PowerShellEdition> ResolvedEditions { get; } = new();

    public string Expand(string value) =>
        Regex.Replace(value, "%([^%]+)%", m => Variables.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    public string SystemRoot => @"C:\Windows";
    public string UserProfile => @"C:\Users\me";
    public bool PathExists(string expandedPath) => ExistingPaths.Contains(expandedPath);

    public PowerShellResolution ResolvePowerShell(PowerShellEdition edition)
    {
        ResolvedEditions.Add(edition);
        return edition switch
        {
            PowerShellEdition.Windows => new(WinPs, false),
            _ when PwshInstalled => new(Pwsh, false),
            PowerShellEdition.Pwsh => new(WinPs, true),
            _ => new(WinPs, false),
        };
    }

    public byte[] PngToIco(byte[] png) => [.. Encoding.ASCII.GetBytes("ICO:"), .. png];

    public byte[] DefaultUrlIcon { get; } = Encoding.ASCII.GetBytes("DEFAULT-URL-ICON");
}
