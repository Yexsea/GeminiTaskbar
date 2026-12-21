using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using TextBox = System.Windows.Controls.TextBox;

namespace GeminiTaskbar.Controls;

/// <summary>
/// Overlays smooth per-character pop-in animations when typing and gravity-drop
/// animations when deleting/clearing text on top of a real native WPF TextBox.
/// </summary>
public sealed class AnimatedInputOverlay
{
    private const int MaxAnimatedBatch = 26;

    private readonly TextBox _textBox;
    private readonly Canvas _fxCanvas;

    private string _previousText = string.Empty;
    private List<Rect> _previousCharRects = [];
    private Brush _maskBackgroundBrush;
    private Brush _sparkAccentBrush;
    private bool _enabled = true;
    private bool _suppressNextChange;

    public AnimatedInputOverlay(TextBox textBox, Canvas fxCanvas, Brush maskBackgroundBrush, Brush sparkAccentBrush)
    {
        _textBox = textBox;
        _fxCanvas = fxCanvas;
        _maskBackgroundBrush = maskBackgroundBrush;
        _sparkAccentBrush = sparkAccentBrush;

        _textBox.TextChanged += OnTextChanged;
        _textBox.LayoutUpdated += (_, _) => RefreshCharRects();
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (!enabled)
        {
            _fxCanvas.Children.Clear();
        }
    }

    public void UpdateThemeBrushes(Brush maskBackgroundBrush, Brush sparkAccentBrush)
    {
        _maskBackgroundBrush = maskBackgroundBrush;
        _sparkAccentBrush = sparkAccentBrush;
    }

    public void ClearWithDropAnimation()
    {
        if (!_enabled || string.IsNullOrEmpty(_textBox.Text))
        {
            _textBox.Clear();
            return;
        }

        var snapshotText = _textBox.Text;
        var snapshotRects = CaptureCurrentCharRects();

        _suppressNextChange = true;
        _textBox.Clear();
        _previousText = string.Empty;
        _previousCharRects.Clear();

        SpawnGravityDrop(snapshotText, snapshotRects, startIndex: 0, count: snapshotText.Length, staggerMs: 18);
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        string currentText = _textBox.Text;

        if (_suppressNextChange)
        {
            _suppressNextChange = false;
            _previousText = currentText;
            RefreshCharRects();
            return;
        }

        if (!_enabled)
        {
            _previousText = currentText;
            RefreshCharRects();
            return;
        }

        foreach (var change in e.Changes)
        {
            if (change.RemovedLength > 0 && _previousText.Length > 0)
            {
                int safeOffset = Math.Clamp(change.Offset, 0, _previousText.Length);
                int safeLen = Math.Min(change.RemovedLength, _previousText.Length - safeOffset);
                if (safeLen > 0)
                {
                    SpawnGravityDrop(_previousText, _previousCharRects, safeOffset, safeLen, staggerMs: safeLen > 1 ? 16 : 0);
                }
            }

            if (change.AddedLength > 0 && change.AddedLength <= 4 && _textBox.SelectionLength == 0)
            {
                int offset = change.Offset;
                int addedLen = change.AddedLength;

                // Wait for layout pass so GetRectFromCharacterIndex reflects newly inserted glyphs
                _textBox.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
                {
                    if (!_enabled || _textBox.SelectionLength > 0) return;

                    var rects = CaptureCurrentCharRects();
                    string liveText = _textBox.Text;

                    for (int k = 0; k < addedLen; k++)
                    {
                        int idx = offset + k;
                        if (idx < 0 || idx >= liveText.Length || idx >= rects.Count) continue;

                        char ch = liveText[idx];
                        if (char.IsWhiteSpace(ch)) continue;

                        var r = rects[idx];
                        if (r.IsEmpty || r.Right < 0 || r.Left > _textBox.ActualWidth) continue;

                        SpawnTypePopIn(ch, r);
                    }

                    _previousCharRects = rects;
                });
            }
        }

        _previousText = currentText;
        _textBox.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RefreshCharRects);
    }

    private void SpawnTypePopIn(char ch, Rect charRect)
    {
        double x = charRect.Left;
        double y = charRect.Top;
        double w = Math.Max(charRect.Width, 6);
        double h = Math.Max(charRect.Height, 16);

        // Briefly mask the static underlying glyph while the animated pop-in lands
        var mask = new Rectangle
        {
            Width = w + 1.5,
            Height = h + 2,
            Fill = _maskBackgroundBrush,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(mask, x - 0.5);
        Canvas.SetTop(mask, y - 1);

        // Soft Gemini-blue sparkle halo behind the newly typed character
        var glow = new Ellipse
        {
            Width = Math.Max(w * 2.2, 14),
            Height = Math.Max(w * 2.2, 14),
            Fill = _sparkAccentBrush,
            Opacity = 0.38,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(glow, x + (w - glow.Width) / 2.0);
        Canvas.SetTop(glow, y + (h - glow.Height) / 2.0);

        var scale = new ScaleTransform(0.68, 0.68);
        var translate = new TranslateTransform(0, -7);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);

        var glyph = new TextBlock
        {
            Text = ch.ToString(),
            FontFamily = _textBox.FontFamily,
            FontSize = _textBox.FontSize,
            FontWeight = _textBox.FontWeight,
            Foreground = _textBox.Foreground,
            Opacity = 0.05,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = group,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(glyph, x);
        Canvas.SetTop(glyph, y);

        _fxCanvas.Children.Add(mask);
        _fxCanvas.Children.Add(glow);
        _fxCanvas.Children.Add(glyph);

        var popDuration = TimeSpan.FromMilliseconds(155);
        var popEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.42 };

        var yAnim = new DoubleAnimation(-7, 0, popDuration) { EasingFunction = popEase };
        var sxAnim = new DoubleAnimation(0.68, 1.0, popDuration) { EasingFunction = popEase };
        var syAnim = new DoubleAnimation(0.68, 1.0, popDuration) { EasingFunction = popEase };
        var opAnim = new DoubleAnimation(0.05, 1.0, TimeSpan.FromMilliseconds(110));
        var glowAnim = new DoubleAnimation(0.38, 0.0, TimeSpan.FromMilliseconds(210))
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

    private void SpawnGravityDrop(string sourceText, List<Rect> sourceRects, int startIndex, int count, int staggerMs)
    {
        int animated = 0;

        for (int i = 0; i < count && animated < MaxAnimatedBatch; i++)
        {
            int idx = startIndex + i;
            if (idx < 0 || idx >= sourceText.Length || idx >= sourceRects.Count) continue;

            char ch = sourceText[idx];
            if (char.IsWhiteSpace(ch)) continue;

            var r = sourceRects[idx];
            if (r.IsEmpty || r.Right < 0 || r.Left > _textBox.ActualWidth + 12) continue;

            int delay = animated * staggerMs;
            animated++;

            var rotate = new RotateTransform(0);
            var translate = new TranslateTransform(0, 0);
            var group = new TransformGroup();
            group.Children.Add(rotate);
            group.Children.Add(translate);

            var glyph = new TextBlock
            {
                Text = ch.ToString(),
                FontFamily = _textBox.FontFamily,
                FontSize = _textBox.FontSize,
                FontWeight = _textBox.FontWeight,
                Foreground = _textBox.Foreground,
                Opacity = 1.0,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = group,
                IsHitTestVisible = false
            };

            Canvas.SetLeft(glyph, r.Left);
            Canvas.SetTop(glyph, r.Top);
            _fxCanvas.Children.Add(glyph);

            double tilt = ((idx % 2 == 0) ? 1 : -1) * (6.0 + (idx * 5 % 10));
            var dropDuration = TimeSpan.FromMilliseconds(270);
            var beginTime = TimeSpan.FromMilliseconds(delay);
            var gravityEase = new CubicEase { EasingMode = EasingMode.EaseIn };

            var yAnim = new DoubleAnimation(0, 26, dropDuration)
            {
                BeginTime = beginTime,
                EasingFunction = gravityEase
            };
            var rotAnim = new DoubleAnimation(0, tilt, dropDuration)
            {
                BeginTime = beginTime,
                EasingFunction = gravityEase
            };
            var opAnim = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(230))
            {
                BeginTime = beginTime
            };

            yAnim.Completed += (_, _) => _fxCanvas.Children.Remove(glyph);

            translate.BeginAnimation(TranslateTransform.YProperty, yAnim);
            rotate.BeginAnimation(RotateTransform.AngleProperty, rotAnim);
            glyph.BeginAnimation(UIElement.OpacityProperty, opAnim);
        }
    }

    private void RefreshCharRects()
    {
        if (!_textBox.IsLoaded) return;
        _previousCharRects = CaptureCurrentCharRects();
    }

    private List<Rect> CaptureCurrentCharRects()
    {
        string text = _textBox.Text;
        var rects = new List<Rect>(text.Length);
        if (string.IsNullOrEmpty(text)) return rects;

        for (int i = 0; i < text.Length; i++)
        {
            var leading = _textBox.GetRectFromCharacterIndex(i, trailingEdge: false);
            var trailing = _textBox.GetRectFromCharacterIndex(i, trailingEdge: true);

            if (leading.IsEmpty)
            {
                rects.Add(Rect.Empty);
                continue;
            }

            double width = !trailing.IsEmpty ? Math.Max(0, trailing.Left - leading.Left) : 7.0;
            rects.Add(new Rect(leading.Left, leading.Top, width, leading.Height));
        }

        return rects;
    }
}
