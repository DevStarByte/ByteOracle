using ByteOracle.Domain.Taxonomy;

namespace ByteOracle.Domain.Objects;

public enum DossierStatus
{
    Open = 0,
    Active = 1,
    Dormant = 2,
    Closed = 3,
}

/// <summary>An information file: rich-text body, category, status and linked records.</summary>
public sealed class Dossier : IntelObject
{
    public Dossier(string title)
        : base(title)
    {
    }

    public override ObjectKind Kind => ObjectKind.Dossier;

    public DossierStatus Status { get; set; } = DossierStatus.Open;

    public Guid? CategoryId { get; set; }

    public Category? Category { get; set; }

    /// <summary>Editor document (ByteOracle.Editor JSON format).</summary>
    public string ContentJson { get; set; } = string.Empty;

    /// <summary>Plain-text projection of <see cref="ContentJson"/> used by full-text search.</summary>
    public string ContentText { get; set; } = string.Empty;

    /// <summary>User-defined metadata fields as a JSON object.</summary>
    public string MetadataJson { get; set; } = "{}";
}
