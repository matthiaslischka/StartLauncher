namespace StartLauncher.Windows.Icons;

/// <summary>
/// Turns user-chosen icon sources into the library's icon format: a normalized 256×256 RGBA PNG (§6.3, §7.5).
/// Accepted: <c>.ico</c> (largest image), <c>.png</c> (or any WIC-decodable image), or an icon from an
/// <c>.exe</c>/<c>.dll</c> by index (largest image in that icon group).
/// All methods are synchronous and thread-agnostic; call them off the UI thread for big files if you like.
/// </summary>
public static class IconImporter
{
    private static readonly string[] ImageExtensions = [".ico", ".png", ".bmp", ".jpg", ".jpeg", ".gif", ".tif", ".tiff"];

    /// <summary>
    /// Imports from a file. Image files (.ico/.png/...) ignore <paramref name="iconIndex"/>;
    /// anything else is treated as a PE file (.exe/.dll/.icl/...) and the icon at <paramref name="iconIndex"/> is used.
    /// </summary>
    public static byte[] FromFile(string path, int iconIndex = 0)
    {
        var ext = Path.GetExtension(path);
        if (ImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            return FromImageBytes(File.ReadAllBytes(path));
        return FromExecutable(path, iconIndex);
    }

    /// <summary>Normalizes .ico / .png / other image bytes (largest frame) to a 256×256 PNG.</summary>
    public static byte[] FromImageBytes(byte[] imageBytes)
        => IconConverter.NormalizeToPng256(ImageDecoder.Decode(imageBytes));

    /// <summary>Extracts icon <paramref name="iconIndex"/> from an exe/dll, using its largest image, as a 256×256 PNG.</summary>
    public static byte[] FromExecutable(string path, int iconIndex)
        => IconConverter.NormalizeToPng256(LoadExecutableIcon(path, iconIndex, 256));

    /// <summary>Number of icons in an exe/dll (0 if none or not a PE file).</summary>
    public static int GetIconCount(string exeOrDll)
    {
        if (!File.Exists(exeOrDll)) throw new FileNotFoundException("File not found.", exeOrDll);
        return NativeIcons.GetIconCount(exeOrDll);
    }

    /// <summary>A preview of one icon of an exe/dll as a <paramref name="size"/>×<paramref name="size"/> PNG.</summary>
    public static byte[] GetPreviewPng(string exeOrDll, int iconIndex, int size = 48)
        => PngEncoder.Encode(ImageResampler.Resize(LoadExecutableIcon(exeOrDll, iconIndex, size), size, size));

    /// <summary>
    /// Previews of every icon in an exe/dll (index = list position) for the icon picker.
    /// Icons that fail to load are returned as null.
    /// </summary>
    public static IReadOnlyList<byte[]?> GetPreviewPngs(string exeOrDll, int size = 48)
    {
        int count = GetIconCount(exeOrDll);
        var list = new List<byte[]?>(count);
        for (int i = 0; i < count; i++)
        {
            try { list.Add(GetPreviewPng(exeOrDll, i, size)); }
            catch (Exception) { list.Add(null); }
        }
        return list;
    }

    private static bool HasVisiblePixels(Bitmap32 bmp)
    {
        for (int i = 3; i < bmp.Bgra.Length; i += 4)
            if (bmp.Bgra[i] != 0) return true;
        return false;
    }

    private static Bitmap32 LoadExecutableIcon(string path, int iconIndex, int sizeHint)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("File not found.", path);
        ArgumentOutOfRangeException.ThrowIfNegative(iconIndex);
        var ico = NativeIcons.TryGetIcoFromResources(path, iconIndex);
        if (ico is not null)
        {
            try
            {
                var bmp = ImageDecoder.Decode(ico);
                if (HasVisiblePixels(bmp)) return bmp;
            }
            catch (Exception) { /* fall back to the shell */ }
        }
        return NativeIcons.ExtractWithShell(path, iconIndex, Math.Max(sizeHint, 256));
    }
}
