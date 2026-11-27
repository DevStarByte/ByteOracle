using ByteOracle.Application.Records;
using ByteOracle.Domain.Taxonomy;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Records;

internal sealed class TaxonomyService(IVaultDatabase database) : ITaxonomyService
{
    public async Task<IReadOnlyList<TagUsage>> ListTagsAsync(CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var tags = await context.Tags.AsNoTracking().ToListAsync(cancellationToken);
        var counts = await context.Objects.AsNoTracking()
            .Where(o => o.ArchivedAtUtc == null)
            .SelectMany(o => o.Tags)
            .GroupBy(t => t.Id)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        return tags
            .Select(t => new TagUsage(t.Id, t.Name, t.Color, counts.GetValueOrDefault(t.Id)))
            .OrderByDescending(t => t.Count)
            .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<CategoryInfo>> ListCategoriesAsync(CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        return (await context.Categories.AsNoTracking().ToListAsync(cancellationToken))
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new CategoryInfo(c.Id, c.Name, c.ParentId))
            .ToList();
    }

    public async Task<CategoryInfo> CreateCategoryAsync(string name, Guid? parentId = null, CancellationToken cancellationToken = default)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length is 0 or > 200)
        {
            throw new RecordValidationException("category", "A category needs a name of up to 200 characters.");
        }

        await using var context = database.CreateContext();
        var existing = (await context.Categories.AsNoTracking().Where(c => c.ParentId == parentId).ToListAsync(cancellationToken))
            .FirstOrDefault(c => string.Equals(c.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return new CategoryInfo(existing.Id, existing.Name, existing.ParentId);
        }

        var category = new Category(trimmed, parentId);
        context.Categories.Add(category);
        await context.SaveChangesAsync(cancellationToken);
        return new CategoryInfo(category.Id, category.Name, category.ParentId);
    }
}
