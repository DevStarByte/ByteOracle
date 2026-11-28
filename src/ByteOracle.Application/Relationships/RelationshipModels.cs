using ByteOracle.Domain.Objects;

namespace ByteOracle.Application.Relationships;

/// <summary>A relationship type; <see cref="LinkCount"/> is filled by <see cref="IRelationshipService.ListTypesAsync"/>.</summary>
public sealed record RelationshipTypeInfo(Guid Id, string Key, string Label, string InverseLabel, bool IsDirected, string Color, bool IsBuiltIn, int LinkCount = 0)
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
    public const string MarriedTo = "married_to";
    public const string ChildOf = "child_of";

    /// <summary>Family ties, for the "Family" filter on the Network page.</summary>
    public static readonly IReadOnlySet<string> Family = new HashSet<string>
    {
        MarriedTo, "partner_of", "ex_partner_of", ChildOf, "sibling_of", "related_to",
    };

    /// <summary>Family plus friends, acquaintances and rivals.</summary>
    public static readonly IReadOnlySet<string> Personal = new HashSet<string>(Family)
    {
        "friend_of", "knows", "rival_of", "associated",
    };

    /// <summary>Employment, hierarchy and membership.</summary>
    public static readonly IReadOnlySet<string> Work = new HashSet<string>
    {
        "works_for", "colleague_of", "reports_to", "mentor_of", "member_of", "owns",
    };
}

/// <summary>A user-defined relationship type. <see cref="InverseLabel"/> is ignored for undirected types.</summary>
public sealed record RelationshipTypeInput(string Label, string InverseLabel, bool IsDirected, string Color);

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
