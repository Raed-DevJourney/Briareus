using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text.Json;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;

namespace Briareus.Tools.Cryptography;

/// <summary>Describes the algorithm and any restriction shown alongside its name.</summary>
internal sealed record CryptoAlgorithm(string Name, string Label, bool RequiresKey = false);

/// <summary>Records one digest and its source metadata.</summary>
internal sealed record CryptoHashResult(string Source, long Length, string Algorithm, byte[] Digest, DateTimeOffset Timestamp);

/// <summary>Computes selected algorithms in a single pass and formats portable checksum reports.</summary>
internal static class CryptographyHashes
{
    private static readonly JsonSerializerOptions ReportOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private const int BufferSize = 128 * 1024;

    /// <summary>Gets the supported algorithms in the order shown by the workspace.</summary>
    internal static IReadOnlyList<CryptoAlgorithm> Algorithms { get; } = Array.AsReadOnly(new CryptoAlgorithm[]
    {
        new("SHA-256", "SHA-256"), new("SHA-384", "SHA-384"), new("SHA-512", "SHA-512"),
        new("SHA3-256", "SHA3-256"), new("SHA3-512", "SHA3-512"),
        new("BLAKE2b", "BLAKE2b-512"), new("BLAKE3", "BLAKE3-256"),
        new("HMAC-SHA256", "HMAC-SHA256", true), new("HMAC-SHA512", "HMAC-SHA512", true),
        new("MD5", "MD5 (legacy)"), new("SHA-1", "SHA-1 (legacy)"),
        new("CRC32", "CRC32 (checksum)"), new("xxHash64", "xxHash64 (checksum)")
    });

    /// <summary>Streams a text buffer or open file through every selected algorithm.</summary>
    internal static async Task<IReadOnlyList<CryptoHashResult>> HashAsync(Stream source, string name, long length,
        IReadOnlyList<string> algorithms, ReadOnlyMemory<byte> key, IProgress<long>? progress, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (algorithms.Count == 0)
        {
            throw new ArgumentException("Select at least one hashing algorithm.");
        }

        var hashes = new List<IStreamingHash>(algorithms.Count);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            foreach (var algorithm in algorithms)
            {
                hashes.Add(Create(algorithm, key.Span));
            }

            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, BufferSize), token).ConfigureAwait(false)) != 0)
            {
                foreach (var hash in hashes)
                {
                    hash.Append(buffer.AsSpan(0, read));
                }

                total += read;
                progress?.Report(total);
            }

            token.ThrowIfCancellationRequested();
            var timestamp = DateTimeOffset.UtcNow;
            return hashes.Select((hash, index) =>
                new CryptoHashResult(name, total, algorithms[index], hash.ReadDigest(), timestamp)).ToArray();
        }
        finally
        {
            foreach (var hash in hashes)
            {
                hash.Dispose();
            }

            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    /// <summary>Compares the digest bytes in constant time for equal-sized values.</summary>
    internal static bool Matches(byte[] digest, string expected, CryptoOutputEncoding encoding)
    {
        var bytes = CryptographyText.Decode(expected, encoding);
        try
        {
            return CryptographicOperations.FixedTimeEquals(digest, bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>Produces a checksum manifest when one algorithm is selected and a labeled report otherwise.</summary>
    internal static string CreateManifest(IReadOnlyList<CryptoHashResult> results, CryptoOutputEncoding encoding)
    {
        var showAlgorithm = results.Select(result => result.Algorithm).Distinct().Skip(1).Any();
        return string.Join(Environment.NewLine, results.Select(result =>
        {
            var digest = CryptographyText.Format(result.Digest, encoding);
            var escaped = result.Source.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "\\r");
            var manifest = (escaped == result.Source ? "" : "\\") + digest + "  " + escaped;
            return showAlgorithm ? result.Algorithm + " " + manifest : manifest;
        })) + Environment.NewLine;
    }

    /// <summary>Exports the result set with digest encoding and input metadata in JSON.</summary>
    internal static string CreateJson(IEnumerable<CryptoHashResult> results, CryptoOutputEncoding encoding) =>
        JsonSerializer.Serialize(new { encoding = encoding.ToString(), results = results.Select(result => new
        {
            file = result.Source,
            bytes = result.Length,
            algorithm = result.Algorithm,
            digest = CryptographyText.Format(result.Digest, encoding),
            timestamp = result.Timestamp
        }) }, ReportOptions);

    /// <summary>Exports a CSV report with its normal delimiters and escaped filenames.</summary>
    internal static string CreateCsv(IEnumerable<CryptoHashResult> results, CryptoOutputEncoding encoding) =>
        "file,bytes,algorithm,digest,timestamp" + Environment.NewLine + string.Join(Environment.NewLine,
            results.Select(result => string.Join(",", QuoteCsvFilename(result.Source), result.Length.ToString(CultureInfo.InvariantCulture),
                result.Algorithm, CryptographyText.Format(result.Digest, encoding), result.Timestamp.ToString("O", CultureInfo.InvariantCulture))))
        + Environment.NewLine;

    /// <summary>Quotes filenames and protects spreadsheet readers from filename-supplied formulas.</summary>
    private static string QuoteCsvFilename(string filename)
    {
        var safe = filename.TrimStart();
        if (safe.Length != 0 && safe[0] is ('=' or '+' or '-' or '@'))
        {
            filename = "'" + filename;
        }

        return "\"" + filename.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>Creates the BCL, Bouncy Castle, or checksum implementation by its displayed identity.</summary>
    private static IStreamingHash Create(string algorithm, ReadOnlySpan<byte> key) => algorithm switch
    {
        "SHA-256" => new IncrementalHasher(IncrementalHash.CreateHash(HashAlgorithmName.SHA256)),
        "SHA-384" => new IncrementalHasher(IncrementalHash.CreateHash(HashAlgorithmName.SHA384)),
        "SHA-512" => new IncrementalHasher(IncrementalHash.CreateHash(HashAlgorithmName.SHA512)),
        "SHA3-256" => new CastleHasher(new Sha3Digest(256)),
        "SHA3-512" => new CastleHasher(new Sha3Digest(512)),
        "BLAKE2b" => new CastleHasher(new Blake2bDigest(512)),
        "BLAKE3" => new CastleHasher(new Blake3Digest()),
        "HMAC-SHA256" => CreateKeyed(HashAlgorithmName.SHA256, key),
        "HMAC-SHA512" => CreateKeyed(HashAlgorithmName.SHA512, key),
        "MD5" => new IncrementalHasher(IncrementalHash.CreateHash(HashAlgorithmName.MD5)),
        "SHA-1" => new IncrementalHasher(IncrementalHash.CreateHash(HashAlgorithmName.SHA1)),
        "CRC32" => new Checksummer(new Crc32()),
        "xxHash64" => new Checksummer(new XxHash64()),
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm), "The hashing algorithm is unavailable.")
    };

    /// <summary>Creates a keyed MAC only when an explicit nonempty key is available.</summary>
    private static IStreamingHash CreateKeyed(HashAlgorithmName algorithm, ReadOnlySpan<byte> key) =>
        !key.IsEmpty ? new IncrementalHasher(IncrementalHash.CreateHMAC(algorithm, key)) :
        throw new ArgumentException("Enter a secret key to calculate HMAC.");

    /// <summary>Combines streaming digest operations across the supported providers.</summary>
    private interface IStreamingHash : IDisposable
    {
        /// <summary>Appends the next source buffer.</summary>
        void Append(ReadOnlySpan<byte> data);

        /// <summary>Returns the resulting digest bytes.</summary>
        byte[] ReadDigest();
    }

    /// <summary>Adapts the native .NET hashing algorithms.</summary>
    private sealed class IncrementalHasher(IncrementalHash hash) : IStreamingHash
    {
        /// <inheritdoc />
        public void Append(ReadOnlySpan<byte> data) => hash.AppendData(data);
        /// <inheritdoc />
        public byte[] ReadDigest() => hash.GetHashAndReset();
        /// <inheritdoc />
        public void Dispose() => hash.Dispose();
    }

    /// <summary>Adapts Bouncy Castle's SHA-3 and BLAKE implementations.</summary>
    private sealed class CastleHasher(IDigest hash) : IStreamingHash
    {
        /// <inheritdoc />
        public void Append(ReadOnlySpan<byte> data) => hash.BlockUpdate(data);
        /// <inheritdoc />
        public byte[] ReadDigest()
        {
            var result = new byte[hash.GetDigestSize()];
            hash.DoFinal(result, 0);
            return result;
        }
        /// <inheritdoc />
        public void Dispose() => hash.Reset();
    }

    /// <summary>Adapts .NET checksums and uses their usual big-endian hexadecimal representation.</summary>
    private sealed class Checksummer(NonCryptographicHashAlgorithm hash) : IStreamingHash
    {
        /// <inheritdoc />
        public void Append(ReadOnlySpan<byte> data) => hash.Append(data);
        /// <inheritdoc />
        public byte[] ReadDigest()
        {
            if (hash is Crc32 crc)
            {
                var result = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(result, crc.GetCurrentHashAsUInt32());
                return result;
            }

            return hash.GetCurrentHash();
        }
        /// <inheritdoc />
        public void Dispose() => hash.Reset();
    }
}
