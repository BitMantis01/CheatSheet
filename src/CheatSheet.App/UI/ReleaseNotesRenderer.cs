using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfCursors = System.Windows.Input.Cursors;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CheatSheet.App.UI;

internal static class ReleaseNotesRenderer
{
    private static readonly WpfFontFamily UiFont = new("Segoe UI");
    private static readonly WpfFontFamily MonoFont = new("Consolas");

    private static readonly WpfBrush HeadingPrimaryBrush = CreateFrozenBrush(0xF1, 0xF5, 0xF9);
    private static readonly WpfBrush BodyBrush = CreateFrozenBrush(0xCB, 0xD5, 0xE1);
    private static readonly WpfBrush MutedBrush = CreateFrozenBrush(0x64, 0x74, 0x8B);
    private static readonly WpfBrush AccentBrush = CreateFrozenBrush(0x2D, 0xD4, 0xBF);
    private static readonly WpfBrush AccentHoverBrush = CreateFrozenBrush(0x5E, 0xEA, 0xD4);
    private static readonly WpfBrush CodeChipBgBrush = CreateFrozenBrush(0x1A, 0x22, 0x2E);
    private static readonly WpfBrush CodeChipBorderBrush = CreateFrozenBrush(0x26, 0x31, 0x42);
    private static readonly WpfBrush CodeChipFgBrush = CreateFrozenBrush(0x5E, 0xEA, 0xD4);
    private static readonly WpfBrush CodeBlockBgBrush = CreateFrozenBrush(0x10, 0x14, 0x1C);
    private static readonly WpfBrush CodeBlockBorderBrush = CreateFrozenBrush(0x1E, 0x26, 0x33);
    private static readonly WpfBrush CodeBlockFgBrush = CreateFrozenBrush(0xD6, 0xDE, 0xEB);
    private static readonly WpfBrush DividerBrush = CreateFrozenBrush(0x1C, 0x22, 0x2D);

    public static FrameworkElement Render(string? markdown, Action<string>? onLinkOpenError = null)
    {
        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);
        return RenderDocument(document, onLinkOpenError);
    }

    public static FrameworkElement RenderDocument(
        ReleaseNoteDocument document,
        Action<string>? onLinkOpenError = null)
    {
        var panel = new StackPanel
        {
            Orientation = WpfOrientation.Vertical
        };

        if (document.IsEmpty)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "No release notes provided for this version.",
                FontFamily = UiFont,
                FontSize = 12.5,
                FontStyle = FontStyles.Italic,
                Foreground = MutedBrush
            });
            return panel;
        }

        for (int index = 0; index < document.Blocks.Count; index++)
        {
            ReleaseNoteBlock block = document.Blocks[index];
            bool isFirst = index == 0;
            FrameworkElement element = BuildBlockElement(block, isFirst, onLinkOpenError);
            panel.Children.Add(element);
        }

        return panel;
    }

    private static FrameworkElement BuildBlockElement(
        ReleaseNoteBlock block,
        bool isFirst,
        Action<string>? onLinkOpenError) =>
        block.Kind switch
        {
            ReleaseNoteBlockKind.Heading => BuildHeading(block, isFirst, onLinkOpenError),
            ReleaseNoteBlockKind.BulletItem => BuildBulletItem(block, onLinkOpenError),
            ReleaseNoteBlockKind.CodeBlock => BuildCodeBlock(block),
            ReleaseNoteBlockKind.Divider => BuildDivider(),
            _ => BuildParagraph(block, onLinkOpenError)
        };

    private static FrameworkElement BuildHeading(
        ReleaseNoteBlock block,
        bool isFirst,
        Action<string>? onLinkOpenError)
    {
        (double fontSize, double topMargin, double bottomMargin) = block.Level switch
        {
            1 => (16.5, isFirst ? 0 : 18, 8),
            2 => (14.5, isFirst ? 0 : 16, 6),
            _ => (13.0, isFirst ? 0 : 12, 4)
        };

        var textBlock = CreateStyledTextBlock(fontSize, FontWeights.SemiBold, HeadingPrimaryBrush, lineHeight: fontSize + 6);
        AppendInlines(textBlock.Inlines, block.Inlines, fontSize - 1.5, onLinkOpenError);

        if (block.Level == 1)
        {
            var stack = new StackPanel
            {
                Margin = new Thickness(0, topMargin, 0, bottomMargin)
            };
            stack.Children.Add(textBlock);
            stack.Children.Add(new Border
            {
                Height = 1,
                Background = DividerBrush,
                Margin = new Thickness(0, 6, 0, 0)
            });
            return stack;
        }

        textBlock.Margin = new Thickness(0, topMargin, 0, bottomMargin);
        return textBlock;
    }

    private static FrameworkElement BuildParagraph(
        ReleaseNoteBlock block,
        Action<string>? onLinkOpenError)
    {
        var textBlock = CreateStyledTextBlock(12.5, FontWeights.Normal, BodyBrush, lineHeight: 19.5);
        textBlock.Margin = new Thickness(0, 0, 0, 8);
        AppendInlines(textBlock.Inlines, block.Inlines, 11.5, onLinkOpenError);
        return textBlock;
    }

    private static FrameworkElement BuildBulletItem(
        ReleaseNoteBlock block,
        Action<string>? onLinkOpenError)
    {
        double leftIndent = Math.Clamp(block.Level, 0, 2) * 18.0;
        var grid = new Grid
        {
            Margin = new Thickness(leftIndent, 0, 0, 5)
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        double dotSize = block.Level == 0 ? 4.5 : 4.0;
        FrameworkElement bulletMarker = block.Level == 0
            ? new System.Windows.Shapes.Ellipse
            {
                Width = dotSize,
                Height = dotSize,
                Fill = AccentBrush,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Margin = new Thickness(3, 7.5, 0, 0)
            }
            : new System.Windows.Shapes.Ellipse
            {
                Width = dotSize,
                Height = dotSize,
                Stroke = AccentBrush,
                StrokeThickness = 1.0,
                Fill = System.Windows.Media.Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Margin = new Thickness(3, 7.5, 0, 0)
            };

        Grid.SetColumn(bulletMarker, 0);
        grid.Children.Add(bulletMarker);

        var textBlock = CreateStyledTextBlock(12.5, FontWeights.Normal, BodyBrush, lineHeight: 19.0);
        AppendInlines(textBlock.Inlines, block.Inlines, 11.5, onLinkOpenError);
        Grid.SetColumn(textBlock, 1);
        grid.Children.Add(textBlock);

        return grid;
    }

    private static FrameworkElement BuildCodeBlock(ReleaseNoteBlock block)
    {
        var codeBox = new System.Windows.Controls.TextBox
        {
            Text = block.RawText,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = MonoFont,
            FontSize = 11.5,
            Foreground = CodeBlockFgBrush,
            TextWrapping = TextWrapping.NoWrap,
            Padding = new Thickness(0),
            FocusVisualStyle = null
        };

        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = codeBox
        };

        return new Border
        {
            Background = CodeBlockBgBrush,
            BorderBrush = CodeBlockBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 4, 0, 10),
            Child = scroller
        };
    }

    private static FrameworkElement BuildDivider() =>
        new Border
        {
            Height = 1,
            Background = DividerBrush,
            Margin = new Thickness(0, 12, 0, 12)
        };

    private static TextBlock CreateStyledTextBlock(
        double fontSize,
        FontWeight fontWeight,
        WpfBrush foreground,
        double lineHeight) =>
        new()
        {
            FontFamily = UiFont,
            FontSize = fontSize,
            FontWeight = fontWeight,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = lineHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
        };

    private static void AppendInlines(
        InlineCollection target,
        IReadOnlyList<ReleaseNoteInline> inlines,
        double codeFontSize,
        Action<string>? onLinkOpenError)
    {
        foreach (ReleaseNoteInline inline in inlines)
        {
            switch (inline.Kind)
            {
                case ReleaseNoteInlineKind.Bold:
                    target.Add(new Run(inline.Text)
                    {
                        FontWeight = FontWeights.SemiBold,
                        Foreground = HeadingPrimaryBrush
                    });
                    break;

                case ReleaseNoteInlineKind.Italic:
                    target.Add(new Run(inline.Text)
                    {
                        FontStyle = FontStyles.Italic
                    });
                    break;

                case ReleaseNoteInlineKind.Code:
                    target.Add(BuildInlineCodeChip(inline.Text, codeFontSize));
                    break;

                case ReleaseNoteInlineKind.Link:
                    target.Add(BuildHyperlink(inline.Text, inline.Url, onLinkOpenError));
                    break;

                default:
                    target.Add(new Run(inline.Text));
                    break;
            }
        }
    }

    private static InlineUIContainer BuildInlineCodeChip(string codeText, double fontSize)
    {
        var chip = new Border
        {
            Background = CodeChipBgBrush,
            BorderBrush = CodeChipBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4.5, 0.5, 4.5, 0.5),
            Margin = new Thickness(1, 0, 1, 0),
            SnapsToDevicePixels = true,
            Child = new TextBlock
            {
                Text = codeText,
                FontFamily = MonoFont,
                FontSize = Math.Max(10.5, fontSize),
                Foreground = CodeChipFgBrush,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        return new InlineUIContainer(chip)
        {
            BaselineAlignment = BaselineAlignment.Center
        };
    }

    private static Hyperlink BuildHyperlink(
        string label,
        string url,
        Action<string>? onLinkOpenError)
    {
        var hyperlink = new Hyperlink(new Run(label))
        {
            Foreground = AccentBrush,
            TextDecorations = null,
            Cursor = WpfCursors.Hand,
            ToolTip = url
        };

        hyperlink.MouseEnter += (_, _) =>
        {
            hyperlink.Foreground = AccentHoverBrush;
            hyperlink.TextDecorations = TextDecorations.Underline;
        };
        hyperlink.MouseLeave += (_, _) =>
        {
            hyperlink.Foreground = AccentBrush;
            hyperlink.TextDecorations = null;
        };

        if (IsSafeHttpUrl(url))
        {
            hyperlink.Click += (_, _) => TryOpenUrl(url, onLinkOpenError);
        }

        return hyperlink;
    }

    private static bool IsSafeHttpUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
        && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase));

    private static void TryOpenUrl(string url, Action<string>? onLinkOpenError)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            onLinkOpenError?.Invoke(ex.Message);
        }
    }

    private static WpfSolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new WpfSolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
