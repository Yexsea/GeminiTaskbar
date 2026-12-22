using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GeminiTaskbar.Services;

/// <summary>
/// Encapsulates the taskbar pill's visual micro-animations: aurora border, typing pulse,
/// magnetic logo hover/swap/breath, success shimmer, and mic-to-send morph transitions.
/// </summary>
internal sealed class BarVisualEffectsController
{
    private readonly Border _auroraBorderOverlay;
    private readonly RotateTransform _auroraBrushRotate;
    private readonly Border _successShimmerLayer;
    private readonly TranslateTransform _shimmerTranslate;
    private readonly ScaleTransform _iconScaleTransform;
    private readonly RotateTransform _iconRotateTransform;
    private readonly TranslateTransform _iconTranslateTransform;
    private readonly FrameworkElement _iconHost;
    private readonly Border _micButton;
    private readonly ScaleTransform _micScale;
    private readonly RotateTransform _micRotate;
    private readonly TranslateTransform _micTranslate;
    private readonly Border _sendButton;
    private readonly ScaleTransform _sendScale;
    private readonly RotateTransform _sendRotate;
    private readonly TranslateTransform _sendTranslate;

    private bool _auroraRunning;
    private bool _auroraSendingSpeed;
    private bool? _lastMicVisibleState;
    private bool? _lastSendVisibleState;

    public BarVisualEffectsController(
        Border auroraBorderOverlay,
        RotateTransform auroraBrushRotate,
        Border successShimmerLayer,
        TranslateTransform shimmerTranslate,
        ScaleTransform iconScaleTransform,
        RotateTransform iconRotateTransform,
        TranslateTransform iconTranslateTransform,
        FrameworkElement iconHost,
        Border micButton,
        ScaleTransform micScale,
        RotateTransform micRotate,
        TranslateTransform micTranslate,
        Border sendButton,
        ScaleTransform sendScale,
        RotateTransform sendRotate,
        TranslateTransform sendTranslate)
    {
        _auroraBorderOverlay = auroraBorderOverlay;
        _auroraBrushRotate = auroraBrushRotate;
        _successShimmerLayer = successShimmerLayer;
        _shimmerTranslate = shimmerTranslate;
        _iconScaleTransform = iconScaleTransform;
        _iconRotateTransform = iconRotateTransform;
        _iconTranslateTransform = iconTranslateTransform;
        _iconHost = iconHost;
        _micButton = micButton;
        _micScale = micScale;
        _micRotate = micRotate;
        _micTranslate = micTranslate;
        _sendButton = sendButton;
        _sendScale = sendScale;
        _sendRotate = sendRotate;
        _sendTranslate = sendTranslate;
    }

    public void UpdateAuroraState(bool enabled, bool animationsSuspended, bool animationsThrottled, bool isFocused, bool isSending)
    {
        bool showAurora = enabled && !animationsSuspended && (isFocused || isSending);

        if (showAurora)
        {
            double targetOpacity = isSending ? 0.95 : (animationsThrottled ? 0.55 : 0.82);
            _auroraBorderOverlay.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(220)));

            if (animationsThrottled)
            {
                if (_auroraRunning)
                {
                    _auroraRunning = false;
                    _auroraBrushRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                }
            }
            else if (!_auroraRunning || _auroraSendingSpeed != isSending)
            {
                _auroraRunning = true;
                _auroraSendingSpeed = isSending;
                double currentAngle = _auroraBrushRotate.Angle % 360.0;
                var spin = new DoubleAnimation(currentAngle, currentAngle + 360.0, TimeSpan.FromSeconds(isSending ? 1.8 : 4.6))
                {
                    RepeatBehavior = RepeatBehavior.Forever
                };
                _auroraBrushRotate.BeginAnimation(RotateTransform.AngleProperty, spin);
            }
        }
        else
        {
            _auroraBorderOverlay.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)));
            if (_auroraRunning)
            {
                _auroraRunning = false;
                _auroraSendingSpeed = false;
                _auroraBrushRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            }
        }
    }

    public void PlayTypingPulse(bool enabled, bool animationsSuspended, bool animationsThrottled, bool isFocused)
    {
        if (animationsSuspended || animationsThrottled || !enabled || !isFocused) return;

        var pulse = new DoubleAnimationUsingKeyFrames();
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(65)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.78, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240)),
            new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
        _auroraBorderOverlay.BeginAnimation(UIElement.OpacityProperty, pulse);
    }

    public void PlayLogoSwapAnimation()
    {
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };
        var scaleAnim = new DoubleAnimationUsingKeyFrames();
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.55, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80)),
            new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(210)), ease));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));

        var spinAnim = new DoubleAnimation(-35, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease };

        _iconScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        _iconScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        _iconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, spinAnim);
    }

    public void PlayLogoBreath(bool animationsSuspended, bool isSending)
    {
        if (animationsSuspended || isSending) return;

        var breath = new DoubleAnimationUsingKeyFrames();
        breath.KeyFrames.Add(new EasingDoubleKeyFrame(1.16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)),
            new SineEase { EasingMode = EasingMode.EaseOut }));
        breath.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(620)),
            new SineEase { EasingMode = EasingMode.EaseInOut }));

        var gentleTilt = new DoubleAnimationUsingKeyFrames();
        gentleTilt.KeyFrames.Add(new EasingDoubleKeyFrame(22, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(280)),
            new SineEase { EasingMode = EasingMode.EaseOut }));
        gentleTilt.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650)),
            new SineEase { EasingMode = EasingMode.EaseInOut }));

        _iconScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, breath);
        _iconScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, breath);
        _iconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, gentleTilt);
    }

    public void PlaySuccessShimmer(double actualWidth, bool animationsSuspended)
    {
        if (animationsSuspended) return;

        double endX = Math.Max(actualWidth, 240) + 40;
        var sweep = new DoubleAnimation(-120, endX, TimeSpan.FromMilliseconds(540))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(540))));

        _shimmerTranslate.BeginAnimation(TranslateTransform.XProperty, sweep);
        _successShimmerLayer.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public void StartSendingIconSpin()
    {
        var spin = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
        };
        _iconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, spin);
    }

    public void StopSendingIconSpin()
    {
        _iconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
        _iconRotateTransform.Angle = 0;
    }

    public void UpdateMagneticLogo(Point cursorRelativeToIconHost, bool enabled, bool animationsSuspended, bool isSending)
    {
        if (!enabled || animationsSuspended || isSending) return;

        double dx = cursorRelativeToIconHost.X - (_iconHost.ActualWidth / 2.0);
        double dy = cursorRelativeToIconHost.Y - (_iconHost.ActualHeight / 2.0);
        double dist = Math.Sqrt((dx * dx) + (dy * dy));

        const double maxRadius = 110.0;
        if (dist < maxRadius)
        {
            double strength = 1.0 - (dist / maxRadius);
            double pullX = Math.Clamp(dx * 0.045 * strength, -2.4, 2.4);
            double pullY = Math.Clamp(dy * 0.09 * strength, -2.0, 2.0);

            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(120);
            _iconTranslateTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(pullX, dur) { EasingFunction = ease });
            _iconTranslateTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(pullY, dur) { EasingFunction = ease });
        }
    }

    public void ResetMagneticLogo()
    {
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        var dur = TimeSpan.FromMilliseconds(240);
        _iconTranslateTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
        _iconTranslateTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
    }

    public void OnIconHoverEnter(bool enabled, bool animationsSuspended, bool isSending)
    {
        if (!enabled || animationsSuspended || isSending) return;

        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };
        var dur = TimeSpan.FromMilliseconds(220);
        _iconScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.16, dur) { EasingFunction = ease });
        _iconScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.16, dur) { EasingFunction = ease });
        _iconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(45, dur) { EasingFunction = ease });
    }

    public void OnIconHoverLeave(bool isSending)
    {
        if (isSending) return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(220);
        _iconScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
        _iconScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
        _iconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
    }

    public void AnimateActionButtonMorph(bool showMic, bool showSend, bool animationsSuspended)
    {
        bool immediate = animationsSuspended || _lastMicVisibleState is null;

        if (_lastMicVisibleState != showMic)
        {
            _lastMicVisibleState = showMic;
            _micButton.IsHitTestVisible = showMic;

            if (immediate)
            {
                _micButton.BeginAnimation(UIElement.OpacityProperty, null);
                _micScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _micScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _micRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                _micTranslate.BeginAnimation(TranslateTransform.YProperty, null);

                _micButton.Opacity = showMic ? 1.0 : 0.0;
                _micScale.ScaleX = showMic ? 1.0 : 0.35;
                _micScale.ScaleY = showMic ? 1.0 : 0.35;
                _micRotate.Angle = showMic ? 0.0 : -28.0;
                _micTranslate.Y = showMic ? 0.0 : 5.0;
            }
            else if (showMic)
            {
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.42 };
                var dur = TimeSpan.FromMilliseconds(220);
                _micButton.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_micButton.Opacity, 1.0, TimeSpan.FromMilliseconds(170)));
                _micScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.4, 1.0, dur) { EasingFunction = ease });
                _micScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.4, 1.0, dur) { EasingFunction = ease });
                _micRotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(25.0, 0.0, dur) { EasingFunction = ease });
                _micTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(5.0, 0.0, dur) { EasingFunction = ease });
            }
            else
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
                var dur = TimeSpan.FromMilliseconds(170);
                _micButton.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_micButton.Opacity, 0.0, dur) { EasingFunction = ease });
                _micScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(_micScale.ScaleX, 0.35, dur) { EasingFunction = ease });
                _micScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(_micScale.ScaleY, 0.35, dur) { EasingFunction = ease });
                _micRotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(_micRotate.Angle, -30.0, dur) { EasingFunction = ease });
                _micTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_micTranslate.Y, 5.0, dur) { EasingFunction = ease });
            }
        }

        if (_lastSendVisibleState != showSend)
        {
            _lastSendVisibleState = showSend;
            _sendButton.IsHitTestVisible = showSend;

            if (immediate)
            {
                _sendButton.BeginAnimation(UIElement.OpacityProperty, null);
                _sendScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _sendScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _sendRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                _sendTranslate.BeginAnimation(TranslateTransform.XProperty, null);

                _sendButton.Opacity = showSend ? 1.0 : 0.0;
                _sendScale.ScaleX = showSend ? 1.0 : 0.4;
                _sendScale.ScaleY = showSend ? 1.0 : 0.4;
                _sendRotate.Angle = showSend ? 0.0 : -20.0;
                _sendTranslate.X = showSend ? 0.0 : -6.0;
            }
            else if (showSend)
            {
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };
                var dur = TimeSpan.FromMilliseconds(210);
                _sendButton.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_sendButton.Opacity, 1.0, TimeSpan.FromMilliseconds(160)));
                _sendScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.4, 1.0, dur) { EasingFunction = ease });
                _sendScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.4, 1.0, dur) { EasingFunction = ease });
                _sendRotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-20.0, 0.0, dur) { EasingFunction = ease });
                _sendTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-6.0, 0.0, dur) { EasingFunction = ease });
            }
            else
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
                var dur = TimeSpan.FromMilliseconds(160);
                _sendButton.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_sendButton.Opacity, 0.0, dur) { EasingFunction = ease });
                _sendScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(_sendScale.ScaleX, 0.4, dur) { EasingFunction = ease });
                _sendScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(_sendScale.ScaleY, 0.4, dur) { EasingFunction = ease });
                _sendTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_sendTranslate.X, 8.0, dur) { EasingFunction = ease });
            }
        }
    }
}
