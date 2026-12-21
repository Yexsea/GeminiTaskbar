using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GeminiTaskbar.Models;

namespace GeminiTaskbar.Services;

/// <summary>
/// Computes accurate text-measured target dimensions and smoothly interpolates the taskbar
/// pill's width and height as the user types without transient wrap/bloat jitter.
/// </summary>
internal sealed class BarAutoExpandController
{
    private const double HorizontalChromeDip = 94.0;
    private const double TextAreaChromeDip = 80.0;

    private readonly TextBox _promptTextBox;
    private readonly DispatcherTimer _animTimer;
    private readonly Action<TaskbarSnapshot, int, int> _applyBounds;

    private Typeface? _cachedTypeface;
    private FontFamily? _cachedFontFamily;
    private TaskbarSnapshot? _lastSnapshot;
    private int _currentWidthPx = 220;
    private int _targetWidthPx = 220;
    private int _currentHeightPx = 32;
    private int _targetHeightPx = 32;
    private bool _shouldWrapAtMaxWidth;

    public BarAutoExpandController(
        TextBox promptTextBox,
        Dispatcher dispatcher,
        Action<TaskbarSnapshot, int, int> applyBounds)
    {
        _promptTextBox = promptTextBox;
        _applyBounds = applyBounds;

        _animTimer = new DispatcherTimer(DispatcherPriority.Render, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _animTimer.Tick += OnAnimTick;
    }

    public void Stop() => _animTimer.Stop();

    public void OnLayoutChanged(TaskbarSnapshot snapshot, AppSettings settings, bool isFocused)
    {
        _lastSnapshot = snapshot;

        var (desiredWidth, desiredHeight, needsWrap) = ComputeDesiredBounds(snapshot, settings, isFocused);
        _targetWidthPx = desiredWidth;
        _targetHeightPx = desiredHeight;
        _shouldWrapAtMaxWidth = needsWrap;

        if (_currentWidthPx < 100 || !settings.EnableAutoExpand)
        {
            _currentWidthPx = desiredWidth;
        }

        if (_currentHeightPx < 24)
        {
            _currentHeightPx = desiredHeight;
        }

        SyncTextWrapping(snapshot, settings);
        _applyBounds(snapshot, _currentWidthPx, _currentHeightPx);
        if (_currentWidthPx != _targetWidthPx || _currentHeightPx != _targetHeightPx)
        {
            _animTimer.Start();
        }
    }

    public void UpdateTarget(TaskbarSnapshot? snapshot, AppSettings settings, bool isFocused, bool animationsSuspended)
    {
        if (snapshot is null)
        {
            return;
        }

        _lastSnapshot = snapshot;
        var (nextWidth, nextHeight, needsWrap) = ComputeDesiredBounds(snapshot, settings, isFocused);
        _shouldWrapAtMaxWidth = needsWrap;
        SyncTextWrapping(snapshot, settings);

        if (nextWidth == _targetWidthPx && nextHeight == _targetHeightPx)
        {
            return;
        }

        _targetWidthPx = nextWidth;
        _targetHeightPx = nextHeight;

        if (animationsSuspended)
        {
            _currentWidthPx = _targetWidthPx;
            _currentHeightPx = _targetHeightPx;
            _animTimer.Stop();
            SyncTextWrapping(snapshot, settings);
            _applyBounds(snapshot, _currentWidthPx, _currentHeightPx);
        }
        else
        {
            _animTimer.Start();
        }
    }

    private void OnAnimTick(object? sender, EventArgs e)
    {
        if (_lastSnapshot is null)
        {
            _animTimer.Stop();
            return;
        }

        int wDiff = _targetWidthPx - _currentWidthPx;
        int hDiff = _targetHeightPx - _currentHeightPx;

        if (Math.Abs(wDiff) <= 2 && Math.Abs(hDiff) <= 2)
        {
            _currentWidthPx = _targetWidthPx;
            _currentHeightPx = _targetHeightPx;
            ApplyWrapState(_shouldWrapAtMaxWidth);
            _applyBounds(_lastSnapshot, _currentWidthPx, _currentHeightPx);
            _animTimer.Stop();
            return;
        }

        if (Math.Abs(wDiff) > 2)
        {
            int wStep = (int)Math.Round(wDiff * 0.42);
            _currentWidthPx += wStep == 0 ? Math.Sign(wDiff) : wStep;
        }
        else
        {
            _currentWidthPx = _targetWidthPx;
        }

        // Only expand vertically once horizontal width has reached (or is within 12px of) target width,
        // preventing the bar from bloating taller while still stretching horizontally.
        bool readyForVerticalGrowth = hDiff <= 0 || Math.Abs(_targetWidthPx - _currentWidthPx) <= 12;
        if (readyForVerticalGrowth && Math.Abs(hDiff) > 2)
        {
            int hStep = (int)Math.Round(hDiff * 0.35);
            _currentHeightPx += hStep == 0 ? Math.Sign(hDiff) : hStep;
        }
        else if (Math.Abs(hDiff) <= 2)
        {
            _currentHeightPx = _targetHeightPx;
        }

        ApplyWrapState(_shouldWrapAtMaxWidth && Math.Abs(_targetWidthPx - _currentWidthPx) <= 8);
        _applyBounds(_lastSnapshot, _currentWidthPx, _currentHeightPx);
    }

    private void SyncTextWrapping(TaskbarSnapshot snapshot, AppSettings settings)
    {
        if (!_shouldWrapAtMaxWidth)
        {
            ApplyWrapState(false);
            return;
        }

        double dpi = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
        int maxPx = settings.EnableAutoExpand
            ? Math.Max(snapshot.BarRect.Width, (int)Math.Round(settings.MaxExpandedWidthPx * dpi))
            : snapshot.BarRect.Width;

        ApplyWrapState(_currentWidthPx >= maxPx - 8);
    }

    private void ApplyWrapState(bool wrap)
    {
        TextWrapping desired = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        if (_promptTextBox.TextWrapping != desired)
        {
            _promptTextBox.TextWrapping = desired;
        }
    }

    private Typeface GetCachedTypeface()
    {
        if (_cachedTypeface is null || !Equals(_cachedFontFamily, _promptTextBox.FontFamily))
        {
            _cachedFontFamily = _promptTextBox.FontFamily;
            _cachedTypeface = new Typeface(
                _promptTextBox.FontFamily,
                _promptTextBox.FontStyle,
                _promptTextBox.FontWeight,
                _promptTextBox.FontStretch);
        }

        return _cachedTypeface;
    }

    private (int WidthPx, int HeightPx, bool NeedsWrap) ComputeDesiredBounds(
        TaskbarSnapshot snapshot,
        AppSettings settings,
        bool isFocused)
    {
        int baseWidth = snapshot.BarRect.Width;
        int baseHeight = snapshot.UsingNativeSearchSlot && snapshot.BarRect.Height == 31
            ? 32
            : snapshot.BarRect.Height;

        string text = _promptTextBox.Text;
        if (string.IsNullOrEmpty(text))
        {
            return (baseWidth, baseHeight, false);
        }

        double dpi = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
        int maxAllowedRight = snapshot.MonitorBounds.Right - 12;
        int maxExpandedPx = settings.EnableAutoExpand
            ? Math.Min((int)Math.Round(settings.MaxExpandedWidthPx * dpi), Math.Max(baseWidth, maxAllowedRight - snapshot.BarRect.Left))
            : baseWidth;
        int effectiveMaxWidthPx = Math.Max(baseWidth, maxExpandedPx);

        var singleLineFormatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            GetCachedTypeface(),
            _promptTextBox.FontSize,
            Brushes.White,
            dpi);

        int chromePx = (int)Math.Round(HorizontalChromeDip * dpi);
        int rawNeededWidthPx = chromePx + (int)Math.Ceiling(singleLineFormatted.WidthIncludingTrailingWhitespace * dpi);

        // When auto-expand is enabled and the single-line text still fits within MaxExpandedWidthPx,
        // grow smoothly horizontally ONLY — keep height strictly locked at baseHeight (zero vertical jitter).
        if (!isFocused && !settings.EnableAutoExpand)
        {
            return (baseWidth, baseHeight, false);
        }

        bool exceedsMaxWidth = rawNeededWidthPx > effectiveMaxWidthPx || text.Contains('\n');
        int targetWidthPx = settings.EnableAutoExpand
            ? Math.Clamp(rawNeededWidthPx, baseWidth, effectiveMaxWidthPx)
            : baseWidth;

        if (!exceedsMaxWidth)
        {
            return (targetWidthPx, baseHeight, false);
        }

        // Only compute multi-line height once text genuinely overflows the full expanded width.
        double textAreaWidthDip = Math.Max(80.0, (targetWidthPx / dpi) - TextAreaChromeDip);
        var wrappedFormatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            GetCachedTypeface(),
            _promptTextBox.FontSize,
            Brushes.White,
            dpi)
        {
            MaxTextWidth = textAreaWidthDip
        };

        double singleLineHeightDip = Math.Max(17.5, _promptTextBox.FontSize * 1.35);
        int estimatedLines = Math.Max(1, (int)Math.Ceiling(wrappedFormatted.Height / singleLineHeightDip));

        // Account for unspaced long tokens (e.g. long URLs) that break mid-word.
        int charWrapLines = (int)Math.Ceiling(singleLineFormatted.WidthIncludingTrailingWhitespace / Math.Max(60.0, textAreaWidthDip - 4.0));
        estimatedLines = Math.Max(estimatedLines, charWrapLines);

        int lines = Math.Clamp(estimatedLines, 1, 5);
        if (lines <= 1)
        {
            return (targetWidthPx, baseHeight, true);
        }

        int extraLinePx = (int)Math.Round(19.0 * dpi);
        int maxHeightPx = (int)Math.Round(118.0 * dpi);
        int targetHeightPx = Math.Clamp(baseHeight + ((lines - 1) * extraLinePx), baseHeight, maxHeightPx);
        return (targetWidthPx, targetHeightPx, true);
    }
}
