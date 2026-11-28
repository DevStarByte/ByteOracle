using System.Security.Cryptography;
using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Vault;
using ByteOracle.Domain.Activity;
using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Relationships;
using ByteOracle.Infrastructure.Crypto;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ByteOracle.Infrastructure.Vault;

/// <summary>
/// Key hierarchy: a random data key (DEK) is wrapped by a password-derived key (Argon2id) and by
/// a recovery-key-derived key (HKDF). The database and file keys are HKDF sub-keys of the DEK,
/// so changing the password never re-encrypts data.
/// </summary>
internal sealed partial class VaultService : IVaultService, IVaultDatabase, IDisposable
{
    private const string DatabaseKeyPurpose = "byteoracle:db:v1";
    private const string FilesKeyPurpose = "byteoracle:files:v1";

    private readonly VaultCryptoOptions _options;
    private readonly IClock _clock;
    private readonly ILogger<VaultService> _logger;
    private readonly Lock _gate = new();

    private OpenVault? _open;

    public VaultService(IOptions<VaultCryptoOptions> options, IClock clock, ILogger<VaultService> logger)
    {
        _options = options.Value;
        _clock = clock;
        _logger = logger;
    }

    public event EventHandler<VaultState>? StateChanged;

    public VaultState State => _open is null ? VaultState.Locked : VaultState.Unlocked;

    public VaultInfo? Current => _open?.Info;

    /// <summary>Key for encrypting attachments; available while unlocked (used from Phase 3).</summary>
    internal SecretKey FilesKey => (_open ?? throw new InvalidOperationException("The vault is locked.")).FilesKey;

    public bool IsVault(string folderPath) => File.Exists(VaultLayout.Header(folderPath));

    public bool IsInUse(string folderPath) =>
        _open is { } open && string.Equals(open.Info.FolderPath, Path.GetFullPath(folderPath), StringComparison.Ordinal)
        || VaultLockFile.IsHeld(Path.GetFullPath(folderPath));

    public VaultInfo Inspect(string folderPath) => VaultHeader.Read(folderPath).ToInfo(folderPath);

    public ByteOracleDbContext CreateContext() =>
        (_open ?? throw new InvalidOperationException("The vault is locked.")).Database.CreateContext();

    public Task<VaultCreationResult> CreateAsync(string folderPath, string name, string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!PasswordPolicy.IsAcceptable(password))
        {
            throw new VaultException($"The password must be at least {PasswordPolicy.MinimumLength} characters long.");
        }

        return Task.Run(() => Create(Path.GetFullPath(folderPath), name.Trim(), password, cancellationToken), cancellationToken);
    }

    public Task UnlockAsync(string folderPath, string password, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                var folder = Path.GetFullPath(folderPath);
                var header = VaultHeader.Read(folder);
                var slot = header.GetSlot(VaultHeader.PasswordSlot);
                using var kek = Argon2idKdf.Derive(password, slot.Salt, header.Kdf.ToParameters());
                var dek = KeyWrap.TryUnwrap(kek, slot.ToWrapped(), header.VaultId, VaultHeader.PasswordSlot)
                          ?? throw new InvalidCredentialsException();
                cancellationToken.ThrowIfCancellationRequested();
                Open(folder, header, dek, ActivityAction.VaultUnlocked);
            },
            cancellationToken);

    public Task RecoverAsync(string folderPath, string recoveryKey, string newPassword, CancellationToken cancellationToken = default)
    {
        if (!PasswordPolicy.IsAcceptable(newPassword))
        {
            throw new VaultException($"The password must be at least {PasswordPolicy.MinimumLength} characters long.");
        }

        return Task.Run(
            () =>
            {
                var folder = Path.GetFullPath(folderPath);
                var header = VaultHeader.Read(folder);
                if (!RecoveryKey.TryParse(recoveryKey, out var secret))
                {
                    throw new InvalidCredentialsException();
                }

                var slot = header.GetSlot(VaultHeader.RecoverySlot);
                SecretKey dek;
                using (var rkek = RecoveryKey.DeriveKek(secret, slot.Salt))
                {
                    CryptographicOperations.ZeroMemory(secret);
                    dek = KeyWrap.TryUnwrap(rkek, slot.ToWrapped(), header.VaultId, VaultHeader.RecoverySlot)
                          ?? throw new InvalidCredentialsException();
                }

                header.SetSlot(CreatePasswordSlot(newPassword, header, dek));
                header.Write(folder);
                Open(folder, header, dek, ActivityAction.PasswordChanged);
                LogRecovered(_logger, header.VaultId);
            },
            cancellationToken);
    }

    public Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        var open = _open ?? throw new InvalidOperationException("The vault is locked.");
        if (!PasswordPolicy.IsAcceptable(newPassword))
        {
            throw new VaultException($"The password must be at least {PasswordPolicy.MinimumLength} characters long.");
        }

        return Task.Run(
            () =>
            {
                var header = VaultHeader.Read(open.Info.FolderPath);
                var slot = header.GetSlot(VaultHeader.PasswordSlot);
                using (var kek = Argon2idKdf.Derive(currentPassword, slot.Salt, header.Kdf.ToParameters()))
                using (var check = KeyWrap.TryUnwrap(kek, slot.ToWrapped(), header.VaultId, VaultHeader.PasswordSlot))
                {
                    if (check is null)
                    {
                        throw new InvalidCredentialsException();
                    }
                }

                header.SetSlot(CreatePasswordSlot(newPassword, header, open.DataKey));
                header.Write(open.Info.FolderPath);
                RecordActivity(open.Database, new ActivityEntry(ActivityAction.PasswordChanged));
            },
            cancellationToken);
    }

    public void Lock()
    {
        OpenVault? closing;
        lock (_gate)
        {
            closing = _open;
            _open = null;
        }

        if (closing is null)
        {
            return;
        }

        try
        {
            RecordActivity(closing.Database, new ActivityEntry(ActivityAction.VaultLocked));
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException or InvalidOperationException)
        {
            LogLockActivityFailed(_logger, ex);
        }

        closing.Dispose();
        LogLocked(_logger, closing.Info.VaultId);
        StateChanged?.Invoke(this, VaultState.Locked);
    }

    public void Dispose() => Lock();

    public Task<bool> DeleteAsync(string folderPath, string password, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                var folder = Path.GetFullPath(folderPath);
                var header = VaultHeader.Read(folder);

                // Same proof of ownership as unlocking: the password must unwrap the data key.
                var slot = header.GetSlot(VaultHeader.PasswordSlot);
                using (var kek = Argon2idKdf.Derive(password, slot.Salt, header.Kdf.ToParameters()))
                using (var dek = KeyWrap.TryUnwrap(kek, slot.ToWrapped(), header.VaultId, VaultHeader.PasswordSlot))
                {
                    if (dek is null)
                    {
                        throw new InvalidCredentialsException();
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (_open is { } open && string.Equals(open.Info.FolderPath, folder, StringComparison.Ordinal))
                {
                    Lock();
                }

                if (VaultLockFile.IsHeld(folder))
                {
                    throw new VaultInUseException("This vault is open in another ByteOracle window. Lock it there before deleting it.");
                }

                SqliteConnection.ClearAllPools();
                var removed = DeleteVaultFiles(folder, header.Database.File);
                LogDeleted(_logger, header.VaultId, removed);
                return removed;
            },
            cancellationToken);

    /// <summary>Removes exactly the files a vault consists of, never anything else that may share the folder.</summary>
    private static bool DeleteVaultFiles(string folder, string databaseFile)
    {
        var database = Path.Combine(folder, databaseFile);
        foreach (var path in new[]
                 {
                     database, database + "-wal", database + "-shm", database + "-journal",
                     VaultLayout.HeaderBackup(folder), VaultLayout.Header(folder), VaultLockFile.PathFor(folder),
                 })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        var files = VaultLayout.Files(folder);
        if (Directory.Exists(files))
        {
            Directory.Delete(files, recursive: true);
        }

        foreach (var temp in Directory.EnumerateFiles(folder, VaultLayout.HeaderFile + ".tmp"))
        {
            File.Delete(temp);
        }

        if (Directory.EnumerateFileSystemEntries(folder).Any())
        {
            return false;
        }

        Directory.Delete(folder);
        return true;
    }

    private VaultCreationResult Create(string folder, string name, string password, CancellationToken cancellationToken)
    {
        if (IsVault(folder))
        {
            throw new VaultException("This folder already contains a ByteOracle vault.");
        }

        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            throw new VaultException("Choose an empty folder for the new vault.");
        }

        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(VaultLayout.Files(folder));
        RestrictPermissions(folder);

        var kdf = _options.FixedParameters ?? Argon2idKdf.Calibrate(_options.CalibrationTarget);
        cancellationToken.ThrowIfCancellationRequested();

        var header = new VaultHeader
        {
            VaultId = Guid.CreateVersion7(),
            Name = name,
            CreatedAtUtc = _clock.UtcNow,
            Kdf = VaultHeader.KdfSection.From(kdf),
        };

        var dek = SecretKey.Generate();
        try
        {
            header.SetSlot(CreatePasswordSlot(password, header, dek));

            var (display, secret) = RecoveryKey.Generate();
            var recoverySalt = RandomNumberGenerator.GetBytes(Argon2idKdf.SaltLength);
            using (var rkek = RecoveryKey.DeriveKek(secret, recoverySalt))
            {
                CryptographicOperations.ZeroMemory(secret);
                header.SetSlot(VaultHeader.KeySlot.From(
                    VaultHeader.RecoverySlot, recoverySalt, KeyWrap.Wrap(rkek, dek, header.VaultId, VaultHeader.RecoverySlot)));
            }

            header.Write(folder);
            Open(folder, header, dek, ActivityAction.VaultCreated);
            LogCreated(_logger, header.VaultId, kdf.MemoryKiB, kdf.Iterations);
            return new VaultCreationResult(header.ToInfo(folder), display);
        }
        catch
        {
            dek.Dispose();
            throw;
        }
    }

    private static VaultHeader.KeySlot CreatePasswordSlot(string password, VaultHeader header, SecretKey dek)
    {
        var salt = RandomNumberGenerator.GetBytes(Argon2idKdf.SaltLength);
        using var kek = Argon2idKdf.Derive(password, salt, header.Kdf.ToParameters());
        return VaultHeader.KeySlot.From(VaultHeader.PasswordSlot, salt, KeyWrap.Wrap(kek, dek, header.VaultId, VaultHeader.PasswordSlot));
    }

    /// <summary>Takes ownership of <paramref name="dek"/>.</summary>
    private void Open(string folder, VaultHeader header, SecretKey dek, ActivityAction action)
    {
        Lock();

        VaultLockFile inUse;
        try
        {
            inUse = VaultLockFile.Acquire(folder);
        }
        catch
        {
            dek.Dispose();
            throw;
        }

        var salt = header.VaultId.ToByteArray();
        var database = new VaultDatabase(folder, header, dek.DeriveSubKey(DatabaseKeyPurpose, salt));
        var open = new OpenVault(header.ToInfo(folder), dek, dek.DeriveSubKey(FilesKeyPurpose, salt), database, inUse);
        try
        {
            using (var context = database.CreateContext())
            {
                context.Database.Migrate();
                // New vaults get every built-in type; older vaults get the ones added since they were created.
                var entityKeys = context.EntityTypes.Select(t => t.Key).ToHashSet();
                context.EntityTypes.AddRange(EntityType.CreateBuiltIns().Where(t => !entityKeys.Contains(t.Key)));
                var relationshipKeys = context.RelationshipTypes.Select(t => t.Key).ToHashSet();
                context.RelationshipTypes.AddRange(RelationshipType.CreateBuiltIns().Where(t => !relationshipKeys.Contains(t.Key)));
                context.SaveChanges();
            }

            RecordActivity(database, new ActivityEntry(action));
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26)
        {
            // SQLITE_NOTADB: header unwrapped fine but the database key does not match the file.
            open.Dispose();
            throw new VaultFormatException("The vault database could not be decrypted. It may be damaged or belong to another vault.", ex);
        }
        catch
        {
            open.Dispose();
            throw;
        }

        lock (_gate)
        {
            _open = open;
        }

        StateChanged?.Invoke(this, VaultState.Unlocked);
    }

    private static void RecordActivity(VaultDatabase database, ActivityEntry entry)
    {
        using var context = database.CreateContext();
        context.Activity.Add(entry);
        context.SaveChanges();
    }

    private static void RestrictPermissions(string folder)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Vault {VaultId} created (Argon2id m={MemoryKiB} KiB, t={Iterations})")]
    private static partial void LogCreated(ILogger logger, Guid vaultId, int memoryKiB, int iterations);

    [LoggerMessage(Level = LogLevel.Information, Message = "Vault {VaultId} locked")]
    private static partial void LogLocked(ILogger logger, Guid vaultId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Vault {VaultId} recovered with recovery key; password reset")]
    private static partial void LogRecovered(ILogger logger, Guid vaultId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Vault {VaultId} deleted (folder removed: {FolderRemoved})")]
    private static partial void LogDeleted(ILogger logger, Guid vaultId, bool folderRemoved);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not record lock activity")]
    private static partial void LogLockActivityFailed(ILogger logger, Exception exception);

    private sealed class OpenVault(VaultInfo info, SecretKey dataKey, SecretKey filesKey, VaultDatabase database, VaultLockFile inUse) : IDisposable
    {
        public VaultInfo Info { get; } = info;

        public SecretKey DataKey { get; } = dataKey;

        public SecretKey FilesKey { get; } = filesKey;

        public VaultDatabase Database { get; } = database;

        public void Dispose()
        {
            Database.Dispose();
            FilesKey.Dispose();
            DataKey.Dispose();
            inUse.Dispose();
        }
    }
}
