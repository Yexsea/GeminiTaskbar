using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Services;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace GeminiTaskbar;

public partial class PreviewBubbleWindow : Window
{
    private const double ShadowMarginDip = 8.0;
    private const string CalculatorIconData = "M 4,2 L 12,2 C 13.1,2 14,2.9 14,4 L 14,12 C 14,13.1 13.1,14 12,14 L 4,14 C 2.9,14 2,13.1 2,12 L 2,4 C 2,2.9 2.9,2 4,2 Z M 4,4 L 4,6 L 12,6 L 12,4 Z M 4,8 L 6,8 L 6,10 L 4,10 Z M 7,8 L 9,8 L 9,10 L 7,10 Z M 10,8 L 12,8 L 12,12 L 10,12 Z M 4,11 L 6,11 L 6,12 L 4,12 Z M 7,11 L 9,11 L 9,12 L 7,12 Z";
    private const string UnitSwapIconData = "M 6.99,11 L 3,15 L 6.99,19 L 6.99,16 L 14,16 L 14,14 L 6.99,14 Z M 21,9 L 17.01,5 L 17.01,8 L 10,8 L 10,10 L 17.01,10 L 17.01,13 Z";

    private static readonly SolidColorBrush HoverOverlayBrush = CreateFrozenBrush(0x14, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush DefaultHintBrush = CreateFrozenBrush(0xA6, 0xB4, 0xC0, 0xD6);
    private static readonly SolidColorBrush CopiedHintDarkBrush = CreateFrozenBrush(0xFF, 0x7E, 0xE7, 0x87);
    private static readonly SolidColorBrush CopiedHintLightBrush = CreateFrozenBrush(0xFF, 0x13, 0x73, 0x33);

    private readonly DispatcherTimer _copiedResetTimer;
    private IntPtr _hwnd;
    private QuickPreviewResult? _currentResult;
    private long _animGeneration;
    private bool _isHiding;
    private bool _allowClose;
    private bool _isDark = true;
    private System.Windows.Media.Brush _defaultHintBrush = DefaultHintBrush;
    private System.Windows.Media.Brush _hoverOverlayBrush = HoverOverlayBrush;

    public event Action<string>? ActionPromptSelected;
    public event Action<string, bool>? UrlActionRequested;

    public PreviewBubbleWindow()
    {
        InitializeComponent();

        _copiedResetTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1100)
        };
        _copiedResetTimer.Tick += OnCopiedResetTick;
        Closing += OnWindowClosing;
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            HidePreview();
        }
    }

    public void ApplyTheme(BarThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);

        _isDark = palette.IsDark;
        CardBorder.Background = palette.PopupSurface;
        CardBorder.BorderBrush = palette.PopupBorder;
        PrimaryResultText.Foreground = palette.TextForeground;
        UrlDomainText.Foreground = palette.TextForeground;

        _defaultHintBrush = palette.PopupSecondaryText;
        _hoverOverlayBrush = palette.IsDark
            ? HoverOverlayBrush
            : CreateFrozenBrush(0x12, 0x10, 0x18, 0x28);

        SecondaryHintText.Foreground = _defaultHintBrush;
        ValueIconPath.Fill = palette.PopupAccentBrush;
        UrlIconPath.Fill = palette.PopupAccentBrush;

        SummarizeButton.Background = palette.PopupButtonBackground;
        SummarizeButton.BorderBrush = palette.PopupAccentBrush;
        SummarizeButton.Foreground = palette.TextForeground;

        TranslateButton.Background = palette.PopupButtonBackground;
        TranslateButton.BorderBrush = palette.PopupBorder;
        TranslateButton.Foreground = palette.PopupMutedText;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        exStyle &= ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));
    }

    public void ShowPreview(
        QuickPreviewResult result,
        TaskbarSnapshot? snapshot,
        int gapPx,
        bool anchorAboveBar = true,
        PixelRect? liveBarRect = null)
    {
        if (result is null || result.Kind == QuickPreviewKind.None)
        {
            HidePreview();
            return;
        }

        bool wasHidden = Visibility != Visibility.Visible || _isHiding;
        _isHiding = false;
        Interlocked.Increment(ref _animGeneration);
        _copiedResetTimer.Stop();
        _currentResult = result;

        if (result.Kind == QuickPreviewKind.Url)
        {
            ValuePanel.Visibility = Visibility.Collapsed;
            UrlPanel.Visibility = Visibility.Visible;

            UrlDomainText.Text = string.IsNullOrWhiteSpace(result.SecondaryHint)
                ? result.CopyText
                : result.SecondaryHint;

            SummarizeButton.Content = "Bu sayfayı özetle";
            SummarizeButton.Visibility = string.IsNullOrWhiteSpace(result.SuggestedPrompt)
                ? Visibility.Collapsed
                : Visibility.Visible;

            TranslateButton.Content = string.IsNullOrWhiteSpace(result.SecondaryActionLabel)
                ? "Türkçeye çevir"
                : result.SecondaryActionLabel;
            TranslateButton.Visibility = string.IsNullOrWhiteSpace(result.SecondarySuggestedPrompt)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
        else
        {
            UrlPanel.Visibility = Visibility.Collapsed;
            ValuePanel.Visibility = Visibility.Visible;

            ValueIconPath.Data = Geometry.Parse(
                result.Kind == QuickPreviewKind.UnitConversion ? UnitSwapIconData : CalculatorIconData);
            PrimaryResultText.Text = result.PrimaryText;
            SecondaryHintText.Text = string.IsNullOrWhiteSpace(result.SecondaryHint)
                ? "Kopyalamak için tıkla"
                : result.SecondaryHint;
            SecondaryHintText.Foreground = _defaultHintBrush;
        }

        if (wasHidden)
        {
            CardBorder.BeginAnimation(OpacityProperty, null);
            CardTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            CardBorder.Opacity = 0.0;
            CardTranslate.Y = 14.0;
            if (Visibility != Visibility.Visible)
            {
                Show();
            }
        }

        UpdateLayout();

        double contentWidth = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double contentHeight = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

        PositionAboveTaskbar(snapshot, contentWidth, contentHeight, gapPx, anchorAboveBar, liveBarRect);

        if (wasHidden)
        {
            PlayShowAnimation();
        }
        else
        {
            CardBorder.BeginAnimation(OpacityProperty, null);
            CardTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            CardBorder.Opacity = 1.0;
            CardTranslate.Y = 0.0;
        }
    }

    public void HidePreview()
    {
        _copiedResetTimer.Stop();
        _currentResult = null;

        if (Visibility != Visibility.Visible || _isHiding)
        {
            return;
        }

        _isHiding = true;
        long hideGen = Interlocked.Increment(ref _animGeneration);

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var duration = TimeSpan.FromMilliseconds(165);

        var fadeOut = new DoubleAnimation(CardBorder.Opacity, 0.0, duration) { EasingFunction = ease };
        var slideDown = new DoubleAnimation(CardTranslate.Y, 12.0, duration) { EasingFunction = ease };

        fadeOut.Completed += (_, _) =>
        {
            if (!_isHiding || hideGen != _animGeneration) return;
            _isHiding = false;
            CardBorder.BeginAnimation(OpacityProperty, null);
            CardTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            CardBorder.Opacity = 0.0;
            CardTranslate.Y = 14.0;
            Hide();
        };

        CardBorder.BeginAnimation(OpacityProperty, fadeOut);
        CardTranslate.BeginAnimation(TranslateTransform.YProperty, slideDown);
    }

    private void PositionAboveTaskbar(
        TaskbarSnapshot? snapshot,
        double widthDip,
        double heightDip,
        int gapPx,
        bool anchorAboveBar,
        PixelRect? liveBarRect)
    {
        int safeGap = Math.Max(0, gapPx);
        PixelRect anchorRect = liveBarRect ?? snapshot?.BarRect ?? default;

        if (snapshot is not null && !anchorRect.IsEmpty)
        {
            double dpiScale = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
            int shadowMarginPx = (int)Math.Round(ShadowMarginDip * dpiScale);
            int widthPx = Math.Max(1, (int)Math.Round(widthDip * dpiScale));
            int heightPx = Math.Max(1, (int)Math.Round(heightDip * dpiScale));

            int adjustedGapPx = safeGap - shadowMarginPx;
            PixelRect targetRect = OverlayLayoutCalculator.ComputeOverlayPosition(
                anchorRect,
                snapshot.TaskbarRect,
                snapshot.WorkArea,
                widthPx,
                heightPx,
                adjustedGapPx,
                anchorAboveBar);

            var (leftDip, topDip, _, _) = OverlayLayoutCalculator.PixelsToDips(targetRect, dpiScale);
            Left = leftDip;
            Top = topDip;

            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    _hwnd,
                    NativeMethods.HWND_TOPMOST,
                    targetRect.Left,
                    targetRect.Top,
                    0,
                    0,
                    NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }

            return;
        }

        System.Windows.Rect workArea = SystemParameters.WorkArea;
        double fallbackLeft = workArea.Left + Math.Max(8, (workArea.Width - widthDip) / 2.0);
        double fallbackTop = workArea.Bottom - heightDip - safeGap + ShadowMarginDip;
        Left = Math.Max(workArea.Left, fallbackLeft);
        Top = Math.Max(workArea.Top, fallbackTop);

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }
    }

    private void PlayShowAnimation()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(210);

        var fadeIn = new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease };
        var slideUp = new DoubleAnimation(14.0, 0.0, duration) { EasingFunction = ease };

        CardBorder.BeginAnimation(OpacityProperty, fadeIn);
        CardTranslate.BeginAnimation(TranslateTransform.YProperty, slideUp);
    }

    private void ValuePanel_MouseEnter(object sender, MouseEventArgs e)
    {
        ValuePanel.Background = _hoverOverlayBrush;
    }

    private void ValuePanel_MouseLeave(object sender, MouseEventArgs e)
    {
        ValuePanel.Background = Brushes.Transparent;
    }

    private void ValuePanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_currentResult is null || string.IsNullOrEmpty(_currentResult.CopyText))
        {
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(_currentResult.CopyText);
            SecondaryHintText.Text = "Kopyalandı ✓";
            SecondaryHintText.Foreground = _isDark ? CopiedHintDarkBrush : CopiedHintLightBrush;
            _copiedResetTimer.Stop();
            _copiedResetTimer.Start();
        }
        catch
        {
            // Ignore transient clipboard lock errors
        }
    }

    private void OnCopiedResetTick(object? sender, EventArgs e)
    {
        _copiedResetTimer.Stop();
        if (_currentResult is null || _currentResult.Kind == QuickPreviewKind.Url)
        {
            return;
        }

        SecondaryHintText.Text = string.IsNullOrWhiteSpace(_currentResult.SecondaryHint)
            ? "Kopyalamak için tıkla"
            : _currentResult.SecondaryHint;
        SecondaryHintText.Foreground = _defaultHintBrush;
    }

    private void SummarizeButton_Click(object sender, RoutedEventArgs e)
    {
        string? url = _currentResult?.CopyText;
        string? prompt = _currentResult?.SuggestedPrompt;
        if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(prompt))
        {
            return;
        }

        HidePreview();
        if (UrlActionRequested is not null && !string.IsNullOrWhiteSpace(url))
        {
            UrlActionRequested.Invoke(url, false);
        }
        else if (!string.IsNullOrWhiteSpace(prompt))
        {
            ActionPromptSelected?.Invoke(prompt);
        }
    }

    private void TranslateButton_Click(object sender, RoutedEventArgs e)
    {
        string? url = _currentResult?.CopyText;
        string? prompt = _currentResult?.SecondarySuggestedPrompt;
        if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(prompt))
        {
            return;
        }

        HidePreview();
        if (UrlActionRequested is not null && !string.IsNullOrWhiteSpace(url))
        {
            UrlActionRequested.Invoke(url, true);
        }
        else if (!string.IsNullOrWhiteSpace(prompt))
        {
            ActionPromptSelected?.Invoke(prompt);
        }
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
