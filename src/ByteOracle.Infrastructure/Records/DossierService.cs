using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Records;
using ByteOracle.Domain.Activity;
using ByteOracle.Domain.Objects;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Records;

internal sealed class DossierService(IVaultDatabase database, IClock clock) : IDossierService
{
    public async Task<IReadOnlyList<DossierListItem>> ListAsync(DossierQuery query, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var q = context.Dossiers.AsNoTracking().Include(d => d.Tags).Include(d => d.Category).AsQueryable();
        if (!query.IncludeArchived)
        {
            q = q.Where(d => d.ArchivedAtUtc == null);
        }

        if (query.Status is { } status)
        {
            q = q.Where(d => d.Status == status);
        }

        if (query.CategoryId is { } category)
        {
            q = q.Where(d => d.CategoryId == category);
        }

        if (query.TagId is { } tag)
        {
            q = q.Where(d => d.Tags.Any(t => t.Id == tag));
        }

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = RecordSupport.LikePattern(query.Text);
            q = q.Where(d => EF.Functions.Like(d.Title, pattern, "\\") || EF.Functions.Like(d.RefCode, pattern, "\\") || EF.Functions.Like(d.Summary, pattern, "\\"));
        }

        var rows = await q.OrderByDescending(d => d.IsPinned).ThenByDescending(d => d.UpdatedAtUtc).ToListAsync(cancellationToken);
        return rows.Select(d => new DossierListItem(
            d.Id, d.RefCode, d.Title, d.Summary, d.Status, d.Sensitivity, d.Category?.Name,
            RecordSupport.TagInfos(d.Tags), d.IsPinned, d.IsArchived, d.UpdatedAtUtc)).ToList();
    }

    public async Task<DossierDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var d = await context.Dossiers.AsNoTracking().Include(x => x.Tags).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        return d is null ? null : ToDetail(d);
    }

    public async Task<DossierDetail> CreateAsync(DossierInput input, CancellationToken cancellationToken = default)
    {
        var (title, summary) = RecordSupport.Validate(input.Title, input.Summary);
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);

        var now = clock.UtcNow;
        var dossier = new Dossier(title);
        dossier.AssignRefCode(await RecordSupport.NextRefCodeAsync(context, ObjectKind.Dossier, now, cancellationToken));
        Apply(dossier, input, summary);
        await ValidateCategoryAsync(context, input.CategoryId, cancellationToken);
        RecordSupport.ReplaceTags(dossier, await RecordSupport.ResolveTagsAsync(context, input.Tags, cancellationToken));
        dossier.Touch(now);
        context.Dossiers.Add(dossier);
        await RecordSupport.LogAsync(context, ActivityAction.Created, dossier, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await RecordSupport.IndexAsync(context, dossier, input.ContentText, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return ToDetail(dossier);
    }

    public async Task<DossierDetail> UpdateAsync(Guid id, DossierInput input, CancellationToken cancellationToken = default)
    {
        var (title, summary) = RecordSupport.Validate(input.Title, input.Summary);
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);

        var dossier = await context.Dossiers.Include(d => d.Tags).FirstOrDefaultAsync(d => d.Id == id, cancellationToken)
                      ?? throw new RecordNotFoundException(id);
        var now = clock.UtcNow;
        dossier.Rename(title);
        Apply(dossier, input, summary);
        await ValidateCategoryAsync(context, input.CategoryId, cancellationToken);
        RecordSupport.ReplaceTags(dossier, await RecordSupport.ResolveTagsAsync(context, input.Tags, cancellationToken));
        dossier.Touch(now);
        await RecordSupport.LogAsync(context, ActivityAction.Updated, dossier, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await RecordSupport.IndexAsync(context, dossier, input.ContentText, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return ToDetail(dossier);
    }

    public async Task SetArchivedAsync(Guid id, bool archived, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var dossier = await context.Dossiers.FirstOrDefaultAsync(d => d.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        if (dossier.IsArchived == archived)
        {
            return;
        }

        var now = clock.UtcNow;
        if (archived)
        {
            dossier.Archive(now);
        }
        else
        {
            dossier.Restore();
        }

        await RecordSupport.LogAsync(context, archived ? ActivityAction.Archived : ActivityAction.Restored, dossier, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SetPinnedAsync(Guid id, bool pinned, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var dossier = await context.Dossiers.FirstOrDefaultAsync(d => d.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        dossier.IsPinned = pinned;
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
        var dossier = await context.Dossiers.FirstOrDefaultAsync(d => d.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        await RecordSupport.LogAsync(context, ActivityAction.Deleted, dossier, clock.UtcNow, cancellationToken);
        context.Dossiers.Remove(dossier);
        await context.SaveChangesAsync(cancellationToken);
        await RecordSupport.RemoveFromIndexAsync(context, id, cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    private static void Apply(Dossier dossier, DossierInput input, string summary)
    {
        dossier.Summary = summary;
        dossier.Status = input.Status;
        dossier.Sensitivity = input.Sensitivity;
        dossier.CategoryId = input.CategoryId;
        dossier.ContentJson = input.ContentJson;
        dossier.ContentText = input.ContentText;
    }

    private static async Task ValidateCategoryAsync(ByteOracleDbContext context, Guid? categoryId, CancellationToken cancellationToken)
    {
        if (categoryId is { } id && !await context.Categories.AnyAsync(c => c.Id == id, cancellationToken))
        {
            throw new RecordValidationException("category", "The selected category no longer exists.");
        }
    }

    private static DossierDetail ToDetail(Dossier d) => new(
        d.Id, d.RefCode, d.Title, d.Summary, d.Status, d.Sensitivity, d.CategoryId, RecordSupport.TagInfos(d.Tags),
        d.ContentJson, d.IsPinned, d.IsArchived, d.CreatedAtUtc, d.UpdatedAtUtc);
}
