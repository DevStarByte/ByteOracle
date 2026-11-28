using System.Security.Cryptography;
using ByteOracle.Infrastructure.Crypto;

namespace ByteOracle.Infrastructure.Storage;

/// <summary>
/// Read-only, seekable view of an encrypted blob. Only the chunk that contains the current
/// position is decrypted (and verified) at a time, so large videos can be played and scrubbed
/// without ever writing plaintext to disk.
/// </summary>
internal sealed class DecryptingStream : Stream
{
    private const int TagSize = 16;
    private const int HeaderSize = 17;

    private readonly FileStream _input;
    private readonly SecretKey _key;
    private readonly AesGcm _aes;
    private readonly string _blobId;
    private readonly byte[] _prefix;
    private readonly int _chunkSize;
    private readonly int _chunkCount;
    private readonly long _length;
    private readonly byte[] _sealed;
    private readonly byte[] _plain;
    private int _loadedChunk = -1;
    private int _loadedLength;
    private long _position;
    private bool _disposed;

    public DecryptingStream(FileStream input, SecretKey key, string blobId, byte[] prefix, int chunkSize, int chunkCount, long length)
    {
        _input = input;
        _key = key;
        _aes = new AesGcm(key.Span, TagSize);
        _blobId = blobId;
        _prefix = prefix;
        _chunkSize = chunkSize;
        _chunkCount = chunkCount;
        _length = length;
        _sealed = new byte[chunkSize + TagSize];
        _plain = new byte[chunkSize];
    }

    public override bool CanRead => !_disposed;

    public override bool CanSeek => !_disposed;

    public override bool CanWrite => false;

    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var total = 0;
        while (buffer.Length > 0 && _position < _length)
        {
            var chunk = (int)(_position / _chunkSize);
            Load(chunk);
            var inChunk = (int)(_position - ((long)chunk * _chunkSize));
            var n = Math.Min(buffer.Length, _loadedLength - inChunk);
            if (n <= 0)
            {
                break;
            }

            _plain.AsSpan(inChunk, n).CopyTo(buffer);
            buffer = buffer[n..];
            _position += n;
            total += n;
        }

        return total;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Read(buffer.Span));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Task.FromResult(Read(buffer.AsSpan(offset, count)));

    public override long Seek(long offset, SeekOrigin origin)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => _length + offset,
        };
        _position = Math.Clamp(target, 0, _length);
        return _position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            CryptographicOperations.ZeroMemory(_plain);
            _aes.Dispose();
            _key.Dispose();
            _input.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Load(int chunk)
    {
        if (chunk == _loadedChunk)
        {
            return;
        }

        var isFinal = chunk == _chunkCount - 1;
        var sealedLength = isFinal ? (int)(_input.Length - HeaderSize - ((long)chunk * (_chunkSize + TagSize))) : _chunkSize + TagSize;
        _input.Position = HeaderSize + ((long)chunk * (_chunkSize + TagSize));
        var read = 0;
        while (read < sealedLength)
        {
            var n = _input.Read(_sealed, read, sealedLength - read);
            if (n == 0)
            {
                throw new BlobCorruptException("The stored file is truncated.");
            }

            read += n;
        }

        var dataLength = sealedLength - TagSize;
        try
        {
            _aes.Decrypt(EncryptedBlobStore.Nonce(_prefix, (uint)chunk), _sealed.AsSpan(0, dataLength), _sealed.AsSpan(dataLength, TagSize),
                _plain.AsSpan(0, dataLength), EncryptedBlobStore.Aad(_blobId, (uint)chunk, isFinal));
        }
        catch (AuthenticationTagMismatchException ex)
        {
            _loadedChunk = -1;
            throw new BlobCorruptException("The stored file failed its integrity check.", ex);
        }

        _loadedChunk = chunk;
        _loadedLength = dataLength;
    }
}
