using System.Runtime.InteropServices;
using System.Text;
using StartLauncher.Core.Model;
using StartLauncher.Windows.ShellLink;

namespace StartLauncher.Windows.Tests;

/// <summary>
/// 8.3 short names (C:\Users\RUNNER~1\...): Windows stores the long form in a .lnk, so the plan
/// must use the long form too, or every run rewrites the shortcut.
/// </summary>
public class ShortPathTests : IDisposable
{
    private readonly RegenFixture _f = new();
    public void Dispose() => _f.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint bufferLength);

    /// <summary>A folder with a long name and its 8.3 short path, or null if the volume has 8.3 names off.</summary>
    private (string Long, string Short)? LongAndShort()
    {
        var dir = _f.Temp.Combine("a folder with a long name");
        Directory.CreateDirectory(dir);
        var sb = new StringBuilder(1024);
        var n = GetShortPathNameW(dir, sb, (uint)sb.Capacity);
        var shortPath = n > 0 ? sb.ToString() : dir;
        return shortPath.Contains('~') ? (dir, shortPath) : null;
    }

    [Fact]
    public void Expand_turns_short_names_into_long_names()
    {
        if (LongAndShort() is not var (longPath, shortPath)) return; // 8.3 names disabled
        var env = new WindowsGenerationEnvironment(_f.Temp.Paths);

        Assert.Equal(longPath, env.Expand(shortPath), ignoreCase: true);
        // A path whose last part doesn't exist yet still gets its existing prefix normalized.
        Assert.Equal(Path.Combine(longPath, "not yet"), env.Expand(Path.Combine(shortPath, "not yet")), ignoreCase: true);
    }

    [Fact]
    public void Folder_shortcut_on_a_short_path_is_not_rewritten_on_the_next_run()
    {
        if (LongAndShort() is not var (_, shortPath)) return; // 8.3 names disabled
        _f.Library.Shortcuts.Add(new FolderShortcut { Id = Guid.NewGuid(), Name = "Short", Path = shortPath });

        var first = _f.Regenerate();
        Assert.True(first.Result.Success, string.Join("\n", first.Result.Errors));
        Assert.True(first.Plan.Links.Single().Descriptor.Matches(ShellLinkFile.Read(_f.Lnk("Short"))));

        Assert.Equal(0, _f.Regenerate().Result.Written);
    }
}
