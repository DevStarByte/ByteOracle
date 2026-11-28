using ByteOracle.Application.Vault;

namespace ByteOracle.Infrastructure.Vault;

/// <summary>
/// Exclusive lock on <c>vault.lock</c>, held while a vault is unlocked. A second window, the demo seed or
/// "delete vault" cannot open or remove a vault that is in use, so two writers never meet in one database.
/// The operating system releases the lock if the app crashes; a leftover file is harmless.
/// </summary>
internal sealed class VaultLockFile : IDisposable
{
    public const string FileName = "vault.lock";

    private readonly FileStream _stream;

    private VaultLockFile(FileStream stream) => _stream = stream;

    public static string PathFor(string folder) => Path.Combine(folder, FileName);

    /// <summary>Takes the lock or throws <see cref="VaultInUseException"/>.</summary>
    public static VaultLockFile Acquire(string folder)
    {
        try
        {
            // FileShare.None is an exclusive advisory lock on Linux/macOS and a sharing lock on Windows.
            return new VaultLockFile(new FileStream(PathFor(folder), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1));
        }
        catch (IOException ex) when (ex is not FileNotFoundException and not DirectoryNotFoundException)
        {
            throw new VaultInUseException("This vault is open in another ByteOracle window. Lock it there first.", ex);
        }
    }

    /// <summary>True when some process currently holds the lock.</summary>
    public static bool IsHeld(string folder)
    {
        if (!File.Exists(PathFor(folder)))
        {
            return false;
        }

        try
        {
            Acquire(folder).Dispose();
            return false;
        }
        catch (VaultInUseException)
        {
            return true;
        }
    }

    public void Dispose() => _stream.Dispose();
}
