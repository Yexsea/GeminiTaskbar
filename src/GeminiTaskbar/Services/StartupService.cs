using System;
using System.IO;
using System.Runtime.InteropServices;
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
            if (File.Exists(GetStartupShortcutPath()))
            {
                return true;
            }

            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            bool hasRunEntry = key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
            if (!hasRunEntry)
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

    public void SetEnabled(bool enabled, string? executablePath = null)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

            if (enabled)
            {
                string resolvedPath = string.IsNullOrWhiteSpace(executablePath)
                    ? Environment.ProcessPath ?? AppContext.BaseDirectory
                    : executablePath;

                string trimmedPath = resolvedPath.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(trimmedPath))
                {
                    return;
                }

                // 1. Register in HKCU\...\Run + explicit StartupApproved\Run = Enabled
                key?.SetValue(ValueName, $"\"{trimmedPath}\"", RegistryValueKind.String);
                SetApprovedEnabled(StartupApprovedPath, ValueName);

                // 2. Also create a Startup folder shortcut (no elevation needed, launches cleanly after Explorer shell is up)
                TryCreateStartupShortcut(trimmedPath);
                SetApprovedEnabled(StartupFolderApprovedPath, ShortcutFileName);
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

    private static void TryCreateStartupShortcut(string exePath)
    {
        try
        {
            string shortcutPath = GetStartupShortcutPath();
            string? dir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return;

            object? shellObj = Activator.CreateInstance(shellType);
            if (shellObj is null) return;

            try
            {
                dynamic shell = shellObj;
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                try
                {
                    shortcut.TargetPath = exePath;
                    shortcut.WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty;
                    shortcut.Description = "GeminiTaskbar";
                    shortcut.Save();
                }
                finally
                {
                    if (Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
                }
            }
            finally
            {
                if (Marshal.IsComObject(shellObj)) Marshal.FinalReleaseComObject(shellObj);
            }
        }
        catch
        {
            // Non-fatal: HKCU\Run remains active
        }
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
