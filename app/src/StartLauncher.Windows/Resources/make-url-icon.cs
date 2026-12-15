// Generator for url.ico (the bundled default URL globe icon). Run once; the .ico output is committed.
// dotnet run src/StartLauncher.Windows/Resources/make-url-icon.cs -- src/StartLauncher.Windows/Resources/url.ico
#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property PublishTrimmed=false
#:project ../StartLauncher.Windows.csproj
using StartLauncher.Windows.Icons;
using System.IO;

const int S = 256, SS = 4;
double cx = 128, cy = 128, R = 112, stroke = 4.0, outline = 3.5;
var px = new byte[S * S * 4];
for (int y = 0; y < S; y++)
for (int x = 0; x < S; x++)
{
    double r = 0, g = 0, b = 0, a = 0;
    for (int sy = 0; sy < SS; sy++)
    for (int sx = 0; sx < SS; sx++)
    {
        double X = x + (sx + 0.5) / SS, Y = y + (sy + 0.5) / SS;
        double dx = X - cx, dy = Y - cy, d = Math.Sqrt(dx * dx + dy * dy);
        if (d > R) continue;
        // base: blue gradient
        double t = Math.Clamp((dx + dy) / (2 * R) + 0.5, 0, 1);
        double cr = 0x4F + (0x17 - 0x4F) * t, cg = 0xA8 + (0x5A - 0xA8) * t, cb = 0xF5 + (0xB8 - 0xF5) * t;
        bool line = false;
        if (Math.Abs(dy) < stroke) line = true;                           // equator
        if (Math.Abs(dx) < stroke) line = true;                           // central meridian
        foreach (var ly in new[] { -60.0, 60.0 }) if (Math.Abs(dy - ly) < stroke) line = true; // latitudes
        foreach (var rx in new[] { 58.0 })                                  // meridian ellipse
        {
            double ry = R;
            double f = (dx * dx) / (rx * rx) + (dy * dy) / (ry * ry) - 1;
            double gx = 2 * dx / (rx * rx), gy = 2 * dy / (ry * ry);
            double gl = Math.Sqrt(gx * gx + gy * gy);
            if (gl > 1e-9 && Math.Abs(f) / gl < stroke) line = true;
        }
        if (line) { cr = 255; cg = 255; cb = 255; }
        if (R - d < outline) { cr = 0x10; cg = 0x46; cb = 0x96; }        // rim
        r += cr; g += cg; b += cb; a += 1;
    }
    int n = SS * SS, o = (y * S + x) * 4;
    if (a == 0) continue;
    px[o] = (byte)Math.Round(b / a); px[o + 1] = (byte)Math.Round(g / a); px[o + 2] = (byte)Math.Round(r / a);
    px[o + 3] = (byte)Math.Round(255.0 * a / n);
}
var ico = IconConverter.BitmapToIco(new Bitmap32(S, S, px));
var outPath = args[0];
File.WriteAllBytes(outPath, ico);
Console.WriteLine($"wrote {ico.Length} bytes");
