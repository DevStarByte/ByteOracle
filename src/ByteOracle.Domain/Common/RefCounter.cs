namespace ByteOracle.Domain.Common;

/// <summary>Next free sequence number per reference prefix and year.</summary>
public sealed class RefCounter
{
    public RefCounter(string prefix, int year)
    {
        Prefix = prefix;
        Year = year;
        Next = 1;
    }

    public string Prefix { get; private set; }

    public int Year { get; private set; }

    public int Next { get; private set; }

    public RefCode Take() => new(Prefix, Year, Next++);
}
