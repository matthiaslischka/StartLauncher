using System.Buffers.Binary;

namespace StartLauncher.Windows.Icons;

/// <summary>
/// Deterministic PNG → multi-resolution ICO conversion (§7.5): 16, 24, 32, 48, 256 px, every entry
/// PNG-compressed (supported by Windows Vista+). Same input bytes → identical output bytes, so the
/// regenerator's byte comparison (§7.3) works.
/// </summary>
public static class IconConverter
{
    public static readonly IReadOnlyList<int> IcoSizes = [16, 24, 32, 48, 256];

    /// <summary>Converts a PNG (normally the normalized 256×256 library icon) to ICO bytes.</summary>
    public static byte[] PngToIco(byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        var decoded = ImageDecoder.Decode(png);
        var master = ImageResampler.Resize(decoded, 256, 256);

        // Reuse the input bytes for the 256 entry when they already are a 256×256 RGBA8 PNG (the normalized
        // library form); this is both deterministic and fast. Otherwise encode our own.
        var png256 = PngEncoder.IsRgba8Png(png, out var w, out var h) && w == 256 && h == 256
            ? png
            : PngEncoder.Encode(master);

        var entries = new List<(int Size, byte[] Png)>(IcoSizes.Count);
        foreach (var size in IcoSizes)
            entries.Add((size, size == 256 ? png256 : PngEncoder.Encode(ImageResampler.Resize(master, size, size))));
        return BuildIco(entries);
    }

    /// <summary>Converts raw pixels to a multi-resolution ICO (used for bundled icons).</summary>
    public static byte[] BitmapToIco(Bitmap32 image)
        => PngToIco(PngEncoder.Encode(ImageResampler.Resize(image, 256, 256)));

    /// <summary>Normalizes any image to a 256×256 RGBA PNG (the library icon format, §6.3).</summary>
    public static byte[] NormalizeToPng256(Bitmap32 image)
        => PngEncoder.Encode(ImageResampler.Resize(image, 256, 256));

    /// <summary>Builds an ICO container whose entries are PNG streams (square sizes 1..256).</summary>
    public static byte[] BuildIco(IReadOnlyList<(int Size, byte[] Png)> entries)
    {
        const int headerSize = 6, entrySize = 16;
        int offset = headerSize + entrySize * entries.Count;
        var total = offset + entries.Sum(e => e.Png.Length);
        var ico = new byte[total];
        var span = ico.AsSpan();
        BinaryPrimitives.WriteUInt16LittleEndian(span[0..], 0);   // reserved
        BinaryPrimitives.WriteUInt16LittleEndian(span[2..], 1);   // type: icon
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], (ushort)entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var (size, data) = entries[i];
            if (size is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(entries), "Icon sizes must be 1..256.");
            var e = span.Slice(headerSize + i * entrySize, entrySize);
            e[0] = (byte)(size == 256 ? 0 : size); // width
            e[1] = (byte)(size == 256 ? 0 : size); // height
            e[2] = 0;                                // palette colors
            e[3] = 0;                                // reserved
            BinaryPrimitives.WriteUInt16LittleEndian(e[4..], 1);   // planes
            BinaryPrimitives.WriteUInt16LittleEndian(e[6..], 32);  // bit count
            BinaryPrimitives.WriteInt32LittleEndian(e[8..], data.Length);
            BinaryPrimitives.WriteInt32LittleEndian(e[12..], offset);
            data.CopyTo(ico, offset);
            offset += data.Length;
        }
        return ico;
    }
}
