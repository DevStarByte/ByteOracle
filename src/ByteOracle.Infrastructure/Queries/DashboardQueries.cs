using ByteOracle.Application.Dashboard;
using ByteOracle.Application.Vault;
using ByteOracle.Domain.Activity;
using ByteOracle.Infrastructure.Persistence;
using ByteOracle.Infrastructure.Vault;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Queries;

internal sealed class DashboardQueries(IVaultDatabase database, IVaultService vault) : IDashboardQueries
{
    private const int MaxCoreEntities = 60;

    public async Task<DashboardSnapshot> GetSnapshotAsync(int activityLimit = 25, int days = 14, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();

        var dossiers = await context.Dossiers.CountAsync(d => d.ArchivedAtUtc == null, cancellationToken);
        var entities = await context.Entities.CountAsync(e => e.ArchivedAtUtc == null, cancellationToken);
        var files = await context.Files.CountAsync(f => f.ArchivedAtUtc == null, cancellationToken);
        var links = await context.Relationships.CountAsync(cancellationToken);

        var typeRows = await context.EntityTypes.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Label).ToListAsync(cancellationToken);
        var perType = await context.Entities
            .Where(e => e.ArchivedAtUtc == null)
            .GroupBy(e => e.EntityTypeId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var types = typeRows.Select(t => new EntityTypeCount(t.Key, t.Label, t.Icon, t.Color, perType.GetValueOrDefault(t.Id))).ToList();

        var typeKeys = typeRows.ToDictionary(t => t.Id, t => t.Key);
        var core = (await context.Entities.AsNoTracking()
                .Where(e => e.ArchivedAtUtc == null)
                .OrderByDescending(e => e.UpdatedAtUtc)
                .Take(MaxCoreEntities)
                .Select(e => new { e.Id, e.Title, e.EntityTypeId })
                .ToListAsync(cancellationToken))
            .Select(e => new CoreEntity(e.Id, e.Title, typeKeys.GetValueOrDefault(e.EntityTypeId, string.Empty)))
            .ToList();

        // The auto-increment id is chronological, so ordering by it avoids sorting converted DateTimes.
        var activity = await context.Activity.AsNoTracking()
            .OrderByDescending(a => a.Id)
            .Take(activityLimit)
            .Select(a => new ActivityItem(a.OccurredAtUtc, a.Action, a.ObjectId, a.ObjectTitle))
            .ToListAsync(cancellationToken);

        var today = DateOnly.FromDateTime(DateTime.Now);
        var firstDay = today.AddDays(-(days - 1));
        var sinceUtc = firstDay.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        var stamps = await context.Activity.AsNoTracking()
            .Where(a => a.OccurredAtUtc >= sinceUtc)
            .Select(a => a.OccurredAtUtc)
            .ToListAsync(cancellationToken);
        var perDay = stamps.GroupBy(s => DateOnly.FromDateTime(s.ToLocalTime())).ToDictionary(g => g.Key, g => g.Count());
        var byDay = Enumerable.Range(0, days)
            .Select(i => firstDay.AddDays(i))
            .Select(d => new DailyActivity(d, perDay.GetValueOrDefault(d)))
            .ToList();

        var lastUnlock = await context.Activity.AsNoTracking()
            .Where(a => a.Action == ActivityAction.VaultUnlocked || a.Action == ActivityAction.VaultCreated)
            .OrderByDescending(a => a.Id)
            .Select(a => (DateTime?)a.OccurredAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        // Quick access: pinned dossiers first, then the most recently changed ones.
        var quick = await context.Dossiers.AsNoTracking()
            .Where(d => d.ArchivedAtUtc == null)
            .OrderByDescending(d => d.IsPinned)
            .ThenByDescending(d => d.UpdatedAtUtc)
            .Take(8)
            .Select(d => new QuickDossier(d.Id, d.RefCode, d.Title, (int)d.Status, d.IsPinned, d.UpdatedAtUtc))
            .ToListAsync(cancellationToken);

        // Relationship density between entity types, for the core's chords.
        var entityTypeById = await context.Entities.AsNoTracking()
            .Where(e => e.ArchivedAtUtc == null)
            .Select(e => new { e.Id, e.EntityTypeId })
            .ToDictionaryAsync(e => e.Id, e => typeKeys.GetValueOrDefault(e.EntityTypeId, string.Empty), cancellationToken);
        var pairs = await context.Relationships.AsNoTracking().Select(r => new { r.SourceId, r.TargetId }).ToListAsync(cancellationToken);
        var typeLinks = pairs
            .Where(p => entityTypeById.ContainsKey(p.SourceId) && entityTypeById.ContainsKey(p.TargetId))
            .Select(p => (A: entityTypeById[p.SourceId], B: entityTypeById[p.TargetId]))
            .Select(p => string.CompareOrdinal(p.A, p.B) <= 0 ? p : (A: p.B, B: p.A))
            .GroupBy(p => p)
            .Select(g => new TypeLink(g.Key.A, g.Key.B, g.Count()))
            .ToList();

        return new DashboardSnapshot(dossiers, entities, files, links, types, activity, byDay, core, DatabaseSize(), lastUnlock, quick, typeLinks);
    }

    /// <summary>Database plus write-ahead log, i.e. what the vault occupies before attachments.</summary>
    private long DatabaseSize()
    {
        if (vault.Current is not { } info)
        {
            return 0;
        }

        var path = VaultLayout.Database(info.FolderPath);
        return new[] { path, path + "-wal" }.Where(File.Exists).Sum(p => new FileInfo(p).Length);
    }
}
