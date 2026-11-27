using ByteOracle.Infrastructure.Crypto;

namespace ByteOracle.Infrastructure.Vault;

public sealed class VaultCryptoOptions
{
    /// <summary>Target unlock time used to calibrate Argon2id on vault creation.</summary>
    public TimeSpan CalibrationTarget { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Skips calibration and uses these parameters (tests only).</summary>
    public KdfParameters? FixedParameters { get; set; }
}
