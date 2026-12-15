using System.Buffers.Binary;
using StartLauncher.Windows.Icons;

namespace StartLauncher.Windows.Tests;

public class IconTests
{
    private static string Sys32(string file) => Path.Combine(Environment.SystemDirectory, file);

    private static List<(int W, int H, int Bpp, byte[] Data)> ParseIco(byte[] ico)
    {
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(ico));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(2)));
        int n = BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4));
        var list = new List<(int, int, int, byte[])>();
        for (int i = 0; i < n; i++)
        {
            var e = ico.AsSpan(6 + 16 * i, 16);
            int w = e[0] == 0 ? 256 : e[0], h = e[1] == 0 ? 256 : e[1];
            int bpp = BinaryPrimitives.ReadUInt16LittleEndian(e[6..]);
            int len = BinaryPrimitives.ReadInt32LittleEndian(e[8..]);
            int off = BinaryPrimitives.ReadInt32LittleEndian(e[12..]);
            list.Add((w, h, bpp, ico.AsSpan(off, len).ToArray()));
        }
        return list;
    }

    [Fact]
    public void PngToIco_produces_five_png_entries_with_the_spec_sizes()
    {
        var ico = IconConverter.PngToIco(IconImporter.FromImageBytes(Samples.Png()));
        var entries = ParseIco(ico);
        Assert.Equal([16, 24, 32, 48, 256], entries.Select(e => e.W));
        foreach (var (w, h, bpp, data) in entries)
        {
            Assert.Equal(w, h);
            Assert.Equal(32, bpp);
            Assert.True(PngEncoder.IsRgba8Png(data, out var pw, out var ph));
            Assert.Equal((w, w), (pw, ph));
            var decoded = ImageDecoder.Decode(data);
            Assert.Equal(w, decoded.Width);
        }
        // Windows (WIC) can read the whole .ico; the largest frame is 256.
        Assert.Equal(256, ImageDecoder.Decode(ico).Width);
    }

    [Fact]
    public void PngToIco_is_deterministic_across_calls()
    {
        var png = IconImporter.FromImageBytes(Samples.Png(100));
        var a = IconConverter.PngToIco(png);
        var b = IconConverter.PngToIco((byte[])png.Clone());
        Assert.Equal(Convert.ToHexString(a), Convert.ToHexString(b));
        // Also for a non-normalized input (re-encodes the 256 entry).
        var c = IconConverter.PngToIco(Samples.Png(37));
        var d = IconConverter.PngToIco(Samples.Png(37));
        Assert.True(c.AsSpan().SequenceEqual(d));
    }

    [Fact]
    public void PngToIco_is_deterministic_across_threads()
    {
        var png = IconImporter.FromImageBytes(Samples.Png(80));
        var expected = IconConverter.PngToIco(png);
        var results = new byte[8][];
        Parallel.For(0, results.Length, i => results[i] = IconConverter.PngToIco(png));
        Assert.All(results, r => Assert.True(r.AsSpan().SequenceEqual(expected)));
    }

    [Fact]
    public void Normalized_png_is_256_rgba_and_deterministic()
    {
        var a = IconImporter.FromImageBytes(Samples.Png(48));
        var b = IconImporter.FromImageBytes(Samples.Png(48));
        Assert.True(a.AsSpan().SequenceEqual(b));
        Assert.True(PngEncoder.IsRgba8Png(a, out var w, out var h));
        Assert.Equal((256, 256), (w, h));
    }

    [Fact]
    public void Resampling_preserves_transparency_and_color()
    {
        var bmp = ImageDecoder.Decode(IconImporter.FromImageBytes(Samples.Png(64)));
        // Transparent top-left quarter stays transparent; opaque area stays opaque.
        Assert.Equal(0, bmp.Bgra[3]);
        int o = (200 * 256 + 200) * 4;
        Assert.Equal(255, bmp.Bgra[o + 3]);
        Assert.InRange(bmp.Bgra[o], 85, 95); // blue channel 90
    }

    [Fact]
    public void Import_from_ico_uses_largest_image()
    {
        var ico = IconConverter.PngToIco(IconImporter.FromImageBytes(Samples.Png()));
        var dir = Directory.CreateTempSubdirectory("slw-ico-");
        try
        {
            var path = Path.Combine(dir.FullName, "x.ico");
            File.WriteAllBytes(path, ico);
            var png = IconImporter.FromFile(path);
            Assert.True(PngEncoder.IsRgba8Png(png, out var w, out _));
            Assert.Equal(256, w);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("shell32.dll")]
    [InlineData("imageres.dll")]
    [InlineData("notepad.exe")]
    public void Exe_and_dll_icons_can_be_counted_and_extracted(string file)
    {
        var path = Sys32(file);
        if (!File.Exists(path)) return; // not present on this edition
        int count = IconImporter.GetIconCount(path);
        Assert.True(count > 0, $"{file}: {count}");
        // Some system DLLs start with blank stub icons (imageres.dll 0 and 1), so look at the first few.
        int visibleIndex = -1;
        byte[] png = [];
        for (int i = 0; i < Math.Min(count, 5) && visibleIndex < 0; i++)
        {
            png = IconImporter.FromFile(path, i);
            Assert.True(PngEncoder.IsRgba8Png(png, out var w, out var h));
            Assert.Equal((256, 256), (w, h));
            var bmp = ImageDecoder.Decode(png);
            if (bmp.Bgra.Where((_, j) => j % 4 == 3).Any(a => a > 0)) visibleIndex = i;
        }
        Assert.True(visibleIndex >= 0, "no visible icon among the first five");
        // Extraction is deterministic too.
        Assert.True(png.AsSpan().SequenceEqual(IconImporter.FromFile(path, visibleIndex)));
        Assert.True(IconImporter.FromFile(path, count - 1).Length > 0);
    }

    [Fact]
    public void Previews_are_returned_per_index()
    {
        var path = Sys32("shell32.dll");
        var count = IconImporter.GetIconCount(path);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var previews = IconImporter.GetPreviewPngs(path, 32);
        Console.WriteLine($"shell32.dll: {count} icons, previews in {sw.ElapsedMilliseconds} ms");
        Assert.Equal(count, previews.Count);
        Assert.True(previews.Count(p => p is not null) > count / 2);
        var first = ImageDecoder.Decode(previews.First(p => p is not null)!);
        Assert.Equal(32, first.Width);
    }

    [Fact]
    public void Missing_index_throws()
    {
        var path = Sys32("notepad.exe");
        Assert.ThrowsAny<Exception>(() => IconImporter.FromExecutable(path, 100000));
    }

    [Fact]
    public void Bundled_url_icon_is_a_valid_multi_size_ico()
    {
        var env = new WindowsGenerationEnvironment(new StartLauncher.Core.AppPaths(Path.GetTempPath(), Path.GetTempPath()));
        var entries = ParseIco(env.DefaultUrlIcon);
        Assert.Equal([16, 24, 32, 48, 256], entries.Select(e => e.W));
        Assert.Same(env.DefaultUrlIcon, env.DefaultUrlIcon);
    }
}
