using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using TextBox = System.Windows.Controls.TextBox;

namespace GeminiTaskbar.Controls;

/// <summary>
/// High-performance O(1) animated character FX engine layered over a native WPF TextBox:
/// - Fast Backspace hold (no O(N) LayoutUpdated stalls; throttles repeat FX smoothly)
/// - Pop-in typing animation with subtle accent halo
/// - Mini Bounce Drop on delete / Ctrl+Backspace
/// - Launch Warp (upward flight into the popup) on Enter submit
/// - 4-color Gemini Sparkle Dissolve particle burst on Escape
/// - Smooth Sliding Caret (VS Code style exponential slide)
/// - Typing cadence event for rhythmic border glow pulse.
/// </summary>
public sealed class AnimatedInputOverlay
{
    private const int MaxAnimatedBatch = 22;
    private const long RepeatFxThrottleMs = 52;

    private static readonly Geometry SparkleStarGeometry = CreateFrozenSparkleGeometry();

    private static readonly SolidColorBrush[] GeminiSparkleBrushes =
    [
        CreateFrozen(0xEA, 0x43, 0x35), // Google Red
        CreateFrozen(0xFB, 0xBC, 0x05), // Google Yellow
        CreateFrozen(0x34, 0xA8, 0x53), // Google Green
        CreateFrozen(0x42, 0x85, 0xF4)  // Google Blue
    ];

    private readonly TextBox _textBox;
    private readonly Canvas _fxCanvas;
    private readonly Rectangle _smoothCaret;
    private readonly TranslateTransform _caretTranslate;
    private readonly Stopwatch _repeatWatch = Stopwatch.StartNew();

    private string _previousText = string.Empty;
    private double _lastCaretX;
    private double _lastCaretY;
    private double _lastCaretHeight = 16;
    private long _lastDeleteFxMs;
    private Brush _maskBackgroundBrush;
    private Brush _sparkAccentBrush;
    private Brush _caretBrush;
    private bool _enabled = true;
    private bool _smoothCaretEnabled = true;
    private bool _sparkleDissolveEnabled = true;
    private bool _suppressNextChange;
    private bool _isFocused;
    private bool _caretBlinkActive;

    public event Action? TypingPulse;

    public AnimatedInputOverlay(
        TextBox textBox,
        Canvas fxCanvas,
        Brush maskBackgroundBrush,
        Brush sparkAccentBrush,
        Brush caretBrush)
    {
        _textBox = textBox;
        _fxCanvas = fxCanvas;
        _maskBackgroundBrush = NormalizeMaskBrush(maskBackgroundBrush);
        _sparkAccentBrush = sparkAccentBrush;
        _caretBrush = caretBrush;

        _caretTranslate = new TranslateTransform(0, 0);
        _smoothCaret = new Rectangle
        {
            Width = 1.9,
            Height = 16,
            RadiusX = 1,
            RadiusY = 1,
            Fill = caretBrush,
            Opacity = 0,
            IsHitTestVisible = false,
            RenderTransform = _caretTranslate
        };
        _fxCanvas.Children.Add(_smoothCaret);

        _textBox.TextChanged += OnTextChanged;
        _textBox.SelectionChanged += (_, _) => UpdateSmoothCaret(animate: true);
        _textBox.GotKeyboardFocus += (_, _) =>
        {
            _isFocused = true;
            ApplyCaretMode();
        };
        _textBox.LostKeyboardFocus += (_, _) =>
        {
            _isFocused = false;
            StopCaretBlink();
        };
    }

    public void Configure(bool enableTypingAnimations, bool enableSmoothCaret, bool enableSparkleDissolve)
    {
        _enabled = enableTypingAnimations;
        _smoothCaretEnabled = enableSmoothCaret;
        _sparkleDissolveEnabled = enableSparkleDissolve;

        if (!_enabled)
        {
            ClearTransientFx();
        }

        ApplyCaretMode();
    }

    public void UpdateThemeBrushes(Brush maskBackgroundBrush, Brush sparkAccentBrush, Brush caretBrush)
    {
        _maskBackgroundBrush = NormalizeMaskBrush(maskBackgroundBrush);
        _sparkAccentBrush = sparkAccentBrush;
        _caretBrush = caretBrush;
        _smoothCaret.Fill = caretBrush;
        ApplyCaretMode();
    }

    private static Brush NormalizeMaskBrush(Brush brush)
    {
        if (brush is GradientBrush gradient && gradient.GradientStops.Count > 0)
        {
            var stops = gradient.GradientStops;
            var solid = new SolidColorBrush(stops[stops.Count / 2].Color);
            solid.Freeze();
            return solid;
        }

        return brush;
    }

    /// <summary>
    /// Animation #2: Launch Warp — characters float swiftly upward into the popup opening above the bar.
    /// </summary>
    public void ClearWithLaunchWarp()
    {
        if (!_enabled || string.IsNullOrEmpty(_textBox.Text))
        {
            SetTextSilently(string.Empty);
            return;
        }

        var snapshotText = _textBox.Text;
        var visibleChars = CaptureVisibleCharRects(snapshotText);
        SetTextSilently(string.Empty);

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        for (int i = 0; i < visibleChars.Count; i++)
        {
            var (ch, r) = visibleChars[i];
            if (char.IsWhiteSpace(ch) || r.IsEmpty) continue;

            var scale = new ScaleTransform(1.0, 1.0);
            var translate = new TranslateTransform(0, 0);
            var group = new TransformGroup();
            group.Children.Add(scale);
            group.Children.Add(translate);

            var glyph = CreateGlyph(ch, r.Left, r.Top, group);
            _fxCanvas.Children.Add(glyph);

            var delay = TimeSpan.FromMilliseconds(i * 12);
            var dur = TimeSpan.FromMilliseconds(245);

            var yAnim = new DoubleAnimation(0, -24, dur) { BeginTime = delay, EasingFunction = ease };
            var sxAnim = new DoubleAnimation(1.0, 0.82, dur) { BeginTime = delay, EasingFunction = ease };
            var syAnim = new DoubleAnimation(1.0, 0.82, dur) { BeginTime = delay, EasingFunction = ease };
            var opAnim = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(210)) { BeginTime = delay };

            yAnim.Completed += (_, _) => _fxCanvas.Children.Remove(glyph);

            translate.BeginAnimation(TranslateTransform.YProperty, yAnim);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);
            glyph.BeginAnimation(UIElement.OpacityProperty, opAnim);
        }
    }

    /// <summary>
    /// Animation #7: 4-color Sparkle Dissolve burst when clearing with Escape.
    /// </summary>
    public void ClearWithSparkleDissolve()
    {
        if (!_enabled || string.IsNullOrEmpty(_textBox.Text))
        {
            SetTextSilently(string.Empty);
            return;
        }

        if (!_sparkleDissolveEnabled)
        {
            ClearWithBounceDrop();
            return;
        }

        var snapshotText = _textBox.Text;
        var visibleChars = CaptureVisibleCharRects(snapshotText);
        SetTextSilently(string.Empty);

        var rng = new Random(snapshotText.Length * 31 + Environment.TickCount);

        for (int i = 0; i < visibleChars.Count; i++)
        {
            var (ch, r) = visibleChars[i];
            if (char.IsWhiteSpace(ch) || r.IsEmpty) continue;

            // Rapid shrink-out of the character itself
            var charScale = new ScaleTransform(1, 1);
            var glyph = CreateGlyph(ch, r.Left, r.Top, charScale);
            _fxCanvas.Children.Add(glyph);

            var cDur = TimeSpan.FromMilliseconds(120);
            var csx = new DoubleAnimation(1, 0.3, cDur);
            var csy = new DoubleAnimation(1, 0.3, cDur);
            var cop = new DoubleAnimation(1, 0, cDur);
            cop.Completed += (_, _) => _fxCanvas.Children.Remove(glyph);
            charScale.BeginAnimation(ScaleTransform.ScaleXProperty, csx);
            charScale.BeginAnimation(ScaleTransform.ScaleYProperty, csy);
            glyph.BeginAnimation(UIElement.OpacityProperty, cop);

            // Spawn 2 tiny 4-point Google-colored sparkles per letter
            for (int p = 0; p < 2; p++)
            {
                var brush = GeminiSparkleBrushes[(i + p) % GeminiSparkleBrushes.Length];
                double sz = 4.2 + rng.NextDouble() * 3.0;
                var sparkle = new Path
                {
                    Data = SparkleStarGeometry,
                    Width = sz,
                    Height = sz,
                    Stretch = Stretch.Uniform,
                    Fill = brush,
                    IsHitTestVisible = false,
                    RenderTransformOrigin = new Point(0.5, 0.5)
                };

                var pScale = new ScaleTransform(0.4, 0.4);
                var pRot = new RotateTransform(0);
                var pTrans = new TranslateTransform(0, 0);
                var pGroup = new TransformGroup();
                pGroup.Children.Add(pScale);
                pGroup.Children.Add(pRot);
                pGroup.Children.Add(pTrans);
                sparkle.RenderTransform = pGroup;

                Canvas.SetLeft(sparkle, r.Left + r.Width / 2 - sz / 2);
                Canvas.SetTop(sparkle, r.Top + r.Height / 2 - sz / 2);
                _fxCanvas.Children.Add(sparkle);

                double dx = (rng.NextDouble() - 0.5) * 28.0;
                double dy = (rng.NextDouble() - 0.65) * 24.0;
                double rot = (rng.NextDouble() - 0.5) * 160.0;
                var pDur = TimeSpan.FromMilliseconds(320 + rng.Next(0, 140));
                var pEase = new CubicEase { EasingMode = EasingMode.EaseOut };

                var tx = new DoubleAnimation(0, dx, pDur) { EasingFunction = pEase };
                var ty = new DoubleAnimation(0, dy, pDur) { EasingFunction = pEase };
                var pr = new DoubleAnimation(0, rot, pDur) { EasingFunction = pEase };
                var ps = new DoubleAnimationUsingKeyFrames();
                ps.KeyFrames.Add(new LinearDoubleKeyFrame(1.15, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(95))));
                ps.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(pDur)));

                var po = new DoubleAnimation(1.0, 0.0, pDur) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
                po.Completed += (_, _) => _fxCanvas.Children.Remove(sparkle);

                pTrans.BeginAnimation(TranslateTransform.XProperty, tx);
                pTrans.BeginAnimation(TranslateTransform.YProperty, ty);
                pRot.BeginAnimation(RotateTransform.AngleProperty, pr);
                pScale.BeginAnimation(ScaleTransform.ScaleXProperty, ps);
                pScale.BeginAnimation(ScaleTransform.ScaleYProperty, ps);
                sparkle.BeginAnimation(UIElement.OpacityProperty, po);
            }
        }
    }

    public void ClearWithBounceDrop()
    {
        if (!_enabled || string.IsNullOrEmpty(_textBox.Text))
        {
            SetTextSilently(string.Empty);
            return;
        }

        var snapshotText = _textBox.Text;
        var visibleChars = CaptureVisibleCharRects(snapshotText);
        SetTextSilently(string.Empty);

        for (int i = 0; i < visibleChars.Count; i++)
        {
            var (ch, r) = visibleChars[i];
            if (char.IsWhiteSpace(ch) || r.IsEmpty) continue;
            SpawnBounceDropGlyph(ch, r, i, delayMs: i * 16);
        }
    }

    public void SetTextSilently(string text)
    {
        _suppressNextChange = true;
        _textBox.Text = text;
        _previousText = text;
        _textBox.CaretIndex = text.Length;
        UpdateSmoothCaret(animate: false);
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        string currentText = _textBox.Text;

        if (_suppressNextChange)
        {
            _suppressNextChange = false;
            _previousText = currentText;
            UpdateSmoothCaret(animate: false);
            return;
        }

        if (!_enabled)
        {
            _previousText = currentText;
            UpdateSmoothCaret(animate: true);
            return;
        }

        long nowMs = _repeatWatch.ElapsedMilliseconds;
        bool isRapidDeleteRepeat = (nowMs - _lastDeleteFxMs) < RepeatFxThrottleMs;

        foreach (var change in e.Changes)
        {
            if (change.RemovedLength > 0 && _previousText.Length > 0)
            {
                int safeOffset = Math.Clamp(change.Offset, 0, _previousText.Length);
                int safeLen = Math.Min(change.RemovedLength, _previousText.Length - safeOffset);

                if (safeLen > 0 && (!isRapidDeleteRepeat || safeLen > 1))
                {
                    _lastDeleteFxMs = nowMs;

                    // O(1) position estimate using the last caret coordinates (no expensive O(N) layout scan!)
                    double baseX = Math.Clamp(_lastCaretX - 6.5, 0, Math.Max(0, _textBox.ActualWidth - 8));
                    double baseY = _lastCaretY;
                    double charH = _lastCaretHeight > 8 ? _lastCaretHeight : 16;

                    int toAnimate = Math.Min(safeLen, 14);
                    for (int k = 0; k < toAnimate; k++)
                    {
                        int idx = safeOffset + safeLen - 1 - k;
                        if (idx < 0 || idx >= _previousText.Length) continue;
                        char ch = _previousText[idx];
                        if (char.IsWhiteSpace(ch)) continue;

                        double x = Math.Max(0, baseX - (k * 6.8));
                        SpawnBounceDropGlyph(ch, new Rect(x, baseY, 7.5, charH), idx, delayMs: toAnimate > 1 ? k * 14 : 0);
                    }
                }
            }

            if (change.AddedLength > 0 && change.AddedLength <= 4 && _textBox.SelectionLength == 0)
            {
                TypingPulse?.Invoke();

                int offset = change.Offset;
                int addedLen = change.AddedLength;

                _textBox.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
                {
                    if (!_enabled || _textBox.SelectionLength > 0) return;
                    string liveText = _textBox.Text;

                    for (int k = 0; k < addedLen; k++)
                    {
                        int idx = offset + k;
                        if (idx < 0 || idx >= liveText.Length) continue;

                        char ch = liveText[idx];
                        if (char.IsWhiteSpace(ch)) continue;

                        var r = GetSingleCharRect(idx);
                        if (r.IsEmpty || r.Right < 0 || r.Left > _textBox.ActualWidth) continue;

                        SpawnTypePopIn(ch, r);
                    }
                });
            }
        }

        _previousText = currentText;
        UpdateSmoothCaret(animate: true);
    }

    private void SpawnTypePopIn(char ch, Rect charRect)
    {
        double x = charRect.Left;
        double y = charRect.Top;
        double w = Math.Max(charRect.Width, 6);
        double h = Math.Max(charRect.Height, 16);

        var mask = new Rectangle
        {
            Width = w + 1.4,
            Height = h + 2,
            Fill = _maskBackgroundBrush,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(mask, x - 0.5);
        Canvas.SetTop(mask, y - 1);

        var glow = new Ellipse
        {
            Width = Math.Max(w * 2.2, 14),
            Height = Math.Max(w * 2.2, 14),
            Fill = _sparkAccentBrush,
            Opacity = 0.34,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(glow, x + (w - glow.Width) / 2.0);
        Canvas.SetTop(glow, y + (h - glow.Height) / 2.0);

        var scale = new ScaleTransform(0.7, 0.7);
        var translate = new TranslateTransform(0, -6.5);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);

        var glyph = CreateGlyph(ch, x, y, group);
        glyph.Opacity = 0.08;

        _fxCanvas.Children.Add(mask);
        _fxCanvas.Children.Add(glow);
        _fxCanvas.Children.Add(glyph);

        var popDuration = TimeSpan.FromMilliseconds(145);
        var popEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.38 };

        var yAnim = new DoubleAnimation(-6.5, 0, popDuration) { EasingFunction = popEase };
        var sxAnim = new DoubleAnimation(0.7, 1.0, popDuration) { EasingFunction = popEase };
        var syAnim = new DoubleAnimation(0.7, 1.0, popDuration) { EasingFunction = popEase };
        var opAnim = new DoubleAnimation(0.08, 1.0, TimeSpan.FromMilliseconds(100));
        var glowAnim = new DoubleAnimation(0.34, 0.0, TimeSpan.FromMilliseconds(195))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };

        yAnim.Completed += (_, _) =>
        {
            _fxCanvas.Children.Remove(mask);
            _fxCanvas.Children.Remove(glyph);
        };
        glowAnim.Completed += (_, _) => _fxCanvas.Children.Remove(glow);

        translate.BeginAnimation(TranslateTransform.YProperty, yAnim);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);
        glyph.BeginAnimation(UIElement.OpacityProperty, opAnim);
        glow.BeginAnimation(UIElement.OpacityProperty, glowAnim);
    }

    private void SpawnBounceDropGlyph(char ch, Rect r, int seedIndex, int delayMs)
    {
        var rotate = new RotateTransform(0);
        var translate = new TranslateTransform(0, 0);
        var group = new TransformGroup();
        group.Children.Add(rotate);
        group.Children.Add(translate);

        var glyph = CreateGlyph(ch, r.Left, r.Top, group);
        _fxCanvas.Children.Add(glyph);

        double tilt = ((seedIndex % 2 == 0) ? 1 : -1) * (6.0 + (seedIndex * 5 % 10));
        var beginTime = TimeSpan.FromMilliseconds(delayMs);

        // Mini bounce off bottom pill edge then drop away
        var yFrames = new DoubleAnimationUsingKeyFrames { BeginTime = beginTime };
        yFrames.KeyFrames.Add(new EasingDoubleKeyFrame(13.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(175)),
            new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        yFrames.KeyFrames.Add(new EasingDoubleKeyFrame(9.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(245)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        yFrames.KeyFrames.Add(new EasingDoubleKeyFrame(25.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(350)),
            new QuadraticEase { EasingMode = EasingMode.EaseIn }));

        var rotAnim = new DoubleAnimation(0, tilt, TimeSpan.FromMilliseconds(350))
        {
            BeginTime = beginTime,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        var opAnim = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(320))
        {
            BeginTime = beginTime
        };

        yFrames.Completed += (_, _) => _fxCanvas.Children.Remove(glyph);

        translate.BeginAnimation(TranslateTransform.YProperty, yFrames);
        rotate.BeginAnimation(RotateTransform.AngleProperty, rotAnim);
        glyph.BeginAnimation(UIElement.OpacityProperty, opAnim);
    }

    private void ApplyCaretMode()
    {
        bool useSmooth = _enabled && _smoothCaretEnabled;
        _textBox.CaretBrush = useSmooth ? Brushes.Transparent : _caretBrush;
        if (!useSmooth || !_isFocused)
        {
            StopCaretBlink();
        }
        else
        {
            UpdateSmoothCaret(animate: false);
            StartCaretBlink();
        }
    }

    private void UpdateSmoothCaret(bool animate)
    {
        if (!_textBox.IsLoaded) return;

        _textBox.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            int caretIdx = Math.Clamp(_textBox.CaretIndex, 0, _textBox.Text.Length);
            var rect = _textBox.GetRectFromCharacterIndex(caretIdx, trailingEdge: false);
            if (rect.IsEmpty || double.IsInfinity(rect.Left) || double.IsNaN(rect.Left))
            {
                return;
            }

            _lastCaretX = rect.Left;
            _lastCaretY = rect.Top;
            _lastCaretHeight = rect.Height > 6 ? rect.Height : 16;

            if (!_enabled || !_smoothCaretEnabled || !_isFocused || _textBox.SelectionLength > 0)
            {
                _smoothCaret.BeginAnimation(UIElement.OpacityProperty, null);
                _smoothCaret.Opacity = 0;
                _caretBlinkActive = false;
                return;
            }

            if (!_caretBlinkActive)
            {
                StartCaretBlink();
            }

            double targetX = Math.Clamp(rect.Left, 0, Math.Max(0, _textBox.ActualWidth - 2));
            double targetY = Math.Max(0, rect.Top + Math.Max(0, (_lastCaretHeight - _smoothCaret.Height) / 2.0));

            if (!animate)
            {
                _caretTranslate.BeginAnimation(TranslateTransform.XProperty, null);
                _caretTranslate.BeginAnimation(TranslateTransform.YProperty, null);
                _caretTranslate.X = targetX;
                _caretTranslate.Y = targetY;
            }
            else
            {
                var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 };
                var dur = TimeSpan.FromMilliseconds(75);
                _caretTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, dur) { EasingFunction = ease });
                _caretTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, dur) { EasingFunction = ease });
            }
        });
    }

    private void StartCaretBlink()
    {
        if (!_enabled || !_smoothCaretEnabled || !_isFocused) return;

        var blink = new DoubleAnimationUsingKeyFrames
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(480))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(680))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(980))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1120))));

        _caretBlinkActive = true;
        _smoothCaret.BeginAnimation(UIElement.OpacityProperty, blink);
    }

    private void StopCaretBlink()
    {
        _caretBlinkActive = false;
        _smoothCaret.BeginAnimation(UIElement.OpacityProperty, null);
        _smoothCaret.Opacity = 0;
    }

    private void ClearTransientFx()
    {
        for (int i = _fxCanvas.Children.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_fxCanvas.Children[i], _smoothCaret))
            {
                _fxCanvas.Children.RemoveAt(i);
            }
        }
    }

    private Rect GetSingleCharRect(int index)
    {
        var leading = _textBox.GetRectFromCharacterIndex(index, trailingEdge: false);
        if (leading.IsEmpty) return Rect.Empty;
        var trailing = _textBox.GetRectFromCharacterIndex(index, trailingEdge: true);
        double width = !trailing.IsEmpty ? Math.Max(0, trailing.Left - leading.Left) : 7.0;
        return new Rect(leading.Left, leading.Top, width, leading.Height);
    }

    private List<(char Char, Rect Rect)> CaptureVisibleCharRects(string text)
    {
        var visible = new List<(char, Rect)>(Math.Min(text.Length, MaxAnimatedBatch));
        int startIndex = Math.Max(0, _textBox.GetCharacterIndexFromPoint(new Point(2, 6), snapToText: true) - 2);
        int limit = Math.Min(text.Length, startIndex + MaxAnimatedBatch + 16);
        for (int i = startIndex; i < limit && visible.Count < MaxAnimatedBatch; i++)
        {
            char ch = text[i];
            if (char.IsWhiteSpace(ch)) continue;

            var r = GetSingleCharRect(i);
            if (!r.IsEmpty && r.Right >= 0 && r.Left <= _textBox.ActualWidth + 10)
            {
                visible.Add((ch, r));
            }
        }
        return visible;
    }

    private TextBlock CreateGlyph(char ch, double left, double top, Transform transform)
    {
        var tb = new TextBlock
        {
            Text = ch.ToString(),
            FontFamily = _textBox.FontFamily,
            FontSize = _textBox.FontSize,
            FontWeight = _textBox.FontWeight,
            Foreground = _textBox.Foreground,
            Opacity = 1.0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = transform,
            IsHitTestVisible = false
        };
        TextOptions.SetTextRenderingMode(tb, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Ideal);
        Canvas.SetLeft(tb, left);
        Canvas.SetTop(tb, top);
        return tb;
    }

    private static Geometry CreateFrozenSparkleGeometry()
    {
        var geometry = Geometry.Parse("M 6,0 C 6.4,3.4 8.6,5.6 12,6 C 8.6,6.4 6.4,8.6 6,12 C 5.6,8.6 3.4,6.4 0,6 C 3.4,5.6 5.6,3.4 6,0 Z");
        geometry.Freeze();
        return geometry;
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
