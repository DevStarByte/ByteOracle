using ByteOracle.Editor.Model;

namespace ByteOracle.Editor.Tests;

/// <summary>Editor v3 blocks: images (references to vault files) and tables.</summary>
public sealed class ImageTableTests
{
    private static readonly Guid Photo = Guid.Parse("01a22000-0000-7000-8000-000000000001");

    [Fact]
    public void An_image_replaces_an_empty_line_and_leaves_a_paragraph_to_continue()
    {
        var result = EditorOps.InsertImage(EditorDocument.Empty, DocSelection.Caret(0, 0), Photo, "CAM 03 still");
        Assert.Equal([BlockType.Image, BlockType.Paragraph], result.Document.Blocks.Select(b => b.Type));
        Assert.Equal(Photo, ImageBlock.FileOf(result.Document.Blocks[0]));
        Assert.Equal(1, result.Selection.Focus.Block);

        var withText = new EditorDocument([Block.Paragraph("Seen at the pier:")]);
        var below = EditorOps.InsertImage(withText, DocSelection.Caret(0, 5), Photo, "x");
        Assert.Equal([BlockType.Paragraph, BlockType.Image, BlockType.Paragraph], below.Document.Blocks.Select(b => b.Type));
    }

    [Fact]
    public void Tables_keep_a_rectangular_grid_and_survive_saving()
    {
        var doc = EditorOps.InsertTable(EditorDocument.Empty, DocSelection.Caret(0, 0), 2, 3).Document;
        var table = doc.Blocks[0];
        Assert.Equal(2, TableBlock.CellsOf(table).Count);
        Assert.All(TableBlock.CellsOf(table), r => Assert.Equal(3, r.Count));

        IReadOnlyList<IReadOnlyList<string>> cells = [["Date", "Who", "Where"], ["14 Nov", "Courier", "Pier 41"], ["28 Nov", "Courier"]];
        doc = EditorOps.SetTableCells(doc, DocSelection.Caret(1, 0), table.Id, cells).Document;
        var reloaded = EditorDocumentSerializer.Deserialize(EditorDocumentSerializer.Serialize(doc));
        var grid = TableBlock.CellsOf(reloaded.Blocks[0]);
        Assert.Equal(3, grid.Count);
        Assert.Equal(["28 Nov", "Courier", ""], grid[2]); // padded
        Assert.Equal("Pier 41", grid[1][2]);
    }

    [Fact]
    public void Captions_and_cells_are_searchable_text()
    {
        var doc = EditorOps.InsertImage(EditorDocument.Empty, DocSelection.Caret(0, 0), Photo, "Night shift at the gate").Document;
        doc = EditorOps.InsertTable(doc, DocSelection.Caret(1, 0), 1, 2).Document;
        doc = EditorOps.SetTableCells(doc, DocSelection.Caret(0, 0), doc.Blocks[1].Id, [["MSKU 7741", "relabelled"]]).Document;
        var text = EditorDocumentSerializer.ToPlainText(doc);
        Assert.Contains("Night shift at the gate", text, StringComparison.Ordinal);
        Assert.Contains("MSKU 7741 | relabelled", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Backspace_after_a_table_removes_it_and_typing_on_it_starts_a_paragraph()
    {
        var doc = EditorOps.InsertTable(new EditorDocument([Block.Paragraph("Intro")]), DocSelection.Caret(0, 5)).Document;
        Assert.Equal(BlockType.Table, doc.Blocks[1].Type);
        var removed = EditorOps.DeleteBackward(doc, DocSelection.Caret(2, 0)).Document;
        Assert.DoesNotContain(removed.Blocks, b => b.Type == BlockType.Table);

        var typed = EditorOps.InsertText(doc, DocSelection.Caret(1, 0), "after").Document;
        Assert.Equal(BlockType.Table, typed.Blocks[1].Type);
        Assert.Equal("after", typed.Blocks[2].PlainText);
    }
}
