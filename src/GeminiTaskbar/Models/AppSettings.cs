using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GeminiTaskbar.Models;

public sealed class AppSettings
{
    private static readonly string[] ValidThemeNames =
    [
        "Auto",
        "GeminiGlass",
        "OledBlack",
        "NeonPurple",
        "IceWhite",
        "SystemAccent"
    ];

    private static readonly string[] ValidHotkeyPresets =
    [
        "Ctrl+Alt+Space",
        "Ctrl+Shift+Space",
        "Alt+Space",
        "Ctrl+Alt+G"
    ];

    public List<string> Placeholders { get; set; } = CreateDefaultPlaceholders();

    public int DisplayDurationMs { get; set; } = 150000;

    public int CharDropDelayMs { get; set; } = 45;

    public int CharTypeDelayMs { get; set; } = 65;

    public bool DefaultNewChat { get; set; } = true;

    public bool AnchorOverlayAboveBar { get; set; } = true;

    public int OverlayGapPx { get; set; } = 8;

    public bool EnableTypingAnimations { get; set; } = true;

    public string GeminiExePath { get; set; } = GetDefaultGeminiExePath();

    public bool StartWithWindows { get; set; } = true;

    public string ThemeName { get; set; } = "GeminiGlass";

    public bool EnableAutoExpand { get; set; } = true;

    public int MaxExpandedWidthPx { get; set; } = 420;

    public bool EnableDynamicPlaceholders { get; set; } = true;

    public bool EnableGamePauseMode { get; set; } = true;

    public bool EnablePowerSaverOnBattery { get; set; } = true;

    public bool EnableVoiceButton { get; set; } = true;

    public bool EnableExperimentalMultiline { get; set; } = true;

    public bool EnableExperimentalYakishAi { get; set; } = false;

    public bool YakishAiAutoSendWhatsApp { get; set; } = false;

    public bool EnableQuickPreviewBubble { get; set; } = true;

    public bool PreferAgyQuickAnswer { get; set; } = true;

    public string AgyModel { get; set; } = "gemini-4-hydrogen-low";

    public string AgyExePath { get; set; } = "agy";

    public string ActiveProvider { get; set; } = "Gemini"; // "Gemini", "Claude", "ChatGpt"

    public string ClaudeModel { get; set; } = "haiku";

    public string ClaudeExePath { get; set; } = "claude";

    public string ChatGptModel { get; set; } = "gpt-5.1-codex-mini";

    public string ChatGptExePath { get; set; } = "codex";

    public bool EnableAuroraBorder { get; set; } = true;

    public bool EnableMagneticLogo { get; set; } = true;

    public bool EnableSmoothCaret { get; set; } = true;

    public bool EnableSparkleDissolve { get; set; } = true;

    public bool EnableGlobalHotkey { get; set; } = true;

    public string GlobalHotkeyPreset { get; set; } = "Ctrl+Alt+Space";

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
        StartWithWindows = StartWithWindows,
        ThemeName = ThemeName,
        EnableAutoExpand = EnableAutoExpand,
        MaxExpandedWidthPx = MaxExpandedWidthPx,
        EnableDynamicPlaceholders = EnableDynamicPlaceholders,
        EnableGamePauseMode = EnableGamePauseMode,
        EnablePowerSaverOnBattery = EnablePowerSaverOnBattery,
        EnableVoiceButton = EnableVoiceButton,
        EnableExperimentalMultiline = EnableExperimentalMultiline,
        EnableExperimentalYakishAi = EnableExperimentalYakishAi,
        YakishAiAutoSendWhatsApp = YakishAiAutoSendWhatsApp,
        EnableQuickPreviewBubble = EnableQuickPreviewBubble,
        PreferAgyQuickAnswer = PreferAgyQuickAnswer,
        AgyModel = AgyModel,
        AgyExePath = AgyExePath,
        ActiveProvider = ActiveProvider,
        ClaudeModel = ClaudeModel,
        ClaudeExePath = ClaudeExePath,
        ChatGptModel = ChatGptModel,
        ChatGptExePath = ChatGptExePath,
        EnableAuroraBorder = EnableAuroraBorder,
        EnableMagneticLogo = EnableMagneticLogo,
        EnableSmoothCaret = EnableSmoothCaret,
        EnableSparkleDissolve = EnableSparkleDissolve,
        EnableGlobalHotkey = EnableGlobalHotkey,
        GlobalHotkeyPreset = GlobalHotkeyPreset
    };

    public void Normalize()
    {
        DisplayDurationMs = Math.Clamp(DisplayDurationMs, 1000, 600000);
        CharDropDelayMs = Math.Clamp(CharDropDelayMs, 10, 150);
        CharTypeDelayMs = Math.Clamp(CharTypeDelayMs, 15, 180);
        OverlayGapPx = Math.Clamp(OverlayGapPx, 0, 64);
        MaxExpandedWidthPx = Math.Clamp(MaxExpandedWidthPx, 240, 680);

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

        var matchedTheme = ValidThemeNames.FirstOrDefault(
            name => string.Equals(name, ThemeName?.Trim(), StringComparison.OrdinalIgnoreCase));
        ThemeName = matchedTheme ?? "GeminiGlass";

        AgyModel = string.IsNullOrWhiteSpace(AgyModel)
            ? "gemini-4-hydrogen-low"
            : AgyModel.Trim();

        AgyExePath = string.IsNullOrWhiteSpace(AgyExePath)
            ? "agy"
            : AgyExePath.Trim();

        ActiveProvider = ActiveProvider?.Trim().ToLowerInvariant() switch
        {
            "claude" => "Claude",
            "chatgpt" or "codex" or "openai" => "ChatGpt",
            "yakishai" or "yakish" => EnableExperimentalYakishAi ? "YakishAi" : "Gemini",
            _ => "Gemini"
        };

        ClaudeModel = string.IsNullOrWhiteSpace(ClaudeModel)
            ? "haiku"
            : ClaudeModel.Trim();

        ClaudeExePath = string.IsNullOrWhiteSpace(ClaudeExePath)
            ? "claude"
            : ClaudeExePath.Trim();

        ChatGptModel = string.IsNullOrWhiteSpace(ChatGptModel)
            ? "gpt-5.1-codex-mini"
            : ChatGptModel.Trim();

        ChatGptExePath = string.IsNullOrWhiteSpace(ChatGptExePath)
            ? "codex"
            : ChatGptExePath.Trim();

        var matchedHotkey = ValidHotkeyPresets.FirstOrDefault(
            preset => string.Equals(preset, GlobalHotkeyPreset?.Trim(), StringComparison.OrdinalIgnoreCase));
        GlobalHotkeyPreset = matchedHotkey ?? "Ctrl+Alt+Space";
    }
}
