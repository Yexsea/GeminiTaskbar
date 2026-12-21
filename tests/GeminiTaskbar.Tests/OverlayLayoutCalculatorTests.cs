using GeminiTaskbar.Services;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class OverlayLayoutCalculatorTests
{
    private static readonly PixelRect DefaultTaskbar = new(0, 1032, 1920, 1080);
    private static readonly PixelRect DefaultWorkArea = new(0, 0, 1920, 1032);

    [Fact]
    public void ComputeOverlayPosition_NormalLeftAlignedBar_AnchorsAboveTaskbarWithMargin()
    {
        var barRect = new PixelRect(57, 1040, 277, 1072);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            DefaultTaskbar,
            DefaultWorkArea,
            overlayWidth: 480,
            overlayHeight: 140,
            gapPx: 8);

        Assert.Equal(new PixelRect(49, 884, 529, 1024), result);
        Assert.Equal(480, result.Width);
        Assert.Equal(140, result.Height);
    }

    [Fact]
    public void ComputeOverlayPosition_NearLeftEdge_ClampsToWorkAreaLeftMargin()
    {
        var barRect = new PixelRect(4, 1040, 224, 1072);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            DefaultTaskbar,
            DefaultWorkArea,
            overlayWidth: 480,
            overlayHeight: 140,
            gapPx: 8);

        Assert.Equal(8, result.Left);
        Assert.Equal(488, result.Right);
    }

    [Fact]
    public void ComputeOverlayPosition_CenteredOrRightAlignedBar_ClampsToWorkAreaRightMargin()
    {
        var barRect = new PixelRect(1650, 1040, 1870, 1072);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            DefaultTaskbar,
            DefaultWorkArea,
            overlayWidth: 480,
            overlayHeight: 140,
            gapPx: 8);

        Assert.Equal(1432, result.Left);
        Assert.Equal(1912, result.Right);
        Assert.Equal(480, result.Width);
    }

    [Fact]
    public void ComputeOverlayPosition_SecondaryMonitorOffset_ClampsToWorkAreaLeftEdge()
    {
        var workArea = new PixelRect(1920, 0, 3840, 1032);
        var taskbar = new PixelRect(1920, 1032, 3840, 1080);
        var barRect = new PixelRect(1922, 1040, 2142, 1072);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            taskbar,
            workArea,
            overlayWidth: 400,
            overlayHeight: 120,
            gapPx: 8);

        Assert.Equal(1928, result.Left);
        Assert.Equal(2328, result.Right);
    }

    [Fact]
    public void ComputeOverlayPosition_TallOverlay_ClampsToWorkAreaTopMargin()
    {
        var barRect = new PixelRect(57, 1040, 277, 1072);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            DefaultTaskbar,
            DefaultWorkArea,
            overlayWidth: 480,
            overlayHeight: 1200,
            gapPx: 8);

        Assert.Equal(8, result.Top);
        Assert.Equal(1208, result.Bottom);
        Assert.Equal(1200, result.Height);
    }

    [Theory]
    [InlineData(0, 892, 1032)]
    [InlineData(16, 876, 1016)]
    [InlineData(32, 860, 1000)]
    public void ComputeOverlayPosition_CustomGapPx_AppliesRequestedVerticalGap(
        int gapPx,
        int expectedTop,
        int expectedBottom)
    {
        var barRect = new PixelRect(57, 1040, 277, 1072);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            DefaultTaskbar,
            DefaultWorkArea,
            overlayWidth: 480,
            overlayHeight: 140,
            gapPx: gapPx);

        Assert.Equal(expectedTop, result.Top);
        Assert.Equal(expectedBottom, result.Bottom);
        Assert.Equal(gapPx, DefaultTaskbar.Top - result.Bottom);
    }

    [Fact]
    public void ComputeFallbackBarRect_WithStartButtonAt100PercentDpi_PlacesNextToStartButton()
    {
        var startButton = new PixelRect(0, 1032, 48, 1080);

        PixelRect result = OverlayLayoutCalculator.ComputeFallbackBarRect(
            startButton,
            DefaultTaskbar,
            dpiScale: 1.0);

        Assert.Equal(new PixelRect(50, 1040, 270, 1072), result);
        Assert.Equal(220, result.Width);
        Assert.Equal(32, result.Height);
    }

    [Fact]
    public void ComputeFallbackBarRect_WithEmptyStartButtonAt100PercentDpi_UsesTaskbarOffset()
    {
        var emptyStart = new PixelRect(0, 0, 0, 0);

        PixelRect result = OverlayLayoutCalculator.ComputeFallbackBarRect(
            emptyStart,
            DefaultTaskbar,
            dpiScale: 1.0);

        Assert.Equal(new PixelRect(57, 1040, 277, 1072), result);
    }

    [Fact]
    public void ComputeFallbackBarRect_WithStartButtonAt150PercentDpi_ScalesDimensionsAndGap()
    {
        var taskbar = new PixelRect(0, 1008, 1920, 1080);
        var startButton = new PixelRect(0, 1008, 72, 1080);

        PixelRect result = OverlayLayoutCalculator.ComputeFallbackBarRect(
            startButton,
            taskbar,
            dpiScale: 1.5);

        Assert.Equal(new PixelRect(75, 1020, 405, 1068), result);
        Assert.Equal(330, result.Width);
        Assert.Equal(48, result.Height);
    }

    [Fact]
    public void ComputeFallbackBarRect_WithEmptyStartButtonAt150PercentDpi_ScalesOffsetAndSize()
    {
        var taskbar = new PixelRect(100, 1008, 1920, 1080);
        var emptyStart = new PixelRect(0, 0, 0, 0);

        PixelRect result = OverlayLayoutCalculator.ComputeFallbackBarRect(
            emptyStart,
            taskbar,
            dpiScale: 1.5);

        Assert.Equal(new PixelRect(186, 1020, 516, 1068), result);
        Assert.Equal(330, result.Width);
        Assert.Equal(48, result.Height);
    }

    [Theory]
    [InlineData(1032, 1080, 1.0, 1040, 1072)]
    [InlineData(1020, 1080, 1.0, 1034, 1066)]
    [InlineData(1008, 1080, 1.5, 1020, 1068)]
    public void ComputeFallbackBarRect_CentersVerticallyInsideTaskbar(
        int taskbarTop,
        int taskbarBottom,
        double dpiScale,
        int expectedTop,
        int expectedBottom)
    {
        var taskbar = new PixelRect(0, taskbarTop, 1920, taskbarBottom);
        var startButton = new PixelRect(0, taskbarTop, 48, taskbarBottom);

        PixelRect result = OverlayLayoutCalculator.ComputeFallbackBarRect(
            startButton,
            taskbar,
            dpiScale);

        Assert.Equal(expectedTop, result.Top);
        Assert.Equal(expectedBottom, result.Bottom);
        Assert.Equal(result.Top - taskbar.Top, taskbar.Bottom - result.Bottom);
    }

    [Fact]
    public void IsWindowFullscreen_ExactMonitorMatch_ReturnsTrue()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);

        bool result = OverlayLayoutCalculator.IsWindowFullscreen(monitor, monitor);

        Assert.True(result);
    }

    [Fact]
    public void IsWindowFullscreen_WithinTolerance_ReturnsTrueAndOutsideReturnsFalse()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var insetWithinTolerance = new PixelRect(2, 2, 1918, 1078);
        var expandedBeyondMonitor = new PixelRect(-4, -4, 1924, 1084);
        var insetOutsideTolerance = new PixelRect(3, 0, 1920, 1080);

        Assert.True(OverlayLayoutCalculator.IsWindowFullscreen(insetWithinTolerance, monitor, tolerancePx: 2));
        Assert.True(OverlayLayoutCalculator.IsWindowFullscreen(expandedBeyondMonitor, monitor, tolerancePx: 2));
        Assert.False(OverlayLayoutCalculator.IsWindowFullscreen(insetOutsideTolerance, monitor, tolerancePx: 2));
    }

    [Fact]
    public void IsWindowFullscreen_NormalOrMaximizedWindow_ReturnsFalse()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var normalWindow = new PixelRect(120, 80, 1280, 800);
        var maximizedWindow = new PixelRect(0, 0, 1920, 1032);

        Assert.False(OverlayLayoutCalculator.IsWindowFullscreen(normalWindow, monitor));
        Assert.False(OverlayLayoutCalculator.IsWindowFullscreen(maximizedWindow, monitor));
    }

    [Fact]
    public void IsWindowFullscreen_EmptyRects_ReturnsFalse()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var empty = new PixelRect(0, 0, 0, 0);

        Assert.False(OverlayLayoutCalculator.IsWindowFullscreen(empty, monitor));
        Assert.False(OverlayLayoutCalculator.IsWindowFullscreen(monitor, empty));
        Assert.False(OverlayLayoutCalculator.IsWindowFullscreen(empty, empty));
    }

    [Theory]
    [InlineData(1.0, 150.0, 300.0, 450.0, 60.0)]
    [InlineData(1.25, 120.0, 240.0, 360.0, 48.0)]
    [InlineData(1.5, 100.0, 200.0, 300.0, 40.0)]
    public void PixelsToDips_ValidDpiScale_DividesCoordinatesAndDimensions(
        double dpiScale,
        double expectedLeft,
        double expectedTop,
        double expectedWidth,
        double expectedHeight)
    {
        var rect = new PixelRect(150, 300, 600, 360);

        (double left, double top, double width, double height) = OverlayLayoutCalculator.PixelsToDips(rect, dpiScale);

        Assert.Equal(expectedLeft, left, precision: 6);
        Assert.Equal(expectedTop, top, precision: 6);
        Assert.Equal(expectedWidth, width, precision: 6);
        Assert.Equal(expectedHeight, height, precision: 6);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.5)]
    [InlineData(0.05)]
    [InlineData(0.1)]
    public void PixelsToDips_InvalidOrTooSmallDpiScale_FallsBackToUnitScale(double invalidScale)
    {
        var rect = new PixelRect(100, 200, 340, 264);

        (double left, double top, double width, double height) = OverlayLayoutCalculator.PixelsToDips(rect, invalidScale);

        Assert.Equal(100.0, left, precision: 6);
        Assert.Equal(200.0, top, precision: 6);
        Assert.Equal(240.0, width, precision: 6);
        Assert.Equal(64.0, height, precision: 6);
    }

    [Fact]
    public void ComputeOverlayPosition_TopDockedTaskbar_PlacesBelowTaskbar()
    {
        var taskbar = new PixelRect(0, 0, 1920, 48);
        var workArea = new PixelRect(0, 48, 1920, 1080);
        var barRect = new PixelRect(57, 8, 277, 40);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            taskbar,
            workArea,
            overlayWidth: 480,
            overlayHeight: 140,
            gapPx: 8);

        Assert.Equal(new PixelRect(49, 56, 529, 196), result);
    }

    [Fact]
    public void ComputeOverlayPosition_LeftDockedTaskbar_PlacesToRightOfTaskbar()
    {
        var taskbar = new PixelRect(0, 0, 62, 1080);
        var workArea = new PixelRect(62, 0, 1920, 1080);
        var barRect = new PixelRect(8, 50, 54, 270);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            taskbar,
            workArea,
            overlayWidth: 480,
            overlayHeight: 140,
            gapPx: 8);

        Assert.Equal(new PixelRect(70, 42, 550, 182), result);
    }

    [Fact]
    public void ComputeOverlayPosition_RightDockedTaskbar_PlacesToLeftOfTaskbar()
    {
        var taskbar = new PixelRect(1858, 0, 1920, 1080);
        var workArea = new PixelRect(0, 0, 1858, 1080);
        var barRect = new PixelRect(1866, 50, 1912, 270);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            taskbar,
            workArea,
            overlayWidth: 480,
            overlayHeight: 140,
            gapPx: 8);

        Assert.Equal(new PixelRect(1370, 42, 1850, 182), result);
    }

    [Fact]
    public void ComputeOverlayPosition_AnchorAboveBarFalse_CentersInWorkArea()
    {
        var barRect = new PixelRect(57, 1040, 277, 1072);

        PixelRect result = OverlayLayoutCalculator.ComputeOverlayPosition(
            barRect,
            DefaultTaskbar,
            DefaultWorkArea,
            overlayWidth: 480,
            overlayHeight: 140,
            gapPx: 8,
            anchorAboveBar: false);

        Assert.Equal(new PixelRect(720, 446, 1200, 586), result);
    }
}
