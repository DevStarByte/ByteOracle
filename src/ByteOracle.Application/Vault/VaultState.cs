namespace ByteOracle.Application.Vault;

public enum VaultState
{
    Locked,
    Unlocked,
}

/// <summary>Public, non-secret facts about a vault, readable without unlocking it.</summary>
public sealed record VaultInfo(Guid VaultId, string Name, string FolderPath, DateTime CreatedAtUtc);

/// <summary>Result of creating a vault. The recovery key is shown once and never stored in plaintext.</summary>
public sealed record VaultCreationResult(VaultInfo Vault, string RecoveryKey);
