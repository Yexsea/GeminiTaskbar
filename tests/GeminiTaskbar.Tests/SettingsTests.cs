using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GeminiTaskbar.Models;
using GeminiTaskbar.Services;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _tempDirectory;

    public SettingsTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"GeminiTaskbarTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void AppSettings_Normalize_ClampsOutOfRangeTimingsAndGapBelowMinimum()
    {
        var settings = new AppSettings
        {
            DisplayDurationMs = 100,
            CharDropDelayMs = 1,
            CharTypeDelayMs = 5,
            OverlayGapPx = -12
        };

        settings.Normalize();

        Assert.Equal(1000, settings.DisplayDurationMs);
        Assert.Equal(10, settings.CharDropDelayMs);
        Assert.Equal(15, settings.CharTypeDelayMs);
        Assert.Equal(0, settings.OverlayGapPx);
    }

    [Fact]
    public void AppSettings_Normalize_ClampsOutOfRangeTimingsAndGapAboveMaximum()
    {
        var settings = new AppSettings
        {
            DisplayDurationMs = 999999,
            CharDropDelayMs = 500,
            CharTypeDelayMs = 400,
            OverlayGapPx = 250
        };

        settings.Normalize();

        Assert.Equal(600000, settings.DisplayDurationMs);
        Assert.Equal(150, settings.CharDropDelayMs);
        Assert.Equal(180, settings.CharTypeDelayMs);
        Assert.Equal(64, settings.OverlayGapPx);
    }

    [Fact]
    public void AppSettings_Normalize_StripsAndTrimsEmptyOrWhitespacePlaceholders()
    {
        var settings = new AppSettings
        {
            Placeholders =
            [
                "",
                "   ",
                "  Gemini'ye sor...  ",
                "\t\r\n",
                "  Özetle veya çevir... "
            ]
        };

        settings.Normalize();

        Assert.Equal(["Gemini'ye sor...", "Özetle veya çevir..."], settings.Placeholders);
    }

    [Fact]
    public void AppSettings_Normalize_RestoresDefaultPlaceholdersWhenAllEmpty()
    {
        var settings = new AppSettings
        {
            Placeholders = ["", "   ", "\t"]
        };

        settings.Normalize();

        Assert.Equal(AppSettings.CreateDefaultPlaceholders(), settings.Placeholders);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void AppSettings_Normalize_RestoresDefaultGeminiExePathWhenBlank(string blankPath)
    {
        var settings = new AppSettings
        {
            GeminiExePath = blankPath
        };

        settings.Normalize();

        Assert.Equal(AppSettings.GetDefaultGeminiExePath(), settings.GeminiExePath);
    }

    [Fact]
    public void AppSettings_Normalize_TrimsNonBlankGeminiExePath()
    {
        var settings = new AppSettings
        {
            GeminiExePath = @"  C:\Tools\Gemini\Gemini.exe  "
        };

        settings.Normalize();

        Assert.Equal(@"C:\Tools\Gemini\Gemini.exe", settings.GeminiExePath);
    }

    [Fact]
    public void AppSettings_Clone_CreatesDeepCopyOfPlaceholdersAndCopiesProperties()
    {
        var original = new AppSettings
        {
            Placeholders = ["Gemini'ye sor...", "Kod yazdır..."],
            DisplayDurationMs = 4500,
            CharDropDelayMs = 35,
            CharTypeDelayMs = 50,
            DefaultNewChat = false,
            AnchorOverlayAboveBar = false,
            OverlayGapPx = 14,
            EnableTypingAnimations = false,
            GeminiExePath = @"C:\Custom\Gemini.exe",
            StartWithWindows = false
        };

        AppSettings clone = original.Clone();

        Assert.NotSame(original, clone);
        Assert.NotSame(original.Placeholders, clone.Placeholders);
        Assert.Equal(original.Placeholders, clone.Placeholders);
        Assert.Equal(original.DisplayDurationMs, clone.DisplayDurationMs);
        Assert.Equal(original.CharDropDelayMs, clone.CharDropDelayMs);
        Assert.Equal(original.CharTypeDelayMs, clone.CharTypeDelayMs);
        Assert.Equal(original.DefaultNewChat, clone.DefaultNewChat);
        Assert.Equal(original.AnchorOverlayAboveBar, clone.AnchorOverlayAboveBar);
        Assert.Equal(original.OverlayGapPx, clone.OverlayGapPx);
        Assert.Equal(original.EnableTypingAnimations, clone.EnableTypingAnimations);
        Assert.Equal(original.GeminiExePath, clone.GeminiExePath);
        Assert.Equal(original.StartWithWindows, clone.StartWithWindows);

        clone.Placeholders.Add("İçerik oluştur");
        clone.Placeholders[0] = "Değiştirildi";

        Assert.Equal(["Gemini'ye sor...", "Kod yazdır..."], original.Placeholders);
    }

    [Fact]
    public void SettingsService_SaveAndLoad_PreservesTurkishUtf8Characters()
    {
        string filePath = Path.Combine(_tempDirectory, "settings.json");
        var service = new SettingsService(filePath);
        var expectedPlaceholders = new List<string>
        {
            "Gemini'ye sor...",
            "Özetle veya çevir...",
            "İçerik oluştur"
        };

        var settings = new AppSettings
        {
            Placeholders = expectedPlaceholders,
            DisplayDurationMs = 5200,
            CharDropDelayMs = 30,
            CharTypeDelayMs = 48,
            DefaultNewChat = false,
            AnchorOverlayAboveBar = true,
            OverlayGapPx = 12,
            EnableTypingAnimations = true,
            GeminiExePath = @"C:\Apps\Gemini.exe",
            StartWithWindows = false
        };

        service.Save(settings);

        string rawJson = File.ReadAllText(filePath, Encoding.UTF8);
        Assert.Contains("Özetle veya çevir...", rawJson);
        Assert.Contains("İçerik oluştur", rawJson);

        AppSettings loaded = service.Load();

        Assert.Equal(expectedPlaceholders, loaded.Placeholders);
        Assert.Equal(5200, loaded.DisplayDurationMs);
        Assert.Equal(30, loaded.CharDropDelayMs);
        Assert.Equal(48, loaded.CharTypeDelayMs);
        Assert.False(loaded.DefaultNewChat);
        Assert.True(loaded.AnchorOverlayAboveBar);
        Assert.Equal(12, loaded.OverlayGapPx);
        Assert.True(loaded.EnableTypingAnimations);
        Assert.Equal(@"C:\Apps\Gemini.exe", loaded.GeminiExePath);
        Assert.False(loaded.StartWithWindows);
    }

    [Fact]
    public void SettingsService_Load_MissingFileReturnsNormalizedDefaults()
    {
        string missingPath = Path.Combine(_tempDirectory, "does_not_exist.json");
        var service = new SettingsService(missingPath);

        AppSettings loaded = service.Load();

        Assert.Equal(AppSettings.CreateDefaultPlaceholders(), loaded.Placeholders);
        Assert.Equal(150000, loaded.DisplayDurationMs);
        Assert.Equal(45, loaded.CharDropDelayMs);
        Assert.Equal(65, loaded.CharTypeDelayMs);
        Assert.Equal(8, loaded.OverlayGapPx);
        Assert.Equal(AppSettings.GetDefaultGeminiExePath(), loaded.GeminiExePath);
    }

    [Fact]
    public void SettingsService_Load_CorruptJsonReturnsNormalizedDefaults()
    {
        string corruptPath = Path.Combine(_tempDirectory, "corrupt.json");
        File.WriteAllText(corruptPath, "{ not valid json :::", Encoding.UTF8);
        var service = new SettingsService(corruptPath);

        AppSettings loaded = service.Load();

        Assert.Equal(AppSettings.CreateDefaultPlaceholders(), loaded.Placeholders);
        Assert.Equal(150000, loaded.DisplayDurationMs);
        Assert.Equal(45, loaded.CharDropDelayMs);
        Assert.Equal(65, loaded.CharTypeDelayMs);
        Assert.Equal(8, loaded.OverlayGapPx);
        Assert.Equal(AppSettings.GetDefaultGeminiExePath(), loaded.GeminiExePath);
    }
}
