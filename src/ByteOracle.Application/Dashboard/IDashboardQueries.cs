using ByteOracle.Domain.Activity;

namespace ByteOracle.Application.Dashboard;

public sealed record ActivityItem(DateTime OccurredAtUtc, ActivityAction Action, Guid? ObjectId, string? ObjectTitle);

public sealed record EntityTypeCount(string Key, string Label, string Icon, string Color, int Count);

/// <summary>Number of logged events on one local calendar day.</summary>
public sealed record DailyActivity(DateOnly Day, int Count);

/// <summary>A dossier in the dashboard quick-access list.</summary>
public sealed record QuickDossier(Guid Id, string RefCode, string Title, int Status, bool IsPinned, DateTime UpdatedAtUtc);

/// <summary>Number of relationships between entities of two types (A ≤ B by key; A == B for links within a type).</summary>
public sealed record TypeLink(string TypeA, string TypeB, int Count);

/// <summary>A record shown as a satellite in the dashboard network view.</summary>
public sealed record CoreEntity(Guid Id, string Title, string TypeKey);

public sealed record DashboardSnapshot(
    int DossierCount,
    int EntityCount,
    int FileCount,
    int RelationshipCount,
    IReadOnlyList<EntityTypeCount> EntityTypes,
    IReadOnlyList<ActivityItem> RecentActivity,
    IReadOnlyList<DailyActivity> ActivityByDay,
    IReadOnlyList<CoreEntity> CoreEntities,
    long DatabaseBytes,
    DateTime? LastUnlockedUtc,
    IReadOnlyList<QuickDossier> QuickAccess,
    IReadOnlyList<TypeLink> TypeLinks);

public interface IDashboardQueries
{
    /// <param name="activityLimit">Rows in the event stream.</param>
    /// <param name="days">Length of the daily activity series, ending today (local time).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    Task<DashboardSnapshot> GetSnapshotAsync(int activityLimit = 25, int days = 14, CancellationToken cancellationToken = default);
}
