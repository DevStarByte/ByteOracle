using System.Security.Cryptography;
using System.Text;

namespace ByteOracle.Infrastructure.Crypto;

/// <summary>
/// Human-transcribable recovery key: 160 random bits plus a 16-bit checksum, encoded in
/// Crockford Base32 and grouped as <c>XXXX-XXXX-…</c> (9 groups). Because it is high-entropy,
/// it is stretched with HKDF rather than a slow password hash.
/// </summary>
internal static class RecoveryKey
{
    public const int SecretLength = 20;
    private const int ChecksumLength = 2;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static (string Display, byte[] Secret) Generate()
    {
        var secret = RandomNumberGenerator.GetBytes(SecretLength);
        return (Format(secret), secret);
    }

    public static string Format(ReadOnlySpan<byte> secret)
    {
        Span<byte> payload = stackalloc byte[SecretLength + ChecksumLength];
        secret.CopyTo(payload);
        Checksum(secret).CopyTo(payload[SecretLength..]);
        var encoded = Encode(payload);

        var builder = new StringBuilder();
        for (var i = 0; i < encoded.Length; i += 4)
        {
            if (i > 0)
            {
                builder.Append('-');
            }

            builder.Append(encoded.AsSpan(i, Math.Min(4, encoded.Length - i)));
        }

        return builder.ToString();
    }

    /// <summary>Parses user input leniently (case, spaces, dashes, O/0 and I/L/1 confusion).</summary>
    public static bool TryParse(string? input, out byte[] secret)
    {
        secret = [];
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var cleaned = new StringBuilder();
        foreach (var raw in input.ToUpperInvariant())
        {
            var c = raw switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                _ => raw,
            };
            if (Alphabet.Contains(c, StringComparison.Ordinal))
            {
                cleaned.Append(c);
            }
            else if (!char.IsWhiteSpace(c) && c != '-')
            {
                return false;
            }
        }

        var bytes = Decode(cleaned.ToString());
        if (bytes is null || bytes.Length != SecretLength + ChecksumLength)
        {
            return false;
        }

        var candidate = bytes.AsSpan(0, SecretLength);
        if (!CryptographicOperations.FixedTimeEquals(Checksum(candidate), bytes.AsSpan(SecretLength)))
        {
            return false;
        }

        secret = candidate.ToArray();
        return true;
    }

    public static SecretKey DeriveKek(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> salt)
    {
        var output = GC.AllocateUninitializedArray<byte>(SecretKey.Length, pinned: true);
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, output, salt, "byteoracle:recovery-kek:v1"u8);
            return SecretKey.From(output);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(output);
        }
    }

    private static byte[] Checksum(ReadOnlySpan<byte> secret) => SHA256.HashData(secret)[..ChecksumLength];

    private static string Encode(ReadOnlySpan<byte> data)
    {
        var builder = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                builder.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            builder.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return builder.ToString();
    }

    private static byte[]? Decode(string text)
    {
        var output = new List<byte>(text.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in text)
        {
            var value = Alphabet.IndexOf(c, StringComparison.Ordinal);
            if (value < 0)
            {
                return null;
            }

            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }

        return output.ToArray();
    }
}
