using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ByteOracle.Application.Records;
using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Relationships;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Records;

/// <summary>
/// Stores profile field values in <see cref="Entity.FieldsJson"/> (inside the encrypted database), validates
/// them against <see cref="FieldCatalog"/>, and keeps the connections created by linked fields in sync.
/// </summary>
internal static class EntityFields
{
    private const int MaxValueLength = 2000;
    private const int MaxValuesPerField = 50;

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public static Dictionary<string, List<Stored>> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, List<Stored>>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return []; // pre-Phase-4 vaults contain "{}"; anything unreadable is treated as empty
        }
    }

    public static string Write(Dictionary<string, List<Stored>> fields) =>
        fields.Count == 0 ? "{}" : JsonSerializer.Serialize(fields.OrderBy(f => f.Key, StringComparer.Ordinal).ToDictionary(), Json);

    /// <summary>Field values as public models, with linked records' current titles.</summary>
    public static async Task<Dictionary<string, IReadOnlyList<FieldValue>>> ToModelAsync(ByteOracleDbContext context, string json, CancellationToken cancellationToken)
    {
        var stored = Read(json);
        var linked = stored.Values.SelectMany(v => v).Where(v => v.Id is not null).Select(v => v.Id!.Value).Distinct().ToList();
        var titles = linked.Count == 0
            ? []
            : await context.Objects.AsNoTracking().Where(o => linked.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Title, cancellationToken);
        return stored.ToDictionary(
            f => f.Key,
            f => (IReadOnlyList<FieldValue>)f.Value.Select(v =>
                v.Id is { } id && titles.TryGetValue(id, out var title)
                    ? new FieldValue(title, v.L, v.A, id)
                    : new FieldValue(v.T, v.L, v.A)).ToList());
    }

    /// <summary>Text added to the search index so field values are searchable.</summary>
    public static string SearchText(string? json)
    {
        var b = new StringBuilder();
        foreach (var value in Read(json).Values.SelectMany(v => v))
        {
            b.Append(value.T).Append(' ');
            if (value.L is { Length: > 0 } label)
            {
                b.Append(label).Append(' ');
            }
        }

        return b.ToString();
    }

    /// <summary>
    /// Validates and stores <paramref name="input"/> for the entity's type, then creates or removes the
    /// connections of linked fields. Values for fields of other types are kept (so switching type and back loses nothing).
    /// </summary>
    public static async Task ApplyAsync(ByteOracleDbContext context, Entity entity, IReadOnlyList<FieldSection> sections, IReadOnlyDictionary<string, IReadOnlyList<FieldValue>> input, CancellationToken cancellationToken)
    {
        var previous = Read(entity.FieldsJson);
        var next = new Dictionary<string, List<Stored>>(previous.Where(f => FieldCatalog.Find(sections, f.Key) is null));

        var linkIds = input.Values.SelectMany(v => v).Where(v => v.LinkedId is not null).Select(v => v.LinkedId!.Value).Distinct().ToList();
        var targets = linkIds.Count == 0
            ? []
            : await context.Entities.AsNoTracking().Include(e => e.EntityType).Where(e => linkIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => (e.Title, Type: e.EntityType!.Key), cancellationToken);

        foreach (var (key, values) in input)
        {
            var definition = FieldCatalog.Find(sections, key) ?? throw new RecordValidationException(key, $"Unknown field \"{key}\".");
            var cleaned = new List<Stored>();
            foreach (var value in values.Take(definition.Multiple ? MaxValuesPerField : 1))
            {
                var text = value.Text.Trim();
                if (text.Length > MaxValueLength)
                {
                    throw new RecordValidationException(key, $"\"{key}\" can be at most {MaxValueLength} characters.");
                }

                Guid? link = null;
                if (value.LinkedId is { } id && definition.CanLink && id != entity.Id
                    && targets.TryGetValue(id, out var target) && definition.AcceptsLinkTo(target.Type))
                {
                    link = id;
                    text = target.Title;
                }

                if (text.Length == 0)
                {
                    continue;
                }

                if (definition.Kind == FieldKind.Number)
                {
                    text = decimal.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var number)
                        ? number.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : throw new RecordValidationException(key, $"\"{text}\" is not a number.");
                }

                if (definition.Kind == FieldKind.Date)
                {
                    text = PartialDate.TryParse(text, out var date)
                        ? date.ToIso()
                        : throw new RecordValidationException(key, $"\"{text}\" is not a date. Use 1971, 1971-03 or 1971-03-02.");
                }

                var label = definition.HasLabel ? value.Label?.Trim() : null;
                cleaned.Add(new Stored
                {
                    T = text,
                    L = string.IsNullOrEmpty(label) ? null : label,
                    A = definition.Kind == FieldKind.Date && value.Approximate,
                    Id = link,
                });
            }

            if (cleaned.Count > 0)
            {
                next[key] = cleaned;
            }
        }

        await SyncLinksAsync(context, entity, sections, previous, next, cancellationToken);
        entity.FieldsJson = Write(next);
    }

    /// <summary>
    /// A linked field that names a relationship type (employer → "works for") creates that connection.
    /// Only connections the field created itself are removed again; links made by hand stay.
    /// </summary>
    private static async Task SyncLinksAsync(ByteOracleDbContext context, Entity entity, IReadOnlyList<FieldSection> sections,
        Dictionary<string, List<Stored>> previous, Dictionary<string, List<Stored>> next, CancellationToken cancellationToken)
    {
        var relationshipKeys = sections.SelectMany(s => s.Fields).Where(f => f.Relationship is not null)
            .ToDictionary(f => f.Key, f => f.Relationship!);
        if (relationshipKeys.Count == 0)
        {
            return;
        }

        var types = await context.RelationshipTypes.Where(t => relationshipKeys.Values.Contains(t.Key)).ToDictionaryAsync(t => t.Key, t => new { t.Id, t.IsDirected }, cancellationToken);
        foreach (var (fieldKey, relationshipKey) in relationshipKeys)
        {
            if (!types.TryGetValue(relationshipKey, out var type))
            {
                continue;
            }

            var typeId = type.Id;
            var undirected = !type.IsDirected;

            var before = previous.GetValueOrDefault(fieldKey) ?? [];
            var after = next.GetValueOrDefault(fieldKey) ?? [];

            foreach (var value in after.Where(v => v.Id is not null))
            {
                // Keep the connection this field made earlier for the same record.
                value.Rel = before.FirstOrDefault(b => b.Id == value.Id && b.Rel is not null)?.Rel;
                if (value.Rel is not null && await context.Relationships.AnyAsync(r => r.Id == value.Rel, cancellationToken))
                {
                    continue;
                }

                // For undirected types (spouse) a link made from the other profile counts too.
                var exists = await context.Relationships.AnyAsync(r => r.TypeId == typeId &&
                    ((r.SourceId == entity.Id && r.TargetId == value.Id) || (undirected && r.SourceId == value.Id && r.TargetId == entity.Id)), cancellationToken);
                if (exists)
                {
                    value.Rel = null; // already linked by hand: not ours to remove later
                    continue;
                }

                var relationship = new Relationship(entity.Id, value.Id!.Value, typeId) { Confidence = 100 };
                context.Relationships.Add(relationship);
                value.Rel = relationship.Id;
            }

            var kept = after.Where(v => v.Rel is not null).Select(v => v.Rel!.Value).ToHashSet();
            var dropped = before.Where(b => b.Rel is not null && !kept.Contains(b.Rel.Value)).Select(b => b.Rel!.Value).ToList();
            if (dropped.Count > 0)
            {
                context.Relationships.RemoveRange(await context.Relationships.Where(r => dropped.Contains(r.Id)).ToListAsync(cancellationToken));
            }
        }
    }

    /// <summary>Stored form of one value (short property names keep the JSON compact).</summary>
    internal sealed class Stored
    {
        /// <summary>Text (for dates the canonical ISO form).</summary>
        public string T { get; set; } = string.Empty;

        /// <summary>Label, e.g. "mobile".</summary>
        public string? L { get; set; }

        /// <summary>Approximate (dates).</summary>
        public bool A { get; set; }

        /// <summary>Linked record.</summary>
        public Guid? Id { get; set; }

        /// <summary>Relationship this value created.</summary>
        public Guid? Rel { get; set; }
    }

    /// <summary>Custom fields stored in <see cref="EntityType.FieldSchemaJson"/>.</summary>
    public static IReadOnlyList<CustomField> ReadSchema(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<CustomField>>(json, SchemaJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string WriteSchema(IReadOnlyList<CustomField> fields) => JsonSerializer.Serialize(fields, SchemaJson);

    public static IReadOnlyList<FieldSection> SectionsOf(EntityType type) => FieldCatalog.Sections(type.Key, ReadSchema(type.FieldSchemaJson));

    private static readonly JsonSerializerOptions SchemaJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };
}
