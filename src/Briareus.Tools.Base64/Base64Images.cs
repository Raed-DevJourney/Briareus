using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Briareus.Tools.Base64;

/// <summary>Provides a validated first-frame preview and the file format detected from the image bytes.</summary>
/// <param name="Preview">The frozen bitmap used for display and clipboard operations.</param>
/// <param name="Extension">The extension, including its leading period, to suggest when saving the original bytes.</param>
/// <param name="FormatName">The display name of the detected raster format.</param>
internal sealed record DecodedImage(BitmapSource Preview, string Extension, string FormatName);

/// <summary>Converts supported local raster images without resolving links or rendering active content.</summary>
internal static class Base64Images
{
    private const int MaximumSide = 8192;
    private const int MaximumPixels = 16_000_000;
    private const int MaximumFrames = 256;
    private const int MaximumDataHeaderLength = 23;
    private const string SupportedImageMessage = "Choose a valid PNG, JPEG, GIF, BMP, or TIFF image.";

    /// <summary>Validates raster bytes and loads the first frame into a frozen, self-contained bitmap.</summary>
    internal static DecodedImage Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        EnsureByteLimit(bytes.Length);
        var format = IdentifyFormat(bytes);
        CheckContainerLimits(bytes, format);

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var frame = CreateDecoder(stream, format).Frames.FirstOrDefault()
                ?? throw new InvalidDataException("The image does not contain a frame to preview.");
            var width = frame.PixelWidth;
            var height = frame.PixelHeight;
            EnsurePixelLimit(width, height);

            var stride = width * 4;
            var pixels = new byte[stride * height];
            ToBgra32(frame).CopyPixels(pixels, stride, 0);
            var preview = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            preview.Freeze();

            var (extension, name) = format switch
            {
                RasterFormat.Png => (".png", "PNG"),
                RasterFormat.Jpeg => (".jpg", "JPEG"),
                RasterFormat.Gif => (".gif", "GIF"),
                RasterFormat.Bmp => (".bmp", "BMP"),
                RasterFormat.Tiff => (".tiff", "TIFF"),
                _ => throw new InvalidOperationException()
            };
            return new DecodedImage(preview, extension, name);
        }
        catch (Exception exception) when (IsImagingFailure(exception))
        {
            throw new InvalidDataException("The image bytes could not be read. Check that the image is complete and valid.", exception);
        }
    }

    /// <summary>Encodes a clipboard bitmap as a PNG with no source metadata.</summary>
    internal static byte[] EncodePng(BitmapSource image)
    {
        ArgumentNullException.ThrowIfNull(image);
        EnsurePixelLimit(image.PixelWidth, image.PixelHeight);

        try
        {
            using var stream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(ToBgra32(image), null, null, null));
            encoder.Save(stream);
            EnsureByteLimit(stream.Length);
            return stream.ToArray();
        }
        catch (Exception exception) when (IsImagingFailure(exception))
        {
            throw new InvalidDataException("The clipboard image could not be converted to PNG. Try copying it again.", exception);
        }
    }

    /// <summary>Decodes plain Base64 or an inline data URI declaring a matching supported image format.</summary>
    internal static byte[] DecodeBase64(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length > Base64Codec.MaxBase64Characters + MaximumDataHeaderLength)
        {
            throw new InvalidDataException("The Base64 image input is too large. Use an image of 16 MiB or less.");
        }

        var value = input.AsSpan().TrimStart();
        if (!value.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return Base64Codec.DecodeBytes(input);
        }

        var separator = value.IndexOf(',');
        if (separator <= 0 || separator >= MaximumDataHeaderLength ||
            !value[..separator].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException("Use plain Base64 or an image data URI such as data:image/png;base64,…");
        }

        var mediaType = value["data:".Length..(separator - ";base64".Length)];
        var declaredFormat = mediaType.ToString().ToLowerInvariant() switch
        {
            "image/png" => RasterFormat.Png,
            "image/jpeg" => RasterFormat.Jpeg,
            "image/gif" => RasterFormat.Gif,
            "image/bmp" => RasterFormat.Bmp,
            "image/tiff" => RasterFormat.Tiff,
            _ => throw new FormatException("Use a PNG, JPEG, GIF, BMP, or TIFF image data URI.")
        };
        var bytes = Base64Codec.DecodeBytes(value[(separator + 1)..].ToString());
        if (IdentifyFormat(bytes) != declaredFormat)
        {
            throw new InvalidDataException("The image bytes do not match the format declared in the data URI.");
        }

        return bytes;
    }

    /// <summary>Identifies the raster signature before passing bytes to a Windows codec.</summary>
    private static RasterFormat IdentifyFormat(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8 && BinaryPrimitives.ReadUInt64BigEndian(bytes) == 0x89504E470D0A1A0A)
        {
            return RasterFormat.Png;
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return RasterFormat.Jpeg;
        }

        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8))
        {
            return RasterFormat.Gif;
        }

        if (bytes.StartsWith("BM"u8))
        {
            return RasterFormat.Bmp;
        }

        if (bytes.StartsWith("II*\0"u8) || bytes.StartsWith("MM\0*"u8))
        {
            return RasterFormat.Tiff;
        }

        return RasterFormat.Unknown;
    }

    /// <summary>Validates container limits before asking WPF to enumerate or decode frames.</summary>
    private static void CheckContainerLimits(ReadOnlySpan<byte> bytes, RasterFormat format)
    {
        switch (format)
        {
            case RasterFormat.Unknown:
                throw new InvalidDataException(SupportedImageMessage);
            case RasterFormat.Png when bytes.Length >= 24 && bytes[12..16].SequenceEqual("IHDR"u8):
                EnsurePixelLimit(BinaryPrimitives.ReadInt32BigEndian(bytes[16..]),
                    BinaryPrimitives.ReadInt32BigEndian(bytes[20..]));
                break;
            case RasterFormat.Gif:
                CheckGifFrames(bytes);
                break;
            case RasterFormat.Tiff:
                CheckTiffFrames(bytes);
                break;
        }
    }

    /// <summary>Bounds the GIF canvas and counts frame descriptors while skipping compressed blocks.</summary>
    private static void CheckGifFrames(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 13)
        {
            throw new InvalidDataException(SupportedImageMessage);
        }

        EnsurePixelLimit(BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]),
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[8..]));
        var position = 13 + GetGifColorTableLength(bytes[10]);
        var frames = 0;
        while (position < bytes.Length)
        {
            var block = bytes[position++];
            switch (block)
            {
                case 0x3B when frames > 0:
                    return;
                case 0x21 when position < bytes.Length:
                    position++;
                    break;
                case 0x2C when bytes.Length - position >= 9:
                    EnsureFrameLimit(++frames);
                    EnsurePixelLimit(BinaryPrimitives.ReadUInt16LittleEndian(bytes[(position + 4)..]),
                        BinaryPrimitives.ReadUInt16LittleEndian(bytes[(position + 6)..]));
                    position += 10 + GetGifColorTableLength(bytes[position + 8]);
                    break;
                default:
                    throw new InvalidDataException(SupportedImageMessage);
            }

            while (position < bytes.Length && bytes[position] != 0)
            {
                position += 1 + bytes[position];
            }

            position++;
        }

        throw new InvalidDataException("The GIF image is incomplete or has no frames.");
    }

    /// <summary>Gets the size of a GIF color table from the packed descriptor byte.</summary>
    private static int GetGifColorTableLength(byte flags) => (flags & 0x80) == 0 ? 0 : 3 << ((flags & 7) + 1);

    /// <summary>Bounds the length of the TIFF page directory chain before Windows creates frame objects.</summary>
    private static void CheckTiffFrames(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8)
        {
            throw new InvalidDataException(SupportedImageMessage);
        }

        var littleEndian = bytes[0] == (byte)'I';
        var next = ReadTiffOffset(bytes[4..], littleEndian);
        var frames = 0;
        while (next != 0)
        {
            EnsureFrameLimit(++frames);
            if (next < 8 || next > bytes.Length - 2)
            {
                throw new InvalidDataException(SupportedImageMessage);
            }

            var directory = bytes[(int)next..];
            var entryCount = littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(directory)
                : BinaryPrimitives.ReadUInt16BigEndian(directory);
            var nextField = 2 + entryCount * 12;
            if (nextField > directory.Length - 4)
            {
                throw new InvalidDataException(SupportedImageMessage);
            }

            next = ReadTiffOffset(directory[nextField..], littleEndian);
        }
    }

    /// <summary>Reads the next page directory offset in the current TIFF byte order.</summary>
    private static uint ReadTiffOffset(ReadOnlySpan<byte> bytes, bool littleEndian) => littleEndian
        ? BinaryPrimitives.ReadUInt32LittleEndian(bytes)
        : BinaryPrimitives.ReadUInt32BigEndian(bytes);

    /// <summary>Initializes the matching built-in Windows codec without caching pixel data.</summary>
    private static BitmapDecoder CreateDecoder(Stream stream, RasterFormat format)
    {
        const BitmapCreateOptions options = BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile;
        const BitmapCacheOption cache = BitmapCacheOption.None;
        return format switch
        {
            RasterFormat.Png => new PngBitmapDecoder(stream, options, cache),
            RasterFormat.Jpeg => new JpegBitmapDecoder(stream, options, cache),
            RasterFormat.Gif => new GifBitmapDecoder(stream, options, cache),
            RasterFormat.Bmp => new BmpBitmapDecoder(stream, options, cache),
            RasterFormat.Tiff => new TiffBitmapDecoder(stream, options, cache),
            _ => throw new InvalidDataException(SupportedImageMessage)
        };
    }

    /// <summary>Normalizes pixel layout for bounded copying while retaining transparency.</summary>
    private static BitmapSource ToBgra32(BitmapSource source) => source.Format == PixelFormats.Bgra32
        ? source
        : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

    /// <summary>Rejects dimensions that exceed the preview allocation limit.</summary>
    private static void EnsurePixelLimit(int width, int height)
    {
        if (width is <= 0 or > MaximumSide || height is <= 0 or > MaximumSide || (long)width * height > MaximumPixels)
        {
            throw new InvalidDataException("Use an image up to 16 megapixels and 8,192 pixels per side.");
        }
    }

    /// <summary>Rejects encoded image data over the converter's input limit.</summary>
    private static void EnsureByteLimit(long length)
    {
        if (length > Base64Codec.MaxBinaryBytes)
        {
            throw new InvalidDataException("Use an image of 16 MiB or less.");
        }
    }

    /// <summary>Rejects unusually large animated or multipage containers before WPF enumerates them.</summary>
    private static void EnsureFrameLimit(int count)
    {
        if (count > MaximumFrames)
        {
            throw new InvalidDataException("Use a GIF or TIFF with 256 frames or pages or fewer.");
        }
    }

    /// <summary>Identifies failures produced by the Windows image codecs for invalid inputs.</summary>
    private static bool IsImagingFailure(Exception exception) => exception is FileFormatException or NotSupportedException
        or COMException or ArgumentException or InvalidOperationException;

    /// <summary>Describes a raster signature supported by this workspace.</summary>
    private enum RasterFormat
    {
        Unknown,
        Png,
        Jpeg,
        Gif,
        Bmp,
        Tiff
    }
}
