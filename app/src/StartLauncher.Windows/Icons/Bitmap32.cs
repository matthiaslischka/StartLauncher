namespace StartLauncher.Windows.Icons;

/// <summary>A 32-bit image: straight (non-premultiplied) BGRA, top-down, stride = Width * 4.</summary>
public sealed class Bitmap32
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Bgra { get; }

    public Bitmap32(int width, int height, byte[] bgra)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image has no pixels.");
        if (bgra.Length != checked(width * height * 4)) throw new ArgumentException("Pixel buffer size mismatch.", nameof(bgra));
        Width = width;
        Height = height;
        Bgra = bgra;
    }
}
