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

    /// <summary>Text in offset space: atomic inlines appear as U+FFFC (one unit each).</summary>
    public string Text => string.Concat(Inlines.Select(i => i is TextRun run ? run.Text : Inline.ObjectReplacement));

    /// <summary>Length in offset space.</summary>
    public int Length => Inlines.Sum(i => i.Length);

    /// <summary>Divider, image and table blocks hold no inline text; the caret steps over them as a unit.</summary>
    public bool IsVoid => Type is BlockType.Divider or BlockType.Image or BlockType.Table;

    public static string NewId() => Guid.CreateVersion7().ToString("N")[..12];
}

/// <summary>Inline node inside a block.</summary>
public abstract record Inline
{
    /// <summary>Stand-in character for atomic inlines in a block's offset-space text.</summary>
    public const string ObjectReplacement = "\uFFFC";

    public abstract string PlainText { get; }

    /// <summary>Units this inline occupies in offset space.</summary>
    public virtual int Length => 1;
}

/// <summary>A run of text sharing the same marks.</summary>
public sealed record TextRun(string Text, ImmutableList<Mark> Marks) : Inline
{
    public override string PlainText => Text;

    public override int Length => Text.Length;

    public bool HasMark(string type) => Marks.Any(m => m.Type == type);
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

/// <summary>
/// Image blocks: <c>attrs.fileId</c> points to a file in the vault (the picture itself stays encrypted there),
/// <c>attrs.caption</c> is shown below it.
/// </summary>
public static class ImageBlock
{
    public const string FileId = "fileId";
    public const string Caption = "caption";

    public static Block Create(Guid fileId, string caption) => Block.Create(BlockType.Image) with
    {
        Attributes = ImmutableDictionary<string, string>.Empty.Add(FileId, fileId.ToString("D")).Add(Caption, caption),
    };

    public static Guid? FileOf(Block block) =>
        block.Type == BlockType.Image && block.Attributes.TryGetValue(FileId, out var id) && Guid.TryParse(id, out var g) ? g : null;

    public static string CaptionOf(Block block) => block.Attributes.GetValueOrDefault(Caption) ?? string.Empty;
}

/// <summary>
/// Table blocks keep their cells as plain text in <c>attrs.cells</c> (a JSON array of rows); the first row is the header.
/// </summary>
public static class TableBlock
{
    public const string Cells = "cells";
    public const int MaxRows = 200;
    public const int MaxColumns = 12;

    public static Block Create(int rows, int columns) =>
        With(Block.Create(BlockType.Table), [.. Enumerable.Range(0, rows).Select(_ => Enumerable.Repeat(string.Empty, columns).ToList())]);

    /// <summary>The cells as a rectangular grid (short rows are padded).</summary>
    public static List<List<string>> CellsOf(Block block)
    {
        List<List<string>> rows = [];
        if (block.Attributes.TryGetValue(Cells, out var json))
        {
            try
            {
                rows = System.Text.Json.JsonSerializer.Deserialize<List<List<string>>>(json) ?? [];
            }
            catch (System.Text.Json.JsonException)
            {
                rows = [];
            }
        }

        if (rows.Count == 0)
        {
            rows.Add([string.Empty]);
        }

        var width = Math.Max(1, rows.Max(r => r.Count));
        foreach (var row in rows)
        {
            while (row.Count < width)
            {
                row.Add(string.Empty);
            }
        }

        return rows;
    }

    public static Block With(Block block, IReadOnlyList<IReadOnlyList<string>> cells) => block with
    {
        Attributes = block.Attributes.SetItem(Cells, System.Text.Json.JsonSerializer.Serialize(
            cells.Take(MaxRows).Select(r => r.Take(MaxColumns).Select(c => c.Replace("\r", string.Empty, StringComparison.Ordinal)).ToList()).ToList())),
    };
}
