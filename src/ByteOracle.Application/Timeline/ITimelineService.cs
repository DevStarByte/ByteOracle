using ByteOracle.Application.Relationships;

namespace ByteOracle.Application.Timeline;

/// <summary>Where a timeline entry comes from.</summary>
public enum TimelineSource
{
    /// <summary>An event entered on the timeline.</summary>
    Event,

    /// <summary>A date field on a profile (birth, last seen, founded, custom dates, …).</summary>
    ProfileDate,
}

/// <summary>
/// One entry on the timeline. <see cref="Date"/> is a partial ISO date. For <see cref="TimelineSource.ProfileDate"/>,
/// <see cref="FieldKey"/> names the field (built-in key or custom key) and <see cref="FieldLabel"/> holds a custom field's name.
/// </summary>
public sealed record TimelineEntry(
    Guid? EventId,
    TimelineSource Source,
    string Date,
    string? Time,
    bool IsApproximate,
    string Title,
    string Notes,
    string Place,
    RecordRef? PlaceRecord,
    IReadOnlyList<RecordRef> Records,
    string? FieldKey = null,
    string? FieldLabel = null);

public sealed record TimelineQuery(Guid? RecordId = null, string? Text = null, bool IncludeProfileDates = true);

/// <summary>
/// An event as entered. <c>Date</c> may be partial (2026, 2026-11, 2026-11-14 or 14.11.2026); <c>Time</c> is optional (HH:mm);
/// <c>PlaceId</c> optionally points to a location record; <c>RecordIds</c> are the records involved.
/// </summary>
public sealed record TimelineEventInput(
    string Title,
    string Date,
    string? Time,
    bool IsApproximate,
    string Notes,
    string Place,
    Guid? PlaceId,
    IReadOnlyList<Guid> RecordIds);

public interface ITimelineService
{
    /// <summary>Entries in chronological order (earliest first). Partial dates sort at the start of their period.</summary>
    Task<IReadOnlyList<TimelineEntry>> ListAsync(TimelineQuery query, CancellationToken cancellationToken = default);

    Task<TimelineEntry> CreateAsync(TimelineEventInput input, CancellationToken cancellationToken = default);

    Task<TimelineEntry> UpdateAsync(Guid id, TimelineEventInput input, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
