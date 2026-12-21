using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using GeminiTaskbar.Models;

namespace GeminiTaskbar.Services;

public sealed record TerminalLaunchCommand(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory);

public sealed record TerminalLaunchResult(bool Success, string? ErrorMessage = null);

/// <summary>
/// Launches an interactive terminal session (preferring Windows Terminal, falling back to PowerShell)
/// that resumes the active provider conversation ID for Gemini (agy), Claude (claude), or ChatGPT (codex).
/// </summary>
public sealed class TerminalSessionLauncher
{
    public TerminalLaunchResult LaunchConversationInTerminal(
        AiProvider provider,
        string? conversationId,
        string? lastPrompt,
        string? configuredExePath)
    {
        try
        {
            string cliExecutable = AgyClientService.ResolvePrimaryExecutable(provider, configuredExePath);
            string workDir = ResolveInteractiveWorkingDirectory();
            string? wtExe = FindWindowsTerminalPath();

            TerminalLaunchCommand command = BuildLaunchCommand(
                provider,
                cliExecutable,
                conversationId,
                lastPrompt,
                workDir,
                wtExe);

            var psi = new ProcessStartInfo
            {
                FileName = command.FileName,
                WorkingDirectory = command.WorkingDirectory,
                UseShellExecute = false,
                CreateNoWindow = false
            };

            foreach (string arg in command.Arguments)
            {
                psi.ArgumentList.Add(arg);
            }

            AgyClientService.ApplyMergedEnvironmentPath(psi);

            using var process = Process.Start(psi);
            return process is not null
                ? new TerminalLaunchResult(true)
                : new TerminalLaunchResult(false, "Terminal penceresi başlatılamadı.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new TerminalLaunchResult(false, $"Terminal açılamadı: {ex.Message}");
        }
    }

    internal static TerminalLaunchCommand BuildLaunchCommand(
        AiProvider provider,
        string cliExecutable,
        string? conversationId,
        string? lastPrompt,
        string workingDirectory,
        string? windowsTerminalPath)
    {
        string trimmedExe = string.IsNullOrWhiteSpace(cliExecutable)
            ? provider switch
            {
                AiProvider.Claude => "claude",
                AiProvider.ChatGpt => "codex",
                _ => "agy"
            }
            : cliExecutable.Trim();

        IReadOnlyList<string> cliArgs = BuildProviderInteractiveArguments(provider, conversationId, lastPrompt);
        string safeWorkDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : workingDirectory;

        bool isBatch = trimmedExe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || trimmedExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(windowsTerminalPath))
        {
            var wtArgs = new List<string>
            {
                "-d",
                safeWorkDir
            };

            if (isBatch)
            {
                string psCommand = BuildPowerShellInvocationCommand(trimmedExe, cliArgs);
                wtArgs.Add("powershell.exe");
                wtArgs.Add("-NoExit");
                wtArgs.Add("-Command");
                wtArgs.Add(psCommand);
            }
            else
            {
                wtArgs.Add(trimmedExe);
                wtArgs.AddRange(cliArgs);
            }

            return new TerminalLaunchCommand(windowsTerminalPath, wtArgs, safeWorkDir);
        }

        string fallbackCommand = BuildPowerShellInvocationCommand(trimmedExe, cliArgs);
        return new TerminalLaunchCommand(
            "powershell.exe",
            ["-NoExit", "-Command", fallbackCommand],
            safeWorkDir);
    }

    internal static IReadOnlyList<string> BuildProviderInteractiveArguments(
        AiProvider provider,
        string? conversationId,
        string? lastPrompt)
    {
        string? cleanId = string.IsNullOrWhiteSpace(conversationId) ? null : conversationId.Trim();
        string? cleanPrompt = string.IsNullOrWhiteSpace(lastPrompt) ? null : lastPrompt.Trim();

        switch (provider)
        {
            case AiProvider.Claude:
                if (cleanId is not null)
                {
                    return ["--resume", cleanId];
                }

                return cleanPrompt is not null ? [cleanPrompt] : [];

            case AiProvider.ChatGpt:
                if (cleanId is not null)
                {
                    return ["resume", "--include-non-interactive", cleanId];
                }

                return cleanPrompt is not null ? [cleanPrompt] : [];

            default:
                if (cleanId is not null)
                {
                    return ["--conversation", cleanId];
                }

                return cleanPrompt is not null ? ["-i", cleanPrompt] : [];
        }
    }

    internal static string BuildPowerShellInvocationCommand(string executable, IReadOnlyList<string> args)
    {
        var sb = new StringBuilder();
        sb.Append("& ").Append(QuotePowerShellLiteral(executable));

        foreach (string arg in args)
        {
            sb.Append(' ').Append(QuotePowerShellLiteral(arg));
        }

        return sb.ToString();
    }

    internal static string QuotePowerShellLiteral(string value)
    {
        return "'" + value.Replace("'", "''") + "'";
    }

    private static string ResolveInteractiveWorkingDirectory()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile) && Directory.Exists(userProfile))
        {
            return userProfile;
        }

        return Path.GetTempPath();
    }

    private static string? FindWindowsTerminalPath()
    {
        try
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                string windowsAppsWt = Path.Combine(localAppData, "Microsoft", "WindowsApps", "wt.exe");
                if (File.Exists(windowsAppsWt))
                {
                    return windowsAppsWt;
                }
            }
        }
        catch
        {
            // Fall through to PATH lookup.
        }

        return AgyClientService.FindExecutableOnMergedPath("wt.exe");
    }
}
