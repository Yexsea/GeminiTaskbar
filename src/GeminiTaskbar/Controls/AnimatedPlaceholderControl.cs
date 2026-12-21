using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace GeminiTaskbar.Controls;

/// <summary>
/// Displays rotating placeholder phrases where characters drop with gravity one-by-one
/// and the next phrase types in smoothly with a subtle spring pop and glowing caret.
/// </summary>
public sealed class AnimatedPlaceholderControl : Grid
{
    private readonly StackPanel _charHost;
    private readonly Canvas _caretCanvas;
    private readonly Rectangle _typingCaret;
    private readonly List<TextBlock> _activeChars = [];

    private IReadOnlyList<string> _phrases = ["Gemini'ye sor..."];
    private int _currentIndex;
    private int _displayDurationMs = 3800;
    private int _charDropDelayMs = 28;
    private int _charTypeDelayMs = 42;
    private bool _isPaused;
    private CancellationTokenSource? _loopCts;

    public Brush TextForeground { get; set; } = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8));
    public Brush CaretBrush { get; set; } = new SolidColorBrush(Color.FromRgb(0x8A, 0xB4, 0xF8));
    public FontFamily TextFontFamily { get; set; } = new("Segoe UI Variable Text, Segoe UI");
    public double TextFontSize { get; set; } = 13.0;

    public AnimatedPlaceholderControl()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Stretch;
        HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;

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
        int charTypeDelayMs)
    {
        _phrases = phrases.Count > 0 ? phrases : ["Gemini'ye sor..."];
        _displayDurationMs = Math.Clamp(displayDurationMs, 1000, 30000);
        _charDropDelayMs = Math.Clamp(charDropDelayMs, 10, 120);
        _charTypeDelayMs = Math.Clamp(charTypeDelayMs, 15, 150);
        _currentIndex %= _phrases.Count;

        if (IsLoaded && !_isPaused)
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

    public void SetPaused(bool paused)
    {
        if (_isPaused == paused) return;
        _isPaused = paused;

        if (paused)
        {
            StopCycle();
            Visibility = Visibility.Collapsed;
        }
        else
        {
            Visibility = Visibility.Visible;
            if (IsLoaded)
            {
                RestartCycle();
            }
        }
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
        _loopCts = new CancellationTokenSource();
        _ = RunAnimationLoopAsync(_loopCts.Token);
    }

    private async Task RunAnimationLoopAsync(CancellationToken ct)
    {
        try
        {
            // Render initial phrase with smooth entrance
            await TypeInPhraseAsync(_phrases[_currentIndex], animate: true, ct);

            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(_displayDurationMs, ct);

                if (_phrases.Count <= 1)
                {
                    continue;
                }

                await DropCurrentCharactersAsync(ct);
                await Task.Delay(135, ct);

                _currentIndex = (_currentIndex + 1) % _phrases.Count;
                await TypeInPhraseAsync(_phrases[_currentIndex], animate: true, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on pause/unloaded
        }
    }

    private async Task DropCurrentCharactersAsync(CancellationToken ct)
    {
        if (_activeChars.Count == 0) return;

        const int dropDurationMs = 285;
        var dropEase = new CubicEase { EasingMode = EasingMode.EaseIn };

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

            // Deterministic gentle tilt per character so letters tumble naturally
            double targetAngle = ((i % 2 == 0) ? 1 : -1) * (4.5 + (i * 3 % 7));

            var yAnim = new DoubleAnimation(0, 26, TimeSpan.FromMilliseconds(dropDurationMs))
            {
                EasingFunction = dropEase
            };
            var rotAnim = new DoubleAnimation(0, targetAngle, TimeSpan.FromMilliseconds(dropDurationMs))
            {
                EasingFunction = dropEase
            };
            var opAnim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(dropDurationMs - 30));

            translate.BeginAnimation(TranslateTransform.YProperty, yAnim);
            rotate.BeginAnimation(RotateTransform.AngleProperty, rotAnim);
            tb.BeginAnimation(OpacityProperty, opAnim);

            if (i < _activeChars.Count - 1)
            {
                await Task.Delay(_charDropDelayMs, ct);
            }
        }

        await Task.Delay(dropDurationMs + 20, ct);

        _charHost.Children.Clear();
        _activeChars.Clear();
    }

    private async Task TypeInPhraseAsync(string phrase, bool animate, CancellationToken ct)
    {
        _charHost.Children.Clear();
        _activeChars.Clear();

        if (string.IsNullOrEmpty(phrase)) return;

        foreach (char ch in phrase)
        {
            var scale = new ScaleTransform(animate ? 0.75 : 1.0, animate ? 0.75 : 1.0);
            var rotate = new RotateTransform(0);
            var translate = new TranslateTransform(0, animate ? -6.5 : 0);

            var group = new TransformGroup();
            group.Children.Add(scale);
            group.Children.Add(rotate);
            group.Children.Add(translate);

            var tb = new TextBlock
            {
                Text = ch.ToString(),
                Foreground = TextForeground,
                FontFamily = TextFontFamily,
                FontSize = TextFontSize,
                Opacity = animate ? 0 : 1,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = group,
                VerticalAlignment = VerticalAlignment.Center
            };

            _activeChars.Add(tb);
            _charHost.Children.Add(tb);
        }

        if (!animate) return;

        _charHost.UpdateLayout();

        // Position caret at start and fade in
        double caretTop = Math.Max(0, (ActualHeight - _typingCaret.Height) / 2.0);
        Canvas.SetTop(_typingCaret, caretTop);
        Canvas.SetLeft(_typingCaret, 0);
        _typingCaret.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 0.9, TimeSpan.FromMilliseconds(90)));

        var popEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.32 };
        var duration = TimeSpan.FromMilliseconds(185);
        var fadeDuration = TimeSpan.FromMilliseconds(135);

        double cumulativeX = 0;

        for (int i = 0; i < _activeChars.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var tb = _activeChars[i];
            if (tb.RenderTransform is TransformGroup group &&
                group.Children[0] is ScaleTransform scale &&
                group.Children[2] is TranslateTransform translate)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.75, 1.0, duration) { EasingFunction = popEase });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.75, 1.0, duration) { EasingFunction = popEase });
                translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6.5, 0, duration) { EasingFunction = popEase });
                tb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1.0, fadeDuration));
            }

            cumulativeX += tb.ActualWidth;
            Canvas.SetLeft(_typingCaret, cumulativeX + 1.5);

            await Task.Delay(_charTypeDelayMs, ct);
        }

        // Brief soft caret hold then fade out cleanly
        await Task.Delay(260, ct);
        _typingCaret.BeginAnimation(OpacityProperty, new DoubleAnimation(0.9, 0, TimeSpan.FromMilliseconds(260)));
    }
}
