using ByteOracle.Domain.Common;

namespace ByteOracle.Domain.Taxonomy;

/// <summary>Hierarchical classification for dossiers.</summary>
public sealed class Category
{
    public Category(string name, Guid? parentId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        ParentId = parentId;
    }

    public Guid Id { get; private set; } = IdGenerator.NewId();

    public string Name { get; set; }

    public Guid? ParentId { get; set; }

    public Category? Parent { get; private set; }

    public int SortOrder { get; set; }
}
