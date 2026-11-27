using ByteOracle.Infrastructure.Crypto;

namespace ByteOracle.Infrastructure.Tests;

public sealed class CryptoTests
{
    [Fact]
    public void Recovery_key_round_trips_and_is_lenient()
    {
        var (display, secret) = RecoveryKey.Generate();
        Assert.True(RecoveryKey.TryParse(display, out var parsed));
        Assert.Equal(secret, parsed);

        var sloppy = " " + display.ToLowerInvariant().Replace('0', 'o').Replace('1', 'l').Replace("-", "  ", StringComparison.Ordinal) + " ";
        Assert.True(RecoveryKey.TryParse(sloppy, out var parsedSloppy));
        Assert.Equal(secret, parsedSloppy);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ABCD-EFGH")]
    [InlineData("not a key at all!")]
    public void Invalid_recovery_keys_are_rejected(string input) => Assert.False(RecoveryKey.TryParse(input, out _));

    [Fact]
    public void Argon2id_is_deterministic_and_unicode_normalised()
    {
        var salt = new byte[16];
        using var a = Argon2idKdf.Derive("Grüße", salt, KdfParameters.Testing);         // precomposed ü
        using var b = Argon2idKdf.Derive("Grüße", salt, KdfParameters.Testing);        // u + combining diaeresis
        Assert.Equal(a.ToHex(), b.ToHex());
    }

    [Fact]
    public void Wrap_unwrap_detects_wrong_key()
    {
        using var kek = SecretKey.Generate();
        using var wrong = SecretKey.Generate();
        using var dek = SecretKey.Generate();
        var id = Guid.NewGuid();
        var wrapped = KeyWrap.Wrap(kek, dek, id, "password");

        using var unwrapped = KeyWrap.TryUnwrap(kek, wrapped, id, "password");
        Assert.Equal(dek.ToHex(), unwrapped!.ToHex());
        Assert.Null(KeyWrap.TryUnwrap(wrong, wrapped, id, "password"));
        Assert.Null(KeyWrap.TryUnwrap(kek, wrapped, id, "recovery"));
    }

    [Fact]
    public void Disposed_key_cannot_be_read()
    {
        var key = SecretKey.Generate();
        key.Dispose();
        Assert.Throws<ObjectDisposedException>(() => key.ToHex());
    }
}

public sealed class KdfCalibrationTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Slow")]
    public void Calibration_hits_target_without_dropping_below_minimum()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var parameters = Argon2idKdf.Calibrate(TimeSpan.FromSeconds(1));
        var calibration = watch.Elapsed;

        watch.Restart();
        using var _ = Argon2idKdf.Derive("benchmark password", new byte[16], parameters);
        var unlock = watch.Elapsed;
        output.WriteLine($"m={parameters.MemoryKiB / 1024} MiB t={parameters.Iterations} p={parameters.Parallelism}; calibration {calibration.TotalSeconds:F1}s; unlock {unlock.TotalMilliseconds:F0} ms");

        Assert.True(parameters.MemoryKiB >= KdfParameters.Minimum.MemoryKiB);
        Assert.True(parameters.Iterations >= KdfParameters.Minimum.Iterations);
        Assert.InRange(unlock, TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(4));
        Assert.True(calibration < TimeSpan.FromSeconds(20), $"Calibration took {calibration}");
    }
}
