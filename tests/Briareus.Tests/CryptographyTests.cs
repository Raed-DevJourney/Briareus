using System.IO;
using System.Security.Cryptography;
using Briareus.Tools.Cryptography;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies cryptographic providers, byte decoding, authenticated envelopes, and output protection.</summary>
public sealed class CryptographyTests
{
    private const int ChunkSize = 1024 * 1024;

    /// <summary>Matches published results when calculating independent digests in one pass.</summary>
    [Fact]
    public async Task HashesMatchKnownVectors()
    {
        var expected = new Dictionary<string, string>
        {
            ["SHA-256"] = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            ["SHA3-256"] = "3a985da74fe225b2045c172d6bd390bd855f086e3e9d525b46bfe24511431532",
            ["BLAKE2b"] = "ba80a53f981c4d0d6a2797b69f12f6e94c212f14685ac4b74b12bb6fdbffa2d17d87c5392aab792dc252d5de4533cc9518d38aa8dbf1925ab92386edd4009923",
            ["BLAKE3"] = "6437b3ac38465133ffb63b75273a8db548c558465d79db03fd359c6cd5bd9d85",
            ["MD5"] = "900150983cd24fb0d6963f7d28e17f72",
            ["CRC32"] = "352441c2",
            ["xxHash64"] = "44bc2cf5ad770999"
        };
        using var input = new MemoryStream("abc"u8.ToArray());
        var results = await CryptographyHashes.HashAsync(input, "example.txt", input.Length, expected.Keys.ToArray(),
            ReadOnlyMemory<byte>.Empty, null, CancellationToken.None);
        Assert.Equal(expected.Count, results.Count);
        foreach (var result in results)
        {
            Assert.Equal(expected[result.Algorithm], Convert.ToHexStringLower(result.Digest));
            Assert.Equal(3, result.Length);
            Assert.Equal("example.txt", result.Source);
        }
    }

    /// <summary>Verifies HMAC before comparing upper- and lowercase hex and case-sensitive Base64.</summary>
    [Fact]
    public async Task HmacAndDigestComparisonUseExactBytes()
    {
        using var input = new MemoryStream("The quick brown fox jumps over the lazy dog"u8.ToArray());
        var result = Assert.Single(await CryptographyHashes.HashAsync(input, "test", input.Length,
            ["HMAC-SHA256"], "key"u8.ToArray(), null, CancellationToken.None));
        const string known = "f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8";
        Assert.True(CryptographyHashes.Matches(result.Digest, known.ToUpperInvariant(), CryptoOutputEncoding.HexLower));
        Assert.False(CryptographyHashes.Matches(result.Digest, known[..^2] + "00", CryptoOutputEncoding.HexLower));
        var encoded = Convert.ToBase64String(result.Digest);
        Assert.True(CryptographyHashes.Matches(result.Digest, encoded, CryptoOutputEncoding.Base64));
        Assert.False(CryptographyHashes.Matches(result.Digest, encoded.ToLowerInvariant(), CryptoOutputEncoding.Base64));
    }

    /// <summary>Normalizes line endings only for textual representations.</summary>
    [Fact]
    public void TextEncodingAndLineEndingsPreserveTheIntendedBytes()
    {
        Assert.Equal("61000d000a006200", Convert.ToHexStringLower(CryptographyText.ReadInput(
            "a\nb", CryptoInputEncoding.Utf16LittleEndian, CryptoLineEndings.Crlf)));
        Assert.Equal("0061000a0062", Convert.ToHexStringLower(CryptographyText.ReadInput(
            "a\rb", CryptoInputEncoding.Utf16BigEndian, CryptoLineEndings.Lf)));
        Assert.Equal(new byte[] { 13, 10, 250 }, CryptographyText.ReadInput(
            "0d 0a fa", CryptoInputEncoding.Hex, CryptoLineEndings.Lf));
        var encoded = CryptographyText.Format(new byte[] { 251, 255 }, CryptoOutputEncoding.Base64Url);
        Assert.Equal("-_8", encoded);
        Assert.Equal(new byte[] { 251, 255 }, CryptographyText.Decode(encoded, CryptoOutputEncoding.Base64Url));
    }

    /// <summary>Verifies every available authenticated cipher with a multirecord round trip.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task RawKeyEnvelopeRoundTripsAcrossRecordBoundaries(int identifier)
    {
        var cipher = (EnvelopeCipher)identifier;
        if (cipher == EnvelopeCipher.ChaCha20Poly1305 && !ChaCha20Poly1305.IsSupported)
        {
            return;
        }

        var key = RandomNumberGenerator.GetBytes(CryptographyEnvelope.KeySize(cipher));
        var plaintext = RandomNumberGenerator.GetBytes(ChunkSize + 59);
        var first = await EncryptBytesAsync(plaintext, cipher, EnvelopeKdf.RawKey, key);
        var second = await EncryptBytesAsync(plaintext, cipher, EnvelopeKdf.RawKey, key);
        Assert.NotEqual(first, second);
        Assert.Equal(plaintext, await DecryptBytesAsync(first, key, raw: true));
        Assert.Equal(plaintext, await DecryptBytesAsync(second, key, raw: true));
    }

    /// <summary>Derives passphrase keys from header parameters and authenticates empty plaintext.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PassphraseEnvelopeAuthenticatesEvenEmptyPlaintext(int identifier)
    {
        var passphrase = "test passphrase"u8.ToArray();
        var envelope = await EncryptBytesAsync([], EnvelopeCipher.Aes256Gcm, (EnvelopeKdf)identifier, passphrase);
        Assert.Empty(await DecryptBytesAsync(envelope, passphrase, raw: false));
        envelope[^1] ^= 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => DecryptBytesAsync(envelope, passphrase, raw: false));
    }

    /// <summary>Rejects modified metadata, record reordering, truncation, and appended data.</summary>
    [Fact]
    public async Task EnvelopeRejectsModifiedStructure()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var plaintext = RandomNumberGenerator.GetBytes(2 * ChunkSize + 1);
        var envelope = await EncryptBytesAsync(plaintext, EnvelopeCipher.Aes256Gcm, EnvelopeKdf.RawKey, key);
        const int header = 60;
        const int record = ChunkSize + 16;
        var reordered = envelope.ToArray();
        envelope.AsSpan(header, record).CopyTo(reordered.AsSpan(header + record));
        envelope.AsSpan(header + record, record).CopyTo(reordered.AsSpan(header));
        var mutatedSalt = envelope.ToArray();
        mutatedSalt[31] ^= 1;

        await Assert.ThrowsAsync<InvalidDataException>(() => DecryptBytesAsync(reordered, key, raw: true));
        await Assert.ThrowsAsync<InvalidDataException>(() => DecryptBytesAsync(mutatedSalt, key, raw: true));
        await Assert.ThrowsAsync<InvalidDataException>(() => DecryptBytesAsync(envelope[..^1], key, raw: true));
        await Assert.ThrowsAsync<InvalidDataException>(() => DecryptBytesAsync([.. envelope, 0], key, raw: true));
    }

    /// <summary>Preserves the existing destination on a late authentication failure and leaves no temporary output.</summary>
    [Fact]
    public async Task FileDecryptionPublishesOnlyFullyAuthenticatedResults()
    {
        var directory = Directory.CreateTempSubdirectory("BriareusCrypto-");
        try
        {
            var source = Path.Combine(directory.FullName, "source.bin");
            var encrypted = Path.Combine(directory.FullName, "encrypted.enc");
            var decrypted = Path.Combine(directory.FullName, "decrypted.bin");
            var plaintext = RandomNumberGenerator.GetBytes(ChunkSize + 137);
            var key = RandomNumberGenerator.GetBytes(32);
            await File.WriteAllBytesAsync(source, plaintext);
            await CryptographyEnvelope.TransformFileAsync(source, encrypted, false, false, EnvelopeCipher.Aes256Gcm,
                EnvelopeKdf.RawKey, key, null, CancellationToken.None);
            await CryptographyEnvelope.TransformFileAsync(encrypted, decrypted, false, true, EnvelopeCipher.Aes256Gcm,
                EnvelopeKdf.RawKey, key, null, CancellationToken.None);
            Assert.Equal(plaintext, await File.ReadAllBytesAsync(decrypted));

            var altered = await File.ReadAllBytesAsync(encrypted);
            altered[^1] ^= 1;
            await File.WriteAllBytesAsync(encrypted, altered);
            await File.WriteAllTextAsync(decrypted, "preserve this");
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => CryptographyEnvelope.TransformFileAsync(
                encrypted, decrypted, true, true, EnvelopeCipher.Aes256Gcm, EnvelopeKdf.RawKey, key, null, CancellationToken.None));
            Assert.Contains("Authentication failed", error.Message, StringComparison.Ordinal);
            Assert.Equal("preserve this", await File.ReadAllTextAsync(decrypted));
            Assert.Empty(directory.EnumerateFiles(".briareus-*.tmp"));
        }
        finally
        {
            foreach (var file in directory.EnumerateFiles())
            {
                file.Delete();
            }
            directory.Delete();
        }
    }

    /// <summary>Writes a private envelope to memory for comparison checks.</summary>
    private static async Task<byte[]> EncryptBytesAsync(byte[] input, EnvelopeCipher cipher, EnvelopeKdf kdf, byte[] key)
    {
        using var source = new MemoryStream(input, writable: false);
        using var output = new MemoryStream();
        await CryptographyEnvelope.EncryptAsync(source, output, source.Length, cipher, kdf, key, null, CancellationToken.None);
        return output.ToArray();
    }

    /// <summary>Reads and authenticates an envelope into a private output stream.</summary>
    private static async Task<byte[]> DecryptBytesAsync(byte[] input, byte[] key, bool raw)
    {
        using var source = new MemoryStream(input, writable: false);
        using var output = new MemoryStream();
        await CryptographyEnvelope.DecryptAsync(source, output, key, raw, CancellationToken.None);
        return output.ToArray();
    }
}
