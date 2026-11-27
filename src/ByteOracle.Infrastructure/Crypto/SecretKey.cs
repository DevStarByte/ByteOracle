using System.Security.Cryptography;

namespace ByteOracle.Infrastructure.Crypto;

/// <summary>
/// 256-bit key held in a pinned array so the GC never copies it, and zeroed on dispose.
/// This is best-effort hygiene: managed runtimes cannot guarantee secrets never reach swap.
/// </summary>
internal sealed class SecretKey : IDisposable
{
    public const int Length = 32;

    private readonly byte[] _bytes;
    private bool _disposed;

    private SecretKey(byte[] pinned)
    {
        _bytes = pinned;
    }

    public ReadOnlySpan<byte> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _bytes;
        }
    }

    public static SecretKey Generate()
    {
        var key = AllocatePinned();
        RandomNumberGenerator.Fill(key);
        return new SecretKey(key);
    }

    /// <summary>Copies <paramref name="source"/> into pinned memory. The caller still owns (and should clear) the source.</summary>
    public static SecretKey From(ReadOnlySpan<byte> source)
    {
        if (source.Length != Length)
        {
            throw new ArgumentException($"Key must be {Length} bytes.", nameof(source));
        }

        var key = AllocatePinned();
        source.CopyTo(key);
        return new SecretKey(key);
    }

    /// <summary>Derives an independent sub-key for one purpose (HKDF-SHA256).</summary>
    public SecretKey DeriveSubKey(string purpose, ReadOnlySpan<byte> salt)
    {
        var output = AllocatePinned();
        HKDF.DeriveKey(HashAlgorithmName.SHA256, Span, output, salt, System.Text.Encoding.UTF8.GetBytes(purpose));
        return new SecretKey(output);
    }

    public string ToHex()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Convert.ToHexStringLower(_bytes);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(_bytes);
        _disposed = true;
    }

    private static byte[] AllocatePinned() => GC.AllocateUninitializedArray<byte>(Length, pinned: true);
}
