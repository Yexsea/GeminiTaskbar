using System.Diagnostics;
using GeminiTaskbar.Interop;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class HiddenDesktopProcessTests
{
    [Fact]
    public void BuildWindowsCommandLine_HandlesSpacesQuotesEmptyArgsAndTrailingBackslashes()
    {
        string cmd = HiddenDesktopLauncher.BuildWindowsCommandLine(
            @"C:\Program Files\Tools\cli.exe",
            [
                "--tools",
                string.Empty,
                "--path",
                @"C:\My Folder\",
                "-p",
                "Say \"hello\" & goodbye\nLine 2"
            ]);

        Assert.Equal(
            "\"C:\\Program Files\\Tools\\cli.exe\" --tools \"\" --path \"C:\\My Folder\\\\\" -p \"Say \\\"hello\\\" & goodbye\nLine 2\"",
            cmd);
    }

    [Fact]
    public async Task HiddenDesktopLauncher_RunsHeadlessProcessWithoutVisibleWindowAndCapturesStdout()
    {
        using var launcher = new HiddenDesktopLauncher();
        using var jobTracker = new ProcessJobTracker();

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            WorkingDirectory = Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("/d");
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("echo hidden_ok");

        using HiddenProcessSession? session = launcher.TryStart(psi, jobTracker, out Exception? startEx);

        Assert.Null(startEx);
        Assert.NotNull(session);

        string output = (await session!.StandardOutput.ReadToEndAsync()).Trim();
        await session.WaitForExitAsync(CancellationToken.None);

        Assert.Equal(0, session.ExitCode);
        Assert.Equal("hidden_ok", output);
    }
}
