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
        return (await context.EntityTypes.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Label).ToListAsync(cancellationToken))
            .Select(ToInfo).ToList();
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

        var rows = await q.OrderByDescending(e => e.IsPinned).ThenBy(e => e.Title).ToListAsync(cancellationToken);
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
            await EntityFields.ApplyAsync(context, entity, type.Key, fields, cancellationToken);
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
            await EntityFields.ApplyAsync(context, entity, type.Key, fields, cancellationToken);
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

    internal static EntityTypeInfo ToInfo(EntityType t) => new(t.Id, t.Key, t.Label, t.Icon, t.Color);

    /// <summary>Search text: notes plus profile field values.</summary>
    internal static string IndexBody(Entity e) => e.ContentText + "\n" + EntityFields.SearchText(e.FieldsJson);

    private static async Task<EntityDetail> ToDetailAsync(ByteOracleDbContext context, Entity e, CancellationToken cancellationToken) => new(
        e.Id, e.RefCode, e.Title, e.Summary, ToInfo(e.EntityType!), e.Sensitivity, RecordSupport.TagInfos(e.Tags),
        e.ContentJson, e.IsPinned, e.IsArchived, e.CreatedAtUtc, e.UpdatedAtUtc, e.ProfileImageId,
        await EntityFields.ToModelAsync(context, e.FieldsJson, cancellationToken));
}
