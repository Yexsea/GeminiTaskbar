using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GeminiTaskbar.Interop;

/// <summary>
/// Launches headless CLI processes attached to an in-memory Windows PseudoConsole (ConPTY)
/// with explicit redirected stdin/stdout/stderr pipes and hidden desktop isolation.
///
/// Why ConPTY + explicit pipes?
/// On Windows 11, launching a CLI with CREATE_NO_WINDOW alone leaves child processes
/// (such as git.exe or cmd.exe spawned by agy/node) without an attached console; when a
/// grandchild allocates a console, Windows 11 delegates via COM to WindowsTerminal.exe
/// on the visible desktop, causing brief CMD/Terminal flashes. Attaching an in-memory
/// headless ConPTY gives the entire process tree a single invisible console that children
/// inherit silently, while explicit STD handles keep stdout/stderr pure UTF-8 NDJSON.
/// </summary>
internal sealed class HiddenDesktopLauncher : IDisposable
{
    private const uint GenericAll = 0x10000000;
    private const uint StartfUseShowWindow = 0x00000001;
    private const uint StartfUseStdHandles = 0x00000100;
    private const short SwHide = 0;
    private const uint CreateSuspended = 0x00000004;
    private const uint CreateNoWindow = 0x08000000;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint HandleFlagInherit = 0x00000001;
    private static readonly IntPtr ProcThreadAttributePseudoConsole = new(0x00020016);
    // Serializes inheritable pipe creation + CreateProcess so concurrent launches cannot leak pipe handles across child trees.
    private static readonly object ProcessLaunchLock = new();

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
        out Exception? startException,
        bool keepStdinOpen = false)
    {
        startException = null;
        if (_disposed)
        {
            return null;
        }

        // Primary path: headless ConPTY + explicit UTF-8 pipes (zero console flashes on Windows 11).
        HiddenProcessSession? conPtySession;
        Exception? conPtyEx;
        lock (ProcessLaunchLock)
        {
            conPtySession = TryStartWithConPty(startInfo, jobTracker, out conPtyEx, keepStdinOpen);
        }

        if (conPtySession is not null)
        {
            return conPtySession;
        }

        // Fallback path: hidden Win32 desktop + CREATE_NO_WINDOW (for older OS builds without ConPTY).
        HiddenProcessSession? desktopSession;
        Exception? desktopEx;
        lock (ProcessLaunchLock)
        {
            desktopSession = TryStartOnHiddenDesktop(startInfo, jobTracker, out desktopEx, keepStdinOpen);
        }

        if (desktopSession is not null)
        {
            return desktopSession;
        }

        startException = conPtyEx ?? desktopEx;
        return null;
    }

    private HiddenProcessSession? TryStartWithConPty(
        ProcessStartInfo startInfo,
        ProcessJobTracker? jobTracker,
        out Exception? startException,
        bool keepStdinOpen)
    {
        startException = null;

        IntPtr ptyInRead = IntPtr.Zero, ptyInWrite = IntPtr.Zero;
        IntPtr ptyOutRead = IntPtr.Zero, ptyOutWrite = IntPtr.Zero;
        IntPtr pseudoConsole = IntPtr.Zero;
        IntPtr outRead = IntPtr.Zero, outWrite = IntPtr.Zero;
        IntPtr errRead = IntPtr.Zero, errWrite = IntPtr.Zero;
        IntPtr inRead = IntPtr.Zero, inWrite = IntPtr.Zero;
        IntPtr envBlock = IntPtr.Zero;
        IntPtr attrList = IntPtr.Zero;
        bool attrListInitialized = false;

        try
        {
            var saInherit = new SECURITY_ATTRIBUTES
            {
                nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                bInheritHandle = true
            };

            var saNoInherit = new SECURITY_ATTRIBUTES
            {
                nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                bInheritHandle = false
            };

            if (!CreatePipe(out ptyInRead, out ptyInWrite, ref saNoInherit, 0) ||
                !CreatePipe(out ptyOutRead, out ptyOutWrite, ref saNoInherit, 0))
            {
                startException = new Win32Exception(Marshal.GetLastWin32Error());
                CloseIfValid(ptyInRead, ptyInWrite, ptyOutRead, ptyOutWrite);
                return null;
            }

            int hr = CreatePseudoConsole(new COORD { X = 120, Y = 30 }, ptyInRead, ptyOutWrite, 0, out pseudoConsole);
            CloseIfValid(ptyInRead, ptyOutWrite);
            ptyInRead = ptyOutWrite = IntPtr.Zero;

            if (hr != 0 || pseudoConsole == IntPtr.Zero)
            {
                startException = Marshal.GetExceptionForHR(hr) ?? new Win32Exception(hr);
                CloseIfValid(ptyInWrite, ptyOutRead);
                return null;
            }

            if (!CreatePipe(out outRead, out outWrite, ref saInherit, 0) ||
                !CreatePipe(out errRead, out errWrite, ref saInherit, 0) ||
                !CreatePipe(out inRead, out inWrite, ref saInherit, 0))
            {
                startException = new Win32Exception(Marshal.GetLastWin32Error());
                ClosePseudoConsole(pseudoConsole);
                CloseIfValid(ptyInWrite, ptyOutRead, outRead, outWrite, errRead, errWrite, inRead, inWrite);
                return null;
            }

            _ = SetHandleInformation(outRead, HandleFlagInherit, 0);
            _ = SetHandleInformation(errRead, HandleFlagInherit, 0);
            _ = SetHandleInformation(inWrite, HandleFlagInherit, 0);

            IntPtr attrSize = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
            if (attrSize == IntPtr.Zero)
            {
                startException = new Win32Exception(Marshal.GetLastWin32Error());
                ClosePseudoConsole(pseudoConsole);
                CloseIfValid(ptyInWrite, ptyOutRead, outRead, outWrite, errRead, errWrite, inRead, inWrite);
                return null;
            }

            attrList = Marshal.AllocHGlobal(attrSize);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
            {
                startException = new Win32Exception(Marshal.GetLastWin32Error());
                ClosePseudoConsole(pseudoConsole);
                CloseIfValid(ptyInWrite, ptyOutRead, outRead, outWrite, errRead, errWrite, inRead, inWrite);
                return null;
            }

            attrListInitialized = true;

            if (!UpdateProcThreadAttribute(
                    attrList,
                    0,
                    ProcThreadAttributePseudoConsole,
                    pseudoConsole,
                    (IntPtr)IntPtr.Size,
                    IntPtr.Zero,
                    IntPtr.Zero))
            {
                startException = new Win32Exception(Marshal.GetLastWin32Error());
                ClosePseudoConsole(pseudoConsole);
                CloseIfValid(ptyInWrite, ptyOutRead, outRead, outWrite, errRead, errWrite, inRead, inWrite);
                return null;
            }

            string commandLine = BuildWindowsCommandLine(startInfo.FileName, startInfo.ArgumentList);
            var cmdBuffer = new StringBuilder(commandLine);

            string envString = BuildUnicodeEnvironmentBlock(startInfo);
            envBlock = Marshal.StringToHGlobalUni(envString);

            IntPtr hiddenDesktop = EnsureDesktopCreated();
            var siEx = new STARTUPINFOEX
            {
                StartupInfo = new STARTUPINFO
                {
                    cb = Marshal.SizeOf<STARTUPINFOEX>(),
                    lpDesktop = hiddenDesktop != IntPtr.Zero ? $"WinSta0\\{_desktopName}" : null,
                    dwFlags = StartfUseStdHandles | StartfUseShowWindow,
                    wShowWindow = SwHide,
                    hStdInput = inRead,
                    hStdOutput = outWrite,
                    hStdError = errWrite
                },
                lpAttributeList = attrList
            };

            string? workDir = string.IsNullOrWhiteSpace(startInfo.WorkingDirectory)
                ? null
                : startInfo.WorkingDirectory;

            bool created = CreateProcessEx(
                lpApplicationName: null,
                lpCommandLine: cmdBuffer,
                lpProcessAttributes: IntPtr.Zero,
                lpThreadAttributes: IntPtr.Zero,
                bInheritHandles: true,
                dwCreationFlags: ExtendedStartupInfoPresent | CreateUnicodeEnvironment | CreateSuspended,
                lpEnvironment: envBlock,
                lpCurrentDirectory: workDir,
                ref siEx,
                out PROCESS_INFORMATION pi);

            // Close child-side pipe ends; close stdin write end unless persistent stdin streaming is requested.
            CloseIfValid(outWrite, errWrite, inRead);
            outWrite = errWrite = inRead = IntPtr.Zero;
            if (!keepStdinOpen)
            {
                CloseIfValid(inWrite);
                inWrite = IntPtr.Zero;
            }

            if (!created)
            {
                int err = Marshal.GetLastWin32Error();
                startException = new Win32Exception(err);
                ClosePseudoConsole(pseudoConsole);
                CloseIfValid(ptyInWrite, ptyOutRead, outRead, errRead, inWrite);
                inWrite = IntPtr.Zero;
                return null;
            }

            // Assign to Job Object BEFORE resuming the primary thread so no grandchild can escape the job.
            jobTracker?.TryAssignProcessHandle(pi.hProcess);
            _ = ResumeThread(pi.hThread);
            CloseIfValid(pi.hThread);

            // Continuously drain ConPTY output on a background task so child console writes never block.
            var ptyOutSafe = new SafeFileHandle(ptyOutRead, ownsHandle: true);
            ptyOutRead = IntPtr.Zero;
            StartConPtyDrainTask(ptyOutSafe);

            var outSafe = new SafeFileHandle(outRead, ownsHandle: true);
            outRead = IntPtr.Zero;
            var errSafe = new SafeFileHandle(errRead, ownsHandle: true);
            errRead = IntPtr.Zero;
            SafeFileHandle? inSafe = null;
            if (keepStdinOpen && inWrite != IntPtr.Zero)
            {
                inSafe = new SafeFileHandle(inWrite, ownsHandle: true);
                inWrite = IntPtr.Zero;
            }

            StreamReader stdoutReader;
            StreamReader stderrReader;
            StreamWriter? stdinWriter = null;
            try
            {
                stdoutReader = new StreamReader(
                    new FileStream(outSafe, FileAccess.Read, bufferSize: 4096, isAsync: false),
                    Encoding.UTF8);
                stderrReader = new StreamReader(
                    new FileStream(errSafe, FileAccess.Read, bufferSize: 4096, isAsync: false),
                    Encoding.UTF8);
                if (inSafe is not null)
                {
                    stdinWriter = new StreamWriter(
                        new FileStream(inSafe, FileAccess.Write, bufferSize: 4096, isAsync: false),
                        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                    {
                        NewLine = "\n"
                    };
                }
            }
            catch
            {
                outSafe.Dispose();
                errSafe.Dispose();
                inSafe?.Dispose();
                ClosePseudoConsole(pseudoConsole);
                CloseIfValid(ptyInWrite, pi.hProcess);
                throw;
            }

            return new HiddenProcessSession(
                pi.hProcess,
                pi.dwProcessId,
                stdoutReader,
                stderrReader,
                pseudoConsole,
                ptyInWrite,
                stdinWriter);
        }
        catch (Exception ex)
        {
            startException = ex;
            if (pseudoConsole != IntPtr.Zero)
            {
                try { ClosePseudoConsole(pseudoConsole); } catch { }
            }

            CloseIfValid(ptyInRead, ptyInWrite, ptyOutRead, ptyOutWrite, outRead, outWrite, errRead, errWrite, inRead, inWrite);
            return null;
        }
        finally
        {
            if (attrListInitialized)
            {
                DeleteProcThreadAttributeList(attrList);
            }

            if (attrList != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(attrList);
            }

            if (envBlock != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(envBlock);
            }
        }
    }

    private HiddenProcessSession? TryStartOnHiddenDesktop(
        ProcessStartInfo startInfo,
        ProcessJobTracker? jobTracker,
        out Exception? startException,
        bool keepStdinOpen)
    {
        startException = null;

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
                lpDesktop = $"WinSta0\\{_desktopName}",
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
                dwCreationFlags: CreateNoWindow | CreateUnicodeEnvironment | CreateSuspended,
                lpEnvironment: envBlock,
                lpCurrentDirectory: workDir,
                ref si,
                out PROCESS_INFORMATION pi);

            CloseIfValid(outWrite, errWrite, inRead);
            outWrite = errWrite = inRead = IntPtr.Zero;
            if (!keepStdinOpen)
            {
                CloseIfValid(inWrite);
                inWrite = IntPtr.Zero;
            }

            if (!created)
            {
                int err = Marshal.GetLastWin32Error();
                startException = new Win32Exception(err);
                CloseIfValid(outRead, errRead, inWrite);
                inWrite = IntPtr.Zero;
                return null;
            }

            jobTracker?.TryAssignProcessHandle(pi.hProcess);
            _ = ResumeThread(pi.hThread);
            CloseIfValid(pi.hThread);

            var outSafe = new SafeFileHandle(outRead, ownsHandle: true);
            outRead = IntPtr.Zero;
            var errSafe = new SafeFileHandle(errRead, ownsHandle: true);
            errRead = IntPtr.Zero;
            SafeFileHandle? inSafe = null;
            if (keepStdinOpen && inWrite != IntPtr.Zero)
            {
                inSafe = new SafeFileHandle(inWrite, ownsHandle: true);
                inWrite = IntPtr.Zero;
            }

            StreamReader stdoutReader;
            StreamReader stderrReader;
            StreamWriter? stdinWriter = null;
            try
            {
                stdoutReader = new StreamReader(
                    new FileStream(outSafe, FileAccess.Read, bufferSize: 4096, isAsync: false),
                    Encoding.UTF8);
                stderrReader = new StreamReader(
                    new FileStream(errSafe, FileAccess.Read, bufferSize: 4096, isAsync: false),
                    Encoding.UTF8);
                if (inSafe is not null)
                {
                    stdinWriter = new StreamWriter(
                        new FileStream(inSafe, FileAccess.Write, bufferSize: 4096, isAsync: false),
                        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                    {
                        NewLine = "\n"
                    };
                }
            }
            catch
            {
                outSafe.Dispose();
                errSafe.Dispose();
                inSafe?.Dispose();
                CloseIfValid(pi.hProcess);
                throw;
            }

            return new HiddenProcessSession(pi.hProcess, pi.dwProcessId, stdoutReader, stderrReader, stdin: stdinWriter);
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

    private static void StartConPtyDrainTask(SafeFileHandle ptyOutSafe)
    {
        _ = Task.Run(() =>
        {
            try
            {
                using var stream = new FileStream(ptyOutSafe, FileAccess.Read, bufferSize: 4096, isAsync: false);
                byte[] buffer = new byte[4096];
                while (stream.Read(buffer, 0, buffer.Length) > 0)
                {
                    // Discard stray console-only writes cleanly.
                }
            }
            catch
            {
                // Expected when ConPTY closes on process exit.
            }
        });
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
    private struct COORD
    {
        public short X;
        public short Y;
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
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
    private static extern int CreatePseudoConsole(
        COORD size,
        IntPtr hInput,
        IntPtr hOutput,
        uint dwFlags,
        out IntPtr phPC);

    private const uint DuplicateSameAccess = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DuplicateHandle(
        IntPtr hSourceProcessHandle,
        IntPtr hSourceHandle,
        IntPtr hTargetProcessHandle,
        out IntPtr lpTargetHandle,
        uint dwDesiredAccess,
        bool bInheritHandle,
        uint dwOptions);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void ClosePseudoConsole(IntPtr hPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(
        IntPtr lpAttributeList,
        int dwAttributeCount,
        int dwFlags,
        ref IntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(
        IntPtr lpAttributeList,
        uint dwFlags,
        IntPtr Attribute,
        IntPtr lpValue,
        IntPtr cbSize,
        IntPtr lpPreviousValue,
        IntPtr lpReturnSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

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

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessEx(
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOEX lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr hThread);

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
    private IntPtr _pseudoConsole;
    private IntPtr _ptyInputWrite;
    private bool _hasExited;
    private int _exitCode = -1;
    private bool _disposed;

    public int ProcessId { get; }
    public StreamReader StandardOutput { get; }
    public StreamReader StandardError { get; }
    public StreamWriter? StandardInput { get; }

    public HiddenProcessSession(
        IntPtr processHandle,
        int processId,
        StreamReader stdout,
        StreamReader stderr,
        IntPtr pseudoConsole = default,
        IntPtr ptyInputWrite = default,
        StreamWriter? stdin = null)
    {
        _processHandle = processHandle;
        _pseudoConsole = pseudoConsole;
        _ptyInputWrite = ptyInputWrite;
        ProcessId = processId;
        StandardOutput = stdout;
        StandardError = stderr;
        StandardInput = stdin;
    }

    public HiddenProcessSession(Process fallbackProcess, bool keepStdinOpen = false)
    {
        _fallbackProcess = fallbackProcess;
        ProcessId = SafeGetPid(fallbackProcess);
        StandardOutput = fallbackProcess.StandardOutput;
        StandardError = fallbackProcess.StandardError;
        StandardInput = keepStdinOpen ? fallbackProcess.StandardInput : null;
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

        cancellationToken.ThrowIfCancellationRequested();

        SafeWaitHandle? dupHandle = null;
        lock (_handleLock)
        {
            if (_disposed || _processHandle == IntPtr.Zero)
            {
                return;
            }

            if (WaitForSingleObject(_processHandle, 0) == WaitObject0)
            {
                if (GetExitCodeProcess(_processHandle, out uint code))
                {
                    _hasExited = true;
                    _exitCode = unchecked((int)code);
                }

                return;
            }

            IntPtr currentProc = GetCurrentProcess();
            if (DuplicateHandle(currentProc, _processHandle, currentProc, out IntPtr dup, 0, false, DuplicateSameAccess) &&
                dup != IntPtr.Zero)
            {
                dupHandle = new SafeWaitHandle(dup, ownsHandle: true);
            }
        }

        if (dupHandle is null)
        {
            return;
        }

        using var waitHandle = new NativeProcessWaitHandle(dupHandle);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        RegisteredWaitHandle? reg = null;

        try
        {
            reg = ThreadPool.RegisterWaitForSingleObject(
                waitHandle,
                static (state, _) => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                tcs,
                Timeout.Infinite,
                executeOnlyOnce: true);

            using (cancellationToken.Register(static state => ((TaskCompletionSource<bool>)state!).TrySetCanceled(), tcs))
            {
                await tcs.Task.ConfigureAwait(false);
            }

            lock (_handleLock)
            {
                if (!_disposed && _processHandle != IntPtr.Zero && GetExitCodeProcess(_processHandle, out uint code))
                {
                    _hasExited = true;
                    _exitCode = unchecked((int)code);
                }
            }
        }
        finally
        {
            reg?.Unregister(null);
        }
    }

    private sealed class NativeProcessWaitHandle : WaitHandle
    {
        public NativeProcessWaitHandle(SafeWaitHandle handle)
        {
            SafeWaitHandle = handle;
        }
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
        IntPtr pcToClose;
        IntPtr ptyInToClose;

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

            pcToClose = _pseudoConsole;
            _pseudoConsole = IntPtr.Zero;
            ptyInToClose = _ptyInputWrite;
            _ptyInputWrite = IntPtr.Zero;
        }

        try { StandardInput?.Dispose(); } catch { }
        try { StandardOutput.Dispose(); } catch { }
        try { StandardError.Dispose(); } catch { }

        if (pcToClose != IntPtr.Zero)
        {
            try { ClosePseudoConsole(pcToClose); } catch { }
        }

        if (ptyInToClose != IntPtr.Zero && ptyInToClose != new IntPtr(-1))
        {
            _ = CloseHandle(ptyInToClose);
        }

        if (_fallbackProcess is not null)
        {
            try { _fallbackProcess.Dispose(); } catch { }
        }
    }

    private static int SafeGetPid(Process process)
    {
        try { return process.Id; } catch { return 0; }
    }

    private const uint DuplicateSameAccess = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DuplicateHandle(
        IntPtr hSourceProcessHandle,
        IntPtr hSourceHandle,
        IntPtr hTargetProcessHandle,
        out IntPtr lpTargetHandle,
        uint dwDesiredAccess,
        bool bInheritHandle,
        uint dwOptions);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void ClosePseudoConsole(IntPtr hPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr hThread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
