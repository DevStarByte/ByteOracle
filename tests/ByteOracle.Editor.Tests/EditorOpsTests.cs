using System.Collections.Immutable;
using ByteOracle.Editor.Model;

namespace ByteOracle.Editor.Tests;

public sealed class EditorOpsTests
{
    private static EditorDocument Doc(params Block[] blocks) => new([.. blocks]);

    private static string Texts(EditorDocument d) => string.Join("|", d.Blocks.Select(b => $"{b.Type}:{b.Text}"));

    [Fact]
    public void Typing_inserts_and_moves_caret()
    {
        var r = EditorOps.InsertText(EditorDocument.Empty, DocSelection.Caret(0, 0), "Grüße");
        r = EditorOps.InsertText(r.Document, r.Selection, " aus Köln");
        Assert.Equal("paragraph:Grüße aus Köln", Texts(r.Document));
        Assert.Equal(DocSelection.Caret(0, 14), r.Selection);
        Assert.Single(r.Document.Blocks[0].Inlines); // runs with equal marks are merged
    }

    [Fact]
    public void Typing_replaces_selection_across_blocks()
    {
        var doc = Doc(Block.Paragraph("Alpha beta"), Block.Paragraph("gamma delta"));
        var r = EditorOps.InsertText(doc, new DocSelection(new(0, 6), new(1, 6)), "X ");
        Assert.Equal("paragraph:Alpha X delta", Texts(r.Document));
        Assert.Equal(DocSelection.Caret(0, 8), r.Selection);
    }

    [Fact]
    public void Pasting_lines_creates_blocks_and_keeps_list_type()
    {
        var doc = Doc(Block.Create(BlockType.BulletItem, new TextRun("ab", [])));
        var r = EditorOps.InsertText(doc, DocSelection.Caret(0, 1), "1\n2\n3");
        Assert.Equal("bullet:a1|bullet:2|bullet:3b", Texts(r.Document));
        Assert.Equal(DocSelection.Caret(2, 1), r.Selection);
    }

    [Fact]
    public void Enter_splits_and_heading_continues_as_paragraph()
    {
        var doc = Doc(Block.Create(BlockType.Heading1, new TextRun("Title text", [])));
        var r = EditorOps.SplitBlock(doc, DocSelection.Caret(0, 5));
        Assert.Equal("heading1:Title|paragraph: text", Texts(r.Document));
        Assert.Equal(DocSelection.Caret(1, 0), r.Selection);
    }

    [Fact]
    public void Enter_at_start_of_heading_inserts_block_above()
    {
        var doc = Doc(Block.Create(BlockType.Heading2, new TextRun("Subject", [])));
        var r = EditorOps.SplitBlock(doc, DocSelection.Caret(0, 0));
        Assert.Equal("paragraph:|heading2:Subject", Texts(r.Document));
        Assert.Equal(DocSelection.Caret(1, 0), r.Selection);
    }

    [Fact]
    public void Enter_on_empty_list_item_leaves_the_list()
    {
        var doc = Doc(Block.Create(BlockType.BulletItem, new TextRun("one", [])), Block.Create(BlockType.BulletItem));
        var r = EditorOps.SplitBlock(doc, DocSelection.Caret(1, 0));
        Assert.Equal("bullet:one|paragraph:", Texts(r.Document));
    }

    [Fact]
    public void Enter_on_nested_empty_item_outdents_first()
    {
        var doc = Doc(Block.Create(BlockType.NumberedItem) with { Indent = 2 });
        var r = EditorOps.SplitBlock(doc, DocSelection.Caret(0, 0));
        Assert.Equal(1, r.Document.Blocks[0].Indent);
        Assert.Equal(BlockType.NumberedItem, r.Document.Blocks[0].Type);
    }

    [Fact]
    public void Backspace_at_block_start_unwinds_formatting_then_merges()
    {
        var doc = Doc(Block.Paragraph("first"), Block.Create(BlockType.BulletItem, new TextRun("second", [])));
        var r = EditorOps.DeleteBackward(doc, DocSelection.Caret(1, 0));
        Assert.Equal("paragraph:first|paragraph:second", Texts(r.Document));
        r = EditorOps.DeleteBackward(r.Document, r.Selection);
        Assert.Equal("paragraph:firstsecond", Texts(r.Document));
        Assert.Equal(DocSelection.Caret(0, 5), r.Selection);
    }

    [Fact]
    public void Backspace_removes_whole_surrogate_pair_and_combining_sequence()
    {
        var emoji = EditorOps.DeleteBackward(Doc(Block.Paragraph("ok👍")), DocSelection.Caret(0, 4));
        Assert.Equal("paragraph:ok", Texts(emoji.Document));
        var combining = EditorOps.DeleteBackward(Doc(Block.Paragraph("Müller")), DocSelection.Caret(0, 3));
        Assert.Equal("paragraph:Mller", Texts(combining.Document));
    }

    [Fact]
    public void Ctrl_backspace_deletes_previous_word()
    {
        var r = EditorOps.DeleteBackward(Doc(Block.Paragraph("meet at the harbour")), DocSelection.Caret(0, 19), word: true);
        Assert.Equal("paragraph:meet at the ", Texts(r.Document));
    }

    [Fact]
    public void Delete_at_end_merges_next_block()
    {
        var r = EditorOps.DeleteForward(Doc(Block.Paragraph("a"), Block.Paragraph("b")), DocSelection.Caret(0, 1));
        Assert.Equal("paragraph:ab", Texts(r.Document));
    }

    [Fact]
    public void Toggle_mark_adds_then_removes_and_splits_runs()
    {
        var doc = Doc(Block.Paragraph("one two three"));
        var sel = new DocSelection(new(0, 4), new(0, 7));
        var bold = EditorOps.ToggleMark(doc, sel, Mark.Bold);
        var runs = bold.Document.Blocks[0].Inlines.Cast<TextRun>().ToList();
        Assert.Equal(["one ", "two", " three"], runs.Select(r => r.Text));
        Assert.True(runs[1].HasMark(Mark.Bold));
        Assert.True(EditorOps.HasMarkEverywhere(bold.Document, sel, Mark.Bold));

        var plain = EditorOps.ToggleMark(bold.Document, sel, Mark.Bold);
        Assert.Single(plain.Document.Blocks[0].Inlines);
    }

    [Fact]
    public void Partially_marked_selection_gets_marked_entirely()
    {
        var doc = Doc(Block.Create(BlockType.Paragraph, new TextRun("ab", [new Mark(Mark.Italic)]), new TextRun("cd", [])));
        var r = EditorOps.ToggleMark(doc, new DocSelection(new(0, 0), new(0, 4)), Mark.Italic);
        var run = Assert.IsType<TextRun>(Assert.Single(r.Document.Blocks[0].Inlines));
        Assert.True(run.HasMark(Mark.Italic));
    }

    [Fact]
    public void Typing_continues_marks_but_not_links()
    {
        var doc = Doc(Block.Create(BlockType.Paragraph, new TextRun("bold", [new Mark(Mark.Bold)]), new TextRun("site", [Mark.LinkTo("https://x.org")])));
        Assert.Contains(EditorOps.MarksAt(doc, new DocPosition(0, 4)), m => m.Type == Mark.Bold);
        Assert.Empty(EditorOps.MarksAt(doc, new DocPosition(0, 8)));
        Assert.Contains(EditorOps.MarksAt(doc, new DocPosition(0, 6)), m => m.Type == Mark.Link);
    }

    [Fact]
    public void Block_type_toggles_back_to_paragraph()
    {
        var doc = Doc(Block.Paragraph("a"), Block.Paragraph("b"));
        var sel = new DocSelection(new(0, 0), new(1, 1));
        var bullets = EditorOps.ToggleBlockType(doc, sel, BlockType.BulletItem);
        Assert.Equal("bullet:a|bullet:b", Texts(bullets.Document));
        Assert.Equal("paragraph:a|paragraph:b", Texts(EditorOps.ToggleBlockType(bullets.Document, sel, BlockType.BulletItem).Document));
    }

    [Theory]
    [InlineData("#", BlockType.Heading1)]
    [InlineData("##", BlockType.Heading2)]
    [InlineData("-", BlockType.BulletItem)]
    [InlineData("1.", BlockType.NumberedItem)]
    public void Markdown_shortcuts_convert_block(string prefix, string expected)
    {
        var doc = Doc(Block.Paragraph(prefix + "rest"));
        var r = EditorOps.TryMarkdownShortcut(doc, DocSelection.Caret(0, prefix.Length));
        Assert.NotNull(r);
        Assert.Equal($"{expected}:rest", Texts(r.Value.Document));
        Assert.Equal(DocSelection.Caret(0, 0), r.Value.Selection);
    }

    [Fact]
    public void Indent_only_affects_list_items_and_is_clamped()
    {
        var doc = Doc(Block.Paragraph("p"), Block.Create(BlockType.BulletItem, new TextRun("b", [])));
        var sel = new DocSelection(new(0, 0), new(1, 0));
        var r = EditorOps.Indent(doc, sel, 1);
        Assert.Equal(0, r.Document.Blocks[0].Indent);
        Assert.Equal(1, r.Document.Blocks[1].Indent);
        Assert.Equal(0, EditorOps.Indent(r.Document, sel, -5).Document.Blocks[1].Indent);
    }

    [Fact]
    public void Mentions_are_atomic_in_offset_space()
    {
        var id = Guid.NewGuid();
        var doc = Doc(Block.Create(BlockType.Paragraph, new TextRun("Met ", []), new Mention(id, "Jane Doe"), new TextRun(" today", [])));
        Assert.Equal(11, doc.Blocks[0].Length);
        var r = EditorOps.DeleteBackward(doc, DocSelection.Caret(0, 5));
        Assert.Equal("paragraph:Met  today", Texts(r.Document));
        var keep = EditorOps.InsertText(doc, DocSelection.Caret(0, 5), "!");
        Assert.IsType<Mention>(keep.Document.Blocks[0].Inlines[1]);
    }

    [Fact]
    public void Selected_text_is_exported_with_newlines()
    {
        var doc = Doc(Block.Paragraph("line one" + EditorOps.SoftBreak + "soft"), Block.Paragraph("next"));
        Assert.Equal("one\nsoft\nne", EditorOps.GetText(doc, new DocSelection(new(0, 5), new(1, 2))));
    }

    [Fact]
    public void Undo_coalesces_typing_and_redo_restores()
    {
        var history = new UndoHistory();
        var t0 = DateTime.UtcNow;
        var state = new EditResult(EditorDocument.Empty, DocSelection.Caret(0, 0));
        foreach (var (ch, i) in "abc".Select((c, i) => (c, i)))
        {
            history.Record(state, "type", t0.AddMilliseconds(i * 100));
            state = EditorOps.InsertText(state.Document, state.Selection, ch.ToString());
        }

        var undone = history.Undo(state)!.Value;
        Assert.True(undone.Document.IsEmpty);
        var redone = history.Redo(undone)!.Value;
        Assert.Equal("paragraph:abc", Texts(redone.Document));
    }

    [Fact]
    public void Word_at_finds_boundaries()
    {
        Assert.Equal((4, 11), EditorOps.WordAt("the harbour wall", 6));
        Assert.Equal((4, 11), EditorOps.WordAt("the harbour wall", 11));
    }
}

public sealed class EditorOpsV2Tests
{
    private static string Texts(EditorDocument d) => string.Join("|", d.Blocks.Select(b => $"{b.Type}:{b.PlainText}"));

    [Fact]
    public void Mention_replaces_the_typed_query_and_adds_a_space()
    {
        var doc = new EditorDocument([Block.Paragraph("Met @vik today")]);
        var id = Guid.NewGuid();
        var r = EditorOps.InsertMention(doc, new DocSelection(new(0, 4), new(0, 8)), id, "Viktor Hale");

        Assert.Equal("paragraph:Met Viktor Hale  today", Texts(r.Document));
        Assert.Equal([id], EditorDocumentSerializer.GetMentions(r.Document));
        Assert.Equal(DocSelection.Caret(0, 6), r.Selection); // after mention (1 unit) and the space
        Assert.IsType<Mention>(r.Document.Blocks[0].Inlines[1]);
    }

    [Fact]
    public void Mention_does_not_inherit_a_link_mark()
    {
        var doc = new EditorDocument([Block.Create(BlockType.Paragraph, new TextRun("site", [Mark.LinkTo("https://x.org")]))]);
        var r = EditorOps.InsertMention(doc, DocSelection.Caret(0, 4), Guid.NewGuid(), "X");
        Assert.DoesNotContain(r.Document.Blocks[0].Inlines.OfType<TextRun>().Skip(1), t => t.HasMark(Mark.Link));
    }

    [Fact]
    public void Divider_is_inserted_after_the_block_with_a_paragraph_for_the_caret()
    {
        var r = EditorOps.InsertDivider(new EditorDocument([Block.Paragraph("above")]), DocSelection.Caret(0, 2));
        Assert.Equal("paragraph:above|divider:|paragraph:", Texts(r.Document));
        Assert.Equal(DocSelection.Caret(2, 0), r.Selection);
    }

    [Fact]
    public void Triple_dash_shortcut_becomes_a_divider()
    {
        var doc = new EditorDocument([Block.Paragraph("---rest")]);
        var r = EditorOps.TryMarkdownShortcut(doc, DocSelection.Caret(0, 3));
        Assert.NotNull(r);
        Assert.Equal("divider:|paragraph:rest", Texts(r.Value.Document));
    }
}
