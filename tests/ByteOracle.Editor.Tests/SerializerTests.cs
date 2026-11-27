using System.Collections.Immutable;
using ByteOracle.Editor.Model;

namespace ByteOracle.Editor.Tests;

public sealed class SerializerTests
{
    [Fact]
    public void Round_trip_preserves_blocks_marks_and_mentions()
    {
        var personId = Guid.NewGuid();
        var doc = new EditorDocument(
        [
            Block.Create(BlockType.Heading1, new TextRun("Subject overview", [])),
            Block.Create(
                BlockType.Paragraph,
                new TextRun("Met with ", []),
                new Mention(personId, "Jane Doe"),
                new TextRun(" at the ", []),
                new TextRun("harbour", [new Mark(Mark.Bold), Mark.LinkTo("https://example.org")])),
            Block.Create(BlockType.CheckItem, new TextRun("Verify alibi", [])) with
            {
                Indent = 2,
                Attributes = ImmutableDictionary<string, string>.Empty.Add("checked", "true"),
            },
            Block.Create(BlockType.Divider),
        ]);

        var json = EditorDocumentSerializer.Serialize(doc);
        var back = EditorDocumentSerializer.Deserialize(json);

        Assert.Equal(json, EditorDocumentSerializer.Serialize(back));
        Assert.Equal(4, back.Blocks.Count);
        Assert.Equal(2, back.Blocks[2].Indent);
        Assert.Equal("true", back.Blocks[2].Attributes["checked"]);
        Assert.Equal([personId], EditorDocumentSerializer.GetMentions(back));
        var bold = Assert.IsType<TextRun>(back.Blocks[1].Inlines[3]);
        Assert.Contains(bold.Marks, m => m.Type == Mark.Link && m.Value == "https://example.org");
    }

    [Fact]
    public void Plain_text_projection_includes_mention_labels()
    {
        var doc = new EditorDocument(
        [
            Block.Paragraph("Contact:"),
            Block.Create(BlockType.Paragraph, new Mention(Guid.NewGuid(), "ACME Corp"), new TextRun(" (supplier)", [])),
            Block.Create(BlockType.Divider),
        ]);

        Assert.Equal($"Contact:{Environment.NewLine}ACME Corp (supplier)", EditorDocumentSerializer.ToPlainText(doc));
    }

    [Fact]
    public void Unknown_content_from_newer_versions_is_preserved()
    {
        const string json = """
            {"format":"byteoracle-doc","version":1,"blocks":[
              {"id":"a1","type":"timeline","attrs":{"from":"2026"},"content":[
                {"type":"text","text":"x"},{"type":"sticker","name":"star","size":3}]}]}
            """;

        var doc = EditorDocumentSerializer.Deserialize(json);
        var again = EditorDocumentSerializer.Deserialize(EditorDocumentSerializer.Serialize(doc));

        Assert.Equal("timeline", again.Blocks[0].Type);
        var unknown = Assert.IsType<UnknownInline>(again.Blocks[0].Inlines[1]);
        Assert.Contains("\"size\":3", unknown.RawJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_input_gives_empty_document(string? json) =>
        Assert.True(EditorDocumentSerializer.Deserialize(json).IsEmpty);

    [Fact]
    public void Foreign_json_is_rejected() =>
        Assert.Throws<FormatException>(() => EditorDocumentSerializer.Deserialize("""{"hello":"world"}"""));
}
