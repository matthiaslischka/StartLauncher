using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using StartLauncher.Core.Settings;

namespace StartLauncher.App.Infrastructure;

/// <summary>
/// STARTLAUNCHER's colors on top of the WPF Fluent theme: a brand accent (instead of the Windows accent,
/// which can be gray) and one color per shortcut type. Values differ for light and dark.
/// The brushes are put directly into Application.Resources, which wins over the Fluent theme dictionaries,
/// and are replaced whenever the effective theme changes.
/// </summary>
public static class BrandPalette
{
    private static Theme _theme = Theme.System;
    private static bool _listening;

    private sealed record Palette(
        Color Accent, Color AccentHover, Color AccentPressed, Color AccentText, Color OnAccent,
        Color Url, Color App, Color File, Color Folder, Color Cmd, Color PowerShell, Color Other,
        Color Danger, byte TileAlpha);

    private static readonly Palette Light = new(
        Accent: Rgb(0x4F46E5), AccentHover: Rgb(0x6159EA), AccentPressed: Rgb(0x7770EE), AccentText: Rgb(0x4338CA),
        OnAccent: Colors.White,
        Url: Rgb(0x2563EB), App: Rgb(0x7C3AED), File: Rgb(0x0F8A7E), Folder: Rgb(0xC26A06),
        Cmd: Rgb(0x15803D), PowerShell: Rgb(0x0369A1), Other: Rgb(0x6B7280),
        Danger: Rgb(0xC42B1C), TileAlpha: 0x1F);

    private static readonly Palette Dark = new(
        Accent: Rgb(0xA5A0FF), AccentHover: Rgb(0x958FF7), AccentPressed: Rgb(0x857EEC), AccentText: Rgb(0xBDB9FF),
        OnAccent: Rgb(0x14113A),
        Url: Rgb(0x6EA8FE), App: Rgb(0xB197FC), File: Rgb(0x3DD6C3), Folder: Rgb(0xFBBF24),
        Cmd: Rgb(0x5EE08B), PowerShell: Rgb(0x56C2F5), Other: Rgb(0x9CA3AF),
        Danger: Rgb(0xFF99A4), TileAlpha: 0x2E);

    /// <summary>Applies the palette for <paramref name="theme"/> (System follows the Windows app theme).</summary>
    public static void Apply(Theme theme)
    {
        _theme = theme;
        if (!_listening)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _listening = true;
        }
        Write(IsDark(theme) ? Dark : Light);
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_theme != Theme.System || e.Category != UserPreferenceCategory.General) return;
        Application.Current?.Dispatcher.BeginInvoke(() => Write(IsDark(Theme.System) ? Dark : Light));
    }

    public static bool IsDark(Theme theme) => theme switch
    {
        Theme.Dark => true,
        Theme.Light => false,
        _ => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is int light && light == 0,
    };

    private static void Write(Palette p)
    {
        var r = Application.Current?.Resources;
        if (r is null) return;

        // Fluent accent keys (colors and brushes) so every accent control uses the brand color.
        r["SystemAccentColor"] = p.Accent;
        r["SystemAccentColorLight1"] = p.Accent;
        r["SystemAccentColorLight2"] = p.Accent;
        r["SystemAccentColorLight3"] = p.Accent;
        r["SystemAccentColorDark1"] = p.Accent;
        r["SystemAccentColorDark2"] = p.AccentHover;
        r["SystemAccentColorDark3"] = p.AccentPressed;
        r["AccentFillColorDefaultBrush"] = Brush(p.Accent);
        r["AccentFillColorSecondaryBrush"] = Brush(p.AccentHover);
        r["AccentFillColorTertiaryBrush"] = Brush(p.AccentPressed);
        r["AccentTextFillColorPrimaryBrush"] = Brush(p.AccentText);
        r["AccentTextFillColorSecondaryBrush"] = Brush(p.AccentText);
        r["AccentTextFillColorTertiaryBrush"] = Brush(p.AccentText);
        r["TextOnAccentFillColorPrimaryBrush"] = Brush(p.OnAccent);
        r["TextOnAccentFillColorSecondaryBrush"] = Brush(p.OnAccent);
        r["TextOnAccentFillColorSelectedTextBrush"] = Brush(p.OnAccent);
        r["AccentButtonBackground"] = Brush(p.Accent);
        r["AccentButtonBackgroundPointerOver"] = Brush(p.AccentHover);
        r["AccentButtonBackgroundPressed"] = Brush(p.AccentPressed);
        r["AccentButtonForeground"] = Brush(p.OnAccent);
        r["AccentButtonForegroundPointerOver"] = Brush(p.OnAccent);
        r["AccentButtonForegroundPressed"] = Brush(p.OnAccent);

        // Controls that read the accent through SystemColors (radio buttons, list selection, …).
        r[SystemColors.AccentColorKey] = p.Accent;
        r[SystemColors.AccentColorLight1Key] = p.Accent;
        r[SystemColors.AccentColorLight2Key] = p.Accent;
        r[SystemColors.AccentColorLight3Key] = p.AccentText;
        r[SystemColors.AccentColorDark1Key] = p.Accent;
        r[SystemColors.AccentColorDark2Key] = p.AccentPressed;
        r[SystemColors.AccentColorDark3Key] = p.AccentText;
        r[SystemColors.AccentColorBrushKey] = Brush(p.Accent);
        r[SystemColors.AccentColorLight1BrushKey] = Brush(p.Accent);
        r[SystemColors.AccentColorLight2BrushKey] = Brush(p.Accent);
        r[SystemColors.AccentColorLight3BrushKey] = Brush(p.AccentText);
        r[SystemColors.AccentColorDark1BrushKey] = Brush(p.Accent);
        r[SystemColors.AccentColorDark2BrushKey] = Brush(p.AccentPressed);
        r[SystemColors.AccentColorDark3BrushKey] = Brush(p.AccentText);
        r[SystemColors.HighlightBrushKey] = Brush(p.Accent, p.TileAlpha);
        r[SystemColors.HighlightTextBrushKey] = Brush(p.AccentText);
        r[SystemColors.InactiveSelectionHighlightBrushKey] = Brush(p.Accent, p.TileAlpha);
        r[SystemColors.InactiveSelectionHighlightTextBrushKey] = Brush(p.AccentText);

        // App-specific keys.
        r["BrandAccentBrush"] = Brush(p.Accent);
        r["BrandAccentTileBrush"] = Brush(p.Accent, p.TileAlpha);
        r["DangerBrush"] = Brush(p.Danger);
        // Group box (§10.1): one neutral tint for every group; the header a little stronger.
        var ink = ReferenceEquals(p, Dark) ? Colors.White : Colors.Black;
        r["GroupBoxBrush"] = Brush(ink, ReferenceEquals(p, Dark) ? (byte)0x0F : (byte)0x09);
        r["GroupHeaderBrush"] = Brush(ink, ReferenceEquals(p, Dark) ? (byte)0x1C : (byte)0x12);
        r["GroupBoxStrokeBrush"] = Brush(ink, ReferenceEquals(p, Dark) ? (byte)0x24 : (byte)0x1A);
        Type(r, "Url", p.Url, p.TileAlpha);
        Type(r, "App", p.App, p.TileAlpha);
        Type(r, "File", p.File, p.TileAlpha);
        Type(r, "Folder", p.Folder, p.TileAlpha);
        Type(r, "Cmd", p.Cmd, p.TileAlpha);
        Type(r, "PowerShell", p.PowerShell, p.TileAlpha);
        Type(r, "Other", p.Other, p.TileAlpha);
    }

    /// <summary>TypeXBrush (glyph/text) and TypeXTileBrush (tinted tile background).</summary>
    private static void Type(ResourceDictionary r, string key, Color c, byte alpha)
    {
        r[$"Type{key}Brush"] = Brush(c);
        r[$"Type{key}TileBrush"] = Brush(c, alpha);
    }

    private static SolidColorBrush Brush(Color c, byte alpha = 0xFF)
    {
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
