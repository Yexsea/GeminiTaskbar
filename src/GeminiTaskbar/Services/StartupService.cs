using System;
using System.IO;
using Microsoft.Win32;

namespace GeminiTaskbar.Services;

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string StartupFolderApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
    private const string ValueName = "GeminiTaskbar";
    private const string ShortcutFileName = "GeminiTaskbar.lnk";

    // Standard Windows 11 StartupApproved "Enabled" binary marker (12 bytes starting with 0x02)
    private static readonly byte[] StartupApprovedEnabledBytes = [0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

    public bool IsEnabled()
    {
        try
        {
            if (!HasAnyRegistration())
            {
                return false;
            }

            using RegistryKey? approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, writable: false);
            if (approvedKey?.GetValue(ValueName) is byte[] bytes && bytes.Length > 0)
            {
                return (bytes[0] & 0x01) == 0;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool HasAnyRegistration()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public void SetEnabled(bool enabled, string? executablePath = null)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

            if (enabled)
            {
                string? resolvedPath = string.IsNullOrWhiteSpace(executablePath)
                    ? Environment.ProcessPath
                    : executablePath;

                string trimmedPath = (resolvedPath ?? string.Empty).Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(trimmedPath) ||
                    !trimmedPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                // Register in HKCU\...\Run + explicit StartupApproved\Run = Enabled
                key?.SetValue(ValueName, $"\"{trimmedPath}\"", RegistryValueKind.String);
                SetApprovedEnabled(StartupApprovedPath, ValueName);

                // Clean up any legacy Startup folder shortcut registration
                TryDeleteStartupShortcut();
                DeleteApprovedEntry(StartupFolderApprovedPath, ShortcutFileName);
            }
            else
            {
                key?.DeleteValue(ValueName, throwOnMissingValue: false);
                DeleteApprovedEntry(StartupApprovedPath, ValueName);
                TryDeleteStartupShortcut();
                DeleteApprovedEntry(StartupFolderApprovedPath, ShortcutFileName);
            }
        }
        catch
        {
            // Ignore registry/filesystem failures so startup settings never crash the app.
        }
    }

    private static string GetStartupShortcutPath()
    {
        string startupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        return Path.Combine(startupFolder, ShortcutFileName);
    }

    private static void TryDeleteStartupShortcut()
    {
        try
        {
            string shortcutPath = GetStartupShortcutPath();
            if (File.Exists(shortcutPath))
            {
                File.Delete(shortcutPath);
            }
        }
        catch
        {
            // Non-fatal
        }
    }

    private static void SetApprovedEnabled(string subKeyPath, string valueName)
    {
        try
        {
            using RegistryKey? approvedKey = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true);
            approvedKey?.SetValue(valueName, StartupApprovedEnabledBytes, RegistryValueKind.Binary);
        }
        catch
        {
            // Non-fatal
        }
    }

    private static void DeleteApprovedEntry(string subKeyPath, string valueName)
    {
        try
        {
            using RegistryKey? approvedKey = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: true);
            approvedKey?.DeleteValue(valueName, throwOnMissingValue: false);
        }
        catch
        {
            // Non-fatal
        }
    }
}
