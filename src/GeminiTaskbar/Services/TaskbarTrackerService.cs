using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using GeminiTaskbar.Interop;

namespace GeminiTaskbar.Services;

public sealed record TaskbarSnapshot(
    PixelRect BarRect,
    PixelRect TaskbarRect,
    PixelRect MonitorBounds,
    PixelRect WorkArea,
    double DpiScale,
    bool ShouldBeVisible,
    bool UsingNativeSearchSlot,
    IntPtr TaskbarHwnd);

public sealed class TaskbarTrackerService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _reconcileTimer;
    private readonly NativeMethods.WinEventDelegate _winEventCallback;

    private IntPtr _foregroundHook;
    private IntPtr _locationHook;
    private IntPtr _showHideHook;

    private IntPtr _ownHwnd;
    private uint _hookedExplorerPid;
    private readonly object _cacheLock = new();
    private IntPtr _cachedTaskbarHwnd;
    private AutomationElement? _cachedSearchButton;
    private AutomationElement? _cachedStartButton;

    private volatile TaskbarSnapshot? _lastSnapshot;
    private volatile string? _lastActiveAppProcess;
    private int _refreshInFlight;
    private int _pendingForceRebind;
    private IntPtr _pendingFgHwnd;
    private int _fgTrackInFlight;
    private bool _started;
    private bool _disposed;

    public event Action<TaskbarSnapshot>? LayoutChanged;
    public event Action? TaskbarActivated;
    public event Action<string?>? ActiveAppChanged;

    public TaskbarSnapshot? CurrentSnapshot => _lastSnapshot;
    public string? LastActiveAppProcessName => _lastActiveAppProcess;

    public TaskbarTrackerService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _winEventCallback = OnWinEvent;

        // WinEvent hooks catch instant transitions; reconcile timer is a low-frequency fallback.
        _reconcileTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(2500)
        };
        _reconcileTimer.Tick += (_, _) => RequestRefresh();
    }

    public void Start(IntPtr ownHwnd)
    {
        if (_disposed || _started) return;
        _started = true;
        _ownHwnd = ownHwnd;

        const uint flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;
        _foregroundHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_MENUEND,
            IntPtr.Zero,
            _winEventCallback,
            0,
            0,
            flags);

        _showHideHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_OBJECT_SHOW,
            NativeMethods.EVENT_OBJECT_FOCUS,
            IntPtr.Zero,
            _winEventCallback,
            0,
            0,
            flags);

        AttachExplorerLocationHook();

        _reconcileTimer.Start();
        RequestRefresh(forceRebind: true);
    }

    private void AttachExplorerLocationHook()
    {
        IntPtr tb = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (tb == IntPtr.Zero) return;

        _ = NativeMethods.GetWindowThreadProcessId(tb, out uint explorerPid);
        if (explorerPid == 0 || explorerPid == _hookedExplorerPid) return;

        if (_locationHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_locationHook);
            _locationHook = IntPtr.Zero;
        }

        const uint flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;
        // Scope LOCATIONCHANGE strictly to explorer.exe so other apps/games never flood our UI queue.
        _locationHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _winEventCallback,
            explorerPid,
            0,
            flags);
        _hookedExplorerPid = _locationHook != IntPtr.Zero ? explorerPid : 0;
    }

    public void ResetCacheAndRefresh()
    {
        lock (_cacheLock)
        {
            _cachedTaskbarHwnd = IntPtr.Zero;
            _cachedSearchButton = null;
            _cachedStartButton = null;
        }

        _dispatcher.BeginInvoke(AttachExplorerLocationHook);
        RequestRefresh(forceRebind: true);
    }

    public void RequestRefresh(bool forceRebind = false)
    {
        if (_disposed) return;

        if (forceRebind)
        {
            Interlocked.Exchange(ref _pendingForceRebind, 1);
        }

        if (Interlocked.Exchange(ref _refreshInFlight, 1) == 1) return;

        Task.Run(() =>
        {
            try
            {
                bool effectiveRebind = Interlocked.Exchange(ref _pendingForceRebind, 0) == 1 || forceRebind;
                var snapshot = CaptureSnapshot(effectiveRebind);
                if (snapshot is null) return;

                bool changed = _lastSnapshot is null || _lastSnapshot != snapshot;
                _lastSnapshot = snapshot;

                if (changed && !_disposed)
                {
                    _dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
                    {
                        if (!_disposed)
                        {
                            LayoutChanged?.Invoke(snapshot);
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TaskbarTracker] Refresh error: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _refreshInFlight, 0);
                if (!_disposed && Interlocked.Exchange(ref _pendingForceRebind, 0) == 1)
                {
                    RequestRefresh(forceRebind: true);
                }
            }
        });
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero || hwnd == _ownHwnd) return;

        if (eventType is NativeMethods.EVENT_SYSTEM_FOREGROUND
            or NativeMethods.EVENT_SYSTEM_MENUSTART
            or NativeMethods.EVENT_SYSTEM_MENUEND)
        {
            if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND)
            {
                TrackForegroundProcessAsync(hwnd);
            }

            _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (!_disposed) TaskbarActivated?.Invoke();
            });

            RequestRefresh();
            return;
        }

        if (hwnd == _cachedTaskbarHwnd)
        {
            if (eventType is NativeMethods.EVENT_OBJECT_SHOW
                or NativeMethods.EVENT_OBJECT_REORDER
                or NativeMethods.EVENT_OBJECT_FOCUS)
            {
                _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                {
                    if (!_disposed) TaskbarActivated?.Invoke();
                });
            }

            if (eventType is NativeMethods.EVENT_OBJECT_LOCATIONCHANGE
                or NativeMethods.EVENT_OBJECT_SHOW
                or NativeMethods.EVENT_OBJECT_HIDE)
            {
                RequestRefresh();
            }
        }
        else if (eventType == NativeMethods.EVENT_OBJECT_HIDE && idObject == 0)
        {
            // Immediately reclaim top Z-order the millisecond Start Menu or Win+S SearchHost hides
            string cls = NativeMethods.GetWindowClassName(hwnd);
            if (cls is "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")
            {
                _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                {
                    if (!_disposed) TaskbarActivated?.Invoke();
                });
            }
        }
    }

    private void TrackForegroundProcessAsync(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || hwnd == _ownHwnd || hwnd == _cachedTaskbarHwnd) return;

        Interlocked.Exchange(ref _pendingFgHwnd, hwnd);
        if (Interlocked.Exchange(ref _fgTrackInFlight, 1) == 1) return;

        Task.Run(() =>
        {
            try
            {
                while (!_disposed)
                {
                    IntPtr target = Interlocked.Exchange(ref _pendingFgHwnd, IntPtr.Zero);
                    if (target == IntPtr.Zero) break;

                    try
                    {
                        string cls = NativeMethods.GetWindowClassName(target);
                        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                            or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")
                        {
                            continue;
                        }

                        _ = NativeMethods.GetWindowThreadProcessId(target, out uint pid);
                        if (pid == 0) continue;

                        using var proc = Process.GetProcessById((int)pid);
                        string name = proc.ProcessName;
                        if (string.IsNullOrWhiteSpace(name) ||
                            string.Equals(name, "GeminiTaskbar", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (!string.Equals(_lastActiveAppProcess, name, StringComparison.OrdinalIgnoreCase))
                        {
                            _lastActiveAppProcess = name;
                            if (!_disposed)
                            {
                                _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                                {
                                    if (!_disposed) ActiveAppChanged?.Invoke(name);
                                });
                            }
                        }
                    }
                    catch
                    {
                        // Process may have exited or require higher privileges
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _fgTrackInFlight, 0);
                if (!_disposed)
                {
                    IntPtr remaining = Interlocked.Exchange(ref _pendingFgHwnd, IntPtr.Zero);
                    if (remaining != IntPtr.Zero)
                    {
                        TrackForegroundProcessAsync(remaining);
                    }
                }
            }
        });
    }

    private TaskbarSnapshot? CaptureSnapshot(bool forceRebind)
    {
        var taskbarHwnd = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (taskbarHwnd == IntPtr.Zero || !NativeMethods.IsWindow(taskbarHwnd))
        {
            return null;
        }

        lock (_cacheLock)
        {
            if (forceRebind || taskbarHwnd != _cachedTaskbarHwnd)
            {
                _cachedTaskbarHwnd = taskbarHwnd;
                _cachedSearchButton = null;
                _cachedStartButton = null;
            }
        }

        if (!NativeMethods.GetWindowRect(taskbarHwnd, out var tbRaw))
        {
            return null;
        }

        var taskbarRect = new PixelRect(tbRaw.Left, tbRaw.Top, tbRaw.Right, tbRaw.Bottom);

        var monitor = NativeMethods.MonitorFromWindow(taskbarHwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var monitorInfo = new NativeMethods.MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        PixelRect monitorBounds;
        PixelRect workArea;
        if (NativeMethods.GetMonitorInfo(monitor, ref monitorInfo))
        {
            monitorBounds = new PixelRect(
                monitorInfo.rcMonitor.Left,
                monitorInfo.rcMonitor.Top,
                monitorInfo.rcMonitor.Right,
                monitorInfo.rcMonitor.Bottom);
            workArea = new PixelRect(
                monitorInfo.rcWork.Left,
                monitorInfo.rcWork.Top,
                monitorInfo.rcWork.Right,
                monitorInfo.rcWork.Bottom);
        }
        else
        {
            monitorBounds = new PixelRect(0, 0, taskbarRect.Right, taskbarRect.Bottom);
            workArea = new PixelRect(0, 0, taskbarRect.Right, taskbarRect.Top);
        }

        uint dpi = NativeMethods.GetDpiForWindow(taskbarHwnd);
        double dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;

        bool taskbarVisible = NativeMethods.IsWindowVisible(taskbarHwnd)
                              && taskbarRect.Height >= 20
                              && taskbarRect.Top < monitorBounds.Bottom - 4;

        bool fullscreenActive = IsFullscreenBlockingTaskbar(monitorBounds, taskbarHwnd);

        PixelRect barRect = default;
        bool usingNativeSlot = false;

        if (taskbarVisible)
        {
            var searchRect = TryReadSearchButtonRect(taskbarHwnd);
            if (!searchRect.IsEmpty && searchRect.Width >= 80 && searchRect.Height >= 20)
            {
                barRect = searchRect;
                usingNativeSlot = true;
            }
            else
            {
                var startRect = TryReadStartButtonRect(taskbarHwnd);
                barRect = OverlayLayoutCalculator.ComputeFallbackBarRect(startRect, taskbarRect, dpiScale);
            }
        }

        bool shouldBeVisible = taskbarVisible && !fullscreenActive && !barRect.IsEmpty;

        return new TaskbarSnapshot(
            BarRect: barRect,
            TaskbarRect: taskbarRect,
            MonitorBounds: monitorBounds,
            WorkArea: workArea,
            DpiScale: dpiScale,
            ShouldBeVisible: shouldBeVisible,
            UsingNativeSearchSlot: usingNativeSlot,
            TaskbarHwnd: taskbarHwnd);
    }

    private PixelRect TryReadSearchButtonRect(IntPtr taskbarHwnd)
    {
        AutomationElement? cached;
        lock (_cacheLock)
        {
            cached = _cachedSearchButton;
        }

        if (cached is not null && TryGetElementRect(cached, out var cachedRect))
        {
            return cachedRect;
        }

        var found = FindTaskbarElementById(taskbarHwnd, "SearchButton");
        lock (_cacheLock)
        {
            _cachedSearchButton = found;
        }

        if (found is not null && TryGetElementRect(found, out var rect))
        {
            return rect;
        }

        return default;
    }

    private PixelRect TryReadStartButtonRect(IntPtr taskbarHwnd)
    {
        AutomationElement? cached;
        lock (_cacheLock)
        {
            cached = _cachedStartButton;
        }

        if (cached is not null && TryGetElementRect(cached, out var cachedRect))
        {
            return cachedRect;
        }

        var found = FindTaskbarElementById(taskbarHwnd, "StartButton");
        lock (_cacheLock)
        {
            _cachedStartButton = found;
        }

        if (found is not null && TryGetElementRect(found, out var rect))
        {
            return rect;
        }

        return default;
    }

    private static AutomationElement? FindTaskbarElementById(IntPtr taskbarHwnd, string automationId)
    {
        try
        {
            var root = AutomationElement.FromHandle(taskbarHwnd);
            if (root is null) return null;

            var condition = new PropertyCondition(AutomationElement.AutomationIdProperty, automationId);
            return root.FindFirst(TreeScope.Descendants, condition);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetElementRect(AutomationElement element, out PixelRect rect)
    {
        rect = default;
        try
        {
            var r = element.Current.BoundingRectangle;
            if (r.IsEmpty || double.IsInfinity(r.Width) || double.IsInfinity(r.Height) || r.Width <= 0 || r.Height <= 0)
            {
                return false;
            }

            rect = new PixelRect(
                (int)Math.Round(r.Left),
                (int)Math.Round(r.Top),
                (int)Math.Round(r.Right),
                (int)Math.Round(r.Bottom));
            return true;
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    private bool IsFullscreenBlockingTaskbar(PixelRect monitorBounds, IntPtr taskbarHwnd)
    {
        if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
        {
            if (state == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN ||
                state == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
            {
                return true;
            }
        }

        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _ownHwnd || fg == taskbarHwnd)
        {
            return false;
        }

        string cls = NativeMethods.GetWindowClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(fg, out var fgRaw))
        {
            return false;
        }

        var fgRect = new PixelRect(fgRaw.Left, fgRaw.Top, fgRaw.Right, fgRaw.Bottom);
        return OverlayLayoutCalculator.IsWindowFullscreen(fgRect, monitorBounds);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _reconcileTimer.Stop();

        if (_foregroundHook != IntPtr.Zero) NativeMethods.UnhookWinEvent(_foregroundHook);
        if (_locationHook != IntPtr.Zero) NativeMethods.UnhookWinEvent(_locationHook);
        if (_showHideHook != IntPtr.Zero) NativeMethods.UnhookWinEvent(_showHideHook);
    }
}
