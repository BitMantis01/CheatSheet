using System.Text;
using CheatSheet.Core.Models;

namespace CheatSheet.Core.Services;

public static class ReleaseNotesMarkdownParser
{
    private const string CodeFencePrefix = "```";
    private const int MinHeadingLevel = 1;
    private const int MaxHeadingLevel = 3;
    private const int MaxRawHeadingHashes = 6;
    private const int MinBulletLevel = 0;
    private const int MaxBulletLevel = 2;
    private const int SpacesPerBulletLevel = 2;
    private const int MinDividerChars = 3;

    private static readonly ReleaseNoteDocument EmptyDocument =
        new(Array.Empty<ReleaseNoteBlock>());

    private static readonly string[] BulletPrefixes = ["- ", "* ", "+ ", "• "];

    public static ReleaseNoteDocument Parse(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return EmptyDocument;
        }

        string[] lines = NormalizeLineEndings(markdown).Split('\n');
        List<ReleaseNoteBlock> blocks = [];
        List<string> pendingParagraphLines = [];

        int index = 0;
        while (index < lines.Length)
        {
            string line = lines[index];

            if (string.IsNullOrWhiteSpace(line))
            {
                FlushParagraph(pendingParagraphLines, blocks);
                index++;
                continue;
            }

            if (IsCodeFenceLine(line))
            {
                FlushParagraph(pendingParagraphLines, blocks);
                blocks.Add(ReadCodeBlock(lines, ref index));
                continue;
            }

            if (TryParseHeading(line, out ReleaseNoteBlock headingBlock))
            {
                FlushParagraph(pendingParagraphLines, blocks);
                blocks.Add(headingBlock);
                index++;
                continue;
            }

            if (IsDividerLine(line))
            {
                FlushParagraph(pendingParagraphLines, blocks);
                blocks.Add(new ReleaseNoteBlock(
                    ReleaseNoteBlockKind.Divider,
                    Array.Empty<ReleaseNoteInline>()));
                index++;
                continue;
            }

            if (TryParseBulletItem(line, out ReleaseNoteBlock bulletBlock))
            {
                FlushParagraph(pendingParagraphLines, blocks);
                blocks.Add(bulletBlock);
                index++;
                continue;
            }

            pendingParagraphLines.Add(line.Trim());
            index++;
        }

        FlushParagraph(pendingParagraphLines, blocks);
        return blocks.Count == 0 ? EmptyDocument : new ReleaseNoteDocument(blocks);
    }

    private static string NormalizeLineEndings(string markdown) =>
        markdown.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');

    private static void FlushParagraph(
        List<string> pendingLines,
        List<ReleaseNoteBlock> blocks)
    {
        if (pendingLines.Count == 0)
        {
            return;
        }

        string joined = string.Join(' ', pendingLines);
        pendingLines.Clear();

        blocks.Add(new ReleaseNoteBlock(
            ReleaseNoteBlockKind.Paragraph,
            ParseInlines(joined)));
    }

    private static bool IsCodeFenceLine(string line) =>
        line.TrimStart().StartsWith(CodeFencePrefix, StringComparison.Ordinal);

    private static ReleaseNoteBlock ReadCodeBlock(string[] lines, ref int index)
    {
        index++;
        List<string> codeLines = [];

        while (index < lines.Length)
        {
            if (IsCodeFenceLine(lines[index]))
            {
                index++;
                break;
            }

            codeLines.Add(lines[index]);
            index++;
        }

        string rawText = string.Join('\n', codeLines);
        return new ReleaseNoteBlock(
            ReleaseNoteBlockKind.CodeBlock,
            Array.Empty<ReleaseNoteInline>(),
            RawText: rawText);
    }

    private static bool TryParseHeading(string line, out ReleaseNoteBlock block)
    {
        string trimmedStart = line.TrimStart();
        int hashCount = 0;
        while (hashCount < trimmedStart.Length && trimmedStart[hashCount] == '#')
        {
            hashCount++;
        }

        if (hashCount is 0 or > MaxRawHeadingHashes ||
            hashCount >= trimmedStart.Length ||
            !IsHorizontalWhitespace(trimmedStart[hashCount]))
        {
            block = default!;
            return false;
        }

        string content = StripTrailingHeadingHashes(trimmedStart[hashCount..].Trim());
        if (string.IsNullOrEmpty(content))
        {
            block = default!;
            return false;
        }

        int level = Math.Clamp(hashCount, MinHeadingLevel, MaxHeadingLevel);
        block = new ReleaseNoteBlock(
            ReleaseNoteBlockKind.Heading,
            ParseInlines(content),
            Level: level);
        return true;
    }

    private static string StripTrailingHeadingHashes(string headingText)
    {
        int end = headingText.Length;
        while (end > 0 && headingText[end - 1] == '#')
        {
            end--;
        }

        if (end == headingText.Length)
        {
            return headingText;
        }

        if (end == 0)
        {
            return string.Empty;
        }

        return IsHorizontalWhitespace(headingText[end - 1])
            ? headingText[..end].TrimEnd()
            : headingText;
    }

    private static bool IsDividerLine(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.Length < MinDividerChars)
        {
            return false;
        }

        char dividerChar = trimmed[0];
        if (dividerChar is not ('-' or '*' or '_'))
        {
            return false;
        }

        int charCount = 0;
        foreach (char character in trimmed)
        {
            if (character == dividerChar)
            {
                charCount++;
            }
            else if (!IsHorizontalWhitespace(character))
            {
                return false;
            }
        }

        return charCount >= MinDividerChars;
    }

    private static bool TryParseBulletItem(string line, out ReleaseNoteBlock block)
    {
        int indentColumns = CountLeadingIndentColumns(line, out int contentStart);
        ReadOnlySpan<char> remainder = line.AsSpan(contentStart);

        foreach (string prefix in BulletPrefixes)
        {
            if (!remainder.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            string itemText = remainder[prefix.Length..].ToString().Trim();
            int level = Math.Clamp(
                indentColumns / SpacesPerBulletLevel,
                MinBulletLevel,
                MaxBulletLevel);

            block = new ReleaseNoteBlock(
                ReleaseNoteBlockKind.BulletItem,
                ParseInlines(itemText),
                Level: level);
            return true;
        }

        block = default!;
        return false;
    }

    private static int CountLeadingIndentColumns(string line, out int firstNonIndentIndex)
    {
        int columns = 0;
        int index = 0;

        while (index < line.Length)
        {
            if (line[index] == ' ')
            {
                columns += 1;
                index++;
            }
            else if (line[index] == '\t')
            {
                columns += SpacesPerBulletLevel;
                index++;
            }
            else
            {
                break;
            }
        }

        firstNonIndentIndex = index;
        return columns;
    }

    private static IReadOnlyList<ReleaseNoteInline> ParseInlines(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Array.Empty<ReleaseNoteInline>();
        }

        List<ReleaseNoteInline> inlines = [];
        StringBuilder plainBuffer = new();
        int index = 0;

        while (index < text.Length)
        {
            if (TryReadInlineCode(text, index, out ReleaseNoteInline inline, out int nextIndex) ||
                TryReadMarkdownLink(text, index, out inline, out nextIndex) ||
                TryReadBold(text, index, out inline, out nextIndex) ||
                TryReadItalic(text, index, out inline, out nextIndex))
            {
                FlushPlainText(plainBuffer, inlines);
                inlines.Add(inline);
                index = nextIndex;
                continue;
            }

            if (StartsWithDoubleEmphasis(text, index))
            {
                plainBuffer.Append(text, index, 2);
                index += 2;
                continue;
            }

            plainBuffer.Append(text[index]);
            index++;
        }

        FlushPlainText(plainBuffer, inlines);
        return inlines;
    }

    private static void FlushPlainText(
        StringBuilder plainBuffer,
        List<ReleaseNoteInline> inlines)
    {
        if (plainBuffer.Length == 0)
        {
            return;
        }

        inlines.Add(new ReleaseNoteInline(
            ReleaseNoteInlineKind.Text,
            plainBuffer.ToString()));
        plainBuffer.Clear();
    }

    private static bool TryReadInlineCode(
        string text,
        int startIndex,
        out ReleaseNoteInline inline,
        out int nextIndex)
    {
        if (text[startIndex] != '`')
        {
            inline = default!;
            nextIndex = startIndex;
            return false;
        }

        int closingIndex = text.IndexOf('`', startIndex + 1);
        if (closingIndex <= startIndex + 1)
        {
            inline = default!;
            nextIndex = startIndex;
            return false;
        }

        string code = text[(startIndex + 1)..closingIndex];
        inline = new ReleaseNoteInline(ReleaseNoteInlineKind.Code, code);
        nextIndex = closingIndex + 1;
        return true;
    }

    private static bool TryReadMarkdownLink(
        string text,
        int startIndex,
        out ReleaseNoteInline inline,
        out int nextIndex)
    {
        if (text[startIndex] != '[')
        {
            inline = default!;
            nextIndex = startIndex;
            return false;
        }

        int labelEnd = text.IndexOf(']', startIndex + 1);
        if (labelEnd <= startIndex + 1 ||
            labelEnd + 1 >= text.Length ||
            text[labelEnd + 1] != '(')
        {
            inline = default!;
            nextIndex = startIndex;
            return false;
        }

        int urlStart = labelEnd + 2;
        int urlEnd = text.IndexOf(')', urlStart);
        if (urlEnd < 0)
        {
            inline = default!;
            nextIndex = startIndex;
            return false;
        }

        string label = text[(startIndex + 1)..labelEnd];
        string url = text[urlStart..urlEnd].Trim();

        if (!IsSafeHttpUrl(url))
        {
            string rawText = text[startIndex..(urlEnd + 1)];
            inline = new ReleaseNoteInline(ReleaseNoteInlineKind.Text, rawText);
            nextIndex = urlEnd + 1;
            return true;
        }

        inline = new ReleaseNoteInline(ReleaseNoteInlineKind.Link, label, url);
        nextIndex = urlEnd + 1;
        return true;
    }

    private static bool TryReadBold(
        string text,
        int startIndex,
        out ReleaseNoteInline inline,
        out int nextIndex)
    {
        if (!StartsWithDoubleEmphasis(text, startIndex) ||
            startIndex + 2 >= text.Length ||
            char.IsWhiteSpace(text[startIndex + 2]))
        {
            inline = default!;
            nextIndex = startIndex;
            return false;
        }

        string marker = text[startIndex..(startIndex + 2)];
        int closingIndex = text.IndexOf(marker, startIndex + 2, StringComparison.Ordinal);
        if (closingIndex <= startIndex + 2 || char.IsWhiteSpace(text[closingIndex - 1]))
        {
            inline = default!;
            nextIndex = startIndex;
            return false;
        }

        string boldText = text[(startIndex + 2)..closingIndex];
        inline = new ReleaseNoteInline(ReleaseNoteInlineKind.Bold, boldText);
        nextIndex = closingIndex + 2;
        return true;
    }

    private static bool TryReadItalic(
        string text,
        int startIndex,
        out ReleaseNoteInline inline,
        out int nextIndex)
    {
        if (text[startIndex] != '*' ||
            startIndex + 1 >= text.Length ||
            text[startIndex + 1] == '*' ||
            char.IsWhiteSpace(text[startIndex + 1]))
        {
            inline = default!;
            nextIndex = startIndex;
            return false;
        }

        int closingIndex = FindClosingItalicAsterisk(text, startIndex + 1);
        if (closingIndex <= startIndex + 1)
        {
            inline = default!;
            nextIndex = startIndex;
            return false;
        }

        string italicText = text[(startIndex + 1)..closingIndex];
        inline = new ReleaseNoteInline(ReleaseNoteInlineKind.Italic, italicText);
        nextIndex = closingIndex + 1;
        return true;
    }

    private static int FindClosingItalicAsterisk(string text, int searchStart)
    {
        int index = searchStart;
        while (index < text.Length)
        {
            int asteriskIndex = text.IndexOf('*', index);
            if (asteriskIndex < 0)
            {
                return -1;
            }

            bool precededByAsterisk = asteriskIndex > searchStart && text[asteriskIndex - 1] == '*';
            bool followedByAsterisk = asteriskIndex + 1 < text.Length && text[asteriskIndex + 1] == '*';
            bool precededByWhitespace = char.IsWhiteSpace(text[asteriskIndex - 1]);

            if (!precededByAsterisk && !followedByAsterisk && !precededByWhitespace)
            {
                return asteriskIndex;
            }

            index = asteriskIndex + 1;
        }

        return -1;
    }

    private static bool StartsWithDoubleEmphasis(string text, int index)
    {
        if (index + 1 >= text.Length)
        {
            return false;
        }

        char current = text[index];
        return (current == '*' || current == '_') && text[index + 1] == current;
    }

    private static bool IsSafeHttpUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
        (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));

    private static bool IsHorizontalWhitespace(char character) =>
        character is ' ' or '\t';
}
