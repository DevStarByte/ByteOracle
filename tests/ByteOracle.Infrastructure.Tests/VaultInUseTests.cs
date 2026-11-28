using ByteOracle.Application.Vault;

namespace ByteOracle.Infrastructure.Tests;

/// <summary>A vault that is unlocked cannot be opened by a second window or deleted from elsewhere.</summary>
public sealed class VaultInUseTests : IDisposable
{
    private readonly TestVault _vault = new();

    public void Dispose() => _vault.Dispose();

    [Fact]
    public async Task An_unlocked_vault_cannot_be_opened_twice()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Busy", TestVault.Password);
        using var second = TestVault.CreateService();

        Assert.True(second.IsInUse(_vault.Folder));
        await Assert.ThrowsAsync<VaultInUseException>(() => second.UnlockAsync(_vault.Folder, TestVault.Password));
        Assert.Equal(VaultState.Locked, second.State);

        _vault.Service.Lock();
        Assert.False(second.IsInUse(_vault.Folder));
        await second.UnlockAsync(_vault.Folder, TestVault.Password);
        Assert.Equal(VaultState.Unlocked, second.State);
        Assert.True(_vault.Service.IsInUse(_vault.Folder));
        second.Lock();
    }

    [Fact]
    public async Task An_open_vault_is_not_deleted_from_elsewhere()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Busy", TestVault.Password);
        using var other = TestVault.CreateService();

        await Assert.ThrowsAsync<VaultInUseException>(() => other.DeleteAsync(_vault.Folder, TestVault.Password));
        Assert.True(other.IsVault(_vault.Folder));

        _vault.Service.Lock();
        Assert.True(await other.DeleteAsync(_vault.Folder, TestVault.Password)); // lock file removed with the vault
        Assert.False(Directory.Exists(_vault.Folder));
    }

    [Fact]
    public async Task A_lock_file_left_by_a_crash_does_not_block_opening()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Crash", TestVault.Password);
        _vault.Service.Lock();
        await File.WriteAllTextAsync(Path.Combine(_vault.Folder, "vault.lock"), string.Empty); // stale file, no holder

        await _vault.Service.UnlockAsync(_vault.Folder, TestVault.Password);
        Assert.Equal(VaultState.Unlocked, _vault.Service.State);
    }
}
