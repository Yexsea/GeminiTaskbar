using GeminiTaskbar.Models;
using GeminiTaskbar.Services;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class TerminalSessionLauncherTests
{
    [Fact]
    public void BuildProviderInteractiveArguments_Gemini_UsesConversationOrInteractiveFlag()
    {
        Assert.Equal(
            ["--conversation", "gem-42"],
            TerminalSessionLauncher.BuildProviderInteractiveArguments(AiProvider.Gemini, "gem-42", "İlk soru"));

        Assert.Equal(
            ["-i", "İlk soru"],
            TerminalSessionLauncher.BuildProviderInteractiveArguments(AiProvider.Gemini, null, "İlk soru"));
    }

    [Fact]
    public void BuildProviderInteractiveArguments_Claude_UsesResumeOrPrompt()
    {
        Assert.Equal(
            ["--resume", "cl-99"],
            TerminalSessionLauncher.BuildProviderInteractiveArguments(AiProvider.Claude, "cl-99", "İlk soru"));

        Assert.Equal(
            ["İlk soru"],
            TerminalSessionLauncher.BuildProviderInteractiveArguments(AiProvider.Claude, "   ", "İlk soru"));
    }

    [Fact]
    public void BuildProviderInteractiveArguments_ChatGpt_UsesResumeWithIncludeNonInteractiveOrPrompt()
    {
        Assert.Equal(
            ["resume", "--include-non-interactive", "thr-12"],
            TerminalSessionLauncher.BuildProviderInteractiveArguments(AiProvider.ChatGpt, "thr-12", "İlk soru"));

        Assert.Equal(
            ["İlk soru"],
            TerminalSessionLauncher.BuildProviderInteractiveArguments(AiProvider.ChatGpt, null, "İlk soru"));
    }

    [Fact]
    public void BuildLaunchCommand_WithWindowsTerminalAndExeCli_LaunchesWtDirectly()
    {
        const string wtPath = @"C:\Tools\wt.exe";
        const string cliPath = @"C:\Tools\agy.exe";
        const string workDir = @"C:\Work";

        TerminalLaunchCommand command = TerminalSessionLauncher.BuildLaunchCommand(
            AiProvider.Gemini,
            cliPath,
            "conv-abc",
            "ignored prompt",
            workDir,
            wtPath);

        Assert.Equal(wtPath, command.FileName);
        Assert.Equal(workDir, command.WorkingDirectory);
        Assert.Equal(["-d", workDir, cliPath, "--conversation", "conv-abc"], command.Arguments);
    }

    [Fact]
    public void BuildLaunchCommand_WithoutWindowsTerminal_FallsBackToPowerShellWithEscapedQuotes()
    {
        const string cliPath = @"C:\Tools\claude.exe";
        const string promptWithQuote = "it's a test";
        const string workDir = @"C:\Work";

        TerminalLaunchCommand command = TerminalSessionLauncher.BuildLaunchCommand(
            AiProvider.Claude,
            cliPath,
            conversationId: null,
            lastPrompt: promptWithQuote,
            workingDirectory: workDir,
            windowsTerminalPath: null);

        Assert.Equal("powershell.exe", command.FileName);
        Assert.Equal(workDir, command.WorkingDirectory);
        Assert.Equal(3, command.Arguments.Count);
        Assert.Equal("-NoExit", command.Arguments[0]);
        Assert.Equal("-Command", command.Arguments[1]);
        Assert.Equal(
            $"& {TerminalSessionLauncher.QuotePowerShellLiteral(cliPath)} 'it''s a test'",
            command.Arguments[2]);
    }
}
