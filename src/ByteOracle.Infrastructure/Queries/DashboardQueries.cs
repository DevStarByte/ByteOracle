using ByteOracle.Application.Dashboard;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Queries;

internal sealed class DashboardQueries(IVaultDatabase database) : IDashboardQueries
{
    public async Task<DashboardSnapshot> GetSnapshotAsync(int activityLimit = 25, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();

        var dossiers = await context.Dossiers.CountAsync(d => d.ArchivedAtUtc == null, cancellationToken);
        var entities = await context.Entities.CountAsync(e => e.ArchivedAtUtc == null, cancellationToken);
        var files = await context.Files.CountAsync(f => f.ArchivedAtUtc == null, cancellationToken);
        var links = await context.Relationships.CountAsync(cancellationToken);

        var perType = await context.Entities
            .Where(e => e.ArchivedAtUtc == null)
            .GroupBy(e => e.EntityTypeId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var types = (await context.EntityTypes.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Label).ToListAsync(cancellationToken))
            .Select(t => new EntityTypeCount(t.Key, t.Label, t.Icon, t.Color, perType.GetValueOrDefault(t.Id)))
            .ToList();

        // SQLite cannot ORDER BY a converted DateTime efficiently; the auto-increment id is chronological.
        var activity = await context.Activity.AsNoTracking()
            .OrderByDescending(a => a.Id)
            .Take(activityLimit)
            .Select(a => new ActivityItem(a.OccurredAtUtc, a.Action, a.ObjectId, a.ObjectTitle))
            .ToListAsync(cancellationToken);

        return new DashboardSnapshot(dossiers, entities, files, links, types, activity);
    }
}
