using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GeminiTaskbar.Models;

namespace GeminiTaskbar.Services;

/// <summary>
/// Computes accurate text-measured target dimensions and smoothly interpolates the taskbar
/// pill's width and height as the user types or clears text.
/// </summary>
internal sealed class BarAutoExpandController
{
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

        int desiredWidth = ComputeDesiredWidthPx(snapshot, settings, isFocused);
        int desiredHeight = ComputeDesiredHeightPx(snapshot, settings, desiredWidth);
        _targetWidthPx = desiredWidth;
        _targetHeightPx = desiredHeight;

        if (_currentWidthPx < 100 || !settings.EnableAutoExpand)
        {
            _currentWidthPx = desiredWidth;
        }

        if (_currentHeightPx < 24)
        {
            _currentHeightPx = desiredHeight;
        }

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
        int nextWidth = ComputeDesiredWidthPx(snapshot, settings, isFocused);
        int nextHeight = ComputeDesiredHeightPx(snapshot, settings, nextWidth);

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
            _applyBounds(_lastSnapshot, _currentWidthPx, _currentHeightPx);
            _animTimer.Stop();
            return;
        }

        if (Math.Abs(wDiff) > 2)
        {
            int wStep = (int)Math.Round(wDiff * 0.28);
            _currentWidthPx += wStep == 0 ? Math.Sign(wDiff) : wStep;
        }
        else
        {
            _currentWidthPx = _targetWidthPx;
        }

        if (Math.Abs(hDiff) > 2)
        {
            int hStep = (int)Math.Round(hDiff * 0.30);
            _currentHeightPx += hStep == 0 ? Math.Sign(hDiff) : hStep;
        }
        else
        {
            _currentHeightPx = _targetHeightPx;
        }

        _applyBounds(_lastSnapshot, _currentWidthPx, _currentHeightPx);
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

    private int ComputeDesiredWidthPx(TaskbarSnapshot snapshot, AppSettings settings, bool isFocused)
    {
        int baseWidth = snapshot.BarRect.Width;
        string text = _promptTextBox.Text;
        if (!settings.EnableAutoExpand || (!isFocused && string.IsNullOrEmpty(text)) || string.IsNullOrEmpty(text))
        {
            return baseWidth;
        }

        double dpi = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            GetCachedTypeface(),
            _promptTextBox.FontSize,
            Brushes.White,
            dpi);

        int chromePx = (int)Math.Round(76 * dpi);
        int needed = chromePx + (int)Math.Ceiling(formatted.WidthIncludingTrailingWhitespace * dpi);
        int maxPx = (int)Math.Round(settings.MaxExpandedWidthPx * dpi);
        return Math.Clamp(needed, baseWidth, Math.Max(baseWidth, maxPx));
    }

    private int ComputeDesiredHeightPx(TaskbarSnapshot snapshot, AppSettings settings, int widthPx)
    {
        int baseHeight = snapshot.UsingNativeSearchSlot && snapshot.BarRect.Height == 31
            ? 32
            : snapshot.BarRect.Height;

        string text = _promptTextBox.Text;
        if (string.IsNullOrEmpty(text))
        {
            return baseHeight;
        }

        double dpi = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
        int maxPx = (int)Math.Round(settings.MaxExpandedWidthPx * dpi);
        bool atMaxWidth = !settings.EnableAutoExpand || widthPx >= maxPx - 4;

        int actualLines = _promptTextBox.IsLoaded ? Math.Max(1, _promptTextBox.LineCount) : 1;
        int estimatedLines = 1;

        if (atMaxWidth)
        {
            double textAreaWidthDip = Math.Max(80.0, (widthPx / dpi) - 66.0);
            var formatted = new FormattedText(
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
            estimatedLines = Math.Max(1, (int)Math.Ceiling(formatted.Height / singleLineHeightDip));

            double totalWidthDip = formatted.WidthIncludingTrailingWhitespace;
            int charWrapLines = (int)Math.Ceiling(totalWidthDip / Math.Max(60.0, textAreaWidthDip - 4.0));
            estimatedLines = Math.Max(estimatedLines, charWrapLines);
        }

        int lines = Math.Clamp(Math.Max(actualLines, estimatedLines), 1, 5);
        if (lines <= 1)
        {
            return baseHeight;
        }

        int extraLinePx = (int)Math.Round(19.0 * dpi);
        int maxHeightPx = (int)Math.Round(118.0 * dpi);
        return Math.Clamp(baseHeight + ((lines - 1) * extraLinePx), baseHeight, maxHeightPx);
    }
}
