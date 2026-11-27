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

    /// <summary>
    /// Categorical colors for the built-in types, in fixed order. Validated as a set against the
    /// dark panel surface (#101720): lightness band, chroma floor, CVD and normal-vision separation, 3:1 contrast.
    /// </summary>
    public static IReadOnlyList<string> BuiltInPalette { get; } = ["#3987E5", "#D95926", "#199E70", "#C98500", "#D55181", "#0CA30C"];

    /// <summary>The six types every vault starts with.</summary>
    public static IReadOnlyList<EntityType> CreateBuiltIns() =>
    [
        new("person", "Person", "user", BuiltInPalette[0], true) { SortOrder = 0 },
        new("organization", "Organization", "network", BuiltInPalette[1], true) { SortOrder = 1 },
        new("company", "Company", "building-2", BuiltInPalette[2], true) { SortOrder = 2 },
        new("location", "Location", "map-pin", BuiltInPalette[3], true) { SortOrder = 3 },
        new("group", "Group", "users", BuiltInPalette[4], true) { SortOrder = 4 },
        new("project", "Project", "briefcase", BuiltInPalette[5], true) { SortOrder = 5 },
    ];
}
