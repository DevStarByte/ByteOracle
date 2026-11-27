using System.Diagnostics;
using System.Text;
using ByteOracle.Application.Vault;
using ByteOracle.Domain.Objects;
using ByteOracle.Infrastructure.Vault;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Tests;

public sealed class VaultServiceTests : IDisposable
{
    private readonly TestVault _vault = new();

    public void Dispose() => _vault.Dispose();

    [Fact]
    public async Task Create_unlocks_vault_and_seeds_builtin_types()
    {
        var result = await _vault.Service.CreateAsync(_vault.Folder, "Operation Test", TestVault.Password);

        Assert.Equal(VaultState.Unlocked, _vault.Service.State);
        Assert.Equal("Operation Test", result.Vault.Name);
        Assert.Matches(@"^([0-9A-Z]{4}-){8}[0-9A-Z]{4}$", result.RecoveryKey);

        await using var context = _vault.Service.CreateContext();
        Assert.Equal(6, await context.EntityTypes.CountAsync());
        Assert.True(await context.RelationshipTypes.AnyAsync());
    }

    [Fact]
    public async Task Database_file_is_encrypted_on_disk()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Enc", TestVault.Password);
        await using (var context = _vault.Service.CreateContext())
        {
            var type = await context.EntityTypes.FirstAsync();
            context.Entities.Add(MakeEntity("Very Secret Person Name", type.Id));
            await context.SaveChangesAsync();
        }

        _vault.Service.Lock();

        var bytes = await File.ReadAllBytesAsync(VaultLayout.Database(_vault.Folder));
        Assert.False(Encoding.ASCII.GetString(bytes, 0, 15) == "SQLite format 3", "Database header is plaintext.");
        Assert.DoesNotContain("Very Secret Person Name", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Database_cannot_be_opened_without_key()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Enc", TestVault.Password);
        _vault.Service.Lock();

        using var connection = new SqliteConnection($"Data Source={VaultLayout.Database(_vault.Folder)};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master";
        var ex = Assert.Throws<SqliteException>(() => command.ExecuteScalar());
        Assert.Equal(26, ex.SqliteErrorCode);
    }

    [Fact]
    public async Task Unlock_with_correct_password_restores_data()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Persist", TestVault.Password);
        await using (var context = _vault.Service.CreateContext())
        {
            var type = await context.EntityTypes.FirstAsync();
            context.Entities.Add(MakeEntity("Jane Doe", type.Id));
            await context.SaveChangesAsync();
        }

        _vault.Service.Lock();
        using var second = TestVault.CreateService();
        await second.UnlockAsync(_vault.Folder, TestVault.Password);

        await using var reopened = second.CreateContext();
        Assert.Equal("Jane Doe", (await reopened.Entities.SingleAsync()).Title);
    }

    [Fact]
    public async Task Unlock_with_wrong_password_fails_and_stays_locked()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "X", TestVault.Password);
        _vault.Service.Lock();

        await Assert.ThrowsAsync<InvalidCredentialsException>(() => _vault.Service.UnlockAsync(_vault.Folder, "wrong password entirely"));
        Assert.Equal(VaultState.Locked, _vault.Service.State);
        Assert.Throws<InvalidOperationException>(() => _vault.Service.CreateContext());
    }

    [Fact]
    public async Task Recovery_key_resets_password()
    {
        var created = await _vault.Service.CreateAsync(_vault.Folder, "X", TestVault.Password);
        _vault.Service.Lock();

        const string newPassword = "a brand new passphrase 42";
        var sloppyInput = created.RecoveryKey.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal);
        await _vault.Service.RecoverAsync(_vault.Folder, sloppyInput, newPassword);
        Assert.Equal(VaultState.Unlocked, _vault.Service.State);

        _vault.Service.Lock();
        await Assert.ThrowsAsync<InvalidCredentialsException>(() => _vault.Service.UnlockAsync(_vault.Folder, TestVault.Password));
        await _vault.Service.UnlockAsync(_vault.Folder, newPassword);
    }

    [Fact]
    public async Task Mistyped_recovery_key_is_rejected_by_checksum()
    {
        var created = await _vault.Service.CreateAsync(_vault.Folder, "X", TestVault.Password);
        _vault.Service.Lock();

        var chars = created.RecoveryKey.ToCharArray();
        chars[0] = chars[0] == 'A' ? 'B' : 'A';
        await Assert.ThrowsAsync<InvalidCredentialsException>(
            () => _vault.Service.RecoverAsync(_vault.Folder, new string(chars), "another passphrase 123"));
    }

    [Fact]
    public async Task Change_password_requires_current_password()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "X", TestVault.Password);

        await Assert.ThrowsAsync<InvalidCredentialsException>(
            () => _vault.Service.ChangePasswordAsync("not the password", "new password value 1"));
        await _vault.Service.ChangePasswordAsync(TestVault.Password, "new password value 1");

        _vault.Service.Lock();
        await _vault.Service.UnlockAsync(_vault.Folder, "new password value 1");
        Assert.True(File.Exists(VaultLayout.HeaderBackup(_vault.Folder)));
    }

    [Fact]
    public async Task Key_slot_from_another_vault_is_rejected()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "A", TestVault.Password);
        _vault.Service.Lock();
        var otherFolder = Path.Combine(_vault.Root, "other");
        using var other = TestVault.CreateService();
        await other.CreateAsync(otherFolder, "B", TestVault.Password);
        other.Lock();

        // Splice vault B's password slot into vault A's header: AAD binding must reject it.
        var a = VaultHeader.Read(_vault.Folder);
        var b = VaultHeader.Read(otherFolder);
        a.SetSlot(b.GetSlot(VaultHeader.PasswordSlot));
        a.Write(_vault.Folder);

        await Assert.ThrowsAsync<InvalidCredentialsException>(() => _vault.Service.UnlockAsync(_vault.Folder, TestVault.Password));
    }

    [Fact]
    public async Task Create_refuses_non_empty_folder()
    {
        Directory.CreateDirectory(_vault.Folder);
        await File.WriteAllTextAsync(Path.Combine(_vault.Folder, "something.txt"), "x");
        await Assert.ThrowsAsync<VaultException>(() => _vault.Service.CreateAsync(_vault.Folder, "X", TestVault.Password));
    }

    [Fact]
    public async Task Short_password_is_rejected()
    {
        await Assert.ThrowsAsync<VaultException>(() => _vault.Service.CreateAsync(_vault.Folder, "X", "short"));
    }

    [Fact]
    public async Task Fts5_is_available_in_encrypted_database()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Fts", TestVault.Password);
        await using var context = _vault.Service.CreateContext();
        await context.Database.ExecuteSqlRawAsync("CREATE VIRTUAL TABLE fts_probe USING fts5(body)");
        await context.Database.ExecuteSqlRawAsync("INSERT INTO fts_probe(body) VALUES ('meeting at the harbour warehouse')");
        var hits = await context.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM fts_probe WHERE fts_probe MATCH 'harbour'").SingleAsync();
        Assert.Equal(1, hits);
    }

    [Fact]
    public async Task Opening_a_connection_is_fast_with_raw_key()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Perf", TestVault.Password);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
        {
            await using var context = _vault.Service.CreateContext();
            await context.EntityTypes.CountAsync();
        }

        // A passphrase KDF (PBKDF2, 256k rounds) would take seconds here; a raw key takes milliseconds.
        Assert.True(watch.ElapsedMilliseconds < 2000, $"20 opens took {watch.ElapsedMilliseconds} ms");
    }

    private static Entity MakeEntity(string title, Guid typeId)
    {
        var entity = new Entity(title, typeId);
        entity.AssignRefCode(new Domain.Common.RefCode("ENT", 2026, 1));
        return entity;
    }
}

public sealed class VaultDeletionTests : IDisposable
{
    private readonly TestVault _vault = new();

    public void Dispose() => _vault.Dispose();

    [Fact]
    public async Task Delete_requires_the_password_and_keeps_the_vault_otherwise()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "D", TestVault.Password);
        _vault.Service.Lock();

        await Assert.ThrowsAsync<InvalidCredentialsException>(() => _vault.Service.DeleteAsync(_vault.Folder, "wrong password here"));
        Assert.True(_vault.Service.IsVault(_vault.Folder));
        await _vault.Service.UnlockAsync(_vault.Folder, TestVault.Password); // still intact
    }

    [Fact]
    public async Task Delete_locks_an_open_vault_and_removes_the_folder()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "D", TestVault.Password);
        Assert.Equal(VaultState.Unlocked, _vault.Service.State);

        Assert.True(await _vault.Service.DeleteAsync(_vault.Folder, TestVault.Password));
        Assert.Equal(VaultState.Locked, _vault.Service.State);
        Assert.False(Directory.Exists(_vault.Folder));
    }

    [Fact]
    public async Task Delete_leaves_unrelated_files_and_their_folder_in_place()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "D", TestVault.Password);
        _vault.Service.Lock();
        var unrelated = Path.Combine(_vault.Folder, "my-notes.txt");
        await File.WriteAllTextAsync(unrelated, "not part of the vault");

        Assert.False(await _vault.Service.DeleteAsync(_vault.Folder, TestVault.Password));
        Assert.True(File.Exists(unrelated));
        Assert.False(_vault.Service.IsVault(_vault.Folder));
        Assert.Equal(["my-notes.txt"], Directory.EnumerateFileSystemEntries(_vault.Folder).Select(Path.GetFileName));
    }
}
