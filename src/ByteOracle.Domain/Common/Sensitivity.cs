namespace ByteOracle.Domain.Common;

/// <summary>Handling label shown on every record. Purely informational for a single-user vault.</summary>
public enum Sensitivity
{
    Unrestricted = 0,
    Internal = 1,
    Confidential = 2,
    Restricted = 3,
}
