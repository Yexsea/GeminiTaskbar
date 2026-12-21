using System;

namespace GeminiTaskbar.Services;

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);

    public int Height => Math.Max(0, Bottom - Top);

    public bool IsEmpty => Width <= 0 || Height <= 0;
}

public static class OverlayLayoutCalculator
{
    private const int MarginPx = 8;

    public static PixelRect ComputeOverlayPosition(
        PixelRect barRect,
        PixelRect taskbarRect,
        PixelRect workArea,
        int overlayWidth,
        int overlayHeight,
        int gapPx,
        bool anchorAboveBar = true)
    {
        int minX = workArea.Left + MarginPx;
        int maxX = Math.Max(minX, workArea.Right - overlayWidth - MarginPx);
        int minY = workArea.Top + MarginPx;
        int maxY = Math.Max(minY, workArea.Bottom - overlayHeight - MarginPx);

        if (!anchorAboveBar)
        {
            int centeredX = workArea.Left + (workArea.Width - overlayWidth) / 2;
            int centeredY = workArea.Top + (workArea.Height - overlayHeight) / 2;
            int clampedX = Math.Clamp(centeredX, minX, maxX);
            int clampedY = Math.Clamp(centeredY, minY, maxY);
            return new PixelRect(clampedX, clampedY, clampedX + overlayWidth, clampedY + overlayHeight);
        }

        // Top taskbar: place below taskbar
        if (taskbarRect.Bottom <= workArea.Top + 4)
        {
            int x = Math.Clamp(barRect.Left - MarginPx, minX, maxX);
            int y = Math.Clamp(taskbarRect.Bottom + gapPx, minY, maxY);
            return new PixelRect(x, y, x + overlayWidth, y + overlayHeight);
        }

        // Left taskbar: place to the right of taskbar
        if (taskbarRect.Right <= workArea.Left + 4)
        {
            int x = Math.Clamp(taskbarRect.Right + gapPx, minX, maxX);
            int y = Math.Clamp(barRect.Top - MarginPx, minY, maxY);
            return new PixelRect(x, y, x + overlayWidth, y + overlayHeight);
        }

        // Right taskbar: place to the left of taskbar
        if (taskbarRect.Left >= workArea.Right - 4)
        {
            int x = Math.Clamp(taskbarRect.Left - gapPx - overlayWidth, minX, maxX);
            int y = Math.Clamp(barRect.Top - MarginPx, minY, maxY);
            return new PixelRect(x, y, x + overlayWidth, y + overlayHeight);
        }

        // Bottom taskbar (default): place above taskbar
        int defaultX = Math.Clamp(barRect.Left - MarginPx, minX, maxX);
        int desiredTop = taskbarRect.Top - gapPx - overlayHeight;
        int defaultY = Math.Max(minY, desiredTop);

        return new PixelRect(defaultX, defaultY, defaultX + overlayWidth, defaultY + overlayHeight);
    }

    public static PixelRect ComputeFallbackBarRect(
        PixelRect startButtonRect,
        PixelRect taskbarRect,
        double dpiScale,
        int defaultDipWidth = 220,
        int defaultDipHeight = 32)
    {
        double safeScale = Math.Max(0.5, dpiScale);
        int width = (int)Math.Round(defaultDipWidth * safeScale);
        int height = (int)Math.Round(defaultDipHeight * safeScale);

        int left = startButtonRect.IsEmpty
            ? taskbarRect.Left + (int)Math.Round(57 * safeScale)
            : startButtonRect.Right + (int)Math.Round(2 * safeScale);

        int top = taskbarRect.Top + (taskbarRect.Height - height) / 2;

        return new PixelRect(left, top, left + width, top + height);
    }

    public static bool IsWindowFullscreen(
        PixelRect windowRect,
        PixelRect monitorBounds,
        int tolerancePx = 2)
    {
        return !windowRect.IsEmpty
            && !monitorBounds.IsEmpty
            && windowRect.Left <= monitorBounds.Left + tolerancePx
            && windowRect.Top <= monitorBounds.Top + tolerancePx
            && windowRect.Right >= monitorBounds.Right - tolerancePx
            && windowRect.Bottom >= monitorBounds.Bottom - tolerancePx;
    }

    public static (double Left, double Top, double Width, double Height) PixelsToDips(
        PixelRect rect,
        double dpiScale)
    {
        double safeScale = dpiScale > 0.1 ? dpiScale : 1.0;

        return (
            rect.Left / safeScale,
            rect.Top / safeScale,
            rect.Width / safeScale,
            rect.Height / safeScale);
    }
}
