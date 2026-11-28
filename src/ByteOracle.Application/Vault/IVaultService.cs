namespace ByteOracle.Application.Vault;

/// <summary>
/// Owns the lifecycle of the single open vault: create, unlock, lock and credential changes.
/// Exactly one vault can be unlocked at a time.
/// </summary>
public interface IVaultService
{
    VaultState State { get; }

    /// <summary>The unlocked vault, or <c>null</c> while locked.</summary>
    VaultInfo? Current { get; }

    event EventHandler<VaultState>? StateChanged;

    /// <summary>Reads the unencrypted header of a vault folder without unlocking it.</summary>
    VaultInfo Inspect(string folderPath);

    bool IsVault(string folderPath);


    /// <summary>True while the vault is unlocked here or in another ByteOracle window.</summary>

    bool IsInUse(string folderPath);

    Task<VaultCreationResult> CreateAsync(string folderPath, string name, string password, CancellationToken cancellationToken = default);

    Task UnlockAsync(string folderPath, string password, CancellationToken cancellationToken = default);

    /// <summary>Unlocks with the recovery key and immediately sets a new password.</summary>
    Task RecoverAsync(string folderPath, string recoveryKey, string newPassword, CancellationToken cancellationToken = default);

    Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default);

    void Lock();

    /// <summary>
    /// Permanently deletes a vault after verifying its password. Locks it first if it is open.
    /// Only the vault's own files are removed; the folder itself is removed only if nothing else is in it.
    /// </summary>
    /// <returns>Whether the folder itself was removed (false when unrelated files remain in it).</returns>
    Task<bool> DeleteAsync(string folderPath, string password, CancellationToken cancellationToken = default);
}
