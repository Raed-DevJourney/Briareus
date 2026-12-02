using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace Briareus.Tools.Cryptography;

/// <summary>Identifies the authenticated cipher stored in an envelope.</summary>
internal enum EnvelopeCipher : byte
{
    /// <summary>AES-GCM with a 256-bit key.</summary>
    Aes256Gcm = 1,
    /// <summary>AES-GCM with a 128-bit key.</summary>
    Aes128Gcm = 2,
    /// <summary>ChaCha20-Poly1305 with a 256-bit key.</summary>
    ChaCha20Poly1305 = 3
}

/// <summary>Identifies the method used to derive the envelope's unique key.</summary>
internal enum EnvelopeKdf : byte
{
    /// <summary>Derives a key from a passphrase with Argon2id.</summary>
    Argon2id = 1,
    /// <summary>Derives a key from a passphrase with PBKDF2-HMAC-SHA256.</summary>
    Pbkdf2Sha256 = 2,
    /// <summary>Diversifies a raw symmetric key with HKDF-SHA256.</summary>
    RawKey = 3
}

/// <summary>Writes and reads a versioned sequence of authenticated records with a unique key per envelope.</summary>
internal static class CryptographyEnvelope
{
    private const int HeaderSize = 60;
    private const int SaltOffset = 28;
    private const int TagSize = 16;
    private const int ChunkSize = 1024 * 1024;
    private const int ArgonMemoryKiB = 64 * 1024;
    private const long MaximumPlaintextLength = 64L * 1024 * 1024 * 1024;
    private const string InvalidEnvelope = "This file has an invalid or unsupported Briareus encryption envelope.";
    private const string InvalidIntegrity = "Authentication failed. Check the key or passphrase and make sure the encrypted data is intact.";

    /// <summary>Returns the size of the raw key accepted by a cipher.</summary>
    internal static int KeySize(EnvelopeCipher cipher) => cipher == EnvelopeCipher.Aes128Gcm ? 16 : 32;

    /// <summary>Encrypts a known-length source using authenticated records.</summary>
    internal static async Task EncryptAsync(Stream source, Stream destination, long plaintextLength, EnvelopeCipher cipher,
        EnvelopeKdf kdf, byte[] secret, IProgress<double>? progress, CancellationToken token)
    {
        if (plaintextLength is < 0 or > MaximumPlaintextLength)
        {
            throw new ArgumentException("Choose data of up to 64 GiB.");
        }

        var header = CreateHeader(plaintextLength, cipher, kdf);
        token.ThrowIfCancellationRequested();
        using var aead = CreateCipher(header, secret);
        await destination.WriteAsync(header.Bytes, token).ConfigureAwait(false);
        await ProcessRecordsAsync(source, destination, header, aead, encrypt: true, progress, 0, 1, token).ConfigureAwait(false);
    }

    /// <summary>Decrypts to a private output stream that the caller exposes only after successful completion.</summary>
    internal static async Task DecryptAsync(Stream source, Stream destination, byte[] secret, bool isRawKey,
        CancellationToken token)
    {
        var header = await ReadHeaderAsync(source, token).ConfigureAwait(false);
        using var aead = OpenCipher(header, secret, isRawKey, token);
        await ProcessRecordsAsync(source, destination, header, aead, encrypt: false, null, 0, 1, token).ConfigureAwait(false);
    }

    /// <summary>Encrypts or decrypts a file and publishes its result only after the entire operation succeeds.</summary>
    internal static async Task TransformFileAsync(string sourcePath, string destinationPath, bool overwrite, bool decrypt,
        EnvelopeCipher cipher, EnvelopeKdf kdf, byte[] secret, IProgress<double>? progress, CancellationToken token)
    {
        sourcePath = Path.GetFullPath(sourcePath);
        destinationPath = Path.GetFullPath(destinationPath);
        if (string.Equals(sourcePath, destinationPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("Choose a destination different from the source file.");
        }

        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (!decrypt)
        {
            await WriteAtomicallyAsync(destinationPath, overwrite,
                output => EncryptAsync(source, output, source.Length, cipher, kdf, secret, progress, token), token).ConfigureAwait(false);
            return;
        }

        var header = await ReadHeaderAsync(source, token).ConfigureAwait(false);
        using var aead = OpenCipher(header, secret, kdf == EnvelopeKdf.RawKey, token);
        // Verify every record before creating a plaintext file. The same read handle refuses concurrent writes.
        await ProcessRecordsAsync(source, null, header, aead, encrypt: false, progress, 0, .5, token).ConfigureAwait(false);
        source.Position = HeaderSize;
        await WriteAtomicallyAsync(destinationPath, overwrite,
            output => ProcessRecordsAsync(source, output, header, aead, encrypt: false, progress, .5, .5, token), token)
            .ConfigureAwait(false);
    }

    /// <summary>Stages output alongside its destination so publication can use a same-volume rename.</summary>
    internal static async Task WriteAtomicallyAsync(string path, bool overwrite, Func<Stream, Task> write, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(path)!;
        var stagingPath = Path.Combine(directory, ".briareus-" + Path.GetRandomFileName() + ".tmp");
        var created = false;
        try
        {
            await using (var staging = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await write(staging).ConfigureAwait(false);
                await staging.FlushAsync(token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            File.Move(stagingPath, path, overwrite);
            created = false;
        }
        finally
        {
            if (created)
            {
                File.Delete(stagingPath);
            }
        }
    }

    /// <summary>Authenticates each record against its envelope, position, and length.</summary>
    private static async Task ProcessRecordsAsync(Stream source, Stream? destination, EnvelopeHeader header, RecordCipher cipher,
        bool encrypt, IProgress<double>? progress, double progressStart, double progressSpan, CancellationToken token)
    {
        var input = ArrayPool<byte>.Shared.Rent(ChunkSize);
        var output = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            var context = new byte[HeaderSize + 8];
            header.Bytes.CopyTo(context, 0);
            var nonce = new byte[12];
            var tag = new byte[TagSize];
            var remaining = header.PlaintextLength;
            var records = CountRecords(header.PlaintextLength);
            for (uint index = 0; index < records; index++)
            {
                var length = (int)Math.Min(remaining, ChunkSize);
                BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(8), index);
                BinaryPrimitives.WriteUInt32BigEndian(context.AsSpan(HeaderSize), index);
                BinaryPrimitives.WriteInt32BigEndian(context.AsSpan(HeaderSize + 4), length);
                await source.ReadExactlyAsync(input.AsMemory(0, length), token).ConfigureAwait(false);
                if (encrypt)
                {
                    cipher.Encrypt(nonce, input.AsSpan(0, length), output.AsSpan(0, length), tag, context);
                    await destination!.WriteAsync(output.AsMemory(0, length), token).ConfigureAwait(false);
                    await destination.WriteAsync(tag, token).ConfigureAwait(false);
                }
                else
                {
                    await source.ReadExactlyAsync(tag, token).ConfigureAwait(false);
                    cipher.Decrypt(nonce, input.AsSpan(0, length), tag, output.AsSpan(0, length), context);
                    if (destination is not null)
                    {
                        await destination.WriteAsync(output.AsMemory(0, length), token).ConfigureAwait(false);
                    }
                }

                remaining -= length;
                var fraction = header.PlaintextLength == 0 ? 1 : 1 - (double)remaining / header.PlaintextLength;
                progress?.Report(progressStart + fraction * progressSpan);
            }

            if (await source.ReadAsync(input.AsMemory(0, 1), token).ConfigureAwait(false) != 0)
            {
                throw new InvalidDataException(encrypt ? "The source changed while encryption was running." : InvalidIntegrity);
            }
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new InvalidDataException(InvalidIntegrity, ex);
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException(encrypt ? "The source changed while encryption was running." : InvalidIntegrity, ex);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(input, clearArray: true);
            ArrayPool<byte>.Shared.Return(output, clearArray: true);
        }
    }

    /// <summary>Creates the canonical version-one header with a fresh 256-bit salt.</summary>
    private static EnvelopeHeader CreateHeader(long length, EnvelopeCipher cipher, EnvelopeKdf kdf)
    {
        if (!Enum.IsDefined(cipher) || !Enum.IsDefined(kdf))
        {
            throw new ArgumentException("Select a supported cipher and key mode.");
        }

        var bytes = new byte[HeaderSize];
        "BRIACRYP"u8.CopyTo(bytes);
        bytes[8] = 1;
        bytes[9] = (byte)cipher;
        bytes[10] = (byte)kdf;
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(12), Iterations(kdf));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), ChunkSize);
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(20), length);
        RandomNumberGenerator.Fill(bytes.AsSpan(SaltOffset));
        return new EnvelopeHeader(bytes, cipher, kdf, length);
    }

    /// <summary>Validates the version, bounded key parameters, and exact envelope length before decrypting.</summary>
    private static async Task<EnvelopeHeader> ReadHeaderAsync(Stream source, CancellationToken token)
    {
        if (!source.CanSeek || source.Length < HeaderSize + TagSize)
        {
            throw new InvalidDataException(InvalidEnvelope);
        }

        var bytes = new byte[HeaderSize];
        await source.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        var cipher = (EnvelopeCipher)bytes[9];
        var kdf = (EnvelopeKdf)bytes[10];
        var length = BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(20));
        if (!bytes.AsSpan(0, 8).SequenceEqual("BRIACRYP"u8) || bytes[8] != 1 || bytes[11] != 0 ||
            !Enum.IsDefined(cipher) || !Enum.IsDefined(kdf) || BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(12)) != Iterations(kdf) ||
            BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)) != ChunkSize || length is < 0 or > MaximumPlaintextLength)
        {
            throw new InvalidDataException(InvalidEnvelope);
        }

        if (source.Length != HeaderSize + length + CountRecords(length) * TagSize)
        {
            throw new InvalidDataException(InvalidIntegrity);
        }

        return new EnvelopeHeader(bytes, cipher, kdf, length);
    }

    /// <summary>Returns at least one record so even an empty envelope authenticates its header.</summary>
    private static long CountRecords(long length) => Math.Max(1, (length + ChunkSize - 1) / ChunkSize);

    /// <summary>Returns the version-one work factor for the selected derivation algorithm.</summary>
    private static int Iterations(EnvelopeKdf kdf) => kdf switch
    {
        EnvelopeKdf.Argon2id => 3,
        EnvelopeKdf.Pbkdf2Sha256 => 600_000,
        EnvelopeKdf.RawKey => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(kdf))
    };

    /// <summary>Checks the selected key representation before deriving the decryption key.</summary>
    private static RecordCipher OpenCipher(EnvelopeHeader header, byte[] secret, bool isRawKey, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (isRawKey != (header.Kdf == EnvelopeKdf.RawKey))
        {
            throw new InvalidDataException(header.Kdf == EnvelopeKdf.RawKey
                ? "This envelope requires a raw key." : "This envelope requires its original passphrase.");
        }

        return CreateCipher(header, secret);
    }

    /// <summary>Derives a private key tied to the envelope's random salt and immediately clears the temporary key.</summary>
    private static RecordCipher CreateCipher(EnvelopeHeader header, byte[] secret)
    {
        if (secret.Length is 0 or > 4096)
        {
            throw new ArgumentException("Enter a key or passphrase of 1 to 4,096 bytes.");
        }

        var key = new byte[KeySize(header.Cipher)];
        var salt = header.Bytes.AsSpan(SaltOffset);
        try
        {
            switch (header.Kdf)
            {
                case EnvelopeKdf.Argon2id:
                    var parameters = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
                        .WithVersion(Argon2Parameters.Version13).WithMemoryAsKB(ArgonMemoryKiB).WithParallelism(1)
                        .WithIterations(Iterations(header.Kdf)).WithSalt(salt.ToArray()).Build();
                    var argon = new Argon2BytesGenerator();
                    argon.Init(parameters);
                    argon.GenerateBytes(secret, key);
                    break;
                case EnvelopeKdf.Pbkdf2Sha256:
                    Rfc2898DeriveBytes.Pbkdf2(secret, salt, key, Iterations(header.Kdf), HashAlgorithmName.SHA256);
                    break;
                case EnvelopeKdf.RawKey:
                    if (secret.Length != key.Length)
                    {
                        throw new ArgumentException($"The raw key must contain {key.Length} bytes.");
                    }

                    HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, key, salt, "Briareus authenticated envelope v1"u8);
                    break;
            }

            return new RecordCipher(header.Cipher, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Holds the exact header bytes together with their validated meaning.</summary>
    private sealed record EnvelopeHeader(byte[] Bytes, EnvelopeCipher Cipher, EnvelopeKdf Kdf, long PlaintextLength);

    /// <summary>Owns the native authenticated cipher for one envelope.</summary>
    private sealed class RecordCipher : IDisposable
    {
        private readonly AesGcm? aes;
        private readonly ChaCha20Poly1305? chacha;

        /// <summary>Creates the selected provider with its full authentication tag length.</summary>
        internal RecordCipher(EnvelopeCipher cipher, byte[] key)
        {
            if (cipher == EnvelopeCipher.ChaCha20Poly1305)
            {
                chacha = new ChaCha20Poly1305(key);
            }
            else
            {
                aes = new AesGcm(key, TagSize);
            }
        }

        /// <summary>Encrypts one record and writes its tag.</summary>
        internal void Encrypt(byte[] nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext, byte[] tag, byte[] context)
        {
            if (aes is not null)
            {
                aes.Encrypt(nonce, plaintext, ciphertext, tag, context);
            }
            else
            {
                chacha!.Encrypt(nonce, plaintext, ciphertext, tag, context);
            }
        }

        /// <summary>Authenticates and decrypts one record.</summary>
        internal void Decrypt(byte[] nonce, ReadOnlySpan<byte> ciphertext, byte[] tag, Span<byte> plaintext, byte[] context)
        {
            if (aes is not null)
            {
                aes.Decrypt(nonce, ciphertext, tag, plaintext, context);
            }
            else
            {
                chacha!.Decrypt(nonce, ciphertext, tag, plaintext, context);
            }
        }

        /// <summary>Disposes the cipher and releases its internal key.</summary>
        public void Dispose()
        {
            aes?.Dispose();
            chacha?.Dispose();
        }
    }
}
