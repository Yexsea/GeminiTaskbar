using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GeminiTaskbar.Services;

public sealed class TrayIconService : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripMenuItem _startWithWindowsItem;
    private readonly Font _menuFont;
    private readonly Font _boldMenuFont;
    private readonly Icon _trayIcon;
    private IntPtr _iconHandle;
    private bool _suppressStartupEvent;
    private bool _disposed;

    public event Action? OpenMiniOverlayRequested;
    public event Action? OpenSettingsRequested;
    public event Action? RefreshPositionRequested;
    public event Action<bool>? StartWithWindowsToggled;
    public event Action? ExitRequested;

    public TrayIconService(bool startWithWindows)
    {
        _menuFont = CreateMenuFont();
        _boldMenuFont = new Font(_menuFont, FontStyle.Bold);
        _trayIcon = CreateSparkleIcon(out _iconHandle);

        _contextMenu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            BackColor = DarkMenuColorTable.SurfaceColor,
            ForeColor = DarkMenuColorTable.TextColor,
            Font = _menuFont,
            ShowImageMargin = false,
            ShowCheckMargin = true,
            Padding = new Padding(4, 6, 4, 6)
        };

        var openMiniItem = CreateMenuItem("Gemini Mini Ekranını Aç");
        openMiniItem.Font = _boldMenuFont;
        openMiniItem.Click += (_, _) => OpenMiniOverlayRequested?.Invoke();

        var settingsItem = CreateMenuItem("Ayarlar...");
        settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke();

        _startWithWindowsItem = CreateMenuItem("Windows ile Başlat");
        _startWithWindowsItem.CheckOnClick = true;
        _startWithWindowsItem.Checked = startWithWindows;
        _startWithWindowsItem.CheckedChanged += OnStartWithWindowsCheckedChanged;

        var refreshItem = CreateMenuItem("Konumu Yenile");
        refreshItem.Click += (_, _) => RefreshPositionRequested?.Invoke();

        var separator = new ToolStripSeparator
        {
            Margin = new Padding(8, 4, 8, 4)
        };

        var exitItem = CreateMenuItem("Çıkış");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _contextMenu.Items.AddRange(
        [
            openMiniItem,
            settingsItem,
            _startWithWindowsItem,
            refreshItem,
            separator,
            exitItem
        ]);

        _notifyIcon = new NotifyIcon
        {
            Text = "GeminiTaskbar",
            Icon = _trayIcon,
            ContextMenuStrip = _contextMenu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenMiniOverlayRequested?.Invoke();
    }

    public void UpdateStartWithWindowsState(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        if (_contextMenu.InvokeRequired)
        {
            _contextMenu.BeginInvoke(() => UpdateStartWithWindowsState(enabled));
            return;
        }

        _suppressStartupEvent = true;
        try
        {
            _startWithWindowsItem.Checked = enabled;
        }
        finally
        {
            _suppressStartupEvent = false;
        }
    }

    public void ShowBalloonTip(string title, string text)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = text;
        _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
        _notifyIcon.ShowBalloonTip(3000);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _startWithWindowsItem.CheckedChanged -= OnStartWithWindowsCheckedChanged;

        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip = null;
        _notifyIcon.Dispose();

        _contextMenu.Dispose();
        _boldMenuFont.Dispose();
        _menuFont.Dispose();
        _trayIcon.Dispose();

        ReleaseIconHandle();
        GC.SuppressFinalize(this);
    }

    ~TrayIconService()
    {
        ReleaseIconHandle();
    }

    private void ReleaseIconHandle()
    {
        if (_iconHandle != IntPtr.Zero)
        {
            DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }

    private void OnStartWithWindowsCheckedChanged(object? sender, EventArgs e)
    {
        if (_suppressStartupEvent || _disposed)
        {
            return;
        }

        StartWithWindowsToggled?.Invoke(_startWithWindowsItem.Checked);
    }

    private ToolStripMenuItem CreateMenuItem(string text)
    {
        return new ToolStripMenuItem(text)
        {
            ForeColor = DarkMenuColorTable.TextColor,
            BackColor = DarkMenuColorTable.SurfaceColor,
            Padding = new Padding(4, 5, 16, 5),
            Margin = new Padding(0, 1, 0, 1)
        };
    }

    private static Font CreateMenuFont()
    {
        string familyName = FontFamily.Families.Any(
            static f => string.Equals(f.Name, "Segoe UI Variable Text", StringComparison.OrdinalIgnoreCase))
            ? "Segoe UI Variable Text"
            : "Segoe UI";

        return new Font(familyName, 9.5f, FontStyle.Regular, GraphicsUnit.Point);
    }

    private static Icon CreateSparkleIcon(out IntPtr iconHandle)
    {
        iconHandle = IntPtr.Zero;

        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("GeminiTaskbar.Assets.gemini_logo.ico");
            if (stream is not null)
            {
                return new Icon(stream, 32, 32);
            }
        }
        catch
        {
            // Fall back to procedural sparkle icon if embedded resource cannot be loaded
        }

        const int size = 32;
        using var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.Clear(Color.Transparent);

            using var starPath = CreateFourPointStarPath(centerX: 16f, centerY: 16f, outerRadius: 14.5f, waistOffset: 3.4f);
            using var gradientBrush = new LinearGradientBrush(
                new PointF(2f, 30f),
                new PointF(30f, 2f),
                Color.FromArgb(255, 78, 124, 247),
                Color.FromArgb(255, 34, 211, 238))
            {
                InterpolationColors = new ColorBlend
                {
                    Colors =
                    [
                        Color.FromArgb(255, 78, 124, 247),
                        Color.FromArgb(255, 139, 92, 246),
                        Color.FromArgb(255, 34, 211, 238)
                    ],
                    Positions = [0f, 0.52f, 1f]
                }
            };

            graphics.FillPath(gradientBrush, starPath);

            using var highlightBrush = new LinearGradientBrush(
                new PointF(8f, 4f),
                new PointF(22f, 20f),
                Color.FromArgb(95, 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255));
            graphics.FillPath(highlightBrush, starPath);
        }

        iconHandle = bitmap.GetHicon();
        return Icon.FromHandle(iconHandle);
    }

    private static GraphicsPath CreateFourPointStarPath(float centerX, float centerY, float outerRadius, float waistOffset)
    {
        var path = new GraphicsPath();

        var top = new PointF(centerX, centerY - outerRadius);
        var right = new PointF(centerX + outerRadius, centerY);
        var bottom = new PointF(centerX, centerY + outerRadius);
        var left = new PointF(centerX - outerRadius, centerY);

        path.StartFigure();
        path.AddBezier(top, new PointF(centerX, centerY - waistOffset), new PointF(centerX + waistOffset, centerY), right);
        path.AddBezier(right, new PointF(centerX + waistOffset, centerY), new PointF(centerX, centerY + waistOffset), bottom);
        path.AddBezier(bottom, new PointF(centerX, centerY + waistOffset), new PointF(centerX - waistOffset, centerY), left);
        path.AddBezier(left, new PointF(centerX - waistOffset, centerY), new PointF(centerX, centerY - waistOffset), top);
        path.CloseFigure();

        return path;
    }

    private sealed class DarkMenuColorTable : ProfessionalColorTable
    {
        public static readonly Color SurfaceColor = Color.FromArgb(0x2B, 0x2B, 0x2B);
        public static readonly Color HoverColor = Color.FromArgb(0x3E, 0x3E, 0x3E);
        public static readonly Color BorderColor = Color.FromArgb(0x42, 0x42, 0x42);
        public static readonly Color SeparatorColor = Color.FromArgb(0x40, 0x40, 0x40);
        public static readonly Color TextColor = Color.FromArgb(0xF3, 0xF3, 0xF3);
        public static readonly Color CheckAccentColor = Color.FromArgb(0x4E, 0x7C, 0xF7);

        public override Color ToolStripDropDownBackground => SurfaceColor;
        public override Color MenuBorder => BorderColor;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => HoverColor;
        public override Color MenuItemSelectedGradientBegin => HoverColor;
        public override Color MenuItemSelectedGradientEnd => HoverColor;
        public override Color ImageMarginGradientBegin => SurfaceColor;
        public override Color ImageMarginGradientMiddle => SurfaceColor;
        public override Color ImageMarginGradientEnd => SurfaceColor;
        public override Color SeparatorDark => SeparatorColor;
        public override Color SeparatorLight => SeparatorColor;
        public override Color CheckBackground => Color.Transparent;
        public override Color CheckPressedBackground => Color.Transparent;
        public override Color CheckSelectedBackground => Color.Transparent;
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(DarkMenuColorTable.BorderColor, 1f);
            var rect = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            e.Graphics.DrawRectangle(pen, rect);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var bounds = new Rectangle(4, 1, Math.Max(0, e.Item.Width - 8), Math.Max(0, e.Item.Height - 2));
            if (e.Item.Selected && e.Item.Enabled)
            {
                using var hoverPath = CreateRoundedRect(bounds, 5);
                using var brush = new SolidBrush(DarkMenuColorTable.HoverColor);
                g.FillPath(brush, hoverPath);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? DarkMenuColorTable.TextColor : Color.FromArgb(0x90, 0x90, 0x90);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(DarkMenuColorTable.SeparatorColor, 1f);
            e.Graphics.DrawLine(pen, 10, y, Math.Max(10, e.Item.Width - 10), y);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var box = new Rectangle(e.ImageRectangle.X + 1, e.ImageRectangle.Y + 1, 14, 14);
            using var boxPath = CreateRoundedRect(box, 3);
            using var fillBrush = new SolidBrush(DarkMenuColorTable.CheckAccentColor);
            g.FillPath(fillBrush, boxPath);

            using var checkPen = new Pen(Color.White, 1.8f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            PointF[] checkPoints =
            [
                new(box.X + 3.2f, box.Y + 7.2f),
                new(box.X + 6.0f, box.Y + 10.0f),
                new(box.X + 10.8f, box.Y + 4.3f)
            ];
            g.DrawLines(checkPen, checkPoints);
        }

        private static GraphicsPath CreateRoundedRect(Rectangle rect, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return path;
            }

            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
