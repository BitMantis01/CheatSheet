using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class ReleaseNotesMarkdownParserTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t\n  ")]
    public void Parse_NullOrWhitespaceInput_ReturnsEmptyDocument(string? markdown)
    {
        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        Assert.True(document.IsEmpty);
        Assert.Empty(document.Blocks);
    }

    [Theory]
    [InlineData("# Title", 1, "Title")]
    [InlineData("## What's New", 2, "What's New")]
    [InlineData("### Details", 3, "Details")]
    [InlineData("#### Clamped Deep Heading", 3, "Clamped Deep Heading")]
    [InlineData("## Trailing Hashes ##", 2, "Trailing Hashes")]
    [InlineData("## C#", 2, "C#")]
    public void Parse_AtxHeadings_MapsLevelAndStripsTrailingHashes(
        string markdown,
        int expectedLevel,
        string expectedText)
    {
        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        ReleaseNoteBlock block = Assert.Single(document.Blocks);
        Assert.Equal(ReleaseNoteBlockKind.Heading, block.Kind);
        Assert.Equal(expectedLevel, block.Level);
        Assert.Equal(expectedText, Assert.Single(block.Inlines).Text);
    }

    [Fact]
    public void Parse_HeadingWithoutSpaceAfterHash_TreatsAsParagraph()
    {
        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse("#hashtag release");

        ReleaseNoteBlock block = Assert.Single(document.Blocks);
        Assert.Equal(ReleaseNoteBlockKind.Paragraph, block.Kind);
        Assert.Equal("#hashtag release", Assert.Single(block.Inlines).Text);
    }

    [Fact]
    public void Parse_ConsecutivePlainLines_JoinsIntoSingleParagraph()
    {
        const string markdown = "First line\r\nsecond line\rthird line\n\nSecond paragraph.";

        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        Assert.Equal(2, document.Blocks.Count);
        Assert.Equal(ReleaseNoteBlockKind.Paragraph, document.Blocks[0].Kind);
        Assert.Equal("First line second line third line", Assert.Single(document.Blocks[0].Inlines).Text);
        Assert.Equal("Second paragraph.", Assert.Single(document.Blocks[1].Inlines).Text);
    }

    [Fact]
    public void Parse_FlatAndNestedBullets_AssignsClampedNestingLevels()
    {
        const string markdown = """
            - Dash item
            * Star item
            + Plus item
            • Bullet item
              - Nested level one
                - Nested level two
                  - Clamped to level two
            """;

        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        Assert.Equal(7, document.Blocks.Count);
        Assert.All(document.Blocks, block => Assert.Equal(ReleaseNoteBlockKind.BulletItem, block.Kind));
        Assert.Equal([0, 0, 0, 0, 1, 2, 2], document.Blocks.Select(block => block.Level));
        Assert.Equal("Dash item", Assert.Single(document.Blocks[0].Inlines).Text);
        Assert.Equal("Bullet item", Assert.Single(document.Blocks[3].Inlines).Text);
        Assert.Equal("Nested level one", Assert.Single(document.Blocks[4].Inlines).Text);
        Assert.Equal("Nested level two", Assert.Single(document.Blocks[5].Inlines).Text);
        Assert.Equal("Clamped to level two", Assert.Single(document.Blocks[6].Inlines).Text);
    }

    [Fact]
    public void Parse_InlineFormatting_ParsesBoldItalicCodeAndLinksInOrder()
    {
        const string markdown =
            "Added **bold**, __underlined__, *italic*, `CheatSheet.exe`, and [Release](https://github.com/BitMantis01/CheatSheet/releases/tag/v1.0.1).";

        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        ReleaseNoteBlock block = Assert.Single(document.Blocks);
        Assert.Equal(
            [
                new ReleaseNoteInline(ReleaseNoteInlineKind.Text, "Added "),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Bold, "bold"),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Text, ", "),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Bold, "underlined"),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Text, ", "),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Italic, "italic"),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Text, ", "),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Code, "CheatSheet.exe"),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Text, ", and "),
                new ReleaseNoteInline(
                    ReleaseNoteInlineKind.Link,
                    "Release",
                    "https://github.com/BitMantis01/CheatSheet/releases/tag/v1.0.1"),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Text, ".")
            ],
            block.Inlines);
    }

    [Fact]
    public void Parse_HttpLink_IsAllowed()
    {
        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse("[Docs](http://example.com/docs)");

        ReleaseNoteInline inline = Assert.Single(Assert.Single(document.Blocks).Inlines);
        Assert.Equal(ReleaseNoteInlineKind.Link, inline.Kind);
        Assert.Equal("Docs", inline.Text);
        Assert.Equal("http://example.com/docs", inline.Url);
    }

    [Theory]
    [InlineData("[Click](javascript:alert(1))")]
    [InlineData("[Data](data:text/html,hello)")]
    [InlineData("[Local](file:///C:/Windows/System32/cmd.exe)")]
    [InlineData("[Relative](/releases/v1.0.1)")]
    public void Parse_UnsafeOrNonHttpLinks_DegradeToPlainText(string markdown)
    {
        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        ReleaseNoteBlock block = Assert.Single(document.Blocks);
        Assert.DoesNotContain(block.Inlines, inline => inline.Kind == ReleaseNoteInlineKind.Link);
        Assert.Equal(markdown, string.Concat(block.Inlines.Select(inline => inline.Text)));
    }

    [Fact]
    public void Parse_FencedCodeBlock_PreservesLinesVerbatim()
    {
        const string markdown = """
            ```powershell
              Get-FileHash .\CheatSheet.exe -Algorithm SHA256
            # comment stays verbatim
            ```
            """;

        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        ReleaseNoteBlock block = Assert.Single(document.Blocks);
        Assert.Equal(ReleaseNoteBlockKind.CodeBlock, block.Kind);
        Assert.Equal(
            "  Get-FileHash .\\CheatSheet.exe -Algorithm SHA256\n# comment stays verbatim",
            block.RawText);
    }

    [Theory]
    [InlineData("---")]
    [InlineData("***")]
    [InlineData("___")]
    [InlineData("-----")]
    [InlineData("- - -")]
    public void Parse_HorizontalDividers_ProducesDividerBlock(string markdown)
    {
        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        ReleaseNoteBlock block = Assert.Single(document.Blocks);
        Assert.Equal(ReleaseNoteBlockKind.Divider, block.Kind);
    }

    [Theory]
    [InlineData("Unclosed **bold marker")]
    [InlineData("Unclosed __double underscore")]
    [InlineData("Unclosed *italic marker")]
    [InlineData("Unclosed `code span")]
    [InlineData("Broken [link](https://example.com")]
    [InlineData("Math 2 * 3 * 4 stays plain")]
    public void Parse_UnclosedOrSpacedMarkers_DegradesGracefullyToPlainText(string markdown)
    {
        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        ReleaseNoteBlock block = Assert.Single(document.Blocks);
        Assert.Equal(ReleaseNoteBlockKind.Paragraph, block.Kind);
        Assert.All(block.Inlines, inline => Assert.Equal(ReleaseNoteInlineKind.Text, inline.Kind));
        Assert.Equal(markdown, string.Concat(block.Inlines.Select(inline => inline.Text)));
    }

    [Fact]
    public void Parse_UnclosedCodeFence_PreservesRemainingLinesAsCodeBlock()
    {
        const string markdown = "```\n132020e5f45eae31042996bff32bcf007e495aade5bac862418f7114cb850384  CheatSheet.exe";

        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        ReleaseNoteBlock block = Assert.Single(document.Blocks);
        Assert.Equal(ReleaseNoteBlockKind.CodeBlock, block.Kind);
        Assert.Equal(
            "132020e5f45eae31042996bff32bcf007e495aade5bac862418f7114cb850384  CheatSheet.exe",
            block.RawText);
    }

    [Fact]
    public void Parse_InlineCode_DoesNotInterpretNestedMarkdownMarkers()
    {
        ReleaseNoteDocument document =
            ReleaseNotesMarkdownParser.Parse("Use `**not bold** and [x](https://a.com)`.");

        ReleaseNoteBlock block = Assert.Single(document.Blocks);
        Assert.Equal(
            [
                new ReleaseNoteInline(ReleaseNoteInlineKind.Text, "Use "),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Code, "**not bold** and [x](https://a.com)"),
                new ReleaseNoteInline(ReleaseNoteInlineKind.Text, ".")
            ],
            block.Inlines);
    }

    [Fact]
    public void Parse_RealisticCheatSheetV101ReleaseNotes_ParsesAllBlockTypes()
    {
        const string markdown = """
            # CheatSheet v1.0.1

            Introduces the new **Minimalist Viewfinder Crop + Stacked Sheets** icon
            across the desktop app and docs.

            ## What's Changed
            - Embedded multi-size icon in `CheatSheet.exe` (`16`–`256` px)
              - Updated taskbar, window chrome, and system tray icons
              - Refreshed *README.md* hero branding
            - Verified release checksum with [GitHub Releases](https://github.com/BitMantis01/CheatSheet/releases/tag/v1.0.1)

            ---

            ### SHA-256
            ```text
            132020e5f45eae31042996bff32bcf007e495aade5bac862418f7114cb850384  CheatSheet.exe
            ```
            """;

        ReleaseNoteDocument document = ReleaseNotesMarkdownParser.Parse(markdown);

        Assert.Equal(
            [
                ReleaseNoteBlockKind.Heading,
                ReleaseNoteBlockKind.Paragraph,
                ReleaseNoteBlockKind.Heading,
                ReleaseNoteBlockKind.BulletItem,
                ReleaseNoteBlockKind.BulletItem,
                ReleaseNoteBlockKind.BulletItem,
                ReleaseNoteBlockKind.BulletItem,
                ReleaseNoteBlockKind.Divider,
                ReleaseNoteBlockKind.Heading,
                ReleaseNoteBlockKind.CodeBlock
            ],
            document.Blocks.Select(block => block.Kind));
        Assert.Equal(1, document.Blocks[0].Level);
        Assert.Equal(2, document.Blocks[2].Level);
        Assert.Equal(0, document.Blocks[3].Level);
        Assert.Equal(1, document.Blocks[4].Level);
        Assert.Equal(1, document.Blocks[5].Level);
        Assert.Equal(3, document.Blocks[8].Level);
        Assert.Contains(
            document.Blocks[6].Inlines,
            inline => inline.Kind == ReleaseNoteInlineKind.Link &&
                      inline.Url == "https://github.com/BitMantis01/CheatSheet/releases/tag/v1.0.1");
        Assert.Equal(
            "132020e5f45eae31042996bff32bcf007e495aade5bac862418f7114cb850384  CheatSheet.exe",
            document.Blocks[9].RawText);
    }
}
