using System;
using System.Collections.Generic;
using System.Linq;
using GeminiTaskbar.Models;
using GeminiTaskbar.Services;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class NewFeaturesTests
{
    [Theory]
    [InlineData("145*12", "1740")]
    [InlineData("(450+120)/3", "190")]
    [InlineData("2^10", "1024")]
    [InlineData("12,5 * 4", "50")]
    [InlineData("sqrt(81)", "9")]
    [InlineData("15% of 800", "120")]
    [InlineData("10 % -3", "1")]
    public void QuickEvaluatorService_TryEvaluate_BasicMathReturnsExpectedResult(string expression, string expectedCopyText)
    {
        QuickPreviewResult? result = QuickEvaluatorService.TryEvaluate(expression);

        Assert.NotNull(result);
        Assert.Equal(QuickPreviewKind.Math, result.Kind);
        Assert.Equal(expectedCopyText, result.CopyText);
        Assert.StartsWith("= ", result.PrimaryText);
    }

    [Theory]
    [InlineData("2026")]
    [InlineData("42")]
    [InlineData("Merhaba dünya")]
    public void QuickEvaluatorService_TryEvaluate_PlainNumberOrTextReturnsNull(string input)
    {
        QuickPreviewResult? result = QuickEvaluatorService.TryEvaluate(input);

        Assert.Null(result);
    }

    [Fact]
    public void QuickEvaluatorService_TryEvaluate_DivisionByZeroReturnsNull()
    {
        QuickPreviewResult? result = QuickEvaluatorService.TryEvaluate("10 / 0");

        Assert.Null(result);
    }

    [Theory]
    [InlineData("100 km to mi", "62,1371", "mi")]
    [InlineData("100 km->mi", "62,1371", "mi")]
    [InlineData("37 c to f", "98,6", "°F")]
    [InlineData("256 mb to gb", "0,25", "GB")]
    [InlineData("10 kg to lb", "22,0462", "lb")]
    [InlineData("2 saat to dk", "120", "dk")]
    public void QuickEvaluatorService_TryEvaluate_UnitConversionsReturnExpectedResult(
        string input,
        string expectedCopyText,
        string expectedUnit)
    {
        QuickPreviewResult? result = QuickEvaluatorService.TryEvaluate(input);

        Assert.NotNull(result);
        Assert.Equal(QuickPreviewKind.UnitConversion, result.Kind);
        Assert.Equal(expectedCopyText, result.CopyText);
        Assert.Contains(expectedUnit, result.PrimaryText);
    }

    [Theory]
    [InlineData("https://example.com/test", "https://example.com/test")]
    [InlineData("www.google.com", "https://www.google.com")]
    [InlineData("http://localhost:3000", "http://localhost:3000")]
    public void QuickEvaluatorService_TryEvaluate_UrlDetectionReturnsUrlKindWithSuggestedPrompts(
        string input,
        string expectedCopyText)
    {
        QuickPreviewResult? result = QuickEvaluatorService.TryEvaluate(input);

        Assert.NotNull(result);
        Assert.Equal(QuickPreviewKind.Url, result.Kind);
        Assert.Equal(expectedCopyText, result.CopyText);
        Assert.False(string.IsNullOrWhiteSpace(result.SuggestedPrompt));
        Assert.False(string.IsNullOrWhiteSpace(result.SecondarySuggestedPrompt));
    }

    [Theory]
    [InlineData("code", AppContextCategory.Coding)]
    [InlineData("chrome", AppContextCategory.Browser)]
    [InlineData("winword", AppContextCategory.Writing)]
    [InlineData("excel", AppContextCategory.Spreadsheet)]
    [InlineData("discord", AppContextCategory.Communication)]
    [InlineData("spotify", AppContextCategory.Media)]
    [InlineData("unknown_app", AppContextCategory.General)]
    public void DynamicPlaceholderService_ClassifyProcessName_MapsExpectedCategories(
        string processName,
        AppContextCategory expectedCategory)
    {
        AppContextCategory actual = DynamicPlaceholderService.ClassifyProcessName(processName);

        Assert.Equal(expectedCategory, actual);
    }

    [Fact]
    public void DynamicPlaceholderService_BuildContextualPlaceholders_DisabledReturnsOnlyUserPlaceholders()
    {
        var userPlaceholders = new List<string> { "Özel istem 1", "Özel istem 2", "özel istem 1" };
        var morning = new DateTime(2026, 6, 15, 9, 0, 0);

        IReadOnlyList<string> result = DynamicPlaceholderService.BuildContextualPlaceholders(
            userPlaceholders,
            morning,
            activeProcessName: "code",
            enableDynamic: false);

        Assert.Equal(["Özel istem 1", "Özel istem 2"], result);
    }

    [Theory]
    [InlineData("Claude'a sor...", "Gemini'ye sor...")]
    [InlineData("ChatGPT'ye sor...", "Gemini'ye sor...")]
    [InlineData("Gemini'ye sor...", "Claude'a sor...")]
    public void DynamicPlaceholderService_BuildContextualPlaceholders_ExcludesOtherProviderLeadPhrases(
        string activeLead,
        string excludedOtherLead)
    {
        var userPlaceholders = new List<string> { "Gemini'ye sor...", "Claude'a sor...", "Aklındaki ne?" };
        var result = DynamicPlaceholderService.BuildContextualPlaceholders(
            userPlaceholders,
            new DateTime(2026, 6, 15, 14, 0, 0),
            activeProcessName: "code",
            enableDynamic: true,
            providerLeadPhrase: activeLead);

        Assert.Equal(activeLead, result[0]);
        Assert.DoesNotContain(excludedOtherLead, result);
        Assert.Contains("Aklındaki ne?", result);
    }

    [Theory]
    [InlineData(9, "Günü planlayalım")]
    [InlineData(14, "Karşılaştırma yap")]
    [InlineData(19, "Günü toparla...")]
    [InlineData(23, "Gece mesaisi mi?")]
    public void DynamicPlaceholderService_BuildContextualPlaceholders_EnabledIncludesContextualAndTimePhrasesWithoutDuplicates(
        int hour,
        string expectedTimePhrase)
    {
        var userPlaceholders = new List<string> { "Kendi sorum", "Bu hatayı çöz..." };
        var localNow = new DateTime(2026, 6, 15, hour, 30, 0);

        IReadOnlyList<string> result = DynamicPlaceholderService.BuildContextualPlaceholders(
            userPlaceholders,
            localNow,
            activeProcessName: "code",
            enableDynamic: true);

        Assert.True(result.Count > userPlaceholders.Count);
        Assert.Contains("Kendi sorum", result);
        Assert.Contains("Bu hatayı çöz...", result);
        Assert.Contains("Regex oluştur...", result);
        Assert.Contains(expectedTimePhrase, result);
        Assert.All(result, phrase => Assert.True(phrase.Length <= 20, $"Phrase too long for 220px pill: '{phrase}' ({phrase.Length})"));

        var distinctCount = result.Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Assert.Equal(distinctCount, result.Count);
    }

    [Theory]
    [InlineData("VALORANT-Win64-Shipping", true)]
    [InlineData("cs2.exe", true)]
    [InlineData("javaw", false)]
    [InlineData("notepad", false)]
    public void PowerAndGameMonitorService_IsKnownGameProcess_IdentifiesGamesCorrectly(
        string processName,
        bool expected)
    {
        bool actual = PowerAndGameMonitorService.IsKnownGameProcess(processName);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(100, 240)]
    [InlineData(420, 420)]
    [InlineData(900, 680)]
    public void AppSettings_Normalize_ClampsMaxExpandedWidthPx(int inputWidth, int expectedWidth)
    {
        var settings = new AppSettings
        {
            MaxExpandedWidthPx = inputWidth
        };

        settings.Normalize();

        Assert.Equal(expectedWidth, settings.MaxExpandedWidthPx);
    }

    [Theory]
    [InlineData("InvalidTheme", "GeminiGlass")]
    [InlineData("", "GeminiGlass")]
    [InlineData("   ", "GeminiGlass")]
    [InlineData("oledblack", "OledBlack")]
    public void AppSettings_Normalize_ResetsInvalidThemeNameAndCanonicalizesValid(string inputTheme, string expectedTheme)
    {
        var settings = new AppSettings
        {
            ThemeName = inputTheme
        };

        settings.Normalize();

        Assert.Equal(expectedTheme, settings.ThemeName);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "\t")]
    public void AppSettings_Normalize_ResetsBlankAgyModelAndAgyExePath(string blankModel, string blankExePath)
    {
        var settings = new AppSettings
        {
            AgyModel = blankModel,
            AgyExePath = blankExePath
        };

        settings.Normalize();

        Assert.Equal("gemini-4-hydrogen-low", settings.AgyModel);
        Assert.Equal("agy", settings.AgyExePath);
    }

    [Theory]
    [InlineData("claude", "Claude")]
    [InlineData("  CLAUDE  ", "Claude")]
    [InlineData("codex", "ChatGpt")]
    [InlineData("openai", "ChatGpt")]
    [InlineData("chatgpt", "ChatGpt")]
    [InlineData("  ChatGPT ", "ChatGpt")]
    [InlineData("gemini", "Gemini")]
    [InlineData("invalid", "Gemini")]
    [InlineData("", "Gemini")]
    [InlineData("   ", "Gemini")]
    public void AppSettings_Normalize_CanonicalizesActiveProvider(string inputProvider, string expectedProvider)
    {
        var settings = new AppSettings
        {
            ActiveProvider = inputProvider
        };

        settings.Normalize();

        Assert.Equal(expectedProvider, settings.ActiveProvider);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "\t")]
    public void AppSettings_Normalize_ResetsBlankClaudeAndChatGptDefaults(string blankModel, string blankExePath)
    {
        var settings = new AppSettings
        {
            ClaudeModel = blankModel,
            ClaudeExePath = blankExePath,
            ChatGptModel = blankModel,
            ChatGptExePath = blankExePath
        };

        settings.Normalize();

        Assert.Equal("haiku", settings.ClaudeModel);
        Assert.Equal("claude", settings.ClaudeExePath);
        Assert.Equal("gpt-5.1-codex-mini", settings.ChatGptModel);
        Assert.Equal("codex", settings.ChatGptExePath);
    }

    [Fact]
    public void AppSettings_Clone_CopiesAllNewPropertiesAndFlags()
    {
        var original = new AppSettings
        {
            ThemeName = "NeonPurple",
            EnableAutoExpand = false,
            MaxExpandedWidthPx = 560,
            EnableDynamicPlaceholders = false,
            EnableGamePauseMode = false,
            EnablePowerSaverOnBattery = false,
            EnableVoiceButton = false,
            EnableExperimentalMultiline = false,
            EnableQuickPreviewBubble = false,
            PreferAgyQuickAnswer = false,
            AgyModel = "gemini-4-neon-medium",
            AgyExePath = @"C:\Tools\agy.exe",
            ActiveProvider = "Claude",
            ClaudeModel = "sonnet",
            ClaudeExePath = @"C:\Tools\claude.exe",
            ChatGptModel = "o4-mini",
            ChatGptExePath = @"C:\Tools\codex.exe",
            EnableAuroraBorder = false,
            EnableMagneticLogo = false,
            EnableSmoothCaret = false,
            EnableSparkleDissolve = false,
            EnableGlobalHotkey = false
        };

        AppSettings clone = original.Clone();

        Assert.Equal(original.ThemeName, clone.ThemeName);
        Assert.Equal(original.EnableAutoExpand, clone.EnableAutoExpand);
        Assert.Equal(original.MaxExpandedWidthPx, clone.MaxExpandedWidthPx);
        Assert.Equal(original.EnableDynamicPlaceholders, clone.EnableDynamicPlaceholders);
        Assert.Equal(original.EnableGamePauseMode, clone.EnableGamePauseMode);
        Assert.Equal(original.EnablePowerSaverOnBattery, clone.EnablePowerSaverOnBattery);
        Assert.Equal(original.EnableVoiceButton, clone.EnableVoiceButton);
        Assert.Equal(original.EnableExperimentalMultiline, clone.EnableExperimentalMultiline);
        Assert.Equal(original.EnableQuickPreviewBubble, clone.EnableQuickPreviewBubble);
        Assert.Equal(original.PreferAgyQuickAnswer, clone.PreferAgyQuickAnswer);
        Assert.Equal(original.AgyModel, clone.AgyModel);
        Assert.Equal(original.AgyExePath, clone.AgyExePath);
        Assert.Equal(original.ActiveProvider, clone.ActiveProvider);
        Assert.Equal(original.ClaudeModel, clone.ClaudeModel);
        Assert.Equal(original.ClaudeExePath, clone.ClaudeExePath);
        Assert.Equal(original.ChatGptModel, clone.ChatGptModel);
        Assert.Equal(original.ChatGptExePath, clone.ChatGptExePath);
        Assert.Equal(original.EnableAuroraBorder, clone.EnableAuroraBorder);
        Assert.Equal(original.EnableMagneticLogo, clone.EnableMagneticLogo);
        Assert.Equal(original.EnableSmoothCaret, clone.EnableSmoothCaret);
        Assert.Equal(original.EnableSparkleDissolve, clone.EnableSparkleDissolve);
        Assert.Equal(original.EnableGlobalHotkey, clone.EnableGlobalHotkey);
    }
}
