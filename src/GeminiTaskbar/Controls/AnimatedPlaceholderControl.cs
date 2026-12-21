using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace GeminiTaskbar.Controls;

/// <summary>
/// Displays rotating placeholder phrases with:
/// - Mini Bounce Drop (characters fall and bounce gently off the lower pill rim)
/// - Wave Reveal Type-In (sinusoidal wave rise + smooth pop + glowing caret)
/// - Graceful click-to-focus dismiss (smooth sweep/fade instead of abrupt hide)
/// - Event hook when a new phrase arrives so the logo can do a subtle breath pulse.
/// </summary>
public sealed class AnimatedPlaceholderControl : Grid
{
    private readonly StackPanel _charHost;
    private readonly Canvas _caretCanvas;
    private readonly Rectangle _typingCaret;
    private readonly List<TextBlock> _activeChars = [];

    private IReadOnlyList<string> _phrases = ["Gemini'ye sor..."];
    private int _currentIndex;
    private int _displayDurationMs = 150000;
    private int _charDropDelayMs = 45;
    private int _charTypeDelayMs = 65;
    private bool _isPaused;
    private bool _animationsSuspended;
    private bool _animationsThrottled;
    private CancellationTokenSource? _loopCts;

    public event Action? PhraseTransitionStarted;

    private static readonly Brush DefaultTextForeground = CreateFrozenBrush(0xB8, 0xB8, 0xB8);
    private static readonly Brush DefaultCaretBrush = CreateFrozenBrush(0x8A, 0xB4, 0xF8);

    public Brush TextForeground { get; set; } = DefaultTextForeground;
    public Brush CaretBrush { get; set; } = DefaultCaretBrush;

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
    public FontFamily TextFontFamily { get; set; } = new("Segoe UI Variable Display, Segoe UI Variable Text, Segoe UI");
    public double TextFontSize { get; set; } = 13.0;

    public AnimatedPlaceholderControl()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Stretch;
        HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        _charHost = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left
        };

        _caretCanvas = new Canvas
        {
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch
        };

        _typingCaret = new Rectangle
        {
            Width = 1.8,
            Height = 14,
            RadiusX = 1,
            RadiusY = 1,
            Fill = CaretBrush,
            Opacity = 0
        };
        _caretCanvas.Children.Add(_typingCaret);

        Children.Add(_charHost);
        Children.Add(_caretCanvas);

        Loaded += (_, _) =>
        {
            if (!_isPaused)
            {
                RestartCycle();
            }
        };

        Unloaded += (_, _) => StopCycle();
    }

    public void Configure(
        IReadOnlyList<string> phrases,
        int displayDurationMs,
        int charDropDelayMs,
        int charTypeDelayMs,
        bool forceRestart = false)
    {
        var nextPhrases = phrases.Count > 0 ? phrases : ["Gemini'ye sor..."];
        bool sameList = _phrases.Count == nextPhrases.Count && _phrases.SequenceEqual(nextPhrases);

        _phrases = nextPhrases;
        _displayDurationMs = Math.Clamp(displayDurationMs, 1000, 600000);
        _charDropDelayMs = Math.Clamp(charDropDelayMs, 10, 150);
        _charTypeDelayMs = Math.Clamp(charTypeDelayMs, 15, 180);

        if (forceRestart)
        {
            _currentIndex = 0;
        }
        else
        {
            _currentIndex %= _phrases.Count;
        }

        // Only interrupt the currently displayed phrase when explicitly requested (e.g. provider switched)
        // or if nothing has been rendered yet. Background app switches update the queue silently!
        if (IsLoaded && !_isPaused && (forceRestart || _activeChars.Count == 0))
        {
            RestartCycle();
        }
    }

    public void SetPerformanceMode(bool suspended, bool throttled)
    {
        if (_animationsSuspended == suspended && _animationsThrottled == throttled)
        {
            return;
        }

        _animationsSuspended = suspended;
        _animationsThrottled = throttled;

        if (suspended)
        {
            StopCycle();
            RenderStaticPhrase(_phrases[_currentIndex]);
        }
        else if (IsLoaded && !_isPaused)
        {
            RestartCycle();
        }
    }

    public void ApplyTheme(Brush textForeground, Brush caretBrush)
    {
        TextForeground = textForeground;
        CaretBrush = caretBrush;
        _typingCaret.Fill = caretBrush;

        foreach (var tb in _activeChars)
        {
            tb.Foreground = textForeground;
        }
    }

    /// <summary>
    /// Smoothly sweeps/dissolves placeholder characters when the user clicks into the bar,
    /// instead of snapping out abruptly. Pass instant=true when user has already typed text.
    /// </summary>
    public void SetPaused(bool paused, bool instant = false)
    {
        if (_isPaused == paused) return;
        _isPaused = paused;

        if (paused)
        {
            StopCycle();

            if (instant || _animationsSuspended || _activeChars.Count == 0)
            {
                Visibility = Visibility.Collapsed;
                Opacity = 1;
                return;
            }

            PlayGracefulFocusDismiss();
        }
        else
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Visibility = Visibility.Visible;
            if (IsLoaded)
            {
                if (_animationsSuspended)
                {
                    RenderStaticPhrase(_phrases[_currentIndex]);
                }
                else
                {
                    RestartCycle();
                }
            }
        }
    }

    private void PlayGracefulFocusDismiss()
    {
        // Rapid silky horizontal glide + gentle downward drift + fade out over 175ms
        const int dismissMs = 175;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        for (int i = 0; i < _activeChars.Count; i++)
        {
            var tb = _activeChars[i];
            if (tb.RenderTransform is TransformGroup group &&
                group.Children.Count >= 3 &&
                group.Children[2] is TranslateTransform translate)
            {
                var delay = TimeSpan.FromMilliseconds(Math.Min(i * 6, 75));
                translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 10, TimeSpan.FromMilliseconds(dismissMs))
                {
                    BeginTime = delay,
                    EasingFunction = ease
                });
                translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 5, TimeSpan.FromMilliseconds(dismissMs))
                {
                    BeginTime = delay,
                    EasingFunction = ease
                });
                tb.BeginAnimation(OpacityProperty, new DoubleAnimation(tb.Opacity, 0, TimeSpan.FromMilliseconds(dismissMs - 20))
                {
                    BeginTime = delay
                });
            }
        }

        var containerFade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(dismissMs + 45));
        containerFade.Completed += (_, _) =>
        {
            if (_isPaused)
            {
                Visibility = Visibility.Collapsed;
                Opacity = 1;
            }
        };
        BeginAnimation(OpacityProperty, containerFade);
    }

    private void StopCycle()
    {
        if (_loopCts is not null)
        {
            _loopCts.Cancel();
            _loopCts.Dispose();
            _loopCts = null;
        }

        _typingCaret.BeginAnimation(OpacityProperty, null);
        _typingCaret.Opacity = 0;
    }

    private void RestartCycle()
    {
        StopCycle();
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;

        if (_animationsSuspended)
        {
            RenderStaticPhrase(_phrases[_currentIndex]);
            return;
        }

        _loopCts = new CancellationTokenSource();
        _ = RunAnimationLoopAsync(_loopCts.Token);
    }

    private void RenderStaticPhrase(string phrase)
    {
        _charHost.Children.Clear();
        _activeChars.Clear();

        if (string.IsNullOrEmpty(phrase)) return;

        foreach (char ch in phrase)
        {
            var tb = CreateCharBlock(ch, initialAnimated: false);
            _activeChars.Add(tb);
            _charHost.Children.Add(tb);
        }
    }

    private async Task RunAnimationLoopAsync(CancellationToken ct)
    {
        try
        {
            await TypeInPhraseWithWaveAsync(_phrases[_currentIndex], animate: !_animationsThrottled, ct);

            while (!ct.IsCancellationRequested)
            {
                int holdMs = _animationsThrottled
                    ? Math.Min(600000, (int)(_displayDurationMs * 1.5))
                    : _displayDurationMs;

                await Task.Delay(holdMs, ct);

                if (_phrases.Count <= 1 || _animationsSuspended)
                {
                    continue;
                }

                await DropCurrentCharactersWithBounceAsync(ct);
                await Task.Delay(230, ct);

                _currentIndex = (_currentIndex + 1) % _phrases.Count;

                // Notify MainWindow so the 4-color Gemini logo performs its subtle breath pulse on new phrase
                PhraseTransitionStarted?.Invoke();

                await TypeInPhraseWithWaveAsync(_phrases[_currentIndex], animate: true, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on pause/unloaded
        }
    }

    private async Task DropCurrentCharactersWithBounceAsync(CancellationToken ct)
    {
        if (_activeChars.Count == 0) return;

        // Animation #5: Mini Bounce Drop — characters fall, bounce subtly at the pill's lower rim, then fade out
        const int totalMs = 410;

        for (int i = 0; i < _activeChars.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var tb = _activeChars[i];
            if (tb.RenderTransform is not TransformGroup group ||
                group.Children.Count < 3 ||
                group.Children[1] is not RotateTransform rotate ||
                group.Children[2] is not TranslateTransform translate)
            {
                continue;
            }

            double targetAngle = ((i % 2 == 0) ? 1 : -1) * (5.0 + (i * 3 % 8));

            var yFrames = new DoubleAnimationUsingKeyFrames();
            yFrames.KeyFrames.Add(new EasingDoubleKeyFrame(14.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(215)),
                new QuadraticEase { EasingMode = EasingMode.EaseIn }));
            yFrames.KeyFrames.Add(new EasingDoubleKeyFrame(10.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(295)),
                new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            yFrames.KeyFrames.Add(new EasingDoubleKeyFrame(26.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(totalMs)),
                new QuadraticEase { EasingMode = EasingMode.EaseIn }));

            var rotAnim = new DoubleAnimation(0, targetAngle, TimeSpan.FromMilliseconds(totalMs))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };

            var opFrames = new DoubleAnimationUsingKeyFrames();
            opFrames.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(210))));
            opFrames.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(totalMs - 20))));

            translate.BeginAnimation(TranslateTransform.YProperty, yFrames);
            rotate.BeginAnimation(RotateTransform.AngleProperty, rotAnim);
            tb.BeginAnimation(OpacityProperty, opFrames);

            if (i < _activeChars.Count - 1)
            {
                await Task.Delay(_charDropDelayMs, ct);
            }
        }

        await Task.Delay(totalMs + 20, ct);

        _charHost.Children.Clear();
        _activeChars.Clear();
    }

    private async Task TypeInPhraseWithWaveAsync(string phrase, bool animate, CancellationToken ct)
    {
        _charHost.Children.Clear();
        _activeChars.Clear();

        if (string.IsNullOrEmpty(phrase)) return;

        foreach (char ch in phrase)
        {
            var tb = CreateCharBlock(ch, initialAnimated: animate);
            _activeChars.Add(tb);
            _charHost.Children.Add(tb);
        }

        if (!animate) return;

        _charHost.UpdateLayout();

        double caretTop = Math.Max(0, (ActualHeight - _typingCaret.Height) / 2.0);
        Canvas.SetTop(_typingCaret, caretTop);
        Canvas.SetLeft(_typingCaret, 0);
        _typingCaret.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 0.9, TimeSpan.FromMilliseconds(100)));

        // Animation #9: Wave Reveal — smooth sinusoidal wave lift settling gracefully into place
        var popEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 };
        var settleDuration = TimeSpan.FromMilliseconds(250);
        var fadeDuration = TimeSpan.FromMilliseconds(175);

        double cumulativeX = 0;

        for (int i = 0; i < _activeChars.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var tb = _activeChars[i];
            if (tb.RenderTransform is TransformGroup group &&
                group.Children[0] is ScaleTransform scale &&
                group.Children[2] is TranslateTransform translate)
            {
                // Sinusoidal wave offset per character index
                double waveStartY = 7.0 + Math.Sin(i * 0.55) * 3.5;

                var yFrames = new DoubleAnimationUsingKeyFrames();
                yFrames.KeyFrames.Add(new DiscreteDoubleKeyFrame(waveStartY, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                yFrames.KeyFrames.Add(new EasingDoubleKeyFrame(-2.2, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(145)),
                    new SineEase { EasingMode = EasingMode.EaseOut }));
                yFrames.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(settleDuration),
                    new SineEase { EasingMode = EasingMode.EaseInOut }));

                scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.78, 1.0, settleDuration) { EasingFunction = popEase });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.78, 1.0, settleDuration) { EasingFunction = popEase });
                translate.BeginAnimation(TranslateTransform.YProperty, yFrames);
                tb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1.0, fadeDuration));
            }

            cumulativeX += tb.ActualWidth;
            Canvas.SetLeft(_typingCaret, cumulativeX + 1.5);

            await Task.Delay(_charTypeDelayMs, ct);
        }

        await Task.Delay(300, ct);
        _typingCaret.BeginAnimation(OpacityProperty, new DoubleAnimation(0.9, 0, TimeSpan.FromMilliseconds(280)));
    }

    private TextBlock CreateCharBlock(char ch, bool initialAnimated)
    {
        var scale = new ScaleTransform(initialAnimated ? 0.78 : 1.0, initialAnimated ? 0.78 : 1.0);
        var rotate = new RotateTransform(0);
        var translate = new TranslateTransform(0, initialAnimated ? 7.0 : 0);

        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(rotate);
        group.Children.Add(translate);

        return new TextBlock
        {
            Text = ch.ToString(),
            Foreground = TextForeground,
            FontFamily = TextFontFamily,
            FontSize = TextFontSize,
            Opacity = initialAnimated ? 0 : 1,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = group,
            VerticalAlignment = VerticalAlignment.Center
        };
    }
}
