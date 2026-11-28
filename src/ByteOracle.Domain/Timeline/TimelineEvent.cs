using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;

namespace ByteOracle.Domain.Timeline;

/// <summary>
/// Something that happened, on a (possibly partial) date, involving records: "14 Nov 2026 22:41, courier seen at Pier 41".
/// <see cref="Date"/> is a partial ISO date (<c>2026</c>, <c>2026-11</c>, <c>2026-11-14</c>).
/// </summary>
public sealed class TimelineEvent
{
    public TimelineEvent(string title, string date)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(date);
        Title = title;
        Date = date;
    }

    public Guid Id { get; private set; } = IdGenerator.NewId();

    public string Title { get; set; }

    public string Notes { get; set; } = string.Empty;

    public string Date { get; set; }

    /// <summary>Time of day as <c>HH:mm</c>, if known.</summary>
    public string? Time { get; set; }

    public bool IsApproximate { get; set; }

    public string Place { get; set; } = string.Empty;

    /// <summary>A location record the place refers to (optional).</summary>
    public Guid? PlaceId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    public List<TimelineEventRecord> Records { get; } = [];
}

/// <summary>A record involved in an event.</summary>
public sealed class TimelineEventRecord(Guid eventId, Guid recordId)
{
    public Guid EventId { get; private set; } = eventId;

    public Guid RecordId { get; private set; } = recordId;

    public IntelObject? Record { get; private set; }
}
