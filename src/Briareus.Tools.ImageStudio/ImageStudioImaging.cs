using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Briareus.Tools.ImageStudio;

/// <summary>Represents one local raster frame with premultiplied BGRA pixels.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Pixels">The owned row-major pixel buffer.</param>
/// <param name="Dpi">The display and print resolution.</param>
internal sealed record StudioRaster(int Width, int Height, byte[] Pixels, double Dpi = 96)
{
    /// <summary>Creates a frozen image for display and encoding.</summary>
    internal BitmapSource ToBitmap()
    {
        var bitmap = BitmapSource.Create(Width, Height, Dpi, Dpi, PixelFormats.Pbgra32, null, Pixels, checked(Width * 4));
        bitmap.Freeze();
        return bitmap;
    }
}

/// <summary>Identifies the static raster and Windows icon formats the workspace can encode.</summary>
internal enum StudioImageFormat
{
    /// <summary>Portable Network Graphics with alpha.</summary>
    Png,
    /// <summary>Joint Photographic Experts Group with a white background.</summary>
    Jpeg,
    /// <summary>Windows bitmap with a white background.</summary>
    Bmp,
    /// <summary>Tagged Image File Format.</summary>
    Tiff,
    /// <summary>Single-frame Graphics Interchange Format.</summary>
    Gif
}

/// <summary>Specifies the pixel sampler for raster scaling.</summary>
internal enum StudioResampling
{
    /// <summary>Copies the closest source pixel.</summary>
    Nearest,
    /// <summary>Uses an interpolated sample in each color and alpha channel.</summary>
    Bilinear
}

/// <summary>Decodes, transforms, and encodes bounded raster data for all workspaces.</summary>
internal static class ImageStudioImaging
{
    internal const int MaximumDimension = 4096;
    internal const int MaximumPixels = 16_777_216;
    private const long MaximumSourceBytes = 64L * 1024 * 1024;

    /// <summary>Validates dimensions before allocating a pixel buffer.</summary>
    internal static void ValidateSize(int width, int height, int maximumPixels = MaximumPixels)
    {
        if (width is < 1 or > MaximumDimension || height is < 1 or > MaximumDimension || (long)width * height > maximumPixels)
        {
            throw new ArgumentException($"Dimensions must be 1–{MaximumDimension:N0} pixels with at most {maximumPixels:N0} total pixels.");
        }
    }

    /// <summary>Decodes one image frame from a bounded Windows Imaging Component stream.</summary>
    internal static StudioRaster Load(string path, int maximumPixels = MaximumPixels)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 1 or > MaximumSourceBytes)
        {
            throw new InvalidDataException("Select an image between 1 byte and 64 MiB.");
        }

        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnDemand);
        var frame = decoder is IconBitmapDecoder
            ? decoder.Frames.MaxBy(frame => (long)frame.PixelWidth * frame.PixelHeight)
            : decoder.Frames.FirstOrDefault();
        if (frame is null)
        {
            throw new InvalidDataException("The image contains no decodable frame.");
        }

        return ReadBitmap(frame, maximumPixels);
    }

    /// <summary>Copies a supported bitmap into the shared premultiplied raster format.</summary>
    internal static StudioRaster ReadBitmap(BitmapSource source, int maximumPixels = MaximumPixels)
    {
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        ValidateSize(width, height, maximumPixels);
        var pixels = new byte[checked(width * height * 4)];
        var converted = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        converted.CopyPixels(pixels, width * 4, 0);
        var dpi = source.DpiX is >= 24 and <= 1200 ? source.DpiX : 96;
        return new StudioRaster(width, height, pixels, dpi);
    }

    /// <summary>Returns a size contained in the provided box while preserving the source aspect ratio.</summary>
    internal static (int Width, int Height) Fit(int width, int height, int boundsWidth, int boundsHeight)
    {
        ValidateSize(width, height);
        ValidateSize(boundsWidth, boundsHeight);
        var scale = Math.Min((double)boundsWidth / width, (double)boundsHeight / height);
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>Returns an image scaled with the selected sampler and preserves premultiplied alpha.</summary>
    internal static StudioRaster Resize(StudioRaster source, int width, int height, StudioResampling sampler, CancellationToken cancellation = default)
    {
        ValidateSize(width, height);
        cancellation.ThrowIfCancellationRequested();
        if (width == source.Width && height == source.Height)
        {
            return source;
        }

        var resized = new byte[checked(width * height * 4)];
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sampleY = Math.Clamp((y + 0.5) * source.Height / height - 0.5, 0, source.Height - 1);
            for (var x = 0; x < width; x++)
            {
                var sampleX = Math.Clamp((x + 0.5) * source.Width / width - 0.5, 0, source.Width - 1);
                var destination = resized.AsSpan((y * width + x) * 4, 4);
                if (sampler == StudioResampling.Nearest)
                {
                    var offset = ((int)(sampleY + 0.5) * source.Width + (int)(sampleX + 0.5)) * 4;
                    source.Pixels.AsSpan(offset, 4).CopyTo(destination);
                }
                else
                {
                    Interpolate(source, sampleX, sampleY, destination);
                }
            }
        }

        return new StudioRaster(width, height, resized, source.Dpi);
    }

    /// <summary>Scales an image to a transparent, centered square for icon export.</summary>
    internal static StudioRaster IconFrame(StudioRaster source, int size, StudioResampling sampler)
    {
        if (size is < 1 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Windows icon images must be between 1 and 256 pixels.");
        }

        var (width, height) = Fit(source.Width, source.Height, size, size);
        var scaled = Resize(source, width, height, sampler);
        var result = new byte[size * size * 4];
        var x = (size - width) / 2;
        var y = (size - height) / 2;
        for (var row = 0; row < height; row++)
        {
            scaled.Pixels.AsSpan(row * width * 4, width * 4).CopyTo(result.AsSpan(((y + row) * size + x) * 4));
        }

        return new StudioRaster(size, size, result);
    }

    /// <summary>Encodes a static raster frame into the provided stream.</summary>
    internal static void Encode(StudioRaster image, StudioImageFormat format, int jpegQuality, Stream output)
    {
        BitmapEncoder encoder = format switch
        {
            StudioImageFormat.Png => new PngBitmapEncoder(),
            StudioImageFormat.Jpeg => new JpegBitmapEncoder { QualityLevel = Math.Clamp(jpegQuality, 1, 100) },
            StudioImageFormat.Bmp => new BmpBitmapEncoder(),
            StudioImageFormat.Tiff => new TiffBitmapEncoder(),
            StudioImageFormat.Gif => new GifBitmapEncoder(),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        var bitmap = format is StudioImageFormat.Jpeg or StudioImageFormat.Bmp ? FlattenOnWhite(image) : image;
        encoder.Frames.Add(BitmapFrame.Create(bitmap.ToBitmap()));
        encoder.Save(output);
    }

    /// <summary>Encodes the selected variants into a PNG-based Windows ICO container.</summary>
    internal static void EncodeIcon(StudioRaster image, IEnumerable<int> sizes, StudioResampling sampler, Stream output)
    {
        var distinct = sizes.Distinct().Order().ToArray();
        if (distinct.Length is < 1 or > 9 || distinct.Any(size => size is < 1 or > 256))
        {
            throw new ArgumentException("Choose between one and nine icon sizes, each from 1 to 256 pixels.");
        }

        var frames = distinct.Select(size =>
        {
            using var frame = new MemoryStream();
            Encode(IconFrame(image, size, sampler), StudioImageFormat.Png, 100, frame);
            return frame.ToArray();
        }).ToArray();

        using var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)distinct.Length);
        var offset = 6 + 16 * distinct.Length;
        for (var index = 0; index < distinct.Length; index++)
        {
            var dimension = distinct[index] == 256 ? (byte)0 : (byte)distinct[index];
            writer.Write(dimension);
            writer.Write(dimension);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(frames[index].Length);
            writer.Write(offset);
            offset += frames[index].Length;
        }

        foreach (var frame in frames)
        {
            writer.Write(frame);
        }
    }

    /// <summary>Writes a complete temporary file before moving it to the chosen destination.</summary>
    internal static void WriteAtomically(string destination, bool overwrite, Action<Stream> write,
        CancellationToken cancellation = default)
    {
        var fullDestination = Path.GetFullPath(destination);
        var directory = Path.GetDirectoryName(fullDestination)!;
        var temporary = Path.Combine(directory, $".briareus-image-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                write(stream);
                stream.Flush();
            }

            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary, fullDestination, overwrite);
            created = false;
        }
        finally
        {
            if (created)
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>Returns the conventional extension for the selected output format.</summary>
    internal static string Extension(StudioImageFormat format) => format switch
    {
        StudioImageFormat.Png => ".png",
        StudioImageFormat.Jpeg => ".jpg",
        StudioImageFormat.Bmp => ".bmp",
        StudioImageFormat.Tiff => ".tiff",
        StudioImageFormat.Gif => ".gif",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    /// <summary>Interpolates neighboring premultiplied color and opacity values.</summary>
    private static void Interpolate(StudioRaster source, double x, double y, Span<byte> destination)
    {
        var left = (int)x;
        var top = (int)y;
        var right = Math.Min(left + 1, source.Width - 1);
        var bottom = Math.Min(top + 1, source.Height - 1);
        var horizontal = x - left;
        var vertical = y - top;
        var topLeft = (top * source.Width + left) * 4;
        var topRight = (top * source.Width + right) * 4;
        var bottomLeft = (bottom * source.Width + left) * 4;
        var bottomRight = (bottom * source.Width + right) * 4;
        for (var channel = 0; channel < 4; channel++)
        {
            var upper = source.Pixels[topLeft + channel] * (1 - horizontal) + source.Pixels[topRight + channel] * horizontal;
            var lower = source.Pixels[bottomLeft + channel] * (1 - horizontal) + source.Pixels[bottomRight + channel] * horizontal;
            destination[channel] = (byte)Math.Round(upper * (1 - vertical) + lower * vertical);
        }
    }

    /// <summary>Composites transparent pixels onto white for opaque output formats.</summary>
    private static StudioRaster FlattenOnWhite(StudioRaster image)
    {
        var result = new byte[image.Pixels.Length];
        for (var offset = 0; offset < result.Length; offset += 4)
        {
            var transparent = 255 - image.Pixels[offset + 3];
            result[offset] = (byte)(image.Pixels[offset] + transparent);
            result[offset + 1] = (byte)(image.Pixels[offset + 1] + transparent);
            result[offset + 2] = (byte)(image.Pixels[offset + 2] + transparent);
            result[offset + 3] = 255;
        }

        return image with { Pixels = result };
    }
}
