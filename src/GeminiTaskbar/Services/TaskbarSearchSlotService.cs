using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace GeminiTaskbar.Services;

/// <summary>
/// Temporarily reserves Windows 11's native taskbar search box slot (SearchboxTaskbarMode = 2)
/// while GeminiTaskbar is running so pinned icons automatically shift aside without overlapping,
/// and restores the user's previous setting cleanly on exit.
/// </summary>
public sealed class TaskbarSearchSlotService : IDisposable
{
    private const string SearchRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Search";
    private const string SearchModeValueName = "SearchboxTaskbarMode";
    private const int SearchBoxMode = 2;

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private readonly object _sync = new();
    private readonly string _backupFilePath;
    private int? _previousMode;
    private bool _modified;
    private bool _disposed;

    public TaskbarSearchSlotService(string? backupFilePath = null)
    {
        _backupFilePath = string.IsNullOrWhiteSpace(backupFilePath)
            ? GetDefaultBackupFilePath()
            : backupFilePath;
    }

    public void EnsureSlotReserved()
    {
        lock (_sync)
        {
            if (_disposed || _modified) return;

            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(SearchRegistryPath);
                if (key is null) return;

                var currentObj = key.GetValue(SearchModeValueName);
                int current = currentObj is int v ? v : 0;

                int? backupMode = TryReadBackupMode(_backupFilePath);
                if (backupMode.HasValue)
                {
                    // A previous run exited uncleanly before restoring the slot.
                    _previousMode = backupMode.Value;
                    _modified = true;

                    if (current != SearchBoxMode)
                    {
                        key.SetValue(SearchModeValueName, SearchBoxMode, RegistryValueKind.DWord);
                    }

                    return;
                }

                if (current != SearchBoxMode)
                {
                    WriteBackupMode(_backupFilePath, current);
                    _previousMode = current;
                    key.SetValue(SearchModeValueName, SearchBoxMode, RegistryValueKind.DWord);
                    _modified = true;
                }
            }
            catch
            {
                // Non-fatal: fallback positioning next to Start button still works
            }
        }
    }

    public void RestoreIfModified()
    {
        int? previousMode;
        lock (_sync)
        {
            if (!_modified) return;
            _modified = false;
            previousMode = _previousMode;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SearchRegistryPath, writable: true);
            if (key is not null && previousMode.HasValue)
            {
                // Only restore if Windows search mode is still our reserved SearchBoxMode (2);
                // if the user changed it manually while running, respect their new setting.
                object? currentObj = key.GetValue(SearchModeValueName);
                int current = currentObj is int v ? v : SearchBoxMode;
                if (current == SearchBoxMode)
                {
                    key.SetValue(SearchModeValueName, previousMode.Value, RegistryValueKind.DWord);
                }
            }

            TryDeleteBackupFile(_backupFilePath);
        }
        catch
        {
            // Ignore registry errors during shutdown
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }

        RestoreIfModified();
    }

    internal static int? TryReadBackupMode(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            string json = File.ReadAllText(path, Utf8NoBom);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("OriginalMode", out JsonElement modeElement) &&
                modeElement.ValueKind == JsonValueKind.Number &&
                modeElement.TryGetInt32(out int mode))
            {
                return mode;
            }
        }
        catch
        {
            // Corrupt or unreadable backup file is ignored
        }

        return null;
    }

    internal static void WriteBackupMode(string path, int mode)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = $"{{\"OriginalMode\": {mode}}}";
        string tempPath = path + ".tmp";
        File.WriteAllText(tempPath, json, Utf8NoBom);
        File.Move(tempPath, path, overwrite: true);
    }

    private static string GetDefaultBackupFilePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Yakishi", "GeminiTaskbar", "search_slot_backup.json");
    }

    private static void TryDeleteBackupFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup errors during shutdown
        }
    }
}
