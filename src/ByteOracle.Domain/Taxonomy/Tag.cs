using ByteOracle.Domain.Common;

namespace ByteOracle.Domain.Taxonomy;

public sealed class Tag
{
    public Tag(string name, string color = "#6B7A90")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        NormalizedName = Normalize(name);
        Color = color;
    }

    public Guid Id { get; private set; } = IdGenerator.NewId();

    public string Name { get; private set; }

    /// <summary>Case-insensitive unique key.</summary>
    public string NormalizedName { get; private set; }

    public string Color { get; set; }

    public static string Normalize(string name) => name.Trim().ToUpperInvariant();
}
