namespace CheatSheet.Core.Models;

public enum ReleaseNoteBlockKind
{
    Heading,
    Paragraph,
    BulletItem,
    CodeBlock,
    Divider
}

public enum ReleaseNoteInlineKind
{
    Text,
    Bold,
    Italic,
    Code,
    Link
}

public sealed record ReleaseNoteInline(
    ReleaseNoteInlineKind Kind,
    string Text,
    string Url = "");

public sealed record ReleaseNoteBlock(
    ReleaseNoteBlockKind Kind,
    IReadOnlyList<ReleaseNoteInline> Inlines,
    int Level = 0,
    string RawText = "");

public sealed record ReleaseNoteDocument(IReadOnlyList<ReleaseNoteBlock> Blocks)
{
    public bool IsEmpty => Blocks.Count == 0;
}
