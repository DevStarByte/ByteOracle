using ByteOracle.Application.Vault;
using Microsoft.Extensions.Logging;

namespace ByteOracle.Desktop.Services;

/// <summary>
/// Decrypted copies for "open with system app". They live in a private folder
/// (<c>byteoracle-open-*</c> under the system temp directory, marked with a marker file, mode 0700, files 0600), are overwritten
/// with zeros and deleted when the vault locks or the app exits, and leftovers from a crash are
/// cleared on the next start. Best effort: once another program has the file open, it may keep its
/// own copies (e.g. caches or recent-file lists) outside ByteOracle's control.
/// </summary>
public sealed partial class TempFiles : IDisposable
{
    private const string Prefix = "byteoracle-open-";

    /// <summary>Only folders containing this marker are ever deleted, so unrelated folders are never touched.</summary>
    private const string Marker = ".byteoracle-decrypted-copies";
    private readonly ILogger<TempFiles> _logger;
    private readonly IVaultService _vault;
    private string? _folder;

    public TempFiles(IVaultService vault, ILogger<TempFiles> logger)
    {
        _vault = vault;
        _logger = logger;
        _vault.StateChanged += OnVaultStateChanged;
        CleanLeftovers();
    }

    /// <summary>Number of decrypted copies currently on disk.</summary>
    public int Count => _folder is not null && Directory.Exists(_folder)
        ? Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).Count(f => Path.GetFileName(f) != Marker)
        : 0;

    /// <summary>Creates a private path for a decrypted copy; the caller writes the content.</summary>
    public string CreatePath(string fileName)
    {
        _folder ??= CreatePrivateFolder();
        var safe = string.Concat(Path.GetFileName(fileName).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var unique = Path.Combine(_folder, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(unique);
        Restrict(unique, directory: true);
        return Path.Combine(unique, string.IsNullOrWhiteSpace(safe) ? "file" : safe);
    }

    public static void RestrictFile(string path) => Restrict(path, directory: false);

    /// <summary>Overwrites and deletes all decrypted copies of this session.</summary>
    public void WipeAll()
    {
        if (_folder is null)
        {
            return;
        }

        Wipe(_folder);
        _folder = null;
    }

    public void Dispose()
    {
        _vault.StateChanged -= OnVaultStateChanged;
        WipeAll();
    }

    private void OnVaultStateChanged(object? sender, VaultState state)
    {
        if (state == VaultState.Locked)
        {
            WipeAll();
        }
    }

    private void CleanLeftovers()
    {
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(Path.GetTempPath(), Prefix + "*"))
            {
                if (File.Exists(Path.Combine(folder, Marker)))
                {
                    Wipe(folder);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWipeFailed(_logger, ex);
        }
    }

    private void Wipe(string folder)
    {
        try
        {
            if (!File.Exists(Path.Combine(folder, Marker)))
            {
                return; // not ours
            }

            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var length = new FileInfo(file).Length;
                    using (var stream = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.None))
                    {
                        var zeros = new byte[64 * 1024];
                        for (long written = 0; written < length; written += zeros.Length)
                        {
                            stream.Write(zeros, 0, (int)Math.Min(zeros.Length, length - written));
                        }

                        stream.Flush(flushToDisk: true);
                    }

                    File.Delete(file);
                }
                catch (IOException)
                {
                    File.Delete(file); // still in use elsewhere on some systems: at least remove the name
                }
            }

            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWipeFailed(_logger, ex);
        }
    }

    private static string CreatePrivateFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        Restrict(folder, directory: true);
        File.WriteAllText(Path.Combine(folder, Marker), "Decrypted copies opened from ByteOracle. Deleted automatically.");
        return folder;
    }

    private static void Restrict(string path, bool directory)
    {
        if (OperatingSystem.IsWindows())
        {
            return; // %TEMP% is already per-user on Windows
        }

        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | (directory ? UnixFileMode.UserExecute : 0);
        File.SetUnixFileMode(path, mode);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not wipe temporary decrypted files")]
    private static partial void LogWipeFailed(ILogger logger, Exception exception);
}
