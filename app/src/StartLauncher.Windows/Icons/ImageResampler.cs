namespace StartLauncher.Windows.Icons;

/// <summary>
/// Deterministic separable resampling in premultiplied-alpha space:
/// area averaging (box) when shrinking, bilinear when enlarging. Pure managed code.
/// </summary>
public static class ImageResampler
{
    public static Bitmap32 Resize(Bitmap32 src, int width, int height)
    {
        if (src.Width == width && src.Height == height) return src;

        int sw = src.Width, sh = src.Height;
        // Premultiplied float planes.
        var pre = new float[sw * sh * 4];
        var s = src.Bgra;
        for (int i = 0; i < s.Length; i += 4)
        {
            float a = s[i + 3] / 255f;
            pre[i] = s[i] * a;
            pre[i + 1] = s[i + 1] * a;
            pre[i + 2] = s[i + 2] * a;
            pre[i + 3] = s[i + 3];
        }

        var wx = Weights(sw, width);
        var wy = Weights(sh, height);

        // Horizontal pass: sh rows × width.
        var tmp = new float[width * sh * 4];
        for (int y = 0; y < sh; y++)
        {
            int rowIn = y * sw * 4, rowOut = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                float b = 0, g = 0, r = 0, a = 0;
                foreach (var (idx, wt) in wx[x])
                {
                    int p = rowIn + idx * 4;
                    b += pre[p] * wt; g += pre[p + 1] * wt; r += pre[p + 2] * wt; a += pre[p + 3] * wt;
                }
                int o = rowOut + x * 4;
                tmp[o] = b; tmp[o + 1] = g; tmp[o + 2] = r; tmp[o + 3] = a;
            }
        }

        // Vertical pass + unpremultiply.
        var dst = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float b = 0, g = 0, r = 0, a = 0;
                foreach (var (idx, wt) in wy[y])
                {
                    int p = (idx * width + x) * 4;
                    b += tmp[p] * wt; g += tmp[p + 1] * wt; r += tmp[p + 2] * wt; a += tmp[p + 3] * wt;
                }
                int o = (y * width + x) * 4;
                byte ab = ClampByte(a);
                dst[o + 3] = ab;
                if (ab == 0) continue; // fully transparent: color 0
                float inv = 255f / a;
                dst[o] = ClampByte(b * inv);
                dst[o + 1] = ClampByte(g * inv);
                dst[o + 2] = ClampByte(r * inv);
            }
        }
        return new Bitmap32(width, height, dst);
    }

    private static byte ClampByte(float v)
    {
        int i = (int)MathF.Round(v, MidpointRounding.AwayFromZero);
        return (byte)Math.Clamp(i, 0, 255);
    }

    private static (int Index, float Weight)[][] Weights(int srcSize, int dstSize)
    {
        var result = new (int, float)[dstSize][];
        double scale = (double)srcSize / dstSize;
        for (int i = 0; i < dstSize; i++)
        {
            var list = new List<(int, float)>(4);
            if (scale >= 1.0)
            {
                // Box: destination pixel i covers [i*scale, (i+1)*scale) in source space.
                double start = i * scale, end = (i + 1) * scale;
                int first = (int)Math.Floor(start), last = Math.Min(srcSize - 1, (int)Math.Ceiling(end) - 1);
                for (int j = first; j <= last; j++)
                {
                    double overlap = Math.Min(end, j + 1) - Math.Max(start, j);
                    if (overlap > 0) list.Add((j, (float)(overlap / scale)));
                }
            }
            else
            {
                double center = (i + 0.5) * scale - 0.5;
                int j0 = (int)Math.Floor(center);
                double f = center - j0;
                int a = Math.Clamp(j0, 0, srcSize - 1), b = Math.Clamp(j0 + 1, 0, srcSize - 1);
                if (a == b) list.Add((a, 1f));
                else { list.Add((a, (float)(1 - f))); list.Add((b, (float)f)); }
            }
            result[i] = list.ToArray();
        }
        return result;
    }
}
