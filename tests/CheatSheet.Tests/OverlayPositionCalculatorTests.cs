using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class OverlayPositionCalculatorTests
{
    private static readonly ScreenBounds PrimaryMonitor = new(0, 0, 1920, 1080);
    private static readonly OverlaySize StandardOverlay = new(360, 180);

    [Fact]
    public void CalculatePosition_WithinWorkArea_PlacesAtCursorPlusOffset()
    {
        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(400, 300),
            StandardOverlay,
            PrimaryMonitor,
            offsetX: 18,
            offsetY: 20);

        Assert.Equal(new ScreenPoint(418, 320), result);
    }

    [Fact]
    public void CalculatePosition_ExactRightAndBottomBoundary_DoesNotFlip()
    {
        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(1920 - 360 - 18, 1080 - 180 - 18),
            StandardOverlay,
            PrimaryMonitor,
            offsetX: 18,
            offsetY: 18);

        Assert.Equal(new ScreenPoint(1560, 900), result);
    }

    [Fact]
    public void CalculatePosition_OverflowingRightEdge_FlipsLeftOfCursor()
    {
        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(1700, 300),
            StandardOverlay,
            PrimaryMonitor,
            offsetX: 18,
            offsetY: 18);

        Assert.Equal(new ScreenPoint(1700 - 18 - 360, 318), result);
    }

    [Fact]
    public void CalculatePosition_OverflowingBottomEdge_FlipsAboveCursor()
    {
        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(400, 980),
            StandardOverlay,
            PrimaryMonitor,
            offsetX: 18,
            offsetY: 18);

        Assert.Equal(new ScreenPoint(418, 980 - 18 - 180), result);
    }

    [Fact]
    public void CalculatePosition_BottomRightCorner_FlipsBothAxes()
    {
        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(1900, 1060),
            StandardOverlay,
            PrimaryMonitor,
            offsetX: 18,
            offsetY: 18);

        Assert.Equal(new ScreenPoint(1900 - 18 - 360, 1060 - 18 - 180), result);
    }

    [Fact]
    public void CalculatePosition_NarrowMonitorFlipWouldUnderflow_ClampsToWorkAreaOrigin()
    {
        ScreenBounds narrowMonitor = new(100, 50, 400, 220);

        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(250, 150),
            StandardOverlay,
            narrowMonitor,
            offsetX: 18,
            offsetY: 18);

        Assert.Equal(new ScreenPoint(100, 50), result);
    }

    [Fact]
    public void CalculatePosition_OverlayLargerThanMonitor_ClampsToTopLeftOfMonitor()
    {
        ScreenBounds smallMonitor = new(100, 50, 200, 100);

        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(150, 80),
            StandardOverlay,
            smallMonitor,
            offsetX: 18,
            offsetY: 18);

        Assert.Equal(new ScreenPoint(100, 50), result);
    }

    [Fact]
    public void CalculatePosition_NegativeMultiMonitorCoordinates_PlacesNormallyInsideLeftMonitor()
    {
        ScreenBounds leftMonitor = new(-1920, -200, 1920, 1080);

        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(-1200, -50),
            StandardOverlay,
            leftMonitor,
            offsetX: 18,
            offsetY: 18);

        Assert.Equal(new ScreenPoint(-1182, -32), result);
    }

    [Fact]
    public void CalculatePosition_NegativeMultiMonitorNearZeroBoundary_FlipsLeftInsideLeftMonitor()
    {
        ScreenBounds leftMonitor = new(-1920, -1080, 1920, 1080);

        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(-100, -50),
            StandardOverlay,
            leftMonitor,
            offsetX: 18,
            offsetY: 18);

        Assert.Equal(new ScreenPoint(-100 - 18 - 360, -50 - 18 - 180), result);
    }

    [Fact]
    public void CalculatePosition_NegativeMultiMonitorCursorOutsideLeftEdge_ClampsToLeftEdge()
    {
        ScreenBounds leftMonitor = new(-1920, 0, 1920, 1080);

        ScreenPoint result = OverlayPositionCalculator.CalculatePosition(
            new ScreenPoint(-1950, -30),
            StandardOverlay,
            leftMonitor,
            offsetX: 10,
            offsetY: 10);

        Assert.Equal(new ScreenPoint(-1920, 0), result);
    }
}
