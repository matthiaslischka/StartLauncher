using System.Buffers.Binary;
using System.IO.Compression;

namespace StartLauncher.Windows.Icons;

/// <summary>
/// Minimal deterministic PNG encoder: 8-bit RGBA, non-interlaced, adaptive row filters, zlib.
/// Writes only IHDR, IDAT and IEND, so no timestamps or other metadata can sneak in.
/// Same pixels → same bytes (for a given runtime's zlib).
/// </summary>
public static class PngEncoder
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] Encode(Bitmap32 image)
    {
        int w = image.Width, h = image.Height, rowLen = w * 4;
        var src = image.Bgra;

        // Raw RGBA scanlines.
        var raw = new byte[rowLen * h];
        for (int i = 0; i < src.Length; i += 4)
        {
            raw[i] = src[i + 2];
            raw[i + 1] = src[i + 1];
            raw[i + 2] = src[i];
            raw[i + 3] = src[i + 3];
        }

        var filtered = new byte[(rowLen + 1) * h];
        var candidate = new byte[rowLen];
        var best = new byte[rowLen];
        var zeroRow = new byte[rowLen];
        for (int y = 0; y < h; y++)
        {
            var cur = raw.AsSpan(y * rowLen, rowLen);
            var prev = y == 0 ? zeroRow : raw.AsSpan((y - 1) * rowLen, rowLen);
            long bestScore = long.MaxValue;
            byte bestType = 0;
            for (byte type = 0; type <= 4; type++)
            {
                long score = Filter(type, cur, prev, candidate);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestType = type;
                    candidate.CopyTo(best, 0);
                }
            }
            int o = y * (rowLen + 1);
            filtered[o] = bestType;
            best.CopyTo(filtered, o + 1);
        }

        byte[] idat;
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                z.Write(filtered);
            idat = ms.ToArray();
        }

        using var output = new MemoryStream(idat.Length + 64);
        output.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), w);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // RGBA
        ihdr[10] = 0; // deflate
        ihdr[11] = 0; // adaptive filtering
        ihdr[12] = 0; // no interlace
        WriteChunk(output, "IHDR", ihdr);
        WriteChunk(output, "IDAT", idat);
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    /// <summary>True if the bytes are a PNG with 8-bit RGBA pixels (IHDR check only).</summary>
    public static bool IsRgba8Png(ReadOnlySpan<byte> png, out int width, out int height)
    {
        width = height = 0;
        if (png.Length < 33 || !png[..8].SequenceEqual(Signature)) return false;
        if (png[12] != (byte)'I' || png[13] != (byte)'H' || png[14] != (byte)'D' || png[15] != (byte)'R') return false;
        width = BinaryPrimitives.ReadInt32BigEndian(png[16..]);
        height = BinaryPrimitives.ReadInt32BigEndian(png[20..]);
        return png[24] == 8 && png[25] == 6 && png[28] == 0;
    }

    private static long Filter(byte type, ReadOnlySpan<byte> cur, ReadOnlySpan<byte> prev, byte[] dst)
    {
        long sum = 0;
        for (int i = 0; i < cur.Length; i++)
        {
            int a = i >= 4 ? cur[i - 4] : 0;
            int b = prev[i];
            int c = i >= 4 ? prev[i - 4] : 0;
            int x = cur[i];
            int v = type switch
            {
                0 => x,
                1 => x - a,
                2 => x - b,
                3 => x - ((a + b) >> 1),
                _ => x - Paeth(a, b, c),
            };
            byte bv = (byte)v;
            dst[i] = bv;
            sum += bv < 128 ? bv : 256 - bv;
        }
        return sum;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        return pb <= pc ? b : c;
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, data.Length);
        s.Write(buf);
        var typeBytes = new byte[] { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
        s.Write(typeBytes);
        s.Write(data);
        uint crc = Crc32.Update(0xFFFFFFFFu, typeBytes);
        crc = Crc32.Update(crc, data) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(buf, crc);
        s.Write(buf);
    }

    private static class Crc32
    {
        private static readonly uint[] Table = CreateTable();

        private static uint[] CreateTable()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        public static uint Update(uint crc, ReadOnlySpan<byte> data)
        {
            foreach (var b in data)
                crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc;
        }
    }
}
