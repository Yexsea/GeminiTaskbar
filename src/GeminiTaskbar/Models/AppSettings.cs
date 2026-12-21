using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GeminiTaskbar.Models;

public sealed class AppSettings
{
    public List<string> Placeholders { get; set; } = CreateDefaultPlaceholders();

    public int DisplayDurationMs { get; set; } = 10000;

    public int CharDropDelayMs { get; set; } = 38;

    public int CharTypeDelayMs { get; set; } = 58;

    public bool DefaultNewChat { get; set; } = true;

    public bool AnchorOverlayAboveBar { get; set; } = true;

    public int OverlayGapPx { get; set; } = 8;

    public bool EnableTypingAnimations { get; set; } = true;

    public string GeminiExePath { get; set; } = GetDefaultGeminiExePath();

    public bool StartWithWindows { get; set; } = true;

    public static List<string> CreateDefaultPlaceholders() =>
    [
        "Gemini'ye sor...",
        "Aklındaki ne?",
        "Bir fikir bul...",
        "Kod yazdır...",
        "Özetle veya çevir...",
        "Hızlıca araştır..."
    ];

    public static string GetDefaultGeminiExePath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Google",
            "Gemini",
            "Gemini.exe");

    public AppSettings Clone() => new()
    {
        Placeholders = Placeholders is null
            ? CreateDefaultPlaceholders()
            : new List<string>(Placeholders),
        DisplayDurationMs = DisplayDurationMs,
        CharDropDelayMs = CharDropDelayMs,
        CharTypeDelayMs = CharTypeDelayMs,
        DefaultNewChat = DefaultNewChat,
        AnchorOverlayAboveBar = AnchorOverlayAboveBar,
        OverlayGapPx = OverlayGapPx,
        EnableTypingAnimations = EnableTypingAnimations,
        GeminiExePath = GeminiExePath,
        StartWithWindows = StartWithWindows
    };

    public void Normalize()
    {
        DisplayDurationMs = Math.Clamp(DisplayDurationMs, 1000, 120000);
        CharDropDelayMs = Math.Clamp(CharDropDelayMs, 10, 150);
        CharTypeDelayMs = Math.Clamp(CharTypeDelayMs, 15, 180);
        OverlayGapPx = Math.Clamp(OverlayGapPx, 0, 64);

        var cleanedPlaceholders = (Placeholders ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim())
            .ToList();

        Placeholders = cleanedPlaceholders.Count > 0
            ? cleanedPlaceholders
            : CreateDefaultPlaceholders();

        if (string.IsNullOrWhiteSpace(GeminiExePath))
        {
            GeminiExePath = GetDefaultGeminiExePath();
        }
        else
        {
            GeminiExePath = GeminiExePath.Trim();
        }
    }
}
