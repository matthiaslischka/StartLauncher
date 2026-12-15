using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace StartLauncher.Windows.Icons;

/// <summary>
/// Icon extraction from PE files (.exe/.dll). Primary path: read the RT_GROUP_ICON resource at the given
/// index and rebuild a complete .ico in memory (so the true largest image is available). Fallback (for
/// modules whose resources are redirected, e.g. MUI): <c>ExtractIconEx</c>/<c>PrivateExtractIcons</c>.
/// Index semantics match <c>ExtractIconEx</c>: 0-based position in the RT_GROUP_ICON enumeration order.
/// </summary>
internal static class NativeIcons
{
    private const uint LOAD_LIBRARY_AS_DATAFILE = 0x2;
    private const uint LOAD_LIBRARY_AS_IMAGE_RESOURCE = 0x20;
    private static readonly IntPtr RT_ICON = 3;
    private static readonly IntPtr RT_GROUP_ICON = 14;

    public static int GetIconCount(string path)
    {
        TryReadGroupIcons(path, wantIndex: -1, out var count);
        if (count > 0) return count;
        // Fallback: ExtractIconEx with nIconIndex = -1 returns the number of icons.
        return (int)ExtractIconExW(path, -1, null, null, 0);
    }

    /// <summary>Returns the icon at <paramref name="index"/> as ICO bytes, or null if resources are not readable.</summary>
    public static byte[]? TryGetIcoFromResources(string path, int index)
        => TryReadGroupIcons(path, index, out _);

    /// <summary>Fallback: extracts one HICON at the requested size via PrivateExtractIcons.</summary>
    public static Bitmap32 ExtractWithShell(string path, int index, int size)
    {
        var icons = new IntPtr[1];
        var ids = new uint[1];
        var n = PrivateExtractIconsW(path, index, size, size, icons, ids, 1, 0);
        if (n == 0 || n == uint.MaxValue || icons[0] == IntPtr.Zero)
            throw new InvalidDataException($"No icon at index {index} in '{path}'.");
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(icons[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            return ImageDecoder.ToBitmap32(src);
        }
        finally
        {
            DestroyIcon(icons[0]);
        }
    }

    private static byte[]? TryReadGroupIcons(string path, int wantIndex, out int count)
    {
        count = 0;
        path = RedirectToMun(path);
        var module = LoadLibraryExW(path, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE);
        if (module == IntPtr.Zero) return null;
        try
        {
            var names = new List<IntPtr>();
            var stringNames = new List<IntPtr>(); // allocated copies to free
            EnumResNameProc proc = (h, type, name, l) =>
            {
                if (IsIntResource(name)) names.Add(name);
                else
                {
                    var copy = Marshal.StringToHGlobalUni(Marshal.PtrToStringUni(name));
                    stringNames.Add(copy);
                    names.Add(copy);
                }
                return true;
            };
            try
            {
                EnumResourceNamesW(module, RT_GROUP_ICON, proc, IntPtr.Zero);
                GC.KeepAlive(proc);
                count = names.Count;
                if (wantIndex < 0 || wantIndex >= names.Count) return null;

                var group = LoadResourceBytes(module, names[wantIndex], RT_GROUP_ICON);
                if (group is null || group.Length < 6) return null;
                int n = BinaryPrimitives.ReadUInt16LittleEndian(group.AsSpan(4));
                var images = new List<(byte[] Header, byte[] Data)>();
                for (int i = 0; i < n; i++)
                {
                    int e = 6 + i * 14;
                    if (e + 14 > group.Length) break;
                    ushort id = BinaryPrimitives.ReadUInt16LittleEndian(group.AsSpan(e + 12));
                    var data = LoadResourceBytes(module, (IntPtr)id, RT_ICON);
                    if (data is null || data.Length == 0) continue;
                    images.Add((group.AsSpan(e, 12).ToArray(), data));
                }
                if (images.Count == 0) return null;

                // Rebuild an .ico: ICONDIR + 16-byte ICONDIRENTRY (12 bytes from GRPICONDIRENTRY + offset).
                int offset = 6 + 16 * images.Count;
                var ico = new byte[offset + images.Sum(x => x.Data.Length)];
                BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2), 1);
                BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4), (ushort)images.Count);
                for (int i = 0; i < images.Count; i++)
                {
                    var (header, data) = images[i];
                    var entry = ico.AsSpan(6 + 16 * i, 16);
                    header.CopyTo(entry);
                    BinaryPrimitives.WriteInt32LittleEndian(entry[8..], data.Length);
                    BinaryPrimitives.WriteInt32LittleEndian(entry[12..], offset);
                    data.CopyTo(ico, offset);
                    offset += data.Length;
                }
                return ico;
            }
            finally
            {
                foreach (var p in stringNames) Marshal.FreeHGlobal(p);
            }
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    /// <summary>
    /// Since Windows 10 1903 the icons of system DLLs (imageres.dll, shell32.dll, ...) live in
    /// %SystemRoot%\SystemResources\&lt;name&gt;.mun; the System32 file only has stub icons. ExtractIconEx
    /// follows this redirection internally, so we do the same.
    /// </summary>
    internal static string RedirectToMun(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var dir = Path.GetDirectoryName(full);
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (dir is null) return path;
            bool systemDir = string.Equals(dir, Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase)
                || string.Equals(dir, Path.Combine(windows, "SysWOW64"), StringComparison.OrdinalIgnoreCase)
                || string.Equals(dir, windows, StringComparison.OrdinalIgnoreCase);
            if (!systemDir) return path;
            var mun = Path.Combine(windows, "SystemResources", Path.GetFileName(full) + ".mun");
            return File.Exists(mun) ? mun : path;
        }
        catch (Exception)
        {
            return path;
        }
    }

    private static byte[]? LoadResourceBytes(IntPtr module, IntPtr name, IntPtr type)
    {
        var res = FindResourceW(module, name, type);
        if (res == IntPtr.Zero) return null;
        var size = SizeofResource(module, res);
        var handle = LoadResource(module, res);
        if (handle == IntPtr.Zero || size == 0) return null;
        var ptr = LockResource(handle);
        if (ptr == IntPtr.Zero) return null;
        var bytes = new byte[size];
        Marshal.Copy(ptr, bytes, 0, (int)size);
        return bytes;
    }

    private static bool IsIntResource(IntPtr p) => ((ulong)p >> 16) == 0;

    private delegate bool EnumResNameProc(IntPtr hModule, IntPtr lpType, IntPtr lpName, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr hModule);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumResourceNamesW(IntPtr hModule, IntPtr lpType, EnumResNameProc lpEnumFunc, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindResourceW(IntPtr hModule, IntPtr lpName, IntPtr lpType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr hModule, IntPtr hResInfo);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr hModule, IntPtr hResInfo);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LockResource(IntPtr hResData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(string szFileName, int nIconIndex, int cxIcon, int cyIcon,
        IntPtr[] phicon, uint[] piconid, uint nIcons, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
