using System.Windows.Interop;
using GeminiTaskbar.Interop;

namespace GeminiTaskbar.Services;

/// <summary>
/// Registers a configurable Win32 global hotkey (default Ctrl+Alt+Space) so users can summon
/// or dismiss the taskbar prompt bar from anywhere without colliding with IDE/Excel shortcuts.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x4754; // "GT"

    public static readonly IReadOnlyList<(string Key, string Label)> AvailablePresets =
    [
        ("Ctrl+Alt+Space", "Ctrl + Alt + Space (Önerilen)"),
        ("Ctrl+Shift+Space", "Ctrl + Shift + Space"),
        ("Alt+Space", "Alt + Space"),
        ("Ctrl+Alt+G", "Ctrl + Alt + G")
    ];

    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private bool _isRegistered;
    private string _registeredPreset = string.Empty;
    private bool _disposed;

    public event Action? HotkeyPressed;
    public bool IsRegistered => _isRegistered;
    public string ActivePreset => _registeredPreset;

    public bool Attach(IntPtr hwnd, bool enabled, string preset = "Ctrl+Alt+Space")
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

        return SetEnabled(enabled, preset);
    }

    public bool SetEnabled(bool enabled, string preset = "Ctrl+Alt+Space")
    {
        if (_disposed || _hwnd == IntPtr.Zero)
        {
            return false;
        }

        string normalizedPreset = NormalizePreset(preset);

        if (enabled)
        {
            if (_isRegistered && string.Equals(_registeredPreset, normalizedPreset, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            Unregister();

            (uint modifiers, uint vk) = ResolveBinding(normalizedPreset);
            _isRegistered = NativeMethods.RegisterHotKey(_hwnd, HotkeyId, modifiers | NativeMethods.MOD_NOREPEAT, vk);
            _registeredPreset = _isRegistered ? normalizedPreset : string.Empty;
            return _isRegistered;
        }

        Unregister();
        return true;
    }

    internal static (uint Modifiers, uint VirtualKey) ResolveBinding(string? preset)
    {
        return NormalizePreset(preset) switch
        {
            "Ctrl+Shift+Space" => (NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, NativeMethods.VK_SPACE),
            "Alt+Space" => (NativeMethods.MOD_ALT, NativeMethods.VK_SPACE),
            "Ctrl+Alt+G" => (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, NativeMethods.VK_G),
            _ => (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, NativeMethods.VK_SPACE)
        };
    }

    internal static string NormalizePreset(string? preset)
    {
        return preset?.Trim().ToLowerInvariant() switch
        {
            "ctrl+shift+space" => "Ctrl+Shift+Space",
            "alt+space" => "Alt+Space",
            "ctrl+alt+g" => "Ctrl+Alt+G",
            _ => "Ctrl+Alt+Space"
        };
    }

    private void Unregister()
    {
        if (!_isRegistered || _hwnd == IntPtr.Zero)
        {
            return;
        }

        _ = NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
        _isRegistered = false;
        _registeredPreset = string.Empty;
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
