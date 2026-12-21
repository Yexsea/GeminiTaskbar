using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace GeminiTaskbar.Services;

public sealed record BarThemePalette(
    string Name,
    string DisplayName,
    bool IsDark,
    System.Windows.Media.Brush PillBackground,
    System.Windows.Media.Brush PillHoverBackground,
    System.Windows.Media.Brush PillFocusBackground,
    System.Windows.Media.Brush PillBorder,
    System.Windows.Media.Brush PillHoverBorder,
    System.Windows.Media.Brush PillFocusBorder,
    System.Windows.Media.Brush TextForeground,
    System.Windows.Media.Brush PlaceholderForeground,
    System.Windows.Media.Brush CaretBrush,
    System.Windows.Media.Brush SparkBrush,
    System.Windows.Media.Brush TopHighlightBrush,
    System.Windows.Media.Color PopupSurfaceColor,
    System.Windows.Media.Color PopupBorderColor,
    System.Windows.Media.Brush PopupSurface,
    System.Windows.Media.Brush PopupBorder,
    System.Windows.Media.Brush PopupDivider,
    System.Windows.Media.Brush PopupChipBackground,
    System.Windows.Media.Brush PopupChipBorder,
    System.Windows.Media.Brush PopupSecondaryText,
    System.Windows.Media.Brush PopupMutedText,
    System.Windows.Media.Brush PopupCodeBackground,
    System.Windows.Media.Brush PopupCodeBorder,
    System.Windows.Media.Brush PopupButtonBackground,
    System.Windows.Media.Brush PopupButtonHoverBackground,
    System.Windows.Media.Brush PopupAccentBrush);

public static class ThemeService
{
    public static IReadOnlyList<(string Key, string Label)> AvailableThemes { get; } =
    [
        ("GeminiGlass", "Gemini Cam (Yarı Saydam)"),
        ("Auto", "Windows 11 Varsayılan (Koyu/Açık Oto)"),
        ("OledBlack", "OLED Saf Siyah"),
        ("NeonPurple", "Neon Mor"),
        ("IceWhite", "Buz Beyazı"),
        ("SystemAccent", "Windows Vurgu Rengi")
    ];

    public static bool ReadSystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int systemLight)
            {
                return systemLight == 0;
            }

            if (key?.GetValue("AppsUseLightTheme") is int appsLight)
            {
                return appsLight == 0;
            }
        }
        catch
        {
            // Registry read failure falls back to dark theme.
        }

        return true;
    }

    public static System.Windows.Media.Color ReadWindowsAccentColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgr)
            {
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                return System.Windows.Media.Color.FromArgb(0xFF, r, g, b);
            }
        }
        catch
        {
            // Registry read failure falls back to default blue accent.
        }

        return System.Windows.Media.Color.FromArgb(0xFF, 0x4E, 0x8D, 0xF7);
    }

    public static BarThemePalette Resolve(string? themeName)
    {
        var key = (themeName ?? string.Empty).Trim();
        return key.ToLowerInvariant() switch
        {
            "auto" => ReadSystemUsesDarkTheme()
                ? CreateWindowsDark()
                : CreateWindowsLight(),
            "oledblack" => CreateOledBlack(),
            "neonpurple" => CreateNeonPurple(),
            "icewhite" => CreateIceWhite(),
            "systemaccent" => CreateSystemAccent(),
            _ => CreateGeminiGlass()
        };
    }

    private static BarThemePalette CreateGeminiGlass() => new(
        Name: "GeminiGlass",
        DisplayName: "Gemini Cam (Yarı Saydam)",
        IsDark: true,
        PillBackground: VerticalGlass(
            FromHex(0xFF, 0x2F, 0x32, 0x3C),
            FromHex(0xFF, 0x23, 0x25, 0x2E)),
        PillHoverBackground: VerticalGlass(
            FromHex(0xFF, 0x38, 0x3C, 0x48),
            FromHex(0xFF, 0x2B, 0x2E, 0x39)),
        PillFocusBackground: VerticalGlass(
            FromHex(0xFF, 0x26, 0x29, 0x33),
            FromHex(0xFF, 0x1D, 0x1F, 0x28)),
        PillBorder: Solid(0x4A, 0xFF, 0xFF, 0xFF),
        PillHoverBorder: Solid(0x80, 0xFF, 0xFF, 0xFF),
        PillFocusBorder: Solid(0xFF, 0x7A, 0xA2, 0xF7),
        TextForeground: Solid(0xFF, 0xF2, 0xF5, 0xFA),
        PlaceholderForeground: Solid(0xC2, 0xD0, 0xD8, 0xE8),
        CaretBrush: Solid(0xFF, 0x8A, 0xB4, 0xF8),
        SparkBrush: CreateSparkGradient(
            FromHex(0xFF, 0x8A, 0xB4, 0xF8),
            FromHex(0xFF, 0xC5, 0x8A, 0xF9)),
        TopHighlightBrush: CreateTopHighlight(0x2E),
        PopupSurfaceColor: FromHex(0xF0, 0x1E, 0x20, 0x28),
        PopupBorderColor: FromHex(0x50, 0xFF, 0xFF, 0xFF),
        PopupSurface: Solid(0xF0, 0x1E, 0x20, 0x28),
        PopupBorder: Solid(0x50, 0xFF, 0xFF, 0xFF),
        PopupDivider: Solid(0x28, 0xFF, 0xFF, 0xFF),
        PopupChipBackground: Solid(0x24, 0xFF, 0xFF, 0xFF),
        PopupChipBorder: Solid(0x36, 0xFF, 0xFF, 0xFF),
        PopupSecondaryText: Solid(0xFF, 0xC6, 0xD0, 0xE2),
        PopupMutedText: Solid(0xFF, 0x94, 0xA0, 0xB8),
        PopupCodeBackground: Solid(0xFF, 0x13, 0x15, 0x1C),
        PopupCodeBorder: Solid(0x30, 0xFF, 0xFF, 0xFF),
        PopupButtonBackground: Solid(0x1E, 0xFF, 0xFF, 0xFF),
        PopupButtonHoverBackground: Solid(0x34, 0xFF, 0xFF, 0xFF),
        PopupAccentBrush: Solid(0xFF, 0x8A, 0xB4, 0xF8));

    private static BarThemePalette CreateWindowsDark() => new(
        Name: "Auto",
        DisplayName: "Windows 11 Varsayılan (Koyu)",
        IsDark: true,
        PillBackground: Solid(0xFF, 0x33, 0x33, 0x33),
        PillHoverBackground: Solid(0xFF, 0x3D, 0x3D, 0x3D),
        PillFocusBackground: Solid(0xFF, 0x2B, 0x2B, 0x2B),
        PillBorder: Solid(0x38, 0xFF, 0xFF, 0xFF),
        PillHoverBorder: Solid(0x58, 0xFF, 0xFF, 0xFF),
        PillFocusBorder: Solid(0xFF, 0x60, 0xCD, 0xFF),
        TextForeground: Solid(0xFF, 0xFF, 0xFF, 0xFF),
        PlaceholderForeground: Solid(0xB8, 0xD8, 0xD8, 0xD8),
        CaretBrush: Solid(0xFF, 0x60, 0xCD, 0xFF),
        SparkBrush: CreateSparkGradient(
            FromHex(0xFF, 0x60, 0xCD, 0xFF),
            FromHex(0xFF, 0x8A, 0xB4, 0xF8)),
        TopHighlightBrush: CreateTopHighlight(0x1E),
        PopupSurfaceColor: FromHex(0xF5, 0x24, 0x24, 0x24),
        PopupBorderColor: FromHex(0x40, 0xFF, 0xFF, 0xFF),
        PopupSurface: Solid(0xF5, 0x24, 0x24, 0x24),
        PopupBorder: Solid(0x40, 0xFF, 0xFF, 0xFF),
        PopupDivider: Solid(0x26, 0xFF, 0xFF, 0xFF),
        PopupChipBackground: Solid(0x22, 0xFF, 0xFF, 0xFF),
        PopupChipBorder: Solid(0x34, 0xFF, 0xFF, 0xFF),
        PopupSecondaryText: Solid(0xFF, 0xD0, 0xD0, 0xD0),
        PopupMutedText: Solid(0xFF, 0x9E, 0x9E, 0x9E),
        PopupCodeBackground: Solid(0xFF, 0x18, 0x18, 0x18),
        PopupCodeBorder: Solid(0x2E, 0xFF, 0xFF, 0xFF),
        PopupButtonBackground: Solid(0x1C, 0xFF, 0xFF, 0xFF),
        PopupButtonHoverBackground: Solid(0x30, 0xFF, 0xFF, 0xFF),
        PopupAccentBrush: Solid(0xFF, 0x60, 0xCD, 0xFF));

    private static BarThemePalette CreateWindowsLight() => new(
        Name: "Auto",
        DisplayName: "Windows 11 Varsayılan (Açık)",
        IsDark: false,
        PillBackground: Solid(0xFF, 0xF6, 0xF6, 0xF6),
        PillHoverBackground: Solid(0xFF, 0xFF, 0xFF, 0xFF),
        PillFocusBackground: Solid(0xFF, 0xFF, 0xFF, 0xFF),
        PillBorder: Solid(0x28, 0x00, 0x00, 0x00),
        PillHoverBorder: Solid(0x42, 0x00, 0x00, 0x00),
        PillFocusBorder: Solid(0xFF, 0x00, 0x67, 0xC0),
        TextForeground: Solid(0xFF, 0x1A, 0x1A, 0x1A),
        PlaceholderForeground: Solid(0xFF, 0x5C, 0x5C, 0x5C),
        CaretBrush: Solid(0xFF, 0x00, 0x67, 0xC0),
        SparkBrush: CreateSparkGradient(
            FromHex(0xFF, 0x1A, 0x73, 0xE8),
            FromHex(0xFF, 0x7B, 0x5E, 0xD6)),
        TopHighlightBrush: CreateTopHighlight(0x70),
        PopupSurfaceColor: FromHex(0xFA, 0xF9, 0xF9, 0xF9),
        PopupBorderColor: FromHex(0x30, 0x00, 0x00, 0x00),
        PopupSurface: Solid(0xFA, 0xF9, 0xF9, 0xF9),
        PopupBorder: Solid(0x30, 0x00, 0x00, 0x00),
        PopupDivider: Solid(0x1F, 0x00, 0x00, 0x00),
        PopupChipBackground: Solid(0x10, 0x00, 0x00, 0x00),
        PopupChipBorder: Solid(0x22, 0x00, 0x00, 0x00),
        PopupSecondaryText: Solid(0xFF, 0x3D, 0x3D, 0x3D),
        PopupMutedText: Solid(0xFF, 0x62, 0x62, 0x62),
        PopupCodeBackground: Solid(0xFF, 0xED, 0xF0, 0xF4),
        PopupCodeBorder: Solid(0x24, 0x00, 0x00, 0x00),
        PopupButtonBackground: Solid(0x0E, 0x00, 0x00, 0x00),
        PopupButtonHoverBackground: Solid(0x1B, 0x00, 0x00, 0x00),
        PopupAccentBrush: Solid(0xFF, 0x00, 0x67, 0xC0));

    private static BarThemePalette CreateOledBlack() => new(
        Name: "OledBlack",
        DisplayName: "OLED Saf Siyah",
        IsDark: true,
        PillBackground: Solid(0xFF, 0x0A, 0x0A, 0x0C),
        PillHoverBackground: Solid(0xFF, 0x14, 0x14, 0x18),
        PillFocusBackground: Solid(0xFF, 0x06, 0x06, 0x08),
        PillBorder: Solid(0xFF, 0x24, 0x24, 0x2A),
        PillHoverBorder: Solid(0xFF, 0x3A, 0x3A, 0x46),
        PillFocusBorder: Solid(0xFF, 0x7A, 0xA2, 0xF7),
        TextForeground: Solid(0xFF, 0xF5, 0xF7, 0xFA),
        PlaceholderForeground: Solid(0xFF, 0x8D, 0x93, 0xA5),
        CaretBrush: Solid(0xFF, 0x7A, 0xA2, 0xF7),
        SparkBrush: CreateSparkGradient(
            FromHex(0xFF, 0x7A, 0xA2, 0xF7),
            FromHex(0xFF, 0xBB, 0x9A, 0xF7)),
        TopHighlightBrush: CreateTopHighlight(0x18),
        PopupSurfaceColor: FromHex(0xFA, 0x09, 0x09, 0x0B),
        PopupBorderColor: FromHex(0xFF, 0x24, 0x24, 0x2A),
        PopupSurface: Solid(0xFA, 0x09, 0x09, 0x0B),
        PopupBorder: Solid(0xFF, 0x24, 0x24, 0x2A),
        PopupDivider: Solid(0xFF, 0x1F, 0x1F, 0x26),
        PopupChipBackground: Solid(0xFF, 0x16, 0x16, 0x1B),
        PopupChipBorder: Solid(0xFF, 0x2B, 0x2B, 0x34),
        PopupSecondaryText: Solid(0xFF, 0xC5, 0xCA, 0xD8),
        PopupMutedText: Solid(0xFF, 0x8D, 0x93, 0xA5),
        PopupCodeBackground: Solid(0xFF, 0x02, 0x02, 0x03),
        PopupCodeBorder: Solid(0xFF, 0x24, 0x24, 0x2A),
        PopupButtonBackground: Solid(0xFF, 0x14, 0x14, 0x19),
        PopupButtonHoverBackground: Solid(0xFF, 0x22, 0x22, 0x2B),
        PopupAccentBrush: Solid(0xFF, 0x7A, 0xA2, 0xF7));

    private static BarThemePalette CreateNeonPurple() => new(
        Name: "NeonPurple",
        DisplayName: "Neon Mor",
        IsDark: true,
        PillBackground: VerticalGlass(
            FromHex(0xFA, 0x22, 0x18, 0x38),
            FromHex(0xF8, 0x19, 0x12, 0x2B)),
        PillHoverBackground: VerticalGlass(
            FromHex(0xFC, 0x2C, 0x1F, 0x48),
            FromHex(0xFA, 0x22, 0x18, 0x38)),
        PillFocusBackground: Solid(0xFC, 0x18, 0x11, 0x29),
        PillBorder: Solid(0xFF, 0x5D, 0x3F, 0xD3),
        PillHoverBorder: Solid(0xFF, 0x8B, 0x5C, 0xF6),
        PillFocusBorder: Solid(0xFF, 0xA8, 0x55, 0xF7),
        TextForeground: Solid(0xFF, 0xF5, 0xF0, 0xFF),
        PlaceholderForeground: Solid(0xC8, 0xC4, 0xB5, 0xFD),
        CaretBrush: Solid(0xFF, 0xC0, 0x84, 0xFC),
        SparkBrush: CreateSparkGradient(
            FromHex(0xFF, 0xA8, 0x55, 0xF7),
            FromHex(0xFF, 0xEC, 0x48, 0x99)),
        TopHighlightBrush: CreateTopHighlight(0x30),
        PopupSurfaceColor: FromHex(0xF2, 0x18, 0x11, 0x29),
        PopupBorderColor: FromHex(0xCC, 0x7C, 0x3A, 0xED),
        PopupSurface: Solid(0xF2, 0x18, 0x11, 0x29),
        PopupBorder: Solid(0xCC, 0x7C, 0x3A, 0xED),
        PopupDivider: Solid(0x40, 0xA8, 0x55, 0xF7),
        PopupChipBackground: Solid(0x2E, 0xA8, 0x55, 0xF7),
        PopupChipBorder: Solid(0x66, 0xA8, 0x55, 0xF7),
        PopupSecondaryText: Solid(0xFF, 0xDC, 0xD0, 0xFF),
        PopupMutedText: Solid(0xFF, 0xAE, 0x9C, 0xD6),
        PopupCodeBackground: Solid(0xFF, 0x10, 0x0B, 0x1C),
        PopupCodeBorder: Solid(0x48, 0x8B, 0x5C, 0xF6),
        PopupButtonBackground: Solid(0x26, 0xA8, 0x55, 0xF7),
        PopupButtonHoverBackground: Solid(0x44, 0xA8, 0x55, 0xF7),
        PopupAccentBrush: Solid(0xFF, 0xC0, 0x84, 0xFC));

    private static BarThemePalette CreateIceWhite() => new(
        Name: "IceWhite",
        DisplayName: "Buz Beyazı",
        IsDark: false,
        PillBackground: VerticalGlass(
            FromHex(0xFC, 0xF7, 0xFA, 0xFF),
            FromHex(0xFA, 0xEB, 0xF0, 0xF7)),
        PillHoverBackground: Solid(0xFE, 0xFF, 0xFF, 0xFF),
        PillFocusBackground: Solid(0xFF, 0xFF, 0xFF, 0xFF),
        PillBorder: Solid(0xB8, 0xCB, 0xD5, 0xE1),
        PillHoverBorder: Solid(0xE0, 0x94, 0xA3, 0xB8),
        PillFocusBorder: Solid(0xFF, 0x3B, 0x82, 0xF6),
        TextForeground: Solid(0xFF, 0x18, 0x1A, 0x1F),
        PlaceholderForeground: Solid(0xFF, 0x5A, 0x65, 0x77),
        CaretBrush: Solid(0xFF, 0x25, 0x63, 0xEB),
        SparkBrush: CreateSparkGradient(
            FromHex(0xFF, 0x3B, 0x82, 0xF6),
            FromHex(0xFF, 0x06, 0xB6, 0xD4)),
        TopHighlightBrush: CreateTopHighlight(0x88),
        PopupSurfaceColor: FromHex(0xF2, 0xF8, 0xFA, 0xFC),
        PopupBorderColor: FromHex(0xC0, 0xCB, 0xD5, 0xE1),
        PopupSurface: Solid(0xF2, 0xF8, 0xFA, 0xFC),
        PopupBorder: Solid(0xC0, 0xCB, 0xD5, 0xE1),
        PopupDivider: Solid(0x88, 0xCB, 0xD5, 0xE1),
        PopupChipBackground: Solid(0xFF, 0xEA, 0xEF, 0xF6),
        PopupChipBorder: Solid(0xD0, 0xCB, 0xD5, 0xE1),
        PopupSecondaryText: Solid(0xFF, 0x33, 0x41, 0x55),
        PopupMutedText: Solid(0xFF, 0x5A, 0x65, 0x77),
        PopupCodeBackground: Solid(0xFF, 0xE9, 0xEE, 0xF5),
        PopupCodeBorder: Solid(0xC8, 0xCB, 0xD5, 0xE1),
        PopupButtonBackground: Solid(0xE6, 0xE2, 0xE8, 0xF0),
        PopupButtonHoverBackground: Solid(0xFF, 0xD5, 0xDF, 0xEC),
        PopupAccentBrush: Solid(0xFF, 0x25, 0x63, 0xEB));

    private static BarThemePalette CreateSystemAccent()
    {
        var accent = ReadWindowsAccentColor();
        var tintedBg = System.Windows.Media.Color.FromArgb(
            0xFA,
            MixByte(0x22, accent.R, 0.16),
            MixByte(0x24, accent.G, 0.16),
            MixByte(0x2C, accent.B, 0.16));
        var tintedHover = System.Windows.Media.Color.FromArgb(
            0xFC,
            MixByte(0x2B, accent.R, 0.22),
            MixByte(0x2D, accent.G, 0.22),
            MixByte(0x36, accent.B, 0.22));
        var tintedFocus = System.Windows.Media.Color.FromArgb(
            0xFE,
            MixByte(0x1B, accent.R, 0.18),
            MixByte(0x1D, accent.G, 0.18),
            MixByte(0x25, accent.B, 0.18));
        var border = System.Windows.Media.Color.FromArgb(0x9A, accent.R, accent.G, accent.B);
        var hoverBorder = System.Windows.Media.Color.FromArgb(0xCC, accent.R, accent.G, accent.B);
        var focusBorder = System.Windows.Media.Color.FromArgb(0xFF, accent.R, accent.G, accent.B);
        var sparkEnd = System.Windows.Media.Color.FromArgb(
            0xFF,
            MixByte(accent.R, 0xFF, 0.35),
            MixByte(accent.G, 0xFF, 0.35),
            MixByte(accent.B, 0xFF, 0.35));

        var popupSurfaceColor = System.Windows.Media.Color.FromArgb(
            0xF2,
            MixByte(0x16, accent.R, 0.12),
            MixByte(0x18, accent.G, 0.12),
            MixByte(0x20, accent.B, 0.12));
        var popupBorderColor = System.Windows.Media.Color.FromArgb(0x88, accent.R, accent.G, accent.B);

        return new BarThemePalette(
            Name: "SystemAccent",
            DisplayName: "Windows Vurgu Rengi",
            IsDark: true,
            PillBackground: Solid(tintedBg),
            PillHoverBackground: Solid(tintedHover),
            PillFocusBackground: Solid(tintedFocus),
            PillBorder: Solid(border),
            PillHoverBorder: Solid(hoverBorder),
            PillFocusBorder: Solid(focusBorder),
            TextForeground: Solid(0xFF, 0xF5, 0xF7, 0xFB),
            PlaceholderForeground: Solid(0xC4, 0xD2, 0xDC, 0xEC),
            CaretBrush: Solid(sparkEnd),
            SparkBrush: CreateSparkGradient(accent, sparkEnd),
            TopHighlightBrush: CreateTopHighlight(0x2C),
            PopupSurfaceColor: popupSurfaceColor,
            PopupBorderColor: popupBorderColor,
            PopupSurface: Solid(popupSurfaceColor),
            PopupBorder: Solid(popupBorderColor),
            PopupDivider: Solid(0x36, accent.R, accent.G, accent.B),
            PopupChipBackground: Solid(0x28, accent.R, accent.G, accent.B),
            PopupChipBorder: Solid(0x5A, accent.R, accent.G, accent.B),
            PopupSecondaryText: Solid(0xFF, 0xD2, 0xDC, 0xEC),
            PopupMutedText: Solid(0xFF, 0x9E, 0xAC, 0xC2),
            PopupCodeBackground: Solid(
                0xFF,
                MixByte(0x0E, accent.R, 0.08),
                MixByte(0x10, accent.G, 0.08),
                MixByte(0x16, accent.B, 0.08)),
            PopupCodeBorder: Solid(0x40, accent.R, accent.G, accent.B),
            PopupButtonBackground: Solid(0x22, accent.R, accent.G, accent.B),
            PopupButtonHoverBackground: Solid(0x3E, accent.R, accent.G, accent.B),
            PopupAccentBrush: Solid(sparkEnd));
    }

    private static byte MixByte(byte baseChannel, byte targetChannel, double ratio)
    {
        var value = baseChannel + ((targetChannel - baseChannel) * ratio);
        return (byte)Math.Clamp(Math.Round(value), 0, 255);
    }

    private static System.Windows.Media.Color FromHex(byte a, byte r, byte g, byte b) =>
        System.Windows.Media.Color.FromArgb(a, r, g, b);

    private static System.Windows.Media.SolidColorBrush Solid(byte a, byte r, byte g, byte b) =>
        Solid(System.Windows.Media.Color.FromArgb(a, r, g, b));

    private static System.Windows.Media.SolidColorBrush Solid(System.Windows.Media.Color color)
    {
        var brush = new System.Windows.Media.SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static System.Windows.Media.LinearGradientBrush CreateSparkGradient(
        System.Windows.Media.Color start,
        System.Windows.Media.Color end)
    {
        var brush = new System.Windows.Media.LinearGradientBrush(start, end, 45);
        brush.Freeze();
        return brush;
    }

    private static System.Windows.Media.LinearGradientBrush VerticalGlass(
        System.Windows.Media.Color top,
        System.Windows.Media.Color bottom)
    {
        var brush = new System.Windows.Media.LinearGradientBrush(
            top,
            bottom,
            new System.Windows.Point(0, 0),
            new System.Windows.Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private static System.Windows.Media.LinearGradientBrush CreateTopHighlight(byte alpha)
    {
        var brush = new System.Windows.Media.LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };
        brush.GradientStops.Add(new System.Windows.Media.GradientStop(
            System.Windows.Media.Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF), 0.0));
        brush.GradientStops.Add(new System.Windows.Media.GradientStop(
            System.Windows.Media.Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.0));
        brush.Freeze();
        return brush;
    }
}
