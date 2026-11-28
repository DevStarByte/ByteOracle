using System.Collections.Immutable;
using System.Globalization;

namespace ByteOracle.Editor.Model;

/// <summary>
/// Pure editing operations. Each takes a document and selection and returns a new document and
/// selection; nothing is mutated, which makes undo a matter of keeping old snapshots.
/// </summary>
public static class EditorOps
{
    /// <summary>Soft line break inside a block (Shift+Enter). Rendered as a line break, exported as "\n".</summary>
    public const char SoftBreak = '\u2028';

    private static readonly ImmutableDictionary<string, string> NoAttributes = ImmutableDictionary<string, string>.Empty;

    // ----------------------------------------------------------------- text

    /// <summary>
    /// Replaces the selection with <paramref name="text"/>. Newlines start new blocks: the first line
    /// joins the current block, later lines become blocks of the same kind (list items stay list items).
    /// </summary>
    public static EditResult InsertText(EditorDocument doc, DocSelection selection, string text, IReadOnlyList<Mark>? marks = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(text);
        var (afterDelete, pos) = DeleteRangeCore(doc, selection.Start, selection.End);
        doc = afterDelete;
        var block = doc.Blocks[pos.Block];
        if (block.IsVoid)
        {
            // Typing on a divider starts a new paragraph after it.
            doc = doc with { Blocks = doc.Blocks.Insert(pos.Block + 1, Block.Paragraph()) };
            pos = new DocPosition(pos.Block + 1, 0);
            block = doc.Blocks[pos.Block];
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var runMarks = (marks ?? MarksAt(doc, pos)).ToImmutableList();
        var (left, right) = Split(block.Inlines, pos.Offset);

        if (lines.Length == 1)
        {
            var inlines = Normalize(left.Add(new TextRun(lines[0], runMarks)).AddRange(right));
            doc = Replace(doc, pos.Block, block with { Inlines = inlines });
            return new EditResult(doc, DocSelection.Caret(pos.Block, pos.Offset + lines[0].Length));
        }

        var blocks = doc.Blocks.SetItem(pos.Block, block with { Inlines = Normalize(left.Add(new TextRun(lines[0], runMarks))) });
        var continuation = ContinuationOf(block);
        var insertAt = pos.Block + 1;
        for (var i = 1; i < lines.Length - 1; i++)
        {
            blocks = blocks.Insert(insertAt++, continuation with { Id = Block.NewId(), Inlines = Normalize([new TextRun(lines[i], runMarks)]) });
        }

        var last = lines[^1];
        blocks = blocks.Insert(insertAt, continuation with { Id = Block.NewId(), Inlines = Normalize(ImmutableList.Create<Inline>(new TextRun(last, runMarks)).AddRange(right)) });
        return new EditResult(doc with { Blocks = blocks }, DocSelection.Caret(insertAt, last.Length));
    }

    /// <summary>Deletes the selected range (no-op for a collapsed selection).</summary>
    public static EditResult DeleteSelection(EditorDocument doc, DocSelection selection)
    {
        var (result, pos) = DeleteRangeCore(doc, selection.Start, selection.End);
        return new EditResult(result, DocSelection.Caret(pos));
    }

    /// <summary>Backspace. Collapsed at a block start it first unwinds list/heading formatting, then merges.</summary>
    public static EditResult DeleteBackward(EditorDocument doc, DocSelection selection, bool word = false)
    {
        if (!selection.IsCollapsed)
        {
            return DeleteSelection(doc, selection);
        }

        var pos = selection.Focus;
        var block = doc.Blocks[pos.Block];
        if (pos.Offset > 0)
        {
            var from = word ? PreviousWordBoundary(block.Text, pos.Offset) : PreviousCaretStop(block.Text, pos.Offset);
            return DeleteSelection(doc, new DocSelection(new DocPosition(pos.Block, from), pos));
        }

        if (BlockType.IsListItem(block.Type) && block.Indent > 0)
        {
            return new EditResult(Replace(doc, pos.Block, block with { Indent = block.Indent - 1 }), selection);
        }

        if (block.Type != BlockType.Paragraph && !block.IsVoid)
        {
            return new EditResult(Replace(doc, pos.Block, ToParagraph(block)), selection);
        }

        if (pos.Block == 0)
        {
            return new EditResult(doc, selection);
        }

        var previous = doc.Blocks[pos.Block - 1];
        if (previous.IsVoid)
        {
            // Backspace after a divider removes the divider.
            return new EditResult(doc with { Blocks = doc.Blocks.RemoveAt(pos.Block - 1) }, DocSelection.Caret(pos.Block - 1, 0));
        }

        return DeleteSelection(doc, new DocSelection(new DocPosition(pos.Block - 1, previous.Length), pos));
    }

    /// <summary>Delete key.</summary>
    public static EditResult DeleteForward(EditorDocument doc, DocSelection selection, bool word = false)
    {
        if (!selection.IsCollapsed)
        {
            return DeleteSelection(doc, selection);
        }

        var pos = selection.Focus;
        var block = doc.Blocks[pos.Block];
        if (pos.Offset < block.Length)
        {
            var to = word ? NextWordBoundary(block.Text, pos.Offset) : NextCaretStop(block.Text, pos.Offset);
            return DeleteSelection(doc, new DocSelection(pos, new DocPosition(pos.Block, to)));
        }

        if (pos.Block == doc.Blocks.Count - 1)
        {
            return new EditResult(doc, selection);
        }

        if (doc.Blocks[pos.Block + 1].IsVoid)
        {
            return new EditResult(doc with { Blocks = doc.Blocks.RemoveAt(pos.Block + 1) }, selection);
        }

        return DeleteSelection(doc, new DocSelection(pos, new DocPosition(pos.Block + 1, 0)));
    }

    /// <summary>
    /// Enter. Splits the block at the caret. An empty list item leaves the list instead; Enter at the
    /// start of a non-empty block inserts an empty block above so headings are not split in two.
    /// </summary>
    public static EditResult SplitBlock(EditorDocument doc, DocSelection selection)
    {
        var (afterDelete, pos) = DeleteRangeCore(doc, selection.Start, selection.End);
        doc = afterDelete;
        var block = doc.Blocks[pos.Block];

        if (BlockType.IsListItem(block.Type) && block.Length == 0)
        {
            var exited = block.Indent > 0 ? block with { Indent = block.Indent - 1 } : ToParagraph(block);
            return new EditResult(Replace(doc, pos.Block, exited), DocSelection.Caret(pos));
        }

        var continuation = ContinuationOf(block) with { Id = Block.NewId() };
        if (pos.Offset == 0 && block.Length > 0)
        {
            var above = (BlockType.IsListItem(block.Type) ? continuation : Block.Paragraph()) with { Inlines = [] };
            return new EditResult(doc with { Blocks = doc.Blocks.Insert(pos.Block, above) }, DocSelection.Caret(pos.Block + 1, 0));
        }

        var (left, right) = Split(block.Inlines, pos.Offset);
        var blocks = doc.Blocks
            .SetItem(pos.Block, block with { Inlines = Normalize(left) })
            .Insert(pos.Block + 1, continuation with { Inlines = Normalize(right) });
        return new EditResult(doc with { Blocks = blocks }, DocSelection.Caret(pos.Block + 1, 0));
    }

    /// <summary>
    /// Replaces <paramref name="range"/> (typically the typed "@query") with a mention of a record,
    /// followed by a space so typing can continue naturally.
    /// </summary>
    public static EditResult InsertMention(EditorDocument doc, DocSelection range, Guid objectId, string label)
    {
        var (afterDelete, pos) = DeleteRangeCore(doc, range.Start, range.End);
        var block = afterDelete.Blocks[pos.Block];
        var marks = MarksAt(afterDelete, pos).RemoveAll(m => m.Type == Mark.Link);
        var (left, right) = Split(block.Inlines, pos.Offset);
        var inlines = Normalize(left.Add(new Mention(objectId, label)).Add(new TextRun(" ", marks)).AddRange(right));
        return new EditResult(Replace(afterDelete, pos.Block, block with { Inlines = inlines }), DocSelection.Caret(pos.Block, pos.Offset + 2));
    }

    /// <summary>Inserts a divider after the caret's block, followed by an empty paragraph for the caret.</summary>
    /// <summary>Inserts an image block (a reference to a vault file) below the current block.</summary>
    public static EditResult InsertImage(EditorDocument doc, DocSelection selection, Guid fileId, string caption) =>
        InsertVoid(doc, selection, ImageBlock.Create(fileId, caption));

    /// <summary>Inserts an empty table below the current block.</summary>
    public static EditResult InsertTable(EditorDocument doc, DocSelection selection, int rows = 3, int columns = 3) =>
        InsertVoid(doc, selection, TableBlock.Create(Math.Clamp(rows, 1, TableBlock.MaxRows), Math.Clamp(columns, 1, TableBlock.MaxColumns)));

    /// <summary>Replaces the cells of the table block with id <paramref name="blockId"/>.</summary>
    public static EditResult SetTableCells(EditorDocument doc, DocSelection selection, string blockId, IReadOnlyList<IReadOnlyList<string>> cells)
    {
        var index = doc.Blocks.FindIndex(b => b.Id == blockId);
        if (index < 0 || doc.Blocks[index].Type != BlockType.Table || cells.Count == 0 || cells[0].Count == 0)
        {
            return new EditResult(doc, selection);
        }

        return new EditResult(doc with { Blocks = doc.Blocks.SetItem(index, TableBlock.With(doc.Blocks[index], cells)) }, selection);
    }

    private static EditResult InsertVoid(EditorDocument doc, DocSelection selection, Block block)
    {
        var index = selection.End.Block;
        var current = doc.Blocks[index];

        // An empty paragraph is replaced instead of leaving a blank line above.
        var replace = current.Type == BlockType.Paragraph && current.Length == 0;
        var blocks = replace ? doc.Blocks.SetItem(index, block) : doc.Blocks.Insert(index + 1, block);
        var at = replace ? index : index + 1;
        blocks = blocks.Insert(at + 1, Block.Paragraph());
        return new EditResult(doc with { Blocks = blocks }, DocSelection.Caret(at + 1, 0));
    }

    public static EditResult InsertDivider(EditorDocument doc, DocSelection selection)
    {
        var index = selection.End.Block;
        var blocks = doc.Blocks
            .Insert(index + 1, Block.Create(BlockType.Divider))
            .Insert(index + 2, Block.Paragraph());
        return new EditResult(doc with { Blocks = blocks }, DocSelection.Caret(index + 2, 0));
    }

    // ----------------------------------------------------------------- formatting

    /// <summary>
    /// Sets the block type of every block touched by the selection. Applying a type that all touched
    /// blocks already have turns them back into paragraphs (toolbar toggle behaviour).
    /// </summary>
    public static EditResult ToggleBlockType(EditorDocument doc, DocSelection selection, string type)
    {
        var start = selection.Start.Block;
        var end = selection.End.Block;
        var all = Enumerable.Range(start, end - start + 1).All(i => doc.Blocks[i].Type == type);
        var target = all ? BlockType.Paragraph : type;
        var blocks = doc.Blocks;
        for (var i = start; i <= end; i++)
        {
            var b = blocks[i];
            if (b.IsVoid)
            {
                continue;
            }

            var attrs = target == BlockType.CheckItem ? b.Attributes : b.Attributes.Remove("checked");
            blocks = blocks.SetItem(i, b with
            {
                Type = target,
                Indent = BlockType.IsListItem(target) ? b.Indent : 0,
                Attributes = attrs,
            });
        }

        return new EditResult(doc with { Blocks = blocks }, selection);
    }

    /// <summary>Adds the mark to all text in the selection, or removes it if every character already has it.</summary>
    public static EditResult ToggleMark(EditorDocument doc, DocSelection selection, string markType, string? value = null)
    {
        if (selection.IsCollapsed)
        {
            return new EditResult(doc, selection);
        }

        var remove = HasMarkEverywhere(doc, selection, markType);
        return new EditResult(ApplyMark(doc, selection, run => remove ? WithoutMark(run, markType) : WithMark(run, new Mark(markType, value))), selection);
    }

    /// <summary>Sets (or with <c>null</c> removes) a link on the selected text.</summary>
    public static EditResult SetLink(EditorDocument doc, DocSelection selection, string? url)
    {
        if (selection.IsCollapsed)
        {
            return new EditResult(doc, selection);
        }

        return new EditResult(
            ApplyMark(doc, selection, run => url is null ? WithoutMark(run, Mark.Link) : WithMark(WithoutMark(run, Mark.Link), Mark.LinkTo(url))),
            selection);
    }

    /// <summary>True when every text character in the (non-empty) selection carries the mark.</summary>
    public static bool HasMarkEverywhere(EditorDocument doc, DocSelection selection, string markType)
    {
        var any = false;
        foreach (var (blockIndex, from, to) in BlockRanges(doc, selection))
        {
            var (_, rest) = Split(doc.Blocks[blockIndex].Inlines, from);
            var (mid, _) = Split(rest, to - from);
            foreach (var run in mid.OfType<TextRun>())
            {
                any = true;
                if (!run.HasMark(markType))
                {
                    return false;
                }
            }
        }

        return any;
    }

    /// <summary>
    /// Marks new text should get at <paramref name="pos"/>: those of the preceding character.
    /// A link does not extend past its end, so typing after a link produces plain text.
    /// </summary>
    public static ImmutableList<Mark> MarksAt(EditorDocument doc, DocPosition pos)
    {
        var block = doc.Blocks[pos.Block];
        if (block.Inlines.IsEmpty)
        {
            return [];
        }

        var probe = Math.Max(0, pos.Offset - 1);
        var (inline, inner) = Locate(block.Inlines, probe);
        if (inline is not TextRun run)
        {
            return [];
        }

        var marks = run.Marks;
        var atRunEnd = pos.Offset > 0 && inner == run.Text.Length - 1;
        if (atRunEnd && run.HasMark(Mark.Link))
        {
            marks = marks.RemoveAll(m => m.Type == Mark.Link);
        }

        return marks;
    }

    /// <summary>Indents or outdents list items in the selection by <paramref name="delta"/> levels.</summary>
    public static EditResult Indent(EditorDocument doc, DocSelection selection, int delta)
    {
        var blocks = doc.Blocks;
        for (var i = selection.Start.Block; i <= selection.End.Block; i++)
        {
            var b = blocks[i];
            if (BlockType.IsListItem(b.Type))
            {
                blocks = blocks.SetItem(i, b with { Indent = Math.Clamp(b.Indent + delta, 0, Block.MaxIndent) });
            }
        }

        return new EditResult(doc with { Blocks = blocks }, selection);
    }

    /// <summary>
    /// Markdown-style shortcuts typed at the start of a paragraph followed by a space:
    /// <c>#</c>, <c>##</c>, <c>###</c>, <c>-</c>, <c>*</c>, <c>1.</c>, <c>[]</c>, <c>&gt;</c>.
    /// Returns <c>null</c> when the text before the caret is not a shortcut.
    /// </summary>
    public static EditResult? TryMarkdownShortcut(EditorDocument doc, DocSelection selection)
    {
        if (!selection.IsCollapsed)
        {
            return null;
        }

        var pos = selection.Focus;
        var block = doc.Blocks[pos.Block];
        if (block.Type != BlockType.Paragraph)
        {
            return null;
        }

        var prefix = block.Text[..pos.Offset];
        if (prefix == "---")
        {
            // "---" + space: the line becomes a divider; the rest of the text moves to a new paragraph.
            var (_, rest) = Split(block.Inlines, pos.Offset);
            var blocks = doc.Blocks
                .SetItem(pos.Block, Block.Create(BlockType.Divider))
                .Insert(pos.Block + 1, Block.Create(BlockType.Paragraph) with { Inlines = Normalize(rest) });
            return new EditResult(doc with { Blocks = blocks }, DocSelection.Caret(pos.Block + 1, 0));
        }

        string? type = prefix switch
        {
            "#" => BlockType.Heading1,
            "##" => BlockType.Heading2,
            "###" => BlockType.Heading3,
            "-" or "*" => BlockType.BulletItem,
            "1." => BlockType.NumberedItem,
            "[]" => BlockType.CheckItem,
            ">" => BlockType.Quote,
            _ => null,
        };
        if (type is null)
        {
            return null;
        }

        var (_, right) = Split(block.Inlines, pos.Offset);
        var converted = block with { Type = type, Inlines = Normalize(right) };
        return new EditResult(Replace(doc, pos.Block, converted), DocSelection.Caret(pos.Block, 0));
    }

    // ----------------------------------------------------------------- queries

    public static DocPosition EndOf(EditorDocument doc) => new(doc.Blocks.Count - 1, doc.Blocks[^1].Length);

    public static DocSelection SelectAll(EditorDocument doc) => new(DocPosition.Start, EndOf(doc));

    /// <summary>Clamps a position into the document (used after the document is replaced externally).</summary>
    public static DocPosition Clamp(EditorDocument doc, DocPosition pos)
    {
        var block = Math.Clamp(pos.Block, 0, doc.Blocks.Count - 1);
        return new DocPosition(block, Math.Clamp(pos.Offset, 0, doc.Blocks[block].Length));
    }

    /// <summary>Plain text of the selection; blocks are joined with newlines, soft breaks become newlines.</summary>
    public static string GetText(EditorDocument doc, DocSelection selection)
    {
        var parts = BlockRanges(doc, selection)
            .Select(r =>
            {
                var (_, rest) = Split(doc.Blocks[r.Block].Inlines, r.From);
                var (mid, _) = Split(rest, r.To - r.From);
                return string.Concat(mid.Select(i => i.PlainText));
            });
        return string.Join('\n', parts).Replace(SoftBreak, '\n');
    }

    /// <summary>Word under or next to the offset, for double-click selection.</summary>
    public static (int Start, int End) WordAt(string text, int offset)
    {
        if (text.Length == 0)
        {
            return (0, 0);
        }

        var i = Math.Clamp(offset, 0, text.Length - 1);
        if (!IsWordChar(text[i]) && i > 0 && IsWordChar(text[i - 1]))
        {
            i--;
        }

        if (!IsWordChar(text[i]))
        {
            return (i, i + 1);
        }

        var start = i;
        while (start > 0 && IsWordChar(text[start - 1]))
        {
            start--;
        }

        var end = i;
        while (end < text.Length && IsWordChar(text[end]))
        {
            end++;
        }

        return (start, end);
    }

    public static int PreviousCaretStop(string text, int offset)
    {
        if (offset <= 0)
        {
            return 0;
        }

        // Walk text elements so surrogate pairs and combining sequences are removed as one unit.
        var last = 0;
        var index = 0;
        while (index < offset)
        {
            last = index;
            index += Math.Max(1, StringInfo.GetNextTextElementLength(text, index));
        }

        return last;
    }

    public static int NextCaretStop(string text, int offset) =>
        offset >= text.Length ? text.Length : Math.Min(text.Length, offset + Math.Max(1, StringInfo.GetNextTextElementLength(text, offset)));

    public static int PreviousWordBoundary(string text, int offset)
    {
        var i = offset;
        while (i > 0 && char.IsWhiteSpace(text[i - 1]))
        {
            i--;
        }

        if (i > 0 && !IsWordChar(text[i - 1]))
        {
            return i - 1;
        }

        while (i > 0 && IsWordChar(text[i - 1]))
        {
            i--;
        }

        return i;
    }

    public static int NextWordBoundary(string text, int offset)
    {
        var i = offset;
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        if (i < text.Length && !IsWordChar(text[i]))
        {
            return i + 1;
        }

        while (i < text.Length && IsWordChar(text[i]))
        {
            i++;
        }

        return i;
    }

    // ----------------------------------------------------------------- inline primitives

    /// <summary>Splits inlines at an offset. Atomic inlines are never cut.</summary>
    public static (ImmutableList<Inline> Left, ImmutableList<Inline> Right) Split(ImmutableList<Inline> inlines, int offset)
    {
        var left = ImmutableList.CreateBuilder<Inline>();
        var right = ImmutableList.CreateBuilder<Inline>();
        var consumed = 0;
        foreach (var inline in inlines)
        {
            var length = inline.Length;
            if (consumed + length <= offset)
            {
                left.Add(inline);
            }
            else if (consumed >= offset)
            {
                right.Add(inline);
            }
            else if (inline is TextRun run)
            {
                var cut = offset - consumed;
                left.Add(run with { Text = run.Text[..cut] });
                right.Add(run with { Text = run.Text[cut..] });
            }
            else
            {
                right.Add(inline);
            }

            consumed += length;
        }

        return (left.ToImmutable(), right.ToImmutable());
    }

    /// <summary>Merges neighbouring runs with identical marks and drops empty runs.</summary>
    public static ImmutableList<Inline> Normalize(ImmutableList<Inline> inlines)
    {
        var result = ImmutableList.CreateBuilder<Inline>();
        foreach (var inline in inlines)
        {
            if (inline is TextRun { Text.Length: 0 })
            {
                continue;
            }

            if (inline is TextRun run && result.Count > 0 && result[^1] is TextRun previous && SameMarks(previous.Marks, run.Marks))
            {
                result[^1] = previous with { Text = previous.Text + run.Text };
            }
            else
            {
                result.Add(inline is TextRun r ? r with { Marks = SortMarks(r.Marks) } : inline);
            }
        }

        return result.ToImmutable();
    }

    private static (Inline? Inline, int Inner) Locate(ImmutableList<Inline> inlines, int offset)
    {
        var consumed = 0;
        foreach (var inline in inlines)
        {
            if (offset < consumed + inline.Length)
            {
                return (inline, offset - consumed);
            }

            consumed += inline.Length;
        }

        return (inlines.Count > 0 ? inlines[^1] : null, inlines.Count > 0 ? inlines[^1].Length - 1 : 0);
    }

    // ----------------------------------------------------------------- helpers

    private static (EditorDocument Doc, DocPosition Pos) DeleteRangeCore(EditorDocument doc, DocPosition start, DocPosition end)
    {
        if (start == end)
        {
            return (doc, start);
        }

        var first = doc.Blocks[start.Block];
        var last = doc.Blocks[end.Block];
        var (left, _) = Split(first.Inlines, start.Offset);
        var (_, right) = Split(last.Inlines, end.Offset);
        var merged = first with { Inlines = Normalize(left.AddRange(right)) };
        var blocks = doc.Blocks.RemoveRange(start.Block + 1, end.Block - start.Block).SetItem(start.Block, merged);
        if (merged.IsVoid && start.Offset == 0 && end.Block > start.Block)
        {
            // Selection started on a divider: keep the content of the following block as text.
            blocks = blocks.SetItem(start.Block, last with { Inlines = Normalize(right) });
        }

        return (doc with { Blocks = blocks.IsEmpty ? [Block.Paragraph()] : blocks }, start);
    }

    private static IEnumerable<(int Block, int From, int To)> BlockRanges(EditorDocument doc, DocSelection selection)
    {
        var start = selection.Start;
        var end = selection.End;
        for (var i = start.Block; i <= end.Block; i++)
        {
            var from = i == start.Block ? start.Offset : 0;
            var to = i == end.Block ? end.Offset : doc.Blocks[i].Length;
            yield return (i, from, to);
        }
    }

    private static EditorDocument ApplyMark(EditorDocument doc, DocSelection selection, Func<TextRun, TextRun> map)
    {
        var blocks = doc.Blocks;
        foreach (var (index, from, to) in BlockRanges(doc, selection))
        {
            var block = blocks[index];
            var (left, rest) = Split(block.Inlines, from);
            var (mid, right) = Split(rest, to - from);
            var mapped = mid.Select(i => i is TextRun run ? map(run) : i).ToImmutableList();
            blocks = blocks.SetItem(index, block with { Inlines = Normalize(left.AddRange(mapped).AddRange(right)) });
        }

        return doc with { Blocks = blocks };
    }

    private static TextRun WithMark(TextRun run, Mark mark) =>
        run.Marks.Contains(mark) ? run : run with { Marks = run.Marks.RemoveAll(m => m.Type == mark.Type).Add(mark) };

    private static TextRun WithoutMark(TextRun run, string type) => run with { Marks = run.Marks.RemoveAll(m => m.Type == type) };

    private static bool SameMarks(ImmutableList<Mark> a, ImmutableList<Mark> b) =>
        a.Count == b.Count && a.All(b.Contains);

    private static ImmutableList<Mark> SortMarks(ImmutableList<Mark> marks) =>
        marks.Count < 2 ? marks : marks.Sort((x, y) => string.CompareOrdinal(x.Type, y.Type));

    private static EditorDocument Replace(EditorDocument doc, int index, Block block) => doc with { Blocks = doc.Blocks.SetItem(index, block) };

    private static Block ToParagraph(Block block) =>
        block with { Type = BlockType.Paragraph, Indent = 0, Attributes = block.Attributes.Remove("checked") };

    /// <summary>The kind of block Enter creates after <paramref name="block"/>.</summary>
    private static Block ContinuationOf(Block block) => BlockType.IsListItem(block.Type)
        ? block with { Inlines = [], Attributes = block.Attributes.Remove("checked") }
        : block with { Type = BlockType.Paragraph, Indent = 0, Attributes = NoAttributes, Inlines = [] };

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '\'' or '-';
}
