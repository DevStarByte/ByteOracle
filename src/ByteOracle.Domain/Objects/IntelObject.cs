using ByteOracle.Domain.Common;
using ByteOracle.Domain.Taxonomy;

namespace ByteOracle.Domain.Objects;

/// <summary>
/// Common base for everything that can be linked, tagged, searched and audited:
/// dossiers, entities and files. Persisted with table-per-type inheritance so that
/// relationships can reference any record through a single foreign key.
/// </summary>
public abstract class IntelObject
{
    protected IntelObject(string title)
    {
        Rename(title);
    }

    public Guid Id { get; private set; } = IdGenerator.NewId();

    public abstract ObjectKind Kind { get; }

    /// <summary>Case reference, assigned once when the record is first saved.</summary>
    public string RefCode { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public Sensitivity Sensitivity { get; set; } = Sensitivity.Internal;

    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; private set; } = DateTime.UtcNow;

    public DateTime? ArchivedAtUtc { get; private set; }

    /// <summary>Pinned records appear under quick access on the dashboard.</summary>
    public bool IsPinned { get; set; }

    public bool IsArchived => ArchivedAtUtc is not null;

    public ICollection<Tag> Tags { get; } = new List<Tag>();

    public void Rename(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Title = title.Trim();
    }

    public void AssignRefCode(RefCode code)
    {
        if (!string.IsNullOrEmpty(RefCode))
        {
            throw new InvalidOperationException($"Record {Id} already has reference code {RefCode}.");
        }

        RefCode = code.ToString();
    }

    public void Touch(DateTime utcNow) => UpdatedAtUtc = utcNow;

    public void Archive(DateTime utcNow) => ArchivedAtUtc ??= utcNow;

    public void Restore() => ArchivedAtUtc = null;
}
