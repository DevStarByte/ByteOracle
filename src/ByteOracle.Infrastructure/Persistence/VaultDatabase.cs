using ByteOracle.Infrastructure.Crypto;
using ByteOracle.Infrastructure.Vault;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Persistence;

/// <summary>Creates DbContexts for one unlocked vault database. Disposing it forgets the database key.</summary>
public interface IVaultDatabase
{
    ByteOracleDbContext CreateContext();
}

internal sealed class VaultDatabase : IVaultDatabase, IDisposable
{
    private readonly SecretKey _databaseKey;
    private readonly DbContextOptions<ByteOracleDbContext> _options;
    private bool _disposed;

    public VaultDatabase(string folder, VaultHeader header, SecretKey databaseKey)
    {
        _databaseKey = databaseKey;
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(folder, header.Database.File),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();

        _options = new DbContextOptionsBuilder<ByteOracleDbContext>()
            .UseSqlite(connectionString)
            .AddInterceptors(new SqlCipherKeyInterceptor(header.Database.Cipher, header.Database.CipherLegacyVersion, databaseKey.ToHex()))
            .Options;
    }

    public ByteOracleDbContext CreateContext()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new ByteOracleDbContext(_options);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _databaseKey.Dispose();
        SqliteConnection.ClearAllPools();
    }
}
