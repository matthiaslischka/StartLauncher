using StartLauncher.Core.Generation;
using StartLauncher.Windows.ShellLink;

namespace StartLauncher.Windows.Tests;

public class ShellLinkTests : IDisposable
{
    private readonly TempRoot _temp = new();
    public void Dispose() => _temp.Dispose();

    private static string Win(params string[] parts) =>
        Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.Windows), .. parts]);

    [Fact]
    public void Round_trips_all_descriptor_fields_including_runas()
    {
        var dir = Directory.CreateDirectory(_temp.Combine("links")).FullName;
        var path = Path.Combine(dir, "My Shortcut.lnk");
        var icon = _temp.Combine("icons dir", "x.ico");
        var d = new LinkDescriptor(Win("System32", "cmd.exe"), "/d /c \"\"C:\\x y\\a.cmd\" arg1 \"arg 2\"\"",
            _temp.Root, icon, 0, ShowCmd.MinNoActive, true);

        ShellLinkFile.Write(path, d);
        var read = ShellLinkFile.Read(path);

        Assert.True(d.Matches(read), $"read back: {read}");
        Assert.Equal(d.Arguments, read.Arguments);
        Assert.True(read.RunAsAdmin);
        Assert.Equal(ShowCmd.MinNoActive, read.ShowCmd);
        Assert.Equal(icon, read.IconLocation, ignoreCase: true);
    }

    [Fact]
    public void RunAs_flag_can_be_cleared_on_rewrite()
    {
        var path = _temp.Combine("a.lnk");
        var d = new LinkDescriptor(Win("explorer.exe"), "\"https://example.com\"", null, null, 0, ShowCmd.Normal, true);
        ShellLinkFile.Write(path, d);
        Assert.True(ShellLinkFile.Read(path).RunAsAdmin);
        ShellLinkFile.Write(path, d with { RunAsAdmin = false });
        var read = ShellLinkFile.Read(path);
        Assert.False(read.RunAsAdmin);
        Assert.True(d.With(runAs: false).Matches(read), read.ToString());
    }

    [Theory]
    [InlineData("Grüße ✓ Ordner")]
    [InlineData("name with  spaces")]
    [InlineData("日本語のショートカット")]
    public void Unicode_and_space_names_and_targets_round_trip(string name)
    {
        var targetDir = Directory.CreateDirectory(_temp.Combine("target " + name)).FullName;
        var path = _temp.Combine(name + ".lnk");
        var d = new LinkDescriptor(targetDir, "", null, null, 0, ShowCmd.Normal, false);
        ShellLinkFile.Write(path, d);
        Assert.True(File.Exists(path));
        var read = ShellLinkFile.Read(path);
        Assert.True(d.Matches(read), read.ToString());
    }

    [Fact]
    public void Nonexistent_target_round_trips()
    {
        var path = _temp.Combine("missing.lnk");
        var d = new LinkDescriptor(@"C:\does not exist\nothing here.exe", "--x", @"C:\does not exist", null, 0, ShowCmd.Normal, false);
        ShellLinkFile.Write(path, d);
        var read = ShellLinkFile.Read(path);
        Assert.True(d.Matches(read), read.ToString());
    }

    [Fact]
    public void Target_under_program_files_and_localappdata_reads_back_expanded()
    {
        // The shell may store env-var forms (EXP_SZ) for well-known folders; Read() must expand them.
        var target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Some App", "app.exe");
        var icon = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "STARTLAUNCHER-test", "icons", "x.ico");
        var path = _temp.Combine("pf.lnk");
        var d = new LinkDescriptor(target, "", null, icon, 0, ShowCmd.Normal, false);
        ShellLinkFile.Write(path, d);
        var read = ShellLinkFile.Read(path);
        Assert.True(d.Matches(read), read.ToString());
    }

    [Fact]
    public void Works_on_STA_thread_too()
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                var path = _temp.Combine("sta.lnk");
                var d = new LinkDescriptor(Win("explorer.exe"), "", null, null, 0, ShowCmd.Normal, false);
                ShellLinkFile.Write(path, d);
                Assert.True(d.Matches(ShellLinkFile.Read(path)));
            }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Assert.Null(error);
    }
}

internal static class LinkDescriptorTestExtensions
{
    public static LinkDescriptor With(this LinkDescriptor d, bool runAs) => d with { RunAsAdmin = runAs };
}
