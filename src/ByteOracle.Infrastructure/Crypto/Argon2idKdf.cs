using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace ByteOracle.Infrastructure.Crypto;

/// <summary>Derives key-encryption keys from passwords with Argon2id.</summary>
internal static class Argon2idKdf
{
    public const int SaltLength = 16;

    public static SecretKey Derive(string password, ReadOnlySpan<byte> salt, KdfParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(password);
        parameters.Validate();

        // NFC normalisation: the same password typed on different OSes / keyboard layouts
        // must produce identical bytes (e.g. precomposed vs. combining umlauts).
        var passwordBytes = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
        try
        {
            using var argon = new Argon2id(passwordBytes)
            {
                Salt = salt.ToArray(),
                MemorySize = parameters.MemoryKiB,
                Iterations = parameters.Iterations,
                DegreeOfParallelism = parameters.Parallelism,
            };
            var raw = argon.GetBytes(SecretKey.Length);
            try
            {
                return SecretKey.From(raw);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(raw);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    /// <summary>
    /// Picks parameters that take roughly <paramref name="target"/> on this machine, never going
    /// below <see cref="KdfParameters.Minimum"/>. Memory is raised first, then iterations.
    /// </summary>
    public static KdfParameters Calibrate(TimeSpan target)
    {
        var parallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        var parameters = KdfParameters.Minimum with { Parallelism = parallelism };
        var salt = RandomNumberGenerator.GetBytes(SaltLength);

        for (var attempt = 0; attempt < 8; attempt++)
        {
            var elapsed = Measure(parameters, salt);
            if (elapsed >= target * 0.7)
            {
                break;
            }

            parameters = parameters.MemoryKiB < 256 * 1024
                ? parameters with { MemoryKiB = parameters.MemoryKiB * 2 }
                : parameters with { Iterations = parameters.Iterations + 1 };
        }

        return parameters;
    }

    private static TimeSpan Measure(KdfParameters parameters, byte[] salt)
    {
        var watch = Stopwatch.StartNew();
        using var _ = Derive("calibration-only", salt, parameters);
        return watch.Elapsed;
    }
}
