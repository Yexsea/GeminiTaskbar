using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Models;
using GeminiTaskbar.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace GeminiTaskbar;

public partial class MultilineInputWindow : Window
{
    private const double ShadowMarginDip = 8.0;

    private IntPtr _hwnd;
    private bool _isClosingAction;
    private bool _allowClose;
    private long _animGeneration;

    public event Action<string, bool, bool>? SubmitRequested;
    public event Action<string, bool>? CancelledWithDraft;

    public MultilineInputWindow()
    {
        InitializeComponent();
        Deactivated += OnWindowDeactivated;
        Closing += OnWindowClosing;
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            CancelAndHide(restoreFocus: false);
        }
    }

    public void ApplyTheme(BarThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);

        CardBorder.Background = palette.PopupSurface;
        CardBorder.BorderBrush = palette.PopupBorder;
        HeaderTitleText.Foreground = palette.TextForeground;
        HeaderHintText.Foreground = palette.PopupMutedText;
        EditorBorder.Background = palette.PopupCodeBackground;
        EditorBorder.BorderBrush = palette.PopupCodeBorder;
        EditorTextBox.Foreground = palette.TextForeground;
        EditorTextBox.CaretBrush = palette.CaretBrush;
        FooterHintText.Foreground = palette.PopupMutedText;

        Resources["ScrollThumbBrush"] = palette.IsDark
            ? CreateFrozenBrush(0x50, 0xFF, 0xFF, 0xFF)
            : CreateFrozenBrush(0x4A, 0x1A, 0x20, 0x2C);
        Resources["ScrollThumbHoverBrush"] = palette.IsDark
            ? CreateFrozenBrush(0x85, 0xFF, 0xFF, 0xFF)
            : CreateFrozenBrush(0x7A, 0x1A, 0x20, 0x2C);
        Resources["ScrollThumbDragBrush"] = palette.PopupAccentBrush;

        System.Windows.Media.Color accentColor = palette.PopupAccentBrush is SolidColorBrush scb
            ? scb.Color
            : (palette.IsDark
                ? System.Windows.Media.Color.FromRgb(0x7A, 0xA2, 0xF7)
                : System.Windows.Media.Color.FromRgb(0x1A, 0x73, 0xE8));

        double luminance = (0.299 * accentColor.R + 0.587 * accentColor.G + 0.114 * accentColor.B) / 255.0;
        bool useDarkText = luminance > 0.55;

        Resources["SendButtonBgBrush"] = CreateFrozenBrush(accentColor.A, accentColor.R, accentColor.G, accentColor.B);
        Resources["SendButtonHoverBrush"] = AdjustBrightness(accentColor, palette.IsDark ? 0.14 : -0.10);
        Resources["SendButtonPressedBrush"] = AdjustBrightness(accentColor, palette.IsDark ? -0.10 : -0.20);
        Resources["SendButtonFgBrush"] = useDarkText
            ? CreateFrozenBrush(0xFF, 0x14, 0x17, 0x20)
            : System.Windows.Media.Brushes.White;
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush AdjustBrightness(System.Windows.Media.Color color, double delta)
    {
        static byte Shift(byte channel, double d)
        {
            double v = d >= 0
                ? channel + (255 - channel) * d
                : channel * (1.0 + d);
            return (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        }

        return CreateFrozenBrush(color.A, Shift(color.R, delta), Shift(color.G, delta), Shift(color.B, delta));
    }

    public void ApplyProvider(AiProvider provider, bool isDark)
    {
        string displayName = AiProviderMetadata.DisplayName(provider);
        string logoUri = AiProviderMetadata.LogoPackUri(provider, isDark);

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(logoUri, UriKind.Absolute);
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            ProviderLogoImage.Source = bitmap;
        }
        catch
        {
            // Keep existing logo if resource fails to load.
        }

        HeaderTitleText.Text = $"{displayName} — Çok Satırlı Editör";
        FooterHintText.Text = $"Enter: Gönder • Shift+Enter: Yeni satır • Alt+Enter: {displayName}";
        FooterHintText.ToolTip = $"Enter: Gönder • Shift+Enter: Yeni satır • Alt+Enter: {displayName} • Ctrl+Enter: Mevcut sohbet";
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
        exStyle &= ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));
    }

    public void OpenWithDraft(
        string initialText,
        TaskbarSnapshot? snapshot,
        int gapPx,
        bool anchorAboveBar = true,
        PixelRect? liveBarRect = null)
    {
        Interlocked.Increment(ref _animGeneration);
        _isClosingAction = false;
        EditorTextBox.Text = initialText ?? string.Empty;

        PositionAboveTaskbar(snapshot, gapPx, anchorAboveBar, liveBarRect);

        if (Visibility != Visibility.Visible)
        {
            Show();
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW);
        }

        Activate();
        EditorTextBox.Focus();
        Keyboard.Focus(EditorTextBox);
        EditorTextBox.CaretIndex = EditorTextBox.Text.Length;

        PlayOpenAnimation();
    }

    private void PositionAboveTaskbar(
        TaskbarSnapshot? snapshot,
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
            int widthPx = (int)Math.Round(Width * dpiScale);
            int heightPx = (int)Math.Round(Height * dpiScale);

            // Offset vertically so the visible card edge sits gapPx above the taskbar pill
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
            return;
        }

        System.Windows.Rect workArea = SystemParameters.WorkArea;
        double fallbackLeft = workArea.Left + Math.Max(8, (workArea.Width - Width) / 2.0);
        double fallbackTop = workArea.Bottom - Height - safeGap + ShadowMarginDip;
        Left = Math.Max(workArea.Left, fallbackLeft);
        Top = Math.Max(workArea.Top, fallbackTop);
    }

    private void PlayOpenAnimation()
    {
        CardBorder.BeginAnimation(OpacityProperty, null);
        CardTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        CardBorder.Opacity = 1.0;
        CardTranslate.Y = 0.0;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(220);

        var fadeIn = new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease };
        var slideUp = new DoubleAnimation(18.0, 0.0, duration) { EasingFunction = ease };

        CardBorder.BeginAnimation(OpacityProperty, fadeIn);
        CardTranslate.BeginAnimation(TranslateTransform.YProperty, slideUp);
    }

    private void AnimateCloseThen(Action afterClose)
    {
        long closeGen = Interlocked.Increment(ref _animGeneration);

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var duration = TimeSpan.FromMilliseconds(170);

        var fadeOut = new DoubleAnimation(CardBorder.Opacity, 0.0, duration) { EasingFunction = ease };
        var slideDown = new DoubleAnimation(CardTranslate.Y, 16.0, duration) { EasingFunction = ease };

        fadeOut.Completed += (_, _) =>
        {
            if (closeGen != _animGeneration)
            {
                return;
            }

            CardBorder.BeginAnimation(OpacityProperty, null);
            CardTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            Hide();
            afterClose();
        };

        CardBorder.BeginAnimation(OpacityProperty, fadeOut);
        CardTranslate.BeginAnimation(TranslateTransform.YProperty, slideDown);
    }

    private void SubmitAndHide(bool useGeminiApp, bool startNewChat)
    {
        if (_isClosingAction) return;
        _isClosingAction = true;

        string text = EditorTextBox.Text;
        AnimateCloseThen(() => SubmitRequested?.Invoke(text, useGeminiApp, startNewChat));
    }

    private void CancelAndHide(bool restoreFocus)
    {
        if (_isClosingAction) return;
        _isClosingAction = true;

        string draft = EditorTextBox.Text;
        AnimateCloseThen(() => CancelledWithDraft?.Invoke(draft, restoreFocus));
    }

    private void EditorTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            e.Handled = true;
            CancelAndHide(restoreFocus: true);
            return;
        }

        if (key == Key.Enter)
        {
            ModifierKeys mods = Keyboard.Modifiers;
            bool shift = (mods & ModifierKeys.Shift) == ModifierKeys.Shift;
            bool alt = (mods & ModifierKeys.Alt) == ModifierKeys.Alt;
            bool ctrl = (mods & ModifierKeys.Control) == ModifierKeys.Control;

            if (shift && !alt && !ctrl)
            {
                // Allow normal newline insertion
                return;
            }

            e.Handled = true;

            if (alt)
            {
                SubmitAndHide(useGeminiApp: true, startNewChat: true);
            }
            else if (ctrl)
            {
                SubmitAndHide(useGeminiApp: false, startNewChat: false);
            }
            else
            {
                SubmitAndHide(useGeminiApp: false, startNewChat: true);
            }
        }
    }

    private void SendButton_Click(object sender, RoutedEventArgs e)
    {
        ModifierKeys mods = Keyboard.Modifiers;
        bool alt = (mods & ModifierKeys.Alt) == ModifierKeys.Alt;
        bool ctrl = (mods & ModifierKeys.Control) == ModifierKeys.Control;
        SubmitAndHide(useGeminiApp: alt, startNewChat: !ctrl || alt);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (!_isClosingAction && Visibility == Visibility.Visible)
        {
            CancelAndHide(restoreFocus: false);
        }
    }
}
