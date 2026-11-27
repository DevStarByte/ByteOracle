namespace ByteOracle.Infrastructure.Crypto;

/// <summary>Argon2id cost parameters, persisted in the vault header so unlock uses the same cost.</summary>
public sealed record KdfParameters(int MemoryKiB, int Iterations, int Parallelism)
{
    /// <summary>Floor that calibration never goes below (well above OWASP's 19 MiB / t=2 minimum).</summary>
    public static KdfParameters Minimum { get; } = new(64 * 1024, 3, 1);

    /// <summary>Cheap parameters for automated tests only.</summary>
    public static KdfParameters Testing { get; } = new(1024, 1, 1);

    public void Validate()
    {
        if (MemoryKiB < 1024 || MemoryKiB > 4 * 1024 * 1024 || Iterations is < 1 or > 64 || Parallelism is < 1 or > 16)
        {
            throw new ArgumentOutOfRangeException(nameof(MemoryKiB), "Argon2id parameters are outside the supported range.");
        }
    }
}
