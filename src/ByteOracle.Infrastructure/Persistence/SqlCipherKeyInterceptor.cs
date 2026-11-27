using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ByteOracle.Infrastructure.Persistence;

/// <summary>
/// Keys every new SQLite connection before EF touches it. Connection pooling is disabled for
/// vault databases, so each physical connection passes through here exactly once.
/// The key is a raw 256-bit key (no passphrase KDF), already derived from the vault's data key.
/// </summary>
internal sealed class SqlCipherKeyInterceptor : DbConnectionInterceptor
{
    private readonly string _pragmas;

    public SqlCipherKeyInterceptor(string cipher, int legacyVersion, string hexKey)
    {
        // Values are internal constants and hex digits only, never user input.
        _pragmas =
            $"PRAGMA cipher = '{cipher}'; PRAGMA legacy = {legacyVersion}; PRAGMA key = \"x'{hexKey}'\";" +
            " PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA synchronous = NORMAL;";
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Apply(connection);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Apply(connection);
        return Task.CompletedTask;
    }

    internal static void ApplyTo(DbConnection connection, string cipher, int legacyVersion, string hexKey) =>
        new SqlCipherKeyInterceptor(cipher, legacyVersion, hexKey).Apply(connection);

    private void Apply(DbConnection connection)
    {
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Built from constants and a hex-encoded key, see constructor.
        command.CommandText = _pragmas;
#pragma warning restore CA2100
        command.ExecuteNonQuery();
    }
}
