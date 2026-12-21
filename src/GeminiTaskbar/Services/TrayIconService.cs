using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GeminiTaskbar.Interop;

namespace GeminiTaskbar.Services;

/// <summary>
/// Pure Win32 Shell_NotifyIconW system tray icon with a themed WPF ContextMenu.
/// Eliminates the entire System.Windows.Forms / System.Drawing runtime footprint.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const uint TrayIconId = 1;
    private const int WmTrayCallback = 0x8001; // WM_APP + 1
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;
    private const uint NiifInfo = 0x00000001;

    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;
    private const uint LrDefaultSize = 0x00000040;

    private readonly Dispatcher _dispatcher;
    private readonly HwndSource _messageWindow;
    private readonly ContextMenu _contextMenu;
    private readonly MenuItem _startWithWindowsItem;
    private readonly IntPtr _iconHandle;
    private readonly bool _ownsIconHandle;
    private readonly uint _taskbarCreatedMsg;

    private bool _iconAdded;
    private bool _disposed;

    public event Action? OpenMiniOverlayRequested;
    public event Action? OpenSettingsRequested;
    public event Action? RefreshPositionRequested;
    public event Action<bool>? StartWithWindowsToggled;
    public event Action? ExitRequested;

    public TrayIconService(bool startWithWindows)
    {
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        var parameters = new HwndSourceParameters("GeminiTaskbarTraySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);

        (_iconHandle, _ownsIconHandle) = LoadTrayIconHandle();
        (_contextMenu, _startWithWindowsItem) = BuildContextMenu(startWithWindows);

        AddTrayIcon();
    }

    public void UpdateStartWithWindowsState(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            _startWithWindowsItem.IsChecked = enabled;
        }
        else
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                {
                    _startWithWindowsItem.IsChecked = enabled;
                }
            });
        }
    }

    public void ShowBalloonTip(string title, string text, int timeoutMs = 3000)
    {
        if (_disposed || !_iconAdded)
        {
            return;
        }

        void PostBalloon()
        {
            if (_disposed || !_iconAdded)
            {
                return;
            }

            var data = CreateBaseIconData();
            data.uFlags = NifInfo;
            data.szInfoTitle = Truncate(title ?? "GeminiTaskbar", 63);
            data.szInfo = Truncate(text ?? string.Empty, 255);
            data.dwInfoFlags = NiifInfo;
            data.uTimeoutOrVersion = (uint)Math.Clamp(timeoutMs, 1000, 10000);
            _ = Shell_NotifyIcon(NimModify, ref data);
        }

        if (_dispatcher.CheckAccess())
        {
            PostBalloon();
        }
        else
        {
            _dispatcher.BeginInvoke(PostBalloon);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            if (_iconAdded)
            {
                var data = CreateBaseIconData();
                _ = Shell_NotifyIcon(NimDelete, ref data);
                _iconAdded = false;
            }
        }
        catch
        {
            // Ignore shell errors on shutdown.
        }

        try
        {
            _contextMenu.IsOpen = false;
            _messageWindow.RemoveHook(WndProc);
            _messageWindow.Dispose();
        }
        catch
        {
            // Ignore disposal errors.
        }

        if (_ownsIconHandle && _iconHandle != IntPtr.Zero)
        {
            _ = NativeMethods.DestroyIcon(_iconHandle);
        }
    }

    private void AddTrayIcon()
    {
        var data = CreateBaseIconData();
        data.uFlags = NifMessage | NifIcon | NifTip;
        data.uCallbackMessage = WmTrayCallback;
        data.hIcon = _iconHandle;
        data.szTip = "GeminiTaskbar";
        _iconAdded = Shell_NotifyIcon(NimAdd, ref data);
    }

    private NOTIFYICONDATA CreateBaseIconData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _messageWindow.Handle,
        uID = TrayIconId
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed)
        {
            return IntPtr.Zero;
        }

        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            AddTrayIcon();
            return IntPtr.Zero;
        }

        if (msg == WmTrayCallback)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WmLButtonDblClk)
            {
                handled = true;
                OpenMiniOverlayRequested?.Invoke();
            }
            else if (mouseMsg is WmRButtonUp or WmContextMenu)
            {
                handled = true;
                ShowContextMenu();
            }
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        if (_disposed)
        {
            return;
        }

        NativeMethods.SetForegroundWindow(_messageWindow.Handle);
        _contextMenu.Placement = PlacementMode.MousePoint;
        _contextMenu.IsOpen = true;
    }

    private (ContextMenu Menu, MenuItem StartWithWindowsItem) BuildContextMenu(bool startWithWindows)
    {
        var bg = CreateFrozenBrush(0xF2, 0x20, 0x22, 0x29);
        var border = CreateFrozenBrush(0xFF, 0x3D, 0x41, 0x4E);
        var fg = CreateFrozenBrush(0xFF, 0xF3, 0xF5, 0xFA);

        var menu = new ContextMenu
        {
            Background = bg,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Foreground = fg,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 12.5
        };

        var openItem = new MenuItem { Header = "Gemini Mini Ekranını Aç (Alt+G)" };
        openItem.Click += (_, _) => OpenMiniOverlayRequested?.Invoke();

        var settingsItem = new MenuItem { Header = "Ayarlar..." };
        settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke();

        var startItem = new MenuItem
        {
            Header = "Windows ile Başlat",
            IsCheckable = true,
            IsChecked = startWithWindows
        };
        startItem.Click += (_, _) => StartWithWindowsToggled?.Invoke(startItem.IsChecked);

        var refreshItem = new MenuItem { Header = "Konumu Yenile" };
        refreshItem.Click += (_, _) => RefreshPositionRequested?.Invoke();

        var exitItem = new MenuItem { Header = "Çıkış" };
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(openItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(startItem);
        menu.Items.Add(refreshItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(exitItem);

        return (menu, startItem);
    }

    private static (IntPtr Handle, bool OwnsHandle) LoadTrayIconHandle()
    {
        try
        {
            string? processPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
            {
                IntPtr extracted = ExtractIcon(IntPtr.Zero, processPath, 0);
                if (extracted != IntPtr.Zero && extracted != new IntPtr(1))
                {
                    return (extracted, true);
                }
            }
        }
        catch
        {
            // Fall through to embedded resource extraction.
        }

        try
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using Stream? stream = asm.GetManifestResourceStream("GeminiTaskbar.Assets.gemini_logo.ico");
            if (stream is not null)
            {
                string tempIcon = Path.Combine(Path.GetTempPath(), $"GeminiTaskbar_tray_{Environment.ProcessId}.ico");
                using (var fs = File.Create(tempIcon))
                {
                    stream.CopyTo(fs);
                }

                IntPtr hIcon = LoadImage(IntPtr.Zero, tempIcon, ImageIcon, 16, 16, LrLoadFromFile | LrDefaultSize);
                try { File.Delete(tempIcon); } catch { }
                if (hIcon != IntPtr.Zero)
                {
                    return (hIcon, true);
                }
            }
        }
        catch
        {
            // Fall back to default OS application icon.
        }

        return (LoadIcon(IntPtr.Zero, new IntPtr(32512)), false);
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, [In] ref NOTIFYICONDATA lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIcon(IntPtr hInst, string lpszExeFileName, int nIconIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(
        IntPtr hinst,
        string lpszName,
        uint uType,
        int cxDesired,
        int cyDesired,
        uint fuLoad);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
}
