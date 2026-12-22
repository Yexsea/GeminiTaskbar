using System.Diagnostics;
using System.Runtime.InteropServices;
using GeminiTaskbar.Interop;

namespace GeminiTaskbar.Services;

public sealed record EnvironmentPerformanceState(
    bool IsOnBattery,
    int BatteryPercent,
    bool IsGameRunning,
    string? DetectedGameName,
    bool ShouldSuspendAnimations,
    bool ShouldThrottleAnimations);

public sealed class PowerAndGameMonitorService : IDisposable
{
    private static readonly TimeSpan GameScanInterval = TimeSpan.FromSeconds(4);

    private static readonly HashSet<string> KnownGameProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "VALORANT-Win64-Shipping",
        "cs2",
        "League of Legends",
        "dota2",
        "GTA5",
        "RDR2",
        "Cyberpunk2077",
        "eldenring",
        "FortniteClient-Win64-Shipping",
        "r5apex",
        "Overwatch",
        "Minecraft",
        "RobloxPlayerBeta",
        "RocketLeague",
        "FIFA",
        "FC24",
        "FC25",
        "RainbowSix",
        "TslGame",
        "bg3",
        "starfield",
        "witcher3",
        "helldivers2"
    };

    private long _lastGameScanTimestamp;
    private bool _cachedIsGameRunning;
    private string? _cachedGameName;
    private bool _disposed;

    public EnvironmentPerformanceState Evaluate(bool enableGamePauseMode, bool enablePowerSaverOnBattery)
    {
        if (_disposed)
        {
            return new EnvironmentPerformanceState(false, 100, false, null, false, false);
        }

        bool isOnBattery = false;
        int batteryPercent = 100;

        try
        {
            if (GetSystemPowerStatus(out SYSTEM_POWER_STATUS powerStatus))
            {
                isOnBattery = powerStatus.ACLineStatus == 0;
                if (powerStatus.BatteryLifePercent <= 100)
                {
                    batteryPercent = powerStatus.BatteryLifePercent;
                }
            }
        }
        catch
        {
            isOnBattery = false;
            batteryPercent = 100;
        }

        bool isGameRunning = false;
        string? detectedGameName = null;

        if (enableGamePauseMode)
        {
            long now = Stopwatch.GetTimestamp();
            if (_lastGameScanTimestamp == 0 || Stopwatch.GetElapsedTime(_lastGameScanTimestamp, now) >= GameScanInterval)
            {
                _lastGameScanTimestamp = now;
                (_cachedIsGameRunning, _cachedGameName) = DetectRunningGameOrFullscreenD3D();
            }

            isGameRunning = _cachedIsGameRunning;
            detectedGameName = _cachedGameName;
        }

        bool shouldSuspend = enableGamePauseMode && isGameRunning;
        bool shouldThrottle = !shouldSuspend && enablePowerSaverOnBattery && isOnBattery;

        return new EnvironmentPerformanceState(
            IsOnBattery: isOnBattery,
            BatteryPercent: batteryPercent,
            IsGameRunning: isGameRunning,
            DetectedGameName: detectedGameName,
            ShouldSuspendAnimations: shouldSuspend,
            ShouldThrottleAnimations: shouldThrottle);
    }

    public static bool IsKnownGameProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        string trimmed = processName.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return KnownGameProcesses.Contains(trimmed);
    }

    private static (bool IsGameRunning, string? DetectedGameName) DetectRunningGameOrFullscreenD3D()
    {
        try
        {
            if (NativeMethods.SHQueryUserNotificationState(out NativeMethods.QUERY_USER_NOTIFICATION_STATE state) == 0 &&
                state is NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                    or NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY)
            {
                return (true, state == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY ? "Fullscreen App" : "Fullscreen D3D");
            }
        }
        catch
        {
            // Ignore shell notification state errors on restricted environments.
        }

        IntPtr snapshot = IntPtr.Zero;
        try
        {
            snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snapshot == IntPtr.Zero || snapshot == InvalidHandleValue)
            {
                return (false, null);
            }

            var entry = new PROCESSENTRY32W
            {
                dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>()
            };

            if (Process32FirstW(snapshot, ref entry))
            {
                do
                {
                    string exeName = entry.szExeFile;
                    if (!string.IsNullOrEmpty(exeName) && IsKnownGameProcess(exeName))
                    {
                        string displayName = exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                            ? exeName[..^4]
                            : exeName;
                        return (true, displayName);
                    }
                }
                while (Process32NextW(snapshot, ref entry));
            }
        }
        catch
        {
            // Ignore process enumeration failures.
        }
        finally
        {
            if (snapshot != IntPtr.Zero && snapshot != InvalidHandleValue)
            {
                CloseHandle(snapshot);
            }
        }

        return (false, null);
    }

    private const uint TH32CS_SNAPPROCESS = 0x00000002;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    public void Dispose()
    {
        _disposed = true;
    }
}
