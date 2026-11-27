using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;

namespace ByteOracle.Domain.Relationships;

/// <summary>A typed edge between any two <see cref="IntelObject"/> records.</summary>
public sealed class Relationship
{
    public Relationship(Guid sourceId, Guid targetId, Guid typeId)
    {
        if (sourceId == targetId)
        {
            throw new ArgumentException("A record cannot be related to itself.", nameof(targetId));
        }

        SourceId = sourceId;
        TargetId = targetId;
        TypeId = typeId;
    }

    public Guid Id { get; private set; } = IdGenerator.NewId();

    public Guid SourceId { get; private set; }

    public IntelObject? Source { get; private set; }

    public Guid TargetId { get; private set; }

    public IntelObject? Target { get; private set; }

    public Guid TypeId { get; set; }

    public RelationshipType? Type { get; private set; }

    public string Note { get; set; } = string.Empty;

    /// <summary>Analyst confidence from 0 (unverified) to 100 (confirmed).</summary>
    public int Confidence
    {
        get;
        set => field = Math.Clamp(value, 0, 100);
    } = 50;

    public DateOnly? ValidFrom { get; set; }

    public DateOnly? ValidTo { get; set; }

    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;
}
