using ByteOracle.Domain.Activity;

namespace ByteOracle.Application.Dashboard;

public sealed record ActivityItem(DateTime OccurredAtUtc, ActivityAction Action, Guid? ObjectId, string? ObjectTitle);

public sealed record EntityTypeCount(string Key, string Label, string Icon, string Color, int Count);

public sealed record DashboardSnapshot(
    int DossierCount,
    int EntityCount,
    int FileCount,
    int RelationshipCount,
    IReadOnlyList<EntityTypeCount> EntityTypes,
    IReadOnlyList<ActivityItem> RecentActivity);

public interface IDashboardQueries
{
    Task<DashboardSnapshot> GetSnapshotAsync(int activityLimit = 25, CancellationToken cancellationToken = default);
}
