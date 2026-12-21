using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GeminiTaskbar.Interop;

/// <summary>
/// Launches headless CLI processes on a dedicated invisible Win32 desktop (CreateDesktopW)
/// with CREATE_NO_WINDOW and SW_HIDE. Because lpDesktop is kernel-inherited by every child
/// and grandchild process (e.g., git.exe, conhost.exe, cmd.exe), no console window can ever
/// flash on the user's visible desktop or steal foreground focus.
/// </summary>
internal sealed class HiddenDesktopLauncher : IDisposable
{
    private const uint GenericAll = 0x10000000;
    private const uint StartfUseShowWindow = 0x00000001;
    private const uint StartfUseStdHandles = 0x00000100;
    private const short SwHide = 0;
    private const uint CreateNoWindow = 0x08000000;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint HandleFlagInherit = 0x00000001;

    private readonly object _desktopLock = new();
    private readonly string _desktopName;
    private IntPtr _desktopHandle;
    private bool _desktopInitAttempted;
    private bool _disposed;

    public HiddenDesktopLauncher()
    {
        _desktopName = $"GeminiTaskbar_Headless_{Environment.ProcessId}";
    }

    public HiddenProcessSession? TryStart(
        ProcessStartInfo startInfo,
        ProcessJobTracker? jobTracker,
        out Exception? startException)
    {
        startException = null;
        if (_disposed)
        {
            return null;
        }

        IntPtr desktop = EnsureDesktopCreated();
        if (desktop == IntPtr.Zero)
        {
            return null;
        }

        IntPtr outRead = IntPtr.Zero, outWrite = IntPtr.Zero;
        IntPtr errRead = IntPtr.Zero, errWrite = IntPtr.Zero;
        IntPtr inRead = IntPtr.Zero, inWrite = IntPtr.Zero;
        IntPtr envBlock = IntPtr.Zero;

        try
        {
            var sa = new SECURITY_ATTRIBUTES
            {
                nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                bInheritHandle = true
            };

            if (!CreatePipe(out outRead, out outWrite, ref sa, 0) ||
                !CreatePipe(out errRead, out errWrite, ref sa, 0) ||
                !CreatePipe(out inRead, out inWrite, ref sa, 0))
            {
                startException = new Win32Exception(Marshal.GetLastWin32Error());
                CloseIfValid(outRead, outWrite, errRead, errWrite, inRead, inWrite);
                return null;
            }

            _ = SetHandleInformation(outRead, HandleFlagInherit, 0);
            _ = SetHandleInformation(errRead, HandleFlagInherit, 0);
            _ = SetHandleInformation(inWrite, HandleFlagInherit, 0);

            string commandLine = BuildWindowsCommandLine(startInfo.FileName, startInfo.ArgumentList);
            var cmdBuffer = new StringBuilder(commandLine);

            string envString = BuildUnicodeEnvironmentBlock(startInfo);
            envBlock = Marshal.StringToHGlobalUni(envString);

            var si = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                lpDesktop = _desktopName,
                dwFlags = StartfUseStdHandles | StartfUseShowWindow,
                wShowWindow = SwHide,
                hStdInput = inRead,
                hStdOutput = outWrite,
                hStdError = errWrite
            };

            string? workDir = string.IsNullOrWhiteSpace(startInfo.WorkingDirectory)
                ? null
                : startInfo.WorkingDirectory;

            bool created = CreateProcess(
                lpApplicationName: null,
                lpCommandLine: cmdBuffer,
                lpProcessAttributes: IntPtr.Zero,
                lpThreadAttributes: IntPtr.Zero,
                bInheritHandles: true,
                dwCreationFlags: CreateNoWindow | CreateUnicodeEnvironment,
                lpEnvironment: envBlock,
                lpCurrentDirectory: workDir,
                ref si,
                out PROCESS_INFORMATION pi);

            // Close child-side pipe ends and stdin write end (signals immediate EOF to the CLI).
            CloseIfValid(outWrite, errWrite, inRead, inWrite);
            outWrite = errWrite = inRead = inWrite = IntPtr.Zero;

            if (!created)
            {
                int err = Marshal.GetLastWin32Error();
                startException = new Win32Exception(err);
                CloseIfValid(outRead, errRead);
                return null;
            }

            CloseIfValid(pi.hThread);
            jobTracker?.TryAssignProcessHandle(pi.hProcess);

            // Transfer raw pipe handles to SafeFileHandles immediately so catch block never double-closes.
            var outSafe = new SafeFileHandle(outRead, ownsHandle: true);
            outRead = IntPtr.Zero;
            var errSafe = new SafeFileHandle(errRead, ownsHandle: true);
            errRead = IntPtr.Zero;

            StreamReader stdoutReader;
            StreamReader stderrReader;
            try
            {
                stdoutReader = new StreamReader(
                    new FileStream(outSafe, FileAccess.Read, bufferSize: 4096, isAsync: false),
                    Encoding.UTF8);
                stderrReader = new StreamReader(
                    new FileStream(errSafe, FileAccess.Read, bufferSize: 4096, isAsync: false),
                    Encoding.UTF8);
            }
            catch
            {
                outSafe.Dispose();
                errSafe.Dispose();
                CloseIfValid(pi.hProcess);
                throw;
            }

            return new HiddenProcessSession(pi.hProcess, pi.dwProcessId, stdoutReader, stderrReader);
        }
        catch (Exception ex)
        {
            startException = ex;
            CloseIfValid(outRead, outWrite, errRead, errWrite, inRead, inWrite);
            return null;
        }
        finally
        {
            if (envBlock != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(envBlock);
            }
        }
    }

    internal static string BuildWindowsCommandLine(string executable, IReadOnlyList<string> arguments)
    {
        var sb = new StringBuilder();
        AppendQuotedArgument(sb, executable);

        for (int i = 0; i < arguments.Count; i++)
        {
            sb.Append(' ');
            AppendQuotedArgument(sb, arguments[i]);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Standard Windows CommandLineToArgvW escaping (handles empty strings, spaces, quotes, and trailing backslashes).
    /// </summary>
    internal static void AppendQuotedArgument(StringBuilder sb, string argument)
    {
        if (argument.Length == 0)
        {
            sb.Append("\"\"");
            return;
        }

        bool needsQuotes = false;
        for (int i = 0; i < argument.Length; i++)
        {
            char c = argument[i];
            if (c is ' ' or '\t' or '\r' or '\n' or '\v' or '"')
            {
                needsQuotes = true;
                break;
            }
        }

        if (!needsQuotes)
        {
            sb.Append(argument);
            return;
        }

        sb.Append('"');
        int idx = 0;
        while (idx < argument.Length)
        {
            int backslashes = 0;
            while (idx < argument.Length && argument[idx] == '\\')
            {
                backslashes++;
                idx++;
            }

            if (idx == argument.Length)
            {
                sb.Append('\\', backslashes * 2);
                break;
            }

            if (argument[idx] == '"')
            {
                sb.Append('\\', (backslashes * 2) + 1);
                sb.Append('"');
            }
            else
            {
                sb.Append('\\', backslashes);
                sb.Append(argument[idx]);
            }

            idx++;
        }

        sb.Append('"');
    }

    private static string BuildUnicodeEnvironmentBlock(ProcessStartInfo startInfo)
    {
        var vars = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && !string.IsNullOrEmpty(key))
            {
                vars[key] = entry.Value?.ToString() ?? string.Empty;
            }
        }

        foreach (KeyValuePair<string, string?> kvp in startInfo.Environment)
        {
            if (string.IsNullOrEmpty(kvp.Key))
            {
                continue;
            }

            if (kvp.Value is null)
            {
                vars.Remove(kvp.Key);
            }
            else
            {
                vars[kvp.Key] = kvp.Value;
            }
        }

        var sb = new StringBuilder();
        foreach (KeyValuePair<string, string> kvp in vars)
        {
            sb.Append(kvp.Key).Append('=').Append(kvp.Value).Append('\0');
        }

        sb.Append('\0');
        return sb.ToString();
    }

    private IntPtr EnsureDesktopCreated()
    {
        lock (_desktopLock)
        {
            if (_disposed)
            {
                return IntPtr.Zero;
            }

            if (!_desktopInitAttempted)
            {
                _desktopInitAttempted = true;
                _desktopHandle = CreateDesktop(_desktopName, IntPtr.Zero, IntPtr.Zero, 0, GenericAll, IntPtr.Zero);
            }

            return _desktopHandle;
        }
    }

    private static void CloseIfValid(params IntPtr[] handles)
    {
        foreach (IntPtr h in handles)
        {
            if (h != IntPtr.Zero && h != new IntPtr(-1))
            {
                _ = CloseHandle(h);
            }
        }
    }

    public void Dispose()
    {
        lock (_desktopLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_desktopHandle != IntPtr.Zero)
            {
                _ = CloseDesktop(_desktopHandle);
                _desktopHandle = IntPtr.Zero;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public bool bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public uint dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(
        string lpszDesktop,
        IntPtr lpszDevice,
        IntPtr pDevmode,
        uint dwFlags,
        uint dwDesiredAccess,
        IntPtr lpsa);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(
        out IntPtr hReadPipe,
        out IntPtr hWritePipe,
        ref SECURITY_ATTRIBUTES lpPipeAttributes,
        uint nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}

internal sealed class HiddenProcessSession : IDisposable
{
    private const uint WaitObject0 = 0x00000000;
    private const uint WaitTimeout = 0x00000102;

    private readonly object _handleLock = new();
    private readonly Process? _fallbackProcess;
    private IntPtr _processHandle;
    private bool _hasExited;
    private int _exitCode = -1;
    private bool _disposed;

    public int ProcessId { get; }
    public StreamReader StandardOutput { get; }
    public StreamReader StandardError { get; }

    public HiddenProcessSession(
        IntPtr processHandle,
        int processId,
        StreamReader stdout,
        StreamReader stderr)
    {
        _processHandle = processHandle;
        ProcessId = processId;
        StandardOutput = stdout;
        StandardError = stderr;
    }

    public HiddenProcessSession(Process fallbackProcess)
    {
        _fallbackProcess = fallbackProcess;
        ProcessId = SafeGetPid(fallbackProcess);
        StandardOutput = fallbackProcess.StandardOutput;
        StandardError = fallbackProcess.StandardError;
    }

    public int ExitCode
    {
        get
        {
            if (_fallbackProcess is not null)
            {
                return _fallbackProcess.HasExited ? _fallbackProcess.ExitCode : -1;
            }

            lock (_handleLock)
            {
                if (_hasExited)
                {
                    return _exitCode;
                }

                if (_processHandle != IntPtr.Zero &&
                    WaitForSingleObject(_processHandle, 0) == WaitObject0 &&
                    GetExitCodeProcess(_processHandle, out uint code))
                {
                    _hasExited = true;
                    _exitCode = unchecked((int)code);
                    return _exitCode;
                }

                return -1;
            }
        }
    }

    public async Task WaitForExitAsync(CancellationToken cancellationToken)
    {
        if (_fallbackProcess is not null)
        {
            await _fallbackProcess.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        await Task.Run(() =>
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                uint wait;
                lock (_handleLock)
                {
                    if (_disposed || _processHandle == IntPtr.Zero)
                    {
                        return;
                    }

                    wait = WaitForSingleObject(_processHandle, 25);
                    if (wait != WaitTimeout)
                    {
                        if (wait == WaitObject0 && GetExitCodeProcess(_processHandle, out uint code))
                        {
                            _hasExited = true;
                            _exitCode = unchecked((int)code);
                        }

                        // Exit cleanly on WAIT_OBJECT_0 or WAIT_FAILED (never spin infinitely).
                        return;
                    }
                }

                Thread.Sleep(15);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }, cancellationToken).ConfigureAwait(false);
    }

    public void KillTree()
    {
        if (_fallbackProcess is not null)
        {
            try
            {
                if (!_fallbackProcess.HasExited)
                {
                    _fallbackProcess.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Already exited.
            }

            return;
        }

        lock (_handleLock)
        {
            if (_disposed || _processHandle == IntPtr.Zero)
            {
                return;
            }

            // Confirm our exact handle is still alive before touching ProcessId (prevents PID reuse race).
            if (WaitForSingleObject(_processHandle, 0) == WaitObject0)
            {
                return;
            }

            if (ProcessId > 0)
            {
                try
                {
                    using var proc = Process.GetProcessById(ProcessId);
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Fall through to TerminateProcess.
                }
            }

            _ = TerminateProcess(_processHandle, 1);
        }
    }

    public void Dispose()
    {
        lock (_handleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_processHandle != IntPtr.Zero)
            {
                _ = CloseHandle(_processHandle);
                _processHandle = IntPtr.Zero;
            }
        }

        try { StandardOutput.Dispose(); } catch { }
        try { StandardError.Dispose(); } catch { }

        if (_fallbackProcess is not null)
        {
            try { _fallbackProcess.Dispose(); } catch { }
        }
    }

    private static int SafeGetPid(Process process)
    {
        try { return process.Id; } catch { return 0; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
