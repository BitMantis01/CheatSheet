using CheatSheet.Core.Models;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfColorConverter = System.Windows.Media.ColorConverter;
using WpfColors = System.Windows.Media.Colors;
using WpfDoubleCollection = System.Windows.Media.DoubleCollection;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CheatSheet.App.UI;

internal static class SelectionBoxStyler
{
    private const byte SubtleFillAlpha = 0x1A;

    private static readonly WpfDoubleCollection SolidDashArray = CreateFrozenDashArray();
    private static readonly WpfDoubleCollection DashedDashArray = CreateFrozenDashArray(4.0, 3.0);
    private static readonly WpfDoubleCollection DottedDashArray = CreateFrozenDashArray(1.5, 2.5);
    private static readonly WpfSolidColorBrush DefaultOutlineBrush = CreateFrozenBrush(WpfColors.Black);

    public static void ApplySettings(WpfRectangle target, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(settings);

        WpfColor outlineColor = ParseOutlineColorOrDefault(settings.SelectionOutlineColor);
        WpfSolidColorBrush strokeBrush = outlineColor == WpfColors.Black
            ? DefaultOutlineBrush
            : CreateFrozenBrush(outlineColor);

        target.Stroke = strokeBrush;
        target.Fill = settings.SelectionFillEnabled
            ? CreateFrozenBrush(WpfColor.FromArgb(SubtleFillAlpha, outlineColor.R, outlineColor.G, outlineColor.B))
            : WpfBrushes.Transparent;

        target.StrokeThickness = double.IsFinite(settings.SelectionOutlineThickness)
            ? Math.Clamp(settings.SelectionOutlineThickness, AppSettings.MinSelectionThickness, AppSettings.MaxSelectionThickness)
            : 1.0;

        target.Opacity = double.IsFinite(settings.SelectionOutlineOpacity)
            ? Math.Clamp(settings.SelectionOutlineOpacity, AppSettings.MinSelectionOpacity, AppSettings.MaxSelectionOpacity)
            : 0.75;

        target.StrokeDashArray = GetDashArray(settings.SelectionOutlineStyle);
    }

    public static bool TryParseHexColor(string? rawColor, out WpfColor parsedColor)
    {
        parsedColor = WpfColors.Black;
        if (string.IsNullOrWhiteSpace(rawColor))
        {
            return false;
        }

        string trimmed = rawColor.Trim();
        if (!IsValidHexColorFormat(trimmed))
        {
            return false;
        }

        object? converted = WpfColorConverter.ConvertFromString(trimmed);
        if (converted is not WpfColor color)
        {
            return false;
        }

        parsedColor = color;
        return true;
    }

    public static WpfColor ParseOutlineColorOrDefault(string? rawColor) =>
        TryParseHexColor(rawColor, out WpfColor parsed) ? parsed : WpfColors.Black;

    private static bool IsValidHexColorFormat(string candidate)
    {
        if (!candidate.StartsWith('#'))
        {
            return false;
        }

        ReadOnlySpan<char> hexDigits = candidate.AsSpan(1);
        if (hexDigits.Length is not (3 or 6 or 8))
        {
            return false;
        }

        foreach (char ch in hexDigits)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static WpfDoubleCollection GetDashArray(SelectionOutlineStyle style) =>
        style switch
        {
            SelectionOutlineStyle.Solid => SolidDashArray,
            SelectionOutlineStyle.Dotted => DottedDashArray,
            _ => DashedDashArray
        };

    private static WpfDoubleCollection CreateFrozenDashArray(params double[] values)
    {
        var collection = new WpfDoubleCollection(values);
        collection.Freeze();
        return collection;
    }

    private static WpfSolidColorBrush CreateFrozenBrush(WpfColor color)
    {
        var brush = new WpfSolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
