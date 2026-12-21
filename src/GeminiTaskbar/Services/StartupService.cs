using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace GeminiTaskbar.Services;

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "GeminiTaskbar";
    private const string ScheduledTaskName = "GeminiTaskbar";

    // Standard Windows 11 StartupApproved "Enabled" binary marker (12 bytes starting with 0x02)
    private static readonly byte[] StartupApprovedEnabledBytes = [0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

    public bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            bool hasRunEntry = key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
            if (!hasRunEntry)
            {
                return false;
            }

            using RegistryKey? approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, writable: false);
            if (approvedKey?.GetValue(ValueName) is byte[] bytes && bytes.Length > 0)
            {
                // Byte 0: 0x02 or 0x06 = enabled; 0x03 = disabled by user in Task Manager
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

            if (key is null)
            {
                return;
            }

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

                key.SetValue(ValueName, $"\"{trimmedPath}\"", RegistryValueKind.String);
                SetStartupApprovedEnabled();
                TryRegisterLogonTask(trimmedPath);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                DeleteStartupApprovedEntry();
                TryDeleteLogonTask();
            }
        }
        catch
        {
            // Ignore registry/task errors so startup settings never crash the app.
        }
    }

    private static void SetStartupApprovedEnabled()
    {
        try
        {
            using RegistryKey? approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(StartupApprovedPath, writable: true);
            approvedKey?.SetValue(ValueName, StartupApprovedEnabledBytes, RegistryValueKind.Binary);
        }
        catch
        {
            // Non-fatal
        }
    }

    private static void DeleteStartupApprovedEntry()
    {
        try
        {
            using RegistryKey? approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, writable: true);
            approvedKey?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // Non-fatal
        }
    }

    private static void TryRegisterLogonTask(string exePath)
    {
        try
        {
            // User-level logon task with 4-second delay guarantees launch after Explorer finishes initializing.
            // Duplicate launches are cleanly ignored by the single-instance Mutex.
            string args = $"/Create /F /SC ONLOGON /DELAY 0000:04 /TN \"{ScheduledTaskName}\" /TR \"\\\"{exePath}\\\"\"";
            RunSchtasks(args);
        }
        catch
        {
            // Non-fatal: HKCU\Run + StartupApproved remains active as primary startup entry.
        }
    }

    private static void TryDeleteLogonTask()
    {
        try
        {
            RunSchtasks($"/Delete /F /TN \"{ScheduledTaskName}\"");
        }
        catch
        {
            // Non-fatal
        }
    }

    private static void RunSchtasks(string arguments)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
        proc?.WaitForExit(3500);
    }
}
