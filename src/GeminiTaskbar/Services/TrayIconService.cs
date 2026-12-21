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

    public void ApplyTheme(BarThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        if (_disposed)
        {
            return;
        }

        void Apply()
        {
            if (_disposed)
            {
                return;
            }

            var hoverBg = palette.IsDark
                ? CreateFrozenBrush(0x28, 0xFF, 0xFF, 0xFF)
                : CreateFrozenBrush(0x18, 0x10, 0x18, 0x28);
            var separatorBrush = palette.IsDark
                ? CreateFrozenBrush(0x28, 0xFF, 0xFF, 0xFF)
                : CreateFrozenBrush(0x22, 0x10, 0x18, 0x28);

            ApplyMenuStyling(
                palette.PopupSurface,
                palette.PopupBorder,
                palette.TextForeground,
                hoverBg,
                separatorBrush,
                palette.PopupAccentBrush,
                palette.IsDark);
        }

        if (_dispatcher.CheckAccess())
        {
            Apply();
        }
        else
        {
            _dispatcher.BeginInvoke(Apply);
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
        _ = PostMessage(_messageWindow.Handle, WmNull, IntPtr.Zero, IntPtr.Zero);
    }

    private (ContextMenu Menu, MenuItem StartWithWindowsItem) BuildContextMenu(bool startWithWindows)
    {
        var menu = new ContextMenu
        {
            BorderThickness = new Thickness(1),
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

        // Apply initial dark theme styling immediately before ApplyTheme is called
        ApplyMenuStylingTo(
            menu,
            CreateFrozenBrush(0xF2, 0x20, 0x22, 0x29),
            CreateFrozenBrush(0xFF, 0x3D, 0x41, 0x4E),
            CreateFrozenBrush(0xFF, 0xF3, 0xF5, 0xFA),
            CreateFrozenBrush(0x28, 0xFF, 0xFF, 0xFF),
            CreateFrozenBrush(0x28, 0xFF, 0xFF, 0xFF),
            CreateFrozenBrush(0xFF, 0x7A, 0xA2, 0xF7),
            isDark: true);

        return (menu, startItem);
    }

    private void ApplyMenuStyling(
        Brush background,
        Brush borderBrush,
        Brush foreground,
        Brush hoverBackground,
        Brush separatorBrush,
        Brush accentBrush,
        bool isDark)
    {
        ApplyMenuStylingTo(_contextMenu, background, borderBrush, foreground, hoverBackground, separatorBrush, accentBrush, isDark);
    }

    private static void ApplyMenuStylingTo(
        ContextMenu menu,
        Brush background,
        Brush borderBrush,
        Brush foreground,
        Brush hoverBackground,
        Brush separatorBrush,
        Brush accentBrush,
        bool isDark)
    {
        menu.Background = background;
        menu.BorderBrush = borderBrush;
        menu.Foreground = foreground;

        // Custom ContextMenu template without Aero gutter
        var menuBorderFactory = new FrameworkElementFactory(typeof(Border));
        menuBorderFactory.SetValue(Border.BackgroundProperty, background);
        menuBorderFactory.SetValue(Border.BorderBrushProperty, borderBrush);
        menuBorderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        menuBorderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        menuBorderFactory.SetValue(Border.PaddingProperty, new Thickness(4));
        menuBorderFactory.SetValue(UIElement.SnapsToDevicePixelsProperty, true);

        var itemsHostFactory = new FrameworkElementFactory(typeof(StackPanel));
        itemsHostFactory.SetValue(Panel.IsItemsHostProperty, true);
        itemsHostFactory.SetValue(System.Windows.Input.KeyboardNavigation.DirectionalNavigationProperty,
            System.Windows.Input.KeyboardNavigationMode.Cycle);
        menuBorderFactory.AppendChild(itemsHostFactory);

        menu.Template = new ControlTemplate(typeof(ContextMenu))
        {
            VisualTree = menuBorderFactory
        };

        // Custom MenuItem style with crisp hover & checkmark
        var itemStyle = new Style(typeof(MenuItem));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, foreground));
        itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Segoe UI Variable Text, Segoe UI")));
        itemStyle.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 6, 12, 6)));
        itemStyle.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
        itemStyle.Setters.Add(new Setter(FrameworkElement.OverridesDefaultStyleProperty, true));

        var rootBorder = new FrameworkElementFactory(typeof(Border), "ItemBorder");
        rootBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        rootBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        rootBorder.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        rootBorder.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 0, 1));
        rootBorder.SetValue(UIElement.SnapsToDevicePixelsProperty, true);

        var grid = new FrameworkElementFactory(typeof(Grid));
        var colCheck = new FrameworkElementFactory(typeof(ColumnDefinition));
        colCheck.SetValue(ColumnDefinition.WidthProperty, new GridLength(20));
        var colHeader = new FrameworkElementFactory(typeof(ColumnDefinition));
        colHeader.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        grid.AppendChild(colCheck);
        grid.AppendChild(colHeader);

        var checkMark = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "CheckMark");
        checkMark.SetValue(Grid.ColumnProperty, 0);
        checkMark.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 1,4.8 L 3.8,7.6 L 9,1.8"));
        checkMark.SetValue(System.Windows.Shapes.Shape.StrokeProperty, accentBrush);
        checkMark.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.7);
        checkMark.SetValue(System.Windows.Shapes.Shape.StrokeStartLineCapProperty, PenLineCap.Round);
        checkMark.SetValue(System.Windows.Shapes.Shape.StrokeEndLineCapProperty, PenLineCap.Round);
        checkMark.SetValue(System.Windows.Shapes.Shape.StrokeLineJoinProperty, PenLineJoin.Round);
        checkMark.SetValue(FrameworkElement.WidthProperty, 10.0);
        checkMark.SetValue(FrameworkElement.HeightProperty, 9.0);
        checkMark.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        checkMark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        checkMark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        grid.AppendChild(checkMark);

        var contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
        contentPresenter.SetValue(Grid.ColumnProperty, 1);
        contentPresenter.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        contentPresenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        contentPresenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        grid.AppendChild(contentPresenter);

        rootBorder.AppendChild(grid);

        var itemTemplate = new ControlTemplate(typeof(MenuItem))
        {
            VisualTree = rootBorder
        };

        var hoverTrigger = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBackground, "ItemBorder"));
        hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty,
            isDark ? CreateFrozenBrush(0xFF, 0xFF, 0xFF, 0xFF) : CreateFrozenBrush(0xFF, 0x0B, 0x10, 0x1A)));
        itemTemplate.Triggers.Add(hoverTrigger);

        var checkedTrigger = new Trigger { Property = MenuItem.IsCheckedProperty, Value = true };
        checkedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "CheckMark"));
        itemTemplate.Triggers.Add(checkedTrigger);

        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
        itemTemplate.Triggers.Add(disabledTrigger);

        itemStyle.Setters.Add(new Setter(Control.TemplateProperty, itemTemplate));

        // Custom Separator style
        var sepStyle = new Style(typeof(Separator));
        sepStyle.Setters.Add(new Setter(FrameworkElement.OverridesDefaultStyleProperty, true));
        var sepLine = new FrameworkElementFactory(typeof(Border));
        sepLine.SetValue(FrameworkElement.HeightProperty, 1.0);
        sepLine.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 4, 8, 4));
        sepLine.SetValue(Border.BackgroundProperty, separatorBrush);
        sepStyle.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Separator))
        {
            VisualTree = sepLine
        }));

        menu.Resources[typeof(MenuItem)] = itemStyle;
        menu.Resources[typeof(Separator)] = sepStyle;

        // Refresh existing MenuItem/Separator foregrounds cleanly
        foreach (object item in menu.Items)
        {
            if (item is MenuItem mi)
            {
                mi.Style = itemStyle;
                mi.Foreground = foreground;
            }
            else if (item is Separator sep)
            {
                sep.Style = sepStyle;
            }
        }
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

    private const uint WmNull = 0x0000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
}
