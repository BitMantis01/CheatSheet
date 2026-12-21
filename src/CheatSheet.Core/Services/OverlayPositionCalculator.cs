using CheatSheet.Core.Models;

namespace CheatSheet.Core.Services;

public static class OverlayPositionCalculator
{
    public static ScreenPoint CalculatePosition(
        ScreenPoint cursor,
        OverlaySize overlaySize,
        ScreenBounds monitorWorkArea,
        int offsetX,
        int offsetY)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(overlaySize);
        ArgumentNullException.ThrowIfNull(monitorWorkArea);

        int x = CalculateAxisPosition(
            cursor.X,
            overlaySize.Width,
            monitorWorkArea.Left,
            monitorWorkArea.Right,
            offsetX);

        int y = CalculateAxisPosition(
            cursor.Y,
            overlaySize.Height,
            monitorWorkArea.Top,
            monitorWorkArea.Bottom,
            offsetY);

        return new ScreenPoint(x, y);
    }

    private static int CalculateAxisPosition(
        int cursorCoordinate,
        int overlayExtent,
        int areaStart,
        int areaEnd,
        int offset)
    {
        int clampedExtent = Math.Max(0, overlayExtent);
        int preferred = cursorCoordinate + offset;
        int candidate = preferred + clampedExtent > areaEnd
            ? cursorCoordinate - offset - clampedExtent
            : preferred;

        int maxStart = Math.Max(areaStart, areaEnd - clampedExtent);
        return Math.Clamp(candidate, areaStart, maxStart);
    }
}
