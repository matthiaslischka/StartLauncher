using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using StartLauncher.Core.Generation;

namespace StartLauncher.Windows.ShellLink;

/// <summary>
/// Writes and reads <c>.lnk</c> files through the shell's <c>IShellLinkW</c> / <c>IPersistFile</c> /
/// <c>IShellLinkDataList</c> (§4, §7.4).
/// <para>
/// Threading: CLSID_ShellLink is registered ThreadingModel=Both, so these methods work on STA and MTA
/// threads alike (UI thread, thread-pool, test threads). COM is initialized implicitly by the CLR
/// (MTA for thread-pool threads). Each call creates and releases its own object; instances are not shared
/// between threads.
/// </para>
/// </summary>
public static class ShellLinkFile
{
    /// <summary>Creates or overwrites the .lnk at <paramref name="path"/> from the descriptor.</summary>
    public static void Write(string path, LinkDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var obj = new CShellLink();
        try
        {
            var link = (IShellLinkW)obj;
            link.SetPath(descriptor.TargetPath ?? "");
            link.SetArguments(descriptor.Arguments ?? "");
            link.SetWorkingDirectory(descriptor.WorkingDirectory ?? "");
            link.SetIconLocation(descriptor.IconLocation ?? "", string.IsNullOrEmpty(descriptor.IconLocation) ? 0 : descriptor.IconIndex);
            link.SetShowCmd(descriptor.ShowCmd);

            var data = (IShellLinkDataList)obj;
            data.GetFlags(out var flags);
            var newFlags = descriptor.RunAsAdmin
                ? flags | ShellLinkConstants.SLDF_RUNAS_USER
                : flags & ~ShellLinkConstants.SLDF_RUNAS_USER;
            if (newFlags != flags) data.SetFlags(newFlags);

            ((IPersistFile)obj).Save(path, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(obj);
        }
    }

    /// <summary>
    /// Reads the descriptor fields of an existing .lnk. Environment-variable forms that the shell may store
    /// (e.g. an unexpanded icon path) are expanded so the result compares with generated descriptors.
    /// </summary>
    public static LinkDescriptor Read(string path)
    {
        using var reader = new ShellLinkReader();
        return reader.Read(path);
    }

    internal static string Expand(string s) => s.Contains('%') ? Environment.ExpandEnvironmentVariables(s) : s;
}

/// <summary>
/// Reads many .lnk files with one ShellLink COM object and one reused native buffer.
/// Not thread-safe: use one instance per thread (STA or MTA) and dispose it on that thread.
/// A read costs roughly 0.5–1 ms, dominated by the shell's own parsing in IPersistFile.Load.
/// </summary>
public sealed class ShellLinkReader : IDisposable
{
    private object? _obj = new CShellLink();
    // Native buffer reused across calls: avoids StringBuilder marshaling copies of large buffers.
    private IntPtr _buffer = Marshal.AllocHGlobal(BufferChars * sizeof(char));
    private const int BufferChars = ShellLinkConstants.MaxPath;

    public LinkDescriptor Read(string path)
    {
        var obj = _obj ?? throw new ObjectDisposedException(nameof(ShellLinkReader));
        ((IPersistFile)obj).Load(path, ShellLinkConstants.STGM_READ);
        var link = (IShellLinkW)obj;
        Clear();
        link.GetPath(_buffer, BufferChars, IntPtr.Zero, ShellLinkConstants.SLGP_RAWPATH);
        var target = ShellLinkFile.Expand(Take());

        Clear();
        link.GetArguments(_buffer, BufferChars);
        var args = Take();

        Clear();
        link.GetWorkingDirectory(_buffer, BufferChars);
        var wd = ShellLinkFile.Expand(Take());

        Clear();
        link.GetIconLocation(_buffer, BufferChars, out var iconIndex);
        var icon = ShellLinkFile.Expand(Take());

        link.GetShowCmd(out var showCmd);
        ((IShellLinkDataList)obj).GetFlags(out var flags);

        return new LinkDescriptor(
            target,
            args,
            string.IsNullOrEmpty(wd) ? null : wd,
            string.IsNullOrEmpty(icon) ? null : icon,
            iconIndex,
            showCmd,
            (flags & ShellLinkConstants.SLDF_RUNAS_USER) != 0);
    }

    private void Clear() => Marshal.WriteInt16(_buffer, 0);
    private string Take() => Marshal.PtrToStringUni(_buffer) ?? "";

    public void Dispose()
    {
        if (_obj is not null)
        {
            Marshal.FinalReleaseComObject(_obj);
            _obj = null;
        }
        if (_buffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
        }
    }
}
