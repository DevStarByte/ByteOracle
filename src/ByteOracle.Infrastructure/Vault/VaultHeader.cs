using System.Text.Json;
using System.Text.Json.Serialization;
using ByteOracle.Application.Vault;
using ByteOracle.Infrastructure.Crypto;

namespace ByteOracle.Infrastructure.Vault;

/// <summary>
/// The only unencrypted file in a vault. Contains no secrets: just identifiers, KDF cost
/// parameters and the data key wrapped once per credential ("key slot").
/// </summary>
internal sealed class VaultHeader
{
    public const string FormatName = "byteoracle-vault";
    public const int CurrentFormatVersion = 1;
    public const string PasswordSlot = "password";
    public const string RecoverySlot = "recovery";

    public string Format { get; set; } = FormatName;

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    public Guid VaultId { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public DatabaseSection Database { get; set; } = new();

    public KdfSection Kdf { get; set; } = new();

    public List<KeySlot> Slots { get; set; } = [];

    public KeySlot GetSlot(string type) =>
        Slots.FirstOrDefault(s => s.Type == type) ?? throw new VaultFormatException($"Vault header has no '{type}' key slot.");

    public void SetSlot(KeySlot slot)
    {
        Slots.RemoveAll(s => s.Type == slot.Type);
        Slots.Add(slot);
    }

    public VaultInfo ToInfo(string folder) => new(VaultId, Name, Path.GetFullPath(folder), CreatedAtUtc);

    public static VaultHeader Read(string folder)
    {
        var path = VaultLayout.Header(folder);
        if (!File.Exists(path))
        {
            throw new VaultNotFoundException(folder);
        }

        VaultHeader? header;
        try
        {
            header = JsonSerializer.Deserialize(File.ReadAllText(path), VaultHeaderJsonContext.Default.VaultHeader);
        }
        catch (JsonException ex)
        {
            throw new VaultFormatException("The vault header is damaged and cannot be read.", ex);
        }

        if (header is null || header.Format != FormatName)
        {
            throw new VaultFormatException("The folder does not contain a ByteOracle vault header.");
        }

        if (header.FormatVersion > CurrentFormatVersion)
        {
            throw new VaultFormatException(
                $"This vault was created by a newer ByteOracle version (format {header.FormatVersion}). Please update ByteOracle.");
        }

        return header;
    }

    /// <summary>Writes atomically and keeps the previous header as a backup copy.</summary>
    public void Write(string folder)
    {
        var path = VaultLayout.Header(folder);
        var temp = path + ".tmp";
        var json = JsonSerializer.Serialize(this, VaultHeaderJsonContext.Default.VaultHeader);
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(json);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(path))
        {
            File.Copy(path, VaultLayout.HeaderBackup(folder), overwrite: true);
        }

        File.Move(temp, path, overwrite: true);
    }

    public sealed class DatabaseSection
    {
        public string File { get; set; } = VaultLayout.DatabaseFile;

        /// <summary>SQLite3 Multiple Ciphers scheme. "sqlcipher" (v4) keeps the file readable by standard SQLCipher tools.</summary>
        public string Cipher { get; set; } = "sqlcipher";

        public int CipherLegacyVersion { get; set; } = 4;
    }

    public sealed class KdfSection
    {
        public string Algorithm { get; set; } = "argon2id";

        public int MemoryKiB { get; set; }

        public int Iterations { get; set; }

        public int Parallelism { get; set; }

        public KdfParameters ToParameters() => new(MemoryKiB, Iterations, Parallelism);

        public static KdfSection From(KdfParameters p) =>
            new() { MemoryKiB = p.MemoryKiB, Iterations = p.Iterations, Parallelism = p.Parallelism };
    }

    public sealed class KeySlot
    {
        public string Type { get; set; } = string.Empty;

        public byte[] Salt { get; set; } = [];

        public byte[] Nonce { get; set; } = [];

        public byte[] Ciphertext { get; set; } = [];

        public byte[] Tag { get; set; } = [];

        public DateTime UpdatedAtUtc { get; set; }

        public WrappedKey ToWrapped() => new(Nonce, Ciphertext, Tag);

        public static KeySlot From(string type, byte[] salt, WrappedKey wrapped) => new()
        {
            Type = type,
            Salt = salt,
            Nonce = wrapped.Nonce,
            Ciphertext = wrapped.Ciphertext,
            Tag = wrapped.Tag,
            UpdatedAtUtc = DateTime.UtcNow,
        };
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(VaultHeader))]
internal sealed partial class VaultHeaderJsonContext : JsonSerializerContext;
