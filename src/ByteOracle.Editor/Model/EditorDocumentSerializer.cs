using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ByteOracle.Editor.Model;

/// <summary>Reads and writes the versioned JSON storage format.</summary>
public static class EditorDocumentSerializer
{
    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };

    public static string Serialize(EditorDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var blocks = new JsonArray();
        foreach (var block in document.Blocks)
        {
            var node = new JsonObject
            {
                ["id"] = block.Id,
                ["type"] = block.Type,
            };
            if (block.Indent > 0)
            {
                node["indent"] = block.Indent;
            }

            if (!block.Attributes.IsEmpty)
            {
                var attrs = new JsonObject();
                foreach (var (key, value) in block.Attributes.OrderBy(a => a.Key, StringComparer.Ordinal))
                {
                    attrs[key] = value;
                }

                node["attrs"] = attrs;
            }

            if (!block.Inlines.IsEmpty)
            {
                node["content"] = new JsonArray([.. block.Inlines.Select(WriteInline)]);
            }

            blocks.Add(node);
        }

        var root = new JsonObject
        {
            ["format"] = "byteoracle-doc",
            ["version"] = EditorDocument.FormatVersion,
            ["blocks"] = blocks,
        };
        return root.ToJsonString(Compact);
    }

    /// <summary>Parses a document. Empty input yields an empty document.</summary>
    /// <exception cref="FormatException">The JSON is not a ByteOracle document.</exception>
    public static EditorDocument Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return EditorDocument.Empty;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new FormatException("Document JSON is malformed.", ex);
        }

        if (root?["format"]?.GetValue<string>() != "byteoracle-doc" || root["blocks"] is not JsonArray blocks)
        {
            throw new FormatException("Not a ByteOracle document.");
        }

        var result = ImmutableList.CreateBuilder<Block>();
        foreach (var node in blocks.OfType<JsonObject>())
        {
            var attrs = ImmutableDictionary.CreateBuilder<string, string>();
            if (node["attrs"] is JsonObject attrObject)
            {
                foreach (var (key, value) in attrObject)
                {
                    if (value is not null)
                    {
                        attrs[key] = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
                    }
                }
            }

            var inlines = node["content"] is JsonArray content
                ? content.OfType<JsonObject>().Select(ReadInline).ToImmutableList()
                : [];

            result.Add(new Block(
                node["id"]?.GetValue<string>() ?? Block.NewId(),
                node["type"]?.GetValue<string>() ?? BlockType.Paragraph,
                Math.Clamp(node["indent"]?.GetValue<int>() ?? 0, 0, Block.MaxIndent),
                attrs.ToImmutable(),
                inlines));
        }

        return result.Count == 0 ? EditorDocument.Empty : new EditorDocument(result.ToImmutable());
    }

    /// <summary>Plain-text projection for full-text search: one line per block.</summary>
    public static string ToPlainText(EditorDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var builder = new StringBuilder();
        foreach (var block in document.Blocks)
        {
            var text = block.Type switch
            {
                BlockType.Image => ImageBlock.CaptionOf(block),
                BlockType.Table => string.Join('\n', TableBlock.CellsOf(block).Select(r => string.Join(" | ", r))),
                _ => block.PlainText,
            };
            if (text.Trim().Length > 0)
            {
                builder.AppendLine(text);
            }
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>All records referenced by mentions, in document order without duplicates.</summary>
    public static IReadOnlyList<Guid> GetMentions(EditorDocument document) =>
        document.Blocks.SelectMany(b => b.Inlines).OfType<Mention>().Select(m => m.ObjectId).Distinct().ToList();

    private static JsonNode WriteInline(Inline inline) => inline switch
    {
        TextRun run => WriteText(run),
        Mention mention => new JsonObject
        {
            ["type"] = "mention",
            ["objectId"] = mention.ObjectId.ToString("D"),
            ["label"] = mention.Label,
        },
        UnknownInline unknown => JsonNode.Parse(unknown.RawJson)!,
        _ => throw new NotSupportedException(inline.GetType().Name),
    };

    private static JsonObject WriteText(TextRun run)
    {
        var node = new JsonObject { ["type"] = "text", ["text"] = run.Text };
        if (!run.Marks.IsEmpty)
        {
            node["marks"] = new JsonArray([.. run.Marks.Select(m =>
            {
                var mark = new JsonObject { ["type"] = m.Type };
                if (m.Value is not null)
                {
                    mark["value"] = m.Value;
                }

                return (JsonNode)mark;
            })]);
        }

        return node;
    }

    private static Inline ReadInline(JsonObject node)
    {
        var type = node["type"]?.GetValue<string>();
        switch (type)
        {
            case "text":
                var marks = node["marks"] is JsonArray array
                    ? array.OfType<JsonObject>()
                        .Select(m => new Mark(m["type"]?.GetValue<string>() ?? string.Empty, m["value"]?.GetValue<string>()))
                        .Where(m => m.Type.Length > 0)
                        .ToImmutableList()
                    : [];
                return new TextRun(node["text"]?.GetValue<string>() ?? string.Empty, marks);
            case "mention" when Guid.TryParse(node["objectId"]?.GetValue<string>(), out var id):
                return new Mention(id, node["label"]?.GetValue<string>() ?? string.Empty);
            default:
                return new UnknownInline(type ?? "unknown", node.ToJsonString(Compact));
        }
    }
}
