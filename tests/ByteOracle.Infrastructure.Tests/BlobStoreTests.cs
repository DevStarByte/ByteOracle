using System.Security.Cryptography;
using System.Text;
using ByteOracle.Infrastructure.Storage;

namespace ByteOracle.Infrastructure.Tests;

public sealed class BlobStoreTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private EncryptedBlobStore _store = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Blobs", TestVault.Password);
        _store = new EncryptedBlobStore(_vault.Service);
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<byte[]> RoundTripAsync(string blobId)
    {
        using var output = new MemoryStream();
        await _store.DecryptToAsync(blobId, output);
        return output.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(EncryptedBlobStore.ChunkSize - 1)]
    [InlineData(EncryptedBlobStore.ChunkSize)]
    [InlineData(EncryptedBlobStore.ChunkSize + 1)]
    [InlineData(EncryptedBlobStore.ChunkSize * 3 + 5)]
    public async Task Content_round_trips_at_every_chunk_boundary(int size)
    {
        var data = RandomNumberGenerator.GetBytes(size);
        var written = await _store.WriteAsync(new MemoryStream(data));

        Assert.Equal(size, written.Size);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(data)), written.Sha256);
        Assert.Equal(data, await RoundTripAsync(written.BlobId));
    }

    [Fact]
    public async Task Stored_file_contains_no_plaintext()
    {
        var secret = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Pier 41 manifest — confidential. ", 3000)));
        var written = await _store.WriteAsync(new MemoryStream(secret));
        var onDisk = await File.ReadAllBytesAsync(_store.PathFor(written.BlobId));
        Assert.DoesNotContain("Pier 41", Encoding.UTF8.GetString(onDisk), StringComparison.Ordinal);
        Assert.Equal(secret.Length + 17 + 16 * ((secret.Length / EncryptedBlobStore.ChunkSize) + 1), onDisk.Length);
    }

    [Fact]
    public async Task A_flipped_byte_is_detected()
    {
        var written = await _store.WriteAsync(new MemoryStream(RandomNumberGenerator.GetBytes(200_000)));
        var path = _store.PathFor(written.BlobId);
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[100_000] ^= 0x01;
        await File.WriteAllBytesAsync(path, bytes);
        await Assert.ThrowsAsync<BlobCorruptException>(() => RoundTripAsync(written.BlobId));
    }

    [Fact]
    public async Task Removing_the_last_chunk_is_detected()
    {
        var written = await _store.WriteAsync(new MemoryStream(RandomNumberGenerator.GetBytes(EncryptedBlobStore.ChunkSize * 2 + 10)));
        var path = _store.PathFor(written.BlobId);
        var bytes = await File.ReadAllBytesAsync(path);
        await File.WriteAllBytesAsync(path, bytes[..(17 + (EncryptedBlobStore.ChunkSize + 16) * 2)]); // drop the final chunk
        await Assert.ThrowsAsync<BlobCorruptException>(() => RoundTripAsync(written.BlobId));
    }

    [Fact]
    public async Task Swapping_two_blobs_is_detected()
    {
        var a = await _store.WriteAsync(new MemoryStream(Encoding.UTF8.GetBytes("first file")));
        var b = await _store.WriteAsync(new MemoryStream(Encoding.UTF8.GetBytes("second file")));
        File.Copy(_store.PathFor(b.BlobId), _store.PathFor(a.BlobId), overwrite: true);
        await Assert.ThrowsAsync<BlobCorruptException>(() => RoundTripAsync(a.BlobId));
    }

    [Fact]
    public async Task Another_vault_cannot_read_the_blob()
    {
        var written = await _store.WriteAsync(new MemoryStream(Encoding.UTF8.GetBytes("vault A only")));
        var path = _store.PathFor(written.BlobId);
        var copy = await File.ReadAllBytesAsync(path);

        using var other = TestVault.CreateService();
        var otherFolder = Path.Combine(_vault.Root, "other");
        await other.CreateAsync(otherFolder, "B", TestVault.Password);
        var otherStore = new EncryptedBlobStore(other);
        var target = otherStore.PathFor(written.BlobId);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await File.WriteAllBytesAsync(target, copy);

        using var output = new MemoryStream();
        await Assert.ThrowsAsync<BlobCorruptException>(() => otherStore.DecryptToAsync(written.BlobId, output));
    }

    [Fact]
    public async Task Missing_blob_and_bad_ids_are_reported()
    {
        await Assert.ThrowsAsync<BlobCorruptException>(() => RoundTripAsync("0123456789abcdef0123456789abcdef"));
        Assert.Throws<ArgumentException>(() => _store.PathFor("../../etc/passwd"));
    }
}

public sealed class DecryptingStreamTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private EncryptedBlobStore _store = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Stream", TestVault.Password);
        _store = new EncryptedBlobStore(_vault.Service);
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(EncryptedBlobStore.ChunkSize)]
    [InlineData(EncryptedBlobStore.ChunkSize * 5 + 333)]
    public async Task Random_reads_match_the_original(int size)
    {
        var data = RandomNumberGenerator.GetBytes(size);
        var written = await _store.WriteAsync(new MemoryStream(data));
        using var stream = _store.OpenRead(written.BlobId);

        Assert.True(stream.CanSeek);
        Assert.Equal(size, stream.Length);
        var random = new Random(3);
        for (var i = 0; i < 40 && size > 0; i++)
        {
            var offset = random.Next(size);
            var count = Math.Min(random.Next(1, 200_000), size - offset);
            var buffer = new byte[count];
            stream.Position = offset;
            var read = 0;
            while (read < count)
            {
                var n = stream.Read(buffer, read, count - read);
                Assert.True(n > 0);
                read += n;
            }

            Assert.Equal(data.AsSpan(offset, count).ToArray(), buffer); // crosses chunk boundaries
        }

        stream.Position = size;
        Assert.Equal(0, stream.Read(new byte[10], 0, 10));
    }

    [Fact]
    public async Task Tampering_is_detected_when_that_part_is_read()
    {
        var data = RandomNumberGenerator.GetBytes(EncryptedBlobStore.ChunkSize * 3);
        var written = await _store.WriteAsync(new MemoryStream(data));
        var path = _store.PathFor(written.BlobId);
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[17 + (EncryptedBlobStore.ChunkSize + 16) + 10] ^= 0xFF; // inside chunk 1
        await File.WriteAllBytesAsync(path, bytes);

        using var stream = _store.OpenRead(written.BlobId);
        var buffer = new byte[100];
        Assert.Equal(100, stream.Read(buffer, 0, 100)); // chunk 0 is fine
        stream.Position = EncryptedBlobStore.ChunkSize + 5;
        Assert.Throws<BlobCorruptException>(() => stream.Read(buffer, 0, 100));
    }
}
