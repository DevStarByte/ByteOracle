using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ByteOracle.Infrastructure.Crypto;
using ByteOracle.Infrastructure.Vault;

namespace ByteOracle.Infrastructure.Storage;

/// <summary>Result of storing a blob: its id, plaintext size and SHA-256.</summary>
internal sealed record BlobWriteResult(string BlobId, long Size, string Sha256);

/// <summary>Raised when a blob is missing, truncated, reordered or altered.</summary>
public sealed class BlobCorruptException : Exception
{
    public BlobCorruptException(string message)
        : base(message)
    {
    }

    public BlobCorruptException()
    {
    }

    public BlobCorruptException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Encrypted file storage inside the vault's <c>files/</c> folder.
///
/// Each blob has its own key: HKDF(vault files key, "byteoracle:blob:v1:" + id). Content is split
/// into 64 KiB chunks, each sealed with AES-256-GCM. The nonce is an 8-byte random prefix plus the
/// chunk index; the associated data binds blob id, chunk index and a final-chunk flag, so swapping
/// blobs, reordering or truncating chunks, or appending data are all detected on read.
///
/// Layout: "BOBF" | version (1) | chunk size (int32 BE) | nonce prefix (8) | { ciphertext | tag(16) }*
/// </summary>
internal sealed class EncryptedBlobStore(VaultService vault)
{
    public const int ChunkSize = 64 * 1024;
    private const int TagSize = 16;
    private const int HeaderSize = 4 + 1 + 4 + 8;
    private static readonly byte[] Magic = "BOBF"u8.ToArray();

    public async Task<BlobWriteResult> WriteAsync(Stream source, CancellationToken cancellationToken = default)
    {
        var blobId = Guid.CreateVersion7().ToString("N");
        var path = PathFor(blobId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";

        using var key = KeyFor(blobId);
        using var aes = new AesGcm(key.Span, TagSize);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var prefix = RandomNumberGenerator.GetBytes(8);
        long size = 0;

        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var header = new byte[HeaderSize];
                Magic.CopyTo(header, 0);
                header[4] = 1;
                BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(5), ChunkSize);
                prefix.CopyTo(header, 9);
                await output.WriteAsync(header, cancellationToken);

                // Read one chunk ahead so the last chunk can be marked final.
                var current = new byte[ChunkSize];
                var next = new byte[ChunkSize];
                var currentLength = await ReadFullAsync(source, current, cancellationToken);
                var cipher = new byte[ChunkSize];
                var tag = new byte[TagSize];
                uint index = 0;
                while (true)
                {
                    var nextLength = currentLength == ChunkSize ? await ReadFullAsync(source, next, cancellationToken) : 0;
                    var isFinal = nextLength == 0;
                    sha.AppendData(current, 0, currentLength);
                    size += currentLength;

                    aes.Encrypt(Nonce(prefix, index), current.AsSpan(0, currentLength), cipher.AsSpan(0, currentLength), tag, Aad(blobId, index, isFinal));
                    await output.WriteAsync(cipher.AsMemory(0, currentLength), cancellationToken);
                    await output.WriteAsync(tag, cancellationToken);
                    if (isFinal)
                    {
                        break;
                    }

                    (current, next) = (next, current);
                    currentLength = nextLength;
                    index++;
                }

                CryptographicOperations.ZeroMemory(current);
                CryptographicOperations.ZeroMemory(next);
                await output.FlushAsync(cancellationToken);
            }

            File.Move(temp, path, overwrite: false);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }

        return new BlobWriteResult(blobId, size, Convert.ToHexStringLower(sha.GetHashAndReset()));
    }

    /// <summary>Decrypts a blob into <paramref name="destination"/>, verifying every chunk.</summary>
    public async Task DecryptToAsync(string blobId, Stream destination, CancellationToken cancellationToken = default)
    {
        var path = PathFor(blobId);
        if (!File.Exists(path))
        {
            throw new BlobCorruptException($"The stored file {blobId} is missing from the vault.");
        }

        using var key = KeyFor(blobId);
        using var aes = new AesGcm(key.Span, TagSize);
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);

        var header = new byte[HeaderSize];
        if (await ReadFullAsync(input, header, cancellationToken) != HeaderSize || !header.AsSpan(0, 4).SequenceEqual(Magic) || header[4] != 1)
        {
            throw new BlobCorruptException("The stored file has an unknown format.");
        }

        var chunkSize = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5));
        if (chunkSize is <= 0 or > 16 * 1024 * 1024)
        {
            throw new BlobCorruptException("The stored file has an invalid chunk size.");
        }

        var prefix = header.AsSpan(9, 8).ToArray();
        var sealedSize = chunkSize + TagSize;
        var current = new byte[sealedSize];
        var next = new byte[sealedSize];
        var plain = new byte[chunkSize];
        var currentLength = await ReadFullAsync(input, current, cancellationToken);
        uint index = 0;
        try
        {
            while (true)
            {
                if (currentLength < TagSize)
                {
                    throw new BlobCorruptException("The stored file is truncated.");
                }

                var nextLength = currentLength == sealedSize ? await ReadFullAsync(input, next, cancellationToken) : 0;
                var isFinal = nextLength == 0;
                var dataLength = currentLength - TagSize;
                try
                {
                    aes.Decrypt(Nonce(prefix, index), current.AsSpan(0, dataLength), current.AsSpan(dataLength, TagSize), plain.AsSpan(0, dataLength), Aad(blobId, index, isFinal));
                }
                catch (AuthenticationTagMismatchException ex)
                {
                    throw new BlobCorruptException("The stored file failed its integrity check.", ex);
                }

                await destination.WriteAsync(plain.AsMemory(0, dataLength), cancellationToken);
                if (isFinal)
                {
                    break;
                }

                (current, next) = (next, current);
                currentLength = nextLength;
                index++;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Opens a blob for random-access reading; each chunk is verified as it is read.</summary>
    public Stream OpenRead(string blobId)
    {
        var path = PathFor(blobId);
        if (!File.Exists(path))
        {
            throw new BlobCorruptException($"The stored file {blobId} is missing from the vault.");
        }

        var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        try
        {
            var header = new byte[HeaderSize];
            if (input.Read(header, 0, HeaderSize) != HeaderSize || !header.AsSpan(0, 4).SequenceEqual(Magic) || header[4] != 1)
            {
                throw new BlobCorruptException("The stored file has an unknown format.");
            }

            var chunkSize = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5));
            var sealedSize = (long)chunkSize + TagSize;
            var body = input.Length - HeaderSize;
            var chunkCount = Math.Max(1, (int)((body + sealedSize - 1) / sealedSize));
            var plainLength = body - ((long)chunkCount * TagSize);
            if (plainLength < 0 || chunkSize is <= 0 or > 16 * 1024 * 1024)
            {
                throw new BlobCorruptException("The stored file is truncated.");
            }

            return new DecryptingStream(input, KeyFor(blobId), blobId, header.AsSpan(9, 8).ToArray(), chunkSize, chunkCount, plainLength);
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    public bool Exists(string blobId) => File.Exists(PathFor(blobId));

    public void Delete(string blobId)
    {
        var path = PathFor(blobId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    internal string PathFor(string blobId)
    {
        if (blobId.Length < 8 || !blobId.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Invalid blob id.", nameof(blobId));
        }

        var root = VaultLayout.Files((vault.Current ?? throw new InvalidOperationException("The vault is locked.")).FolderPath);
        return Path.Combine(root, blobId[..2], blobId[2..4], blobId + ".bin");
    }

    private SecretKey KeyFor(string blobId) => vault.FilesKey.DeriveSubKey("byteoracle:blob:v1:" + blobId, []);

    internal static byte[] Nonce(byte[] prefix, uint index)
    {
        var nonce = new byte[12];
        prefix.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(8), index);
        return nonce;
    }

    internal static byte[] Aad(string blobId, uint index, bool isFinal) =>
        Encoding.ASCII.GetBytes($"byteoracle-blob|v1|{blobId}|{index}|{(isFinal ? 1 : 0)}");

    private static async Task<int> ReadFullAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
