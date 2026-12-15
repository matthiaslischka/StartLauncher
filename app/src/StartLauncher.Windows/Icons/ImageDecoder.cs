using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StartLauncher.Windows.Icons;

/// <summary>
/// Decodes PNG / ICO / BMP / other WIC-supported bytes into <see cref="Bitmap32"/> using WPF imaging (WIC).
/// For multi-frame inputs (ICO) the largest frame is used (by pixel area, then bit depth).
/// Works on STA and MTA threads; nothing is shared between calls.
/// </summary>
public static class ImageDecoder
{
    public static Bitmap32 Decode(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var ms = new MemoryStream(data, writable: false);
        var decoder = BitmapDecoder.Create(ms,
            BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) throw new InvalidDataException("Image contains no frames.");

        BitmapFrame best = decoder.Frames[0];
        foreach (var f in decoder.Frames)
        {
            long area = (long)f.PixelWidth * f.PixelHeight, bestArea = (long)best.PixelWidth * best.PixelHeight;
            if (area > bestArea || (area == bestArea && f.Format.BitsPerPixel > best.Format.BitsPerPixel))
                best = f;
        }
        return ToBitmap32(best);
    }

    internal static Bitmap32 ToBitmap32(BitmapSource source)
    {
        BitmapSource src = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var pixels = new byte[w * h * 4];
        src.CopyPixels(pixels, w * 4, 0);
        return new Bitmap32(w, h, pixels);
    }
}
