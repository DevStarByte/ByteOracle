using ByteOracle.Domain.Common;

namespace ByteOracle.Domain.Objects;

/// <summary>Defines a category of entity and the custom fields it carries.</summary>
public sealed class EntityType
{
    public EntityType(string key, string label, string icon, string color, bool isBuiltIn = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Key = key;
        Label = label;
        Icon = icon;
        Color = color;
        IsBuiltIn = isBuiltIn;
    }

    public Guid Id { get; private set; } = IdGenerator.NewId();

    /// <summary>Stable machine key, e.g. <c>person</c>. Built-in keys are localized in the UI.</summary>
    public string Key { get; private set; }

    public string Label { get; set; }

    /// <summary>Icon name from the ByteOracle icon set.</summary>
    public string Icon { get; set; }

    /// <summary>Accent color as <c>#RRGGBB</c>.</summary>
    public string Color { get; set; }

    public bool IsBuiltIn { get; private set; }

    /// <summary>JSON array describing custom fields. Interpreted from Phase 4 onwards.</summary>
    public string FieldSchemaJson { get; set; } = "[]";

    public int SortOrder { get; set; }

    /// <summary>The six types every vault starts with.</summary>
    public static IReadOnlyList<EntityType> CreateBuiltIns() =>
    [
        new("person", "Person", "user", "#5FA8D3", true) { SortOrder = 0 },
        new("organization", "Organization", "network", "#8C7AE6", true) { SortOrder = 1 },
        new("company", "Company", "building-2", "#4FB8A8", true) { SortOrder = 2 },
        new("location", "Location", "map-pin", "#D4A35F", true) { SortOrder = 3 },
        new("group", "Group", "users", "#C77A9B", true) { SortOrder = 4 },
        new("project", "Project", "briefcase", "#7FA65A", true) { SortOrder = 5 },
    ];
}
