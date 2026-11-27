using ByteOracle.Application.Abstractions;
using ByteOracle.Infrastructure.Crypto;
using ByteOracle.Infrastructure.Vault;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ByteOracle.Infrastructure.Tests;

/// <summary>Temporary vault folder plus a service configured with cheap KDF parameters.</summary>
internal sealed class TestVault : IDisposable
{
    public const string Password = "correct horse battery staple";

    public TestVault()
    {
        Root = Path.Combine(Path.GetTempPath(), "byteoracle-tests", Guid.NewGuid().ToString("N"));
        Folder = Path.Combine(Root, "vault");
        Service = CreateService();
    }

    public string Root { get; }

    public string Folder { get; }

    public VaultService Service { get; }

    public static VaultService CreateService() => new(
        Options.Create(new VaultCryptoOptions { FixedParameters = KdfParameters.Testing }),
        new SystemClock(),
        NullLogger<VaultService>.Instance);

    public void Dispose()
    {
        Service.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
