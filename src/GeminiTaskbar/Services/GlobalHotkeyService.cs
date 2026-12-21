using System.Windows.Interop;
using GeminiTaskbar.Interop;

namespace GeminiTaskbar.Services;

/// <summary>
/// Registers a lightweight Win32 global hotkey (Ctrl+Shift+Space) so users can summon
/// or dismiss the taskbar prompt bar from anywhere without reaching for the mouse.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x4754; // "GT"

    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private bool _isRegistered;
    private bool _disposed;

    public event Action? HotkeyPressed;

    public bool Attach(IntPtr hwnd, bool enabled)
    {
        if (_disposed || hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (_hwnd != IntPtr.Zero || _hwndSource is not null)
        {
            Unregister();
            _hwndSource?.RemoveHook(WndProc);
            _hwndSource = null;
        }

        _hwnd = hwnd;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);

        return SetEnabled(enabled);
    }

    public bool SetEnabled(bool enabled)
    {
        if (_disposed || _hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (enabled)
        {
            if (_isRegistered)
            {
                return true;
            }

            uint modifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT;
            _isRegistered = NativeMethods.RegisterHotKey(_hwnd, HotkeyId, modifiers, NativeMethods.VK_SPACE);
            return _isRegistered;
        }

        Unregister();
        return true;
    }

    private void Unregister()
    {
        if (!_isRegistered || _hwnd == IntPtr.Zero)
        {
            return;
        }

        _ = NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
        _isRegistered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            HotkeyPressed?.Invoke();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Unregister();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        _hwnd = IntPtr.Zero;
    }
}
