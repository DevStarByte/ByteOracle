using ByteOracle.Domain.Objects;

namespace ByteOracle.Application.Relationships;

public sealed record RelationshipTypeInfo(Guid Id, string Key, string Label, string InverseLabel, bool IsDirected, string Color, bool IsBuiltIn)
{
    /// <summary>Managed automatically from @-mentions; never created or edited by hand.</summary>
    public bool IsAutomatic => Key == RelationshipKeys.MentionedIn;

    /// <summary>File attachments; managed through the attachments panel, not the connections panel.</summary>
    public bool IsAttachment => Key == RelationshipKeys.AttachedTo;

    /// <summary>Links the user cannot create or edit as ordinary connections.</summary>
    public bool IsManaged => IsAutomatic || IsAttachment;
}

public static class RelationshipKeys
{
    public const string MentionedIn = "mentioned_in";
    public const string AttachedTo = "attached_to";
}

/// <summary>A record as it appears at the end of a link or as a graph node.</summary>
public sealed record RecordRef(Guid Id, ObjectKind Kind, string RefCode, string Title, string? TypeKey, string? TypeColor, string? TypeIcon, bool IsArchived, Guid? ProfileImageId = null);

/// <summary>
/// A relationship seen from one record. <see cref="Outgoing"/> tells whether that record is the
/// source; the UI reads <see cref="RelationshipTypeInfo.Label"/> for outgoing and
/// <see cref="RelationshipTypeInfo.InverseLabel"/> for incoming links.
/// </summary>
public sealed record RelationshipView(
    Guid Id,
    RelationshipTypeInfo Type,
    bool Outgoing,
    RecordRef Other,
    string Note,
    int Confidence,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    DateTime CreatedAtUtc);

public sealed record RelationshipInput(
    Guid SourceId,
    Guid TargetId,
    Guid TypeId,
    string Note,
    int Confidence,
    DateOnly? ValidFrom,
    DateOnly? ValidTo);

public sealed record GraphEdge(Guid Id, Guid SourceId, Guid TargetId, RelationshipTypeInfo Type, int Confidence);

public sealed record GraphData(IReadOnlyList<RecordRef> Nodes, IReadOnlyList<GraphEdge> Edges, bool Truncated);

/// <summary>Neighbourhood query; <see cref="CenterId"/> null means the whole vault.</summary>
public sealed record GraphQuery(
    Guid? CenterId = null,
    int Depth = 2,
    IReadOnlySet<Guid>? RelationshipTypeIds = null,
    bool IncludeMentions = true,
    bool IncludeArchived = false,
    int MaxNodes = 400);
