using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace GeminiTaskbar;

public partial class MultilineInputWindow : Window
{
    private const double ShadowMarginDip = 8.0;

    private IntPtr _hwnd;
    private bool _isClosingAction;

    public event Action<string, bool, bool>? SubmitRequested;
    public event Action<string>? CancelledWithDraft;

    public MultilineInputWindow()
    {
        InitializeComponent();
        Deactivated += OnWindowDeactivated;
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

    public void OpenWithDraft(string initialText, TaskbarSnapshot? snapshot, int gapPx)
    {
        _isClosingAction = false;
        EditorTextBox.Text = initialText ?? string.Empty;

        PositionAboveTaskbar(snapshot, gapPx);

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

    private void PositionAboveTaskbar(TaskbarSnapshot? snapshot, int gapPx)
    {
        int safeGap = Math.Max(0, gapPx);

        if (snapshot is not null && !snapshot.BarRect.IsEmpty)
        {
            double dpiScale = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
            int shadowMarginPx = (int)Math.Round(ShadowMarginDip * dpiScale);
            int widthPx = (int)Math.Round(Width * dpiScale);
            int heightPx = (int)Math.Round(Height * dpiScale);

            // Offset vertically so the visible card edge sits gapPx above the taskbar pill
            int adjustedGapPx = safeGap - shadowMarginPx;
            PixelRect targetRect = OverlayLayoutCalculator.ComputeOverlayPosition(
                snapshot.BarRect,
                snapshot.TaskbarRect,
                snapshot.WorkArea,
                widthPx,
                heightPx,
                adjustedGapPx);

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

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(220);

        var fadeIn = new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease };
        var slideUp = new DoubleAnimation(18.0, 0.0, duration) { EasingFunction = ease };

        CardBorder.BeginAnimation(OpacityProperty, fadeIn);
        CardTranslate.BeginAnimation(TranslateTransform.YProperty, slideUp);
    }

    private void AnimateCloseThen(Action afterClose)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var duration = TimeSpan.FromMilliseconds(170);

        var fadeOut = new DoubleAnimation(CardBorder.Opacity, 0.0, duration) { EasingFunction = ease };
        var slideDown = new DoubleAnimation(CardTranslate.Y, 16.0, duration) { EasingFunction = ease };

        fadeOut.Completed += (_, _) =>
        {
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

    private void CancelAndHide()
    {
        if (_isClosingAction) return;
        _isClosingAction = true;

        string draft = EditorTextBox.Text;
        AnimateCloseThen(() => CancelledWithDraft?.Invoke(draft));
    }

    private void EditorTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            e.Handled = true;
            CancelAndHide();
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
            CancelAndHide();
        }
    }
}
