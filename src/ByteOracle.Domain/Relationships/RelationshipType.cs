using ByteOracle.Domain.Common;

namespace ByteOracle.Domain.Relationships;

/// <summary>A kind of link, e.g. "works for" / "employs".</summary>
public sealed class RelationshipType
{
    public RelationshipType(string key, string label, string inverseLabel, bool isDirected, string color, bool isBuiltIn = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Key = key;
        Label = label;
        InverseLabel = inverseLabel;
        IsDirected = isDirected;
        Color = color;
        IsBuiltIn = isBuiltIn;
    }

    public Guid Id { get; private set; } = IdGenerator.NewId();

    public string Key { get; private set; }

    public string Label { get; set; }

    public string InverseLabel { get; set; }

    public bool IsDirected { get; set; }

    public string Color { get; set; }

    public bool IsBuiltIn { get; private set; }

    public static IReadOnlyList<RelationshipType> CreateBuiltIns() =>
    [
        new("associated", "associated with", "associated with", false, "#6B7A90", true),
        new("member_of", "member of", "has member", true, "#8C7AE6", true),
        new("works_for", "works for", "employs", true, "#4FB8A8", true),
        new("owns", "owns", "owned by", true, "#D4A35F", true),
        new("located_at", "located at", "location of", true, "#D4A35F", true),
        new("lives_in", "lives in", "residence of", true, "#C98500", true),
        new("related_to", "related to", "related to", false, "#5FA8D3", true),
        new("mentioned_in", "mentioned in", "mentions", true, "#6B7A90", true),
        new("subject_of", "subject of", "concerns", true, "#3FB8D4", true),
        new("attached_to", "attached to", "has attachment", true, "#5F6F82", true),

        // Personal and family
        new("married_to", "married to", "married to", false, "#E5484D", true),
        new("partner_of", "partner of", "partner of", false, "#D55181", true),
        new("ex_partner_of", "former partner of", "former partner of", false, "#B07A93", true),
        new("child_of", "child of", "parent of", true, "#F07A3A", true),
        new("sibling_of", "sibling of", "sibling of", false, "#E0A02E", true),
        new("friend_of", "friend of", "friend of", false, "#3FBF7F", true),
        new("knows", "knows", "knows", false, "#7F9CB5", true),
        new("rival_of", "rival of", "rival of", false, "#C0392B", true),

        // Work
        new("colleague_of", "colleague of", "colleague of", false, "#2BA3A3", true),
        new("reports_to", "reports to", "manages", true, "#3987E5", true),
        new("mentor_of", "mentor of", "mentored by", true, "#7A8CFF", true),
    ];
}
