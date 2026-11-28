using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Records;
using ByteOracle.Domain.Activity;
using ByteOracle.Domain.Objects;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Records;

internal sealed class EntityService(IVaultDatabase database, IClock clock) : IEntityService
{
    public async Task<IReadOnlyList<EntityTypeInfo>> ListTypesAsync(CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var counts = await context.Entities.GroupBy(e => e.EntityTypeId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return (await context.EntityTypes.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Label).ToListAsync(cancellationToken))
            .Select(t => ToInfo(t) with { EntityCount = counts.GetValueOrDefault(t.Id) }).ToList();
    }

    public async Task<IReadOnlyList<EntityListItem>> ListAsync(EntityQuery query, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var q = context.Entities.AsNoTracking().Include(e => e.Tags).Include(e => e.EntityType).AsQueryable();
        if (!query.IncludeArchived)
        {
            q = q.Where(e => e.ArchivedAtUtc == null);
        }

        if (query.EntityTypeId is { } type)
        {
            q = q.Where(e => e.EntityTypeId == type);
        }

        if (query.TagId is { } tag)
        {
            q = q.Where(e => e.Tags.Any(t => t.Id == tag));
        }

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = RecordSupport.LikePattern(query.Text);
            q = q.Where(e => EF.Functions.Like(e.Title, pattern, "\\") || EF.Functions.Like(e.RefCode, pattern, "\\") || EF.Functions.Like(e.Summary, pattern, "\\"));
        }

        if (query.Sensitivities is { Count: > 0 } sensitivities)
        {
            q = q.Where(e => sensitivities.Contains(e.Sensitivity));
        }

        if (query.HasPhoto is { } hasPhoto)
        {
            q = hasPhoto ? q.Where(e => e.ProfileImageId != null) : q.Where(e => e.ProfileImageId == null);
        }

        if (query.Tags is { Count: > 0 } tags)
        {
            // Every listed tag must be present.
            foreach (var name in tags.Select(Domain.Taxonomy.Tag.Normalize))
            {
                q = q.Where(e => e.Tags.Any(t => t.NormalizedName == name));
            }
        }

        var rows = await q.OrderByDescending(e => e.IsPinned).ThenBy(e => e.Title).ToListAsync(cancellationToken);
        if (query.Conditions is { Count: > 0 } conditions)
        {
            rows = rows.Where(e =>
            {
                var values = EntityFields.Read(e.FieldsJson).ToDictionary(
                    f => f.Key, f => (IReadOnlyList<FieldValue>)f.Value.Select(v => new FieldValue(v.T, v.L, v.A, v.Id)).ToList());
                return conditions.All(c => c.Matches(values.GetValueOrDefault(c.FieldKey)));
            }).ToList();
        }

        return rows.Select(e => new EntityListItem(
            e.Id, e.RefCode, e.Title, e.Summary, ToInfo(e.EntityType!), e.Sensitivity,
            RecordSupport.TagInfos(e.Tags), e.IsPinned, e.IsArchived, e.UpdatedAtUtc, e.ProfileImageId)).ToList();
    }

    public async Task<EntityDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var e = await context.Entities.AsNoTracking().Include(x => x.Tags).Include(x => x.EntityType).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        return e is null ? null : await ToDetailAsync(context, e, cancellationToken);
    }

    public async Task<EntityDetail> CreateAsync(EntityInput input, CancellationToken cancellationToken = default)
    {
        var (title, summary) = RecordSupport.Validate(input.Title, input.Summary);
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);

        var type = await RequireTypeAsync(context, input.EntityTypeId, cancellationToken);
        var now = clock.UtcNow;
        var entity = new Entity(title, type.Id);
        entity.AssignRefCode(await RecordSupport.NextRefCodeAsync(context, ObjectKind.Entity, now, cancellationToken));
        Apply(entity, input, summary);
        RecordSupport.ReplaceTags(entity, await RecordSupport.ResolveTagsAsync(context, input.Tags, cancellationToken));
        entity.Touch(now);
        context.Entities.Add(entity);
        if (input.Fields is { } fields)
        {
            await EntityFields.ApplyAsync(context, entity, EntityFields.SectionsOf(type), fields, cancellationToken);
        }

        await RecordSupport.LogAsync(context, ActivityAction.Created, entity, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await RecordSupport.IndexAsync(context, entity, IndexBody(entity), cancellationToken);
        await tx.CommitAsync(cancellationToken);
        entity.EntityType = type;
        return await ToDetailAsync(context, entity, cancellationToken);
    }

    public async Task<EntityDetail> UpdateAsync(Guid id, EntityInput input, CancellationToken cancellationToken = default)
    {
        var (title, summary) = RecordSupport.Validate(input.Title, input.Summary);
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);

        var entity = await context.Entities.Include(e => e.Tags).FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
                     ?? throw new RecordNotFoundException(id);
        var type = await RequireTypeAsync(context, input.EntityTypeId, cancellationToken);
        var now = clock.UtcNow;
        entity.Rename(title);
        Apply(entity, input, summary);
        RecordSupport.ReplaceTags(entity, await RecordSupport.ResolveTagsAsync(context, input.Tags, cancellationToken));
        if (input.Fields is { } fields)
        {
            await EntityFields.ApplyAsync(context, entity, EntityFields.SectionsOf(type), fields, cancellationToken);
        }

        entity.Touch(now);
        await RecordSupport.LogAsync(context, ActivityAction.Updated, entity, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await RecordSupport.IndexAsync(context, entity, IndexBody(entity), cancellationToken);
        await tx.CommitAsync(cancellationToken);
        entity.EntityType = type;
        return await ToDetailAsync(context, entity, cancellationToken);
    }

    public async Task SetArchivedAsync(Guid id, bool archived, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var entity = await context.Entities.FirstOrDefaultAsync(e => e.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        if (entity.IsArchived == archived)
        {
            return;
        }

        var now = clock.UtcNow;
        if (archived)
        {
            entity.Archive(now);
        }
        else
        {
            entity.Restore();
        }

        await RecordSupport.LogAsync(context, archived ? ActivityAction.Archived : ActivityAction.Restored, entity, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SetPinnedAsync(Guid id, bool pinned, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var entity = await context.Entities.FirstOrDefaultAsync(e => e.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        entity.IsPinned = pinned;
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SetProfileImageAsync(Guid entityId, Guid? fileId, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var entity = await context.Entities.FirstOrDefaultAsync(e => e.Id == entityId, cancellationToken) ?? throw new RecordNotFoundException(entityId);
        if (fileId is { } id)
        {
            var file = await context.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
            if (!file.MediaType.StartsWith("image/", StringComparison.Ordinal))
            {
                throw new RecordValidationException("image", "Only images can be used as a profile photo.");
            }

            var attachType = await context.RelationshipTypes.Where(t => t.Key == "attached_to").Select(t => t.Id).FirstAsync(cancellationToken);
            if (!await context.Relationships.AnyAsync(r => r.TypeId == attachType && r.SourceId == id && r.TargetId == entityId, cancellationToken))
            {
                context.Relationships.Add(new Domain.Relationships.Relationship(id, entityId, attachType) { Confidence = 100 });
            }
        }

        entity.ProfileImageId = fileId;
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
        var entity = await context.Entities.FirstOrDefaultAsync(e => e.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        await RecordSupport.LogAsync(context, ActivityAction.Deleted, entity, clock.UtcNow, cancellationToken);
        context.Entities.Remove(entity);
        await context.SaveChangesAsync(cancellationToken);
        await RecordSupport.RemoveFromIndexAsync(context, id, cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    private static void Apply(Entity entity, EntityInput input, string summary)
    {
        entity.Summary = summary;
        entity.EntityTypeId = input.EntityTypeId;
        entity.Sensitivity = input.Sensitivity;
        entity.ContentJson = input.ContentJson;
        entity.ContentText = input.ContentText;
    }

    private static async Task<EntityType> RequireTypeAsync(ByteOracleDbContext context, Guid typeId, CancellationToken cancellationToken) =>
        await context.EntityTypes.FirstOrDefaultAsync(t => t.Id == typeId, cancellationToken)
        ?? throw new RecordValidationException("type", "Choose an entity type.");

    internal static EntityTypeInfo ToInfo(EntityType t) => new(t.Id, t.Key, t.Label, t.Icon, t.Color, t.IsBuiltIn, EntityFields.ReadSchema(t.FieldSchemaJson));

    public async Task SetFieldAsync(Guid id, string fieldKey, IReadOnlyList<FieldValue> values, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
        var entity = await context.Entities.Include(e => e.Tags).Include(e => e.EntityType).FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
                     ?? throw new RecordNotFoundException(id);
        var sections = EntityFields.SectionsOf(entity.EntityType!);
        var current = await EntityFields.ToModelAsync(context, entity.FieldsJson, cancellationToken);
        var input = sections.SelectMany(s => s.Fields).ToDictionary(f => f.Key, f => current.GetValueOrDefault(f.Key) ?? []);
        if (!input.ContainsKey(fieldKey))
        {
            throw new RecordValidationException(fieldKey, $"Unknown field \"{fieldKey}\".");
        }

        input[fieldKey] = values;
        await EntityFields.ApplyAsync(context, entity, sections, input, cancellationToken);
        entity.Touch(clock.UtcNow);
        await context.SaveChangesAsync(cancellationToken);
        await RecordSupport.IndexAsync(context, entity, IndexBody(entity), cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- types

    public async Task<EntityTypeInfo> CreateTypeAsync(EntityTypeInput input, CancellationToken cancellationToken = default)
    {
        var label = ValidateType(input);
        await using var context = database.CreateContext();
        if ((await context.EntityTypes.Select(t => t.Label).ToListAsync(cancellationToken)).Contains(label, StringComparer.OrdinalIgnoreCase))
        {
            throw new RecordValidationException("label", $"A type named \"{label}\" already exists.");
        }

        var type = new EntityType("custom_" + Guid.NewGuid().ToString("N")[..10], label, input.Icon, input.Color)
        {
            SortOrder = (await context.EntityTypes.MaxAsync(t => (int?)t.SortOrder, cancellationToken) ?? 0) + 1,
            FieldSchemaJson = EntityFields.WriteSchema(ToSchema(input.Fields, [])),
        };
        context.EntityTypes.Add(type);
        await context.SaveChangesAsync(cancellationToken);
        return ToInfo(type);
    }

    public async Task<EntityTypeInfo> UpdateTypeAsync(Guid id, EntityTypeInput input, CancellationToken cancellationToken = default)
    {
        var label = ValidateType(input);
        await using var context = database.CreateContext();
        var type = await context.EntityTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        if (!type.IsBuiltIn)
        {
            if ((await context.EntityTypes.Where(t => t.Id != id).Select(t => t.Label).ToListAsync(cancellationToken)).Contains(label, StringComparer.OrdinalIgnoreCase))
            {
                throw new RecordValidationException("label", $"A type named \"{label}\" already exists.");
            }

            type.Label = label;
        }

        type.Icon = input.Icon;
        type.Color = input.Color;
        type.FieldSchemaJson = EntityFields.WriteSchema(ToSchema(input.Fields, EntityFields.ReadSchema(type.FieldSchemaJson)));
        await context.SaveChangesAsync(cancellationToken);
        return ToInfo(type);
    }

    public async Task DeleteTypeAsync(Guid id, Guid? moveEntitiesTo, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
        var type = await context.EntityTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        if (type.IsBuiltIn)
        {
            throw new RecordValidationException("type", "Built-in types cannot be deleted.");
        }

        var members = await context.Entities.Where(e => e.EntityTypeId == id).ToListAsync(cancellationToken);
        if (members.Count > 0)
        {
            if (moveEntitiesTo is not { } target || target == id || !await context.EntityTypes.AnyAsync(t => t.Id == target, cancellationToken))
            {
                throw new RecordValidationException("move", "Choose a type for the entities of this type.");
            }

            foreach (var entity in members)
            {
                entity.EntityTypeId = target; // their field values stay stored
            }
        }

        context.EntityTypes.Remove(type);
        await context.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    private static string ValidateType(EntityTypeInput input)
    {
        var label = input.Label.Trim();
        if (label.Length is 0 or > 60)
        {
            throw new RecordValidationException("label", "Give the type a name (up to 60 characters).");
        }

        if (!System.Text.RegularExpressions.Regex.IsMatch(input.Color, "^#[0-9A-Fa-f]{6}$"))
        {
            throw new RecordValidationException("color", "Colors are written as #RRGGBB.");
        }

        if (string.IsNullOrWhiteSpace(input.Icon))
        {
            throw new RecordValidationException("icon", "Choose an icon.");
        }

        return label;
    }

    /// <summary>Validates edited custom fields; existing keys are kept so stored values stay attached to their field.</summary>
    private static List<CustomField> ToSchema(IReadOnlyList<CustomFieldInput> fields, IReadOnlyList<CustomField> existing)
    {
        var known = existing.Select(f => f.Key).ToHashSet();
        var result = new List<CustomField>();
        foreach (var field in fields)
        {
            var label = field.Label.Trim();
            if (label.Length is 0 or > 60)
            {
                throw new RecordValidationException("field", "Every field needs a name (up to 60 characters).");
            }

            if (!CustomField.Kinds.Contains(field.Kind))
            {
                throw new RecordValidationException("field", $"\"{field.Kind}\" cannot be used for custom fields.");
            }

            if (result.Any(f => string.Equals(f.Label, label, StringComparison.OrdinalIgnoreCase)))
            {
                throw new RecordValidationException("field", $"There are two fields named \"{label}\".");
            }

            var key = field.Key is { } k && known.Contains(k) ? k : "c_" + Guid.NewGuid().ToString("N")[..10];
            result.Add(new CustomField(key, label, field.Kind, field.Multiple));
        }

        return result;
    }

    /// <summary>Search text: notes plus profile field values.</summary>
    internal static string IndexBody(Entity e) => e.ContentText + "\n" + EntityFields.SearchText(e.FieldsJson);

    private static async Task<EntityDetail> ToDetailAsync(ByteOracleDbContext context, Entity e, CancellationToken cancellationToken) => new(
        e.Id, e.RefCode, e.Title, e.Summary, ToInfo(e.EntityType!), e.Sensitivity, RecordSupport.TagInfos(e.Tags),
        e.ContentJson, e.IsPinned, e.IsArchived, e.CreatedAtUtc, e.UpdatedAtUtc, e.ProfileImageId,
        await EntityFields.ToModelAsync(context, e.FieldsJson, cancellationToken));
}
