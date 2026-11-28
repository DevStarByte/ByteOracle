namespace ByteOracle.Domain.Objects;

/// <summary>A person, organization, location or any other typed subject of interest.</summary>
public sealed class Entity : IntelObject
{
    public Entity(string title, Guid entityTypeId)
        : base(title)
    {
        EntityTypeId = entityTypeId;
    }

    public override ObjectKind Kind => ObjectKind.Entity;

    public Guid EntityTypeId { get; set; }

    public EntityType? EntityType { get; set; }

    /// <summary>Field values, validated against <see cref="Objects.EntityType.FieldSchemaJson"/>.</summary>
    public string FieldsJson { get; set; } = "{}";

    /// <summary>Attached image shown as this entity's portrait.</summary>
    public Guid? ProfileImageId { get; set; }

    public string ContentJson { get; set; } = string.Empty;

    public string ContentText { get; set; } = string.Empty;
}
