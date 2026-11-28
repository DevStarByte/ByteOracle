using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;

namespace ByteOracle.Application.Records;

public sealed record TagInfo(Guid Id, string Name, string Color);

public sealed record TagUsage(Guid Id, string Name, string Color, int Count);

public sealed record CategoryInfo(Guid Id, string Name, Guid? ParentId);

public sealed record EntityTypeInfo(Guid Id, string Key, string Label, string Icon, string Color, bool IsBuiltIn = true, IReadOnlyList<CustomField>? CustomFields = null, int EntityCount = 0)
{
    public IReadOnlyList<CustomField> Fields => CustomFields ?? [];

    /// <summary>Built-in and custom field sections of this type.</summary>
    public IReadOnlyList<FieldSection> Sections => FieldCatalog.Sections(Key, Fields);
}

/// <summary>Values for creating or editing an entity type. Built-in types keep their name; their icon, color and custom fields can change.</summary>
public sealed record EntityTypeInput(string Label, string Icon, string Color, IReadOnlyList<CustomFieldInput> Fields);

/// <summary>A custom field as edited; <c>Key</c> is null for a new field.</summary>
public sealed record CustomFieldInput(string? Key, string Label, FieldKind Kind, bool Multiple = false);

// ---------------------------------------------------------------- dossiers

public sealed record DossierListItem(
    Guid Id,
    string RefCode,
    string Title,
    string Summary,
    DossierStatus Status,
    Sensitivity Sensitivity,
    string? CategoryName,
    IReadOnlyList<TagInfo> Tags,
    bool IsPinned,
    bool IsArchived,
    DateTime UpdatedAtUtc);

public sealed record DossierDetail(
    Guid Id,
    string RefCode,
    string Title,
    string Summary,
    DossierStatus Status,
    Sensitivity Sensitivity,
    Guid? CategoryId,
    IReadOnlyList<TagInfo> Tags,
    string ContentJson,
    bool IsPinned,
    bool IsArchived,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

/// <summary>Editable fields of a dossier. <paramref name="ContentText"/> is the plain-text projection used for search.</summary>
public sealed record DossierInput(
    string Title,
    string Summary,
    DossierStatus Status,
    Sensitivity Sensitivity,
    Guid? CategoryId,
    IReadOnlyList<string> Tags,
    string ContentJson,
    string ContentText);

public sealed record DossierQuery(
    string? Text = null,
    DossierStatus? Status = null,
    Guid? CategoryId = null,
    Guid? TagId = null,
    bool IncludeArchived = false);

// ---------------------------------------------------------------- entities

public sealed record EntityListItem(
    Guid Id,
    string RefCode,
    string Title,
    string Summary,
    EntityTypeInfo Type,
    Sensitivity Sensitivity,
    IReadOnlyList<TagInfo> Tags,
    bool IsPinned,
    bool IsArchived,
    DateTime UpdatedAtUtc,
    Guid? ProfileImageId = null);

public sealed record EntityDetail(
    Guid Id,
    string RefCode,
    string Title,
    string Summary,
    EntityTypeInfo Type,
    Sensitivity Sensitivity,
    IReadOnlyList<TagInfo> Tags,
    string ContentJson,
    bool IsPinned,
    bool IsArchived,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    Guid? ProfileImageId = null,
    IReadOnlyDictionary<string, IReadOnlyList<FieldValue>>? Fields = null)
{
    /// <summary>Profile field values by field key (see <see cref="FieldCatalog"/>); linked titles are current.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<FieldValue>> FieldValues => Fields ?? EmptyFields;

    private static readonly Dictionary<string, IReadOnlyList<FieldValue>> EmptyFields = [];
}

/// <summary>Values for creating or updating an entity. <c>Fields</c> holds profile field values by key; null leaves the stored fields unchanged.</summary>
public sealed record EntityInput(
    string Title,
    string Summary,
    Guid EntityTypeId,
    Sensitivity Sensitivity,
    IReadOnlyList<string> Tags,
    string ContentJson,
    string ContentText,
    IReadOnlyDictionary<string, IReadOnlyList<FieldValue>>? Fields = null);

public sealed record EntityQuery(
    string? Text = null,
    Guid? EntityTypeId = null,
    Guid? TagId = null,
    bool IncludeArchived = false,
    IReadOnlyList<string>? Tags = null,
    IReadOnlyList<Sensitivity>? Sensitivities = null,
    bool? HasPhoto = null,
    IReadOnlyList<FieldCondition>? Conditions = null);

/// <summary>A user-correctable input problem, e.g. a missing title.</summary>
public sealed class RecordValidationException : Exception
{
    public RecordValidationException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    public RecordValidationException()
    {
        Field = string.Empty;
    }

    public RecordValidationException(string message)
        : base(message)
    {
        Field = string.Empty;
    }

    public RecordValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Field = string.Empty;
    }

    public string Field { get; }
}

public sealed class RecordNotFoundException : Exception
{
    public RecordNotFoundException(Guid id)
        : base($"Record {id} does not exist.")
    {
    }

    public RecordNotFoundException()
    {
    }

    public RecordNotFoundException(string message)
        : base(message)
    {
    }

    public RecordNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
