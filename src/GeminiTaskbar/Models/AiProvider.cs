using System.Windows.Media;

using Color = System.Windows.Media.Color;

namespace GeminiTaskbar.Models;

public enum AiProvider
{
    Gemini,
    Claude,
    ChatGpt
}

public static class AiProviderMetadata
{
    public static AiProvider Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return AiProvider.Gemini;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "claude" => AiProvider.Claude,
            "chatgpt" or "codex" or "openai" => AiProvider.ChatGpt,
            _ => AiProvider.Gemini
        };
    }

    public static string ToKey(AiProvider p) => p switch
    {
        AiProvider.Claude => "Claude",
        AiProvider.ChatGpt => "ChatGpt",
        _ => "Gemini"
    };

    public static string DisplayName(AiProvider p) => p switch
    {
        AiProvider.Claude => "Claude",
        AiProvider.ChatGpt => "ChatGPT",
        _ => "Gemini"
    };

    public static string LeadPlaceholder(AiProvider p) => p switch
    {
        AiProvider.Claude => "Claude'a sor...",
        AiProvider.ChatGpt => "ChatGPT'ye sor...",
        _ => "Gemini'ye sor..."
    };

    public static string LogoPackUri(AiProvider p, bool isDarkSurface) => p switch
    {
        AiProvider.Claude => "pack://application:,,,/Assets/claude_logo.png",
        AiProvider.ChatGpt => isDarkSurface
            ? "pack://application:,,,/Assets/chatgpt_logo_light.png"
            : "pack://application:,,,/Assets/chatgpt_logo_dark.png",
        _ => "pack://application:,,,/Assets/gemini_logo.png"
    };

    public static AiProvider Next(AiProvider p) => p switch
    {
        AiProvider.Gemini => AiProvider.Claude,
        AiProvider.Claude => AiProvider.ChatGpt,
        _ => AiProvider.Gemini
    };

    public static AiProvider Previous(AiProvider p) => p switch
    {
        AiProvider.Gemini => AiProvider.ChatGpt,
        AiProvider.ChatGpt => AiProvider.Claude,
        _ => AiProvider.Gemini
    };

    public static (Color C0, Color C1, Color C2, Color C3) AuroraColors(AiProvider p) => p switch
    {
        AiProvider.Claude => (
            Color.FromRgb(0xD9, 0x77, 0x57),
            Color.FromRgb(0xF4, 0xA8, 0x7E),
            Color.FromRgb(0xC2, 0x5A, 0x38),
            Color.FromRgb(0xE8, 0x8D, 0x67)),
        AiProvider.ChatGpt => (
            Color.FromRgb(0x10, 0xA3, 0x7F),
            Color.FromRgb(0x34, 0xD3, 0x99),
            Color.FromRgb(0xD8, 0xE4, 0xEC),
            Color.FromRgb(0x0D, 0x94, 0x88)),
        _ => (
            Color.FromRgb(0xEA, 0x43, 0x35),
            Color.FromRgb(0xFB, 0xBC, 0x05),
            Color.FromRgb(0x34, 0xA8, 0x53),
            Color.FromRgb(0x42, 0x85, 0xF4))
    };

    public static Color AccentColor(AiProvider p, bool isDarkSurface) => p switch
    {
        AiProvider.Claude => isDarkSurface
            ? Color.FromRgb(0xE8, 0x8D, 0x67)
            : Color.FromRgb(0xC2, 0x5A, 0x38),
        AiProvider.ChatGpt => isDarkSurface
            ? Color.FromRgb(0x34, 0xD3, 0x99)
            : Color.FromRgb(0x0D, 0x8A, 0x6A),
        _ => isDarkSurface
            ? Color.FromRgb(0x8A, 0xB4, 0xF8)
            : Color.FromRgb(0x1A, 0x73, 0xE8)
    };
}
