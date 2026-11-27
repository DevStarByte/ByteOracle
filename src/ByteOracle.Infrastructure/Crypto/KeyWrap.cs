using System.Security.Cryptography;
using System.Text;

namespace ByteOracle.Infrastructure.Crypto;

/// <summary>AES-256-GCM wrapped key material: <c>nonce | ciphertext | tag</c>.</summary>
internal sealed record WrappedKey(byte[] Nonce, byte[] Ciphertext, byte[] Tag);

/// <summary>
/// Wraps the vault's data key with a key-encryption key. The associated data binds each
/// wrapped key to its vault and slot, so slots cannot be swapped between vaults.
/// </summary>
internal static class KeyWrap
{
    private const int NonceLength = 12;
    private const int TagLength = 16;

    public static WrappedKey Wrap(SecretKey kek, SecretKey dataKey, Guid vaultId, string slot)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var ciphertext = new byte[SecretKey.Length];
        var tag = new byte[TagLength];
        using var aes = new AesGcm(kek.Span, TagLength);
        aes.Encrypt(nonce, dataKey.Span, ciphertext, tag, AssociatedData(vaultId, slot));
        return new WrappedKey(nonce, ciphertext, tag);
    }

    /// <summary>Returns <c>null</c> when authentication fails (wrong key or tampered slot).</summary>
    public static SecretKey? TryUnwrap(SecretKey kek, WrappedKey wrapped, Guid vaultId, string slot)
    {
        if (wrapped.Nonce.Length != NonceLength || wrapped.Tag.Length != TagLength || wrapped.Ciphertext.Length != SecretKey.Length)
        {
            return null;
        }

        var plaintext = GC.AllocateUninitializedArray<byte>(SecretKey.Length, pinned: true);
        try
        {
            using var aes = new AesGcm(kek.Span, TagLength);
            aes.Decrypt(wrapped.Nonce, wrapped.Ciphertext, wrapped.Tag, plaintext, AssociatedData(vaultId, slot));
            return SecretKey.From(plaintext);
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] AssociatedData(Guid vaultId, string slot) =>
        Encoding.UTF8.GetBytes($"byteoracle-vault-key|v1|{vaultId:N}|{slot}");
}
