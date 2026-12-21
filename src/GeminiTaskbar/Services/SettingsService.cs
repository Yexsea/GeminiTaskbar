using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using GeminiTaskbar.Models;

namespace GeminiTaskbar.Services;

public sealed class SettingsService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public string SettingsFilePath { get; }

    public SettingsService(string? customFilePath = null)
    {
        SettingsFilePath = string.IsNullOrWhiteSpace(customFilePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Yakishi",
                "GeminiTaskbar",
                "settings.json")
            : customFilePath;
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
            {
                var defaults = new AppSettings();
                defaults.Normalize();
                return defaults;
            }

            string json = File.ReadAllText(SettingsFilePath, Utf8NoBom);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            AppSettings result = loaded ?? new AppSettings();
            result.Normalize();
            return result;
        }
        catch
        {
            var fallback = new AppSettings();
            fallback.Normalize();
            return fallback;
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        settings.Normalize();

        string? directory = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        string tempFilePath = $"{SettingsFilePath}.{Guid.NewGuid():N}.tmp";

        try
        {
            File.WriteAllText(tempFilePath, json, Utf8NoBom);
            File.Move(tempFilePath, SettingsFilePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempFilePath))
                {
                    File.Delete(tempFilePath);
                }
            }
            catch
            {
                // Best-effort cleanup for temporary file.
            }

            throw;
        }
    }
}
