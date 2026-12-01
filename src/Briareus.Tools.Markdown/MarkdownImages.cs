using System.Buffers.Binary;
using System.IO;

namespace Briareus.Tools.Markdown;

/// <summary>Reads only bounded raster image data from files explicitly selected for insertion.</summary>
internal static class MarkdownImages
{
    /// <summary>Gets the maximum encoded file size before conversion to Base64.</summary>
    internal const int MaximumBytes = 900 * 1024;
    private const int MaximumSide = 8192;
    private const int MaximumPixels = 16_000_000;

    /// <summary>Reads a selected image and prepares a portable Markdown data URL.</summary>
    internal static async Task<string> ReadDataUrlAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var length = input.Length;
        if (length > MaximumBytes)
        {
            throw new InvalidDataException("Choose an image of 900 KB or less.");
        }

        var bytes = new byte[(int)length];
        await input.ReadExactlyAsync(bytes, cancellationToken);
        var header = ReadHeader(bytes);
        if (header is null)
        {
            throw new InvalidDataException("Choose a valid PNG, JPEG, GIF, or WebP image.");
        }

        var (mediaType, width, height) = header.Value;
        if (width is 0 or > MaximumSide || height is 0 or > MaximumSide || width * height > MaximumPixels)
        {
            throw new InvalidDataException("Choose an image under 16 megapixels and up to 8,192 pixels per side.");
        }

        return $"data:image/{mediaType};base64,{Convert.ToBase64String(bytes)}";
    }

    /// <summary>Identifies a supported format and reads its declared dimensions without decoding pixels.</summary>
    private static (string MediaType, uint Width, uint Height)? ReadHeader(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 33 && BinaryPrimitives.ReadUInt64BigEndian(bytes) == 0x89504e470d0a1a0a &&
            BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]) == 13 && bytes[12..16].SequenceEqual("IHDR"u8))
        {
            return ("png", BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]), BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]));
        }

        if (bytes.Length >= 13 && (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)))
        {
            return ("gif", BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[8..]));
        }

        if (bytes.Length >= 4 && bytes[0] == 0xff && bytes[1] == 0xd8)
        {
            return ReadJpegHeader(bytes);
        }

        if (bytes.Length >= 25 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8) &&
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) == bytes.Length - 8)
        {
            return ReadWebpHeader(bytes);
        }

        return null;
    }

    /// <summary>Reads JPEG dimensions from its first Start of Frame segment.</summary>
    private static (string MediaType, uint Width, uint Height)? ReadJpegHeader(ReadOnlySpan<byte> bytes)
    {
        var position = 2;
        while (position < bytes.Length && bytes[position++] == 0xff)
        {
            while (position < bytes.Length && bytes[position] == 0xff)
            {
                position++;
            }

            if (position >= bytes.Length - 2)
            {
                break;
            }

            var marker = bytes[position++];
            if (marker is 0xd9 or 0xda)
            {
                break;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[position..]);
            if (length < 2 || length > bytes.Length - position)
            {
                break;
            }

            if (length >= 8 && marker is >= 0xc0 and <= 0xcf and not (0xc4 or 0xc8 or 0xcc))
            {
                return ("jpeg", BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 5)..]),
                    BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 3)..]));
            }

            position += length;
        }

        return null;
    }

    /// <summary>Reads dimensions from the leading WebP image or extended canvas chunk.</summary>
    private static (string MediaType, uint Width, uint Height)? ReadWebpHeader(ReadOnlySpan<byte> bytes)
    {
        var type = bytes[12..16];
        var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes[16..]);
        if (size > bytes.Length - 20)
        {
            return null;
        }

        var chunk = bytes.Slice(20, (int)size);
        if (type.SequenceEqual("VP8X"u8) && chunk.Length == 10)
        {
            return ("webp", ReadCanvasDimension(chunk[4..]), ReadCanvasDimension(chunk[7..]));
        }

        if (type.SequenceEqual("VP8L"u8) && chunk.Length >= 5 && chunk[0] == 0x2f && (chunk[4] & 0xe0) == 0)
        {
            var dimensions = BinaryPrimitives.ReadUInt32LittleEndian(chunk[1..]);
            return ("webp", (dimensions & 0x3fff) + 1, ((dimensions >> 14) & 0x3fff) + 1);
        }

        if (type.SequenceEqual("VP8 "u8) && chunk.Length >= 10 && (chunk[0] & 1) == 0 &&
            chunk[3] == 0x9d && chunk[4] == 0x01 && chunk[5] == 0x2a)
        {
            return ("webp", (uint)(BinaryPrimitives.ReadUInt16LittleEndian(chunk[6..]) & 0x3fff),
                (uint)(BinaryPrimitives.ReadUInt16LittleEndian(chunk[8..]) & 0x3fff));
        }

        return null;
    }

    /// <summary>Reads a three-byte WebP canvas dimension encoded as size minus one.</summary>
    private static uint ReadCanvasDimension(ReadOnlySpan<byte> bytes) =>
        1u + bytes[0] + ((uint)bytes[1] << 8) + ((uint)bytes[2] << 16);
}
