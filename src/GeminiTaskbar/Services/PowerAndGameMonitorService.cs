using System.Diagnostics;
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
        "javaw",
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
            System.Windows.Forms.PowerStatus powerStatus = System.Windows.Forms.SystemInformation.PowerStatus;
            isOnBattery = powerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;

            float lifePercent = powerStatus.BatteryLifePercent;
            if (float.IsFinite(lifePercent) && lifePercent >= 0f && lifePercent <= 1f)
            {
                batteryPercent = (int)Math.Round(lifePercent * 100f);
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
                state == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN)
            {
                return (true, "Fullscreen D3D");
            }
        }
        catch
        {
            // Ignore shell notification state errors on restricted environments.
        }

        Process[]? processes = null;
        try
        {
            processes = Process.GetProcesses();
            foreach (Process process in processes)
            {
                try
                {
                    string name = process.ProcessName;
                    if (IsKnownGameProcess(name))
                    {
                        return (true, name);
                    }
                }
                catch
                {
                    // Process may have exited or access may be denied.
                }
            }
        }
        catch
        {
            // Ignore process enumeration failures.
        }
        finally
        {
            if (processes is not null)
            {
                foreach (Process process in processes)
                {
                    try
                    {
                        process.Dispose();
                    }
                    catch
                    {
                        // Ignore disposal errors.
                    }
                }
            }
        }

        return (false, null);
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
