using System.Collections.Immutable;

namespace ByteOracle.Editor.Model;

/// <summary>
/// Immutable rich-text document: a flat sequence of blocks (Notion-style). Nesting of lists is
/// expressed with <see cref="Block.Indent"/> rather than a tree, which keeps editing operations
/// and cross-block selection simple. Every edit produces a new document (cheap undo/redo).
/// </summary>
/// <remarks>
/// Storage format v1 is defined in <c>docs/editor-format.md</c>. Unknown block and mark types are
/// preserved on load and save so older builds never destroy content written by newer ones.
/// </remarks>
public sealed record EditorDocument(ImmutableList<Block> Blocks)
{
    public const int FormatVersion = 1;

    public static EditorDocument Empty { get; } = new([Block.Paragraph()]);

    public bool IsEmpty => Blocks.All(b => b.Type == BlockType.Paragraph && b.Inlines.All(i => i is TextRun { Text.Length: 0 }));
}

public static class BlockType
{
    public const string Paragraph = "paragraph";
    public const string Heading1 = "heading1";
    public const string Heading2 = "heading2";
    public const string Heading3 = "heading3";
    public const string BulletItem = "bullet";
    public const string NumberedItem = "numbered";
    public const string CheckItem = "check";
    public const string Quote = "quote";
    public const string Code = "code";
    public const string Callout = "callout";
    public const string Divider = "divider";
    public const string Image = "image";
    public const string Table = "table";

    public static bool IsListItem(string type) => type is BulletItem or NumberedItem or CheckItem;
}

/// <summary>A block-level node.</summary>
/// <param name="Id">Stable identifier used for selection anchors and diffing.</param>
/// <param name="Type">One of <see cref="BlockType"/>, or an unknown type preserved verbatim.</param>
/// <param name="Indent">Nesting depth for list items (0–8).</param>
/// <param name="Attributes">Type-specific attributes (e.g. <c>checked</c>, <c>language</c>, <c>fileId</c>).</param>
/// <param name="Inlines">Inline content. Empty for void blocks such as dividers and images.</param>
public sealed record Block(
    string Id,
    string Type,
    int Indent,
    ImmutableDictionary<string, string> Attributes,
    ImmutableList<Inline> Inlines)
{
    public const int MaxIndent = 8;

    public static Block Create(string type, params Inline[] inlines) =>
        new(NewId(), type, 0, ImmutableDictionary<string, string>.Empty, [.. inlines]);

    public static Block Paragraph(string text = "") => Create(BlockType.Paragraph, new TextRun(text, []));

    public string PlainText => string.Concat(Inlines.Select(i => i.PlainText));

    public static string NewId() => Guid.CreateVersion7().ToString("N")[..12];
}

/// <summary>Inline node inside a block.</summary>
public abstract record Inline
{
    public abstract string PlainText { get; }
}

/// <summary>A run of text sharing the same marks.</summary>
public sealed record TextRun(string Text, ImmutableList<Mark> Marks) : Inline
{
    public override string PlainText => Text;
}

/// <summary>
/// A reference to another ByteOracle record. Rendered as a chip and, from editor v2,
/// mirrored as a "mentioned in" relationship.
/// </summary>
public sealed record Mention(Guid ObjectId, string Label) : Inline
{
    public override string PlainText => Label;
}

/// <summary>An inline node of a type this build does not know; kept as raw JSON.</summary>
public sealed record UnknownInline(string Type, string RawJson) : Inline
{
    public override string PlainText => string.Empty;
}

/// <summary>Formatting applied to a <see cref="TextRun"/>.</summary>
public sealed record Mark(string Type, string? Value = null)
{
    public const string Bold = "bold";
    public const string Italic = "italic";
    public const string Underline = "underline";
    public const string Strike = "strike";
    public const string Code = "code";
    public const string Highlight = "highlight";
    public const string Link = "link";

    public static Mark LinkTo(string url) => new(Link, url);
}
