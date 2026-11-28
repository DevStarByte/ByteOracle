using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace ByteOracle.Desktop.Tests;

public sealed class TempFilesTests
{
    [Fact]
    public void Cleanup_never_touches_folders_it_did_not_create()
    {
        // Looks like ours by name, but has no marker: must survive.
        var lookalike = Path.Combine(Path.GetTempPath(), "byteoracle-open-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(lookalike);
        File.WriteAllText(Path.Combine(lookalike, "important.txt"), "user data");
        try
        {
            using var temp = new TempFiles(new LockedVault(), NullLogger<TempFiles>.Instance);
            Assert.True(File.Exists(Path.Combine(lookalike, "important.txt")));
        }
        finally
        {
            Directory.Delete(lookalike, recursive: true);
        }
    }

    [Fact]
    public void Copies_are_private_and_wiped()
    {
        using var temp = new TempFiles(new LockedVault(), NullLogger<TempFiles>.Instance);
        var path = temp.CreatePath("../../evil name.pdf");
        Assert.Equal("evil name.pdf", Path.GetFileName(path)); // directory parts are dropped: no path traversal
        Assert.StartsWith(Path.Combine(Path.GetTempPath(), "byteoracle-open-"), path, StringComparison.Ordinal);
        File.WriteAllText(path, "decrypted");
        TempFiles.RestrictFile(path);
        Assert.Equal(1, temp.Count);

        temp.WipeAll();
        Assert.False(File.Exists(path));
        Assert.Equal(0, temp.Count);
    }

    private sealed class LockedVault : IVaultService
    {
        public VaultState State => VaultState.Locked;

        public VaultInfo? Current => null;

        public event EventHandler<VaultState>? StateChanged
        {
            add { }
            remove { }
        }

        public VaultInfo Inspect(string folderPath) => throw new NotSupportedException();

        public bool IsVault(string folderPath) => false;

        public bool IsInUse(string folderPath) => false;

        public Task<VaultCreationResult> CreateAsync(string folderPath, string name, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UnlockAsync(string folderPath, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task RecoverAsync(string folderPath, string recoveryKey, string newPassword, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Lock()
        {
        }

        public Task<bool> DeleteAsync(string folderPath, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
