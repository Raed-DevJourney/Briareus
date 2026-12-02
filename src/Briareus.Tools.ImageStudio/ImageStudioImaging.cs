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
    /// <summary>Averages the covered source area when shrinking and interpolates between neighbors when enlarging.</summary>
    Smooth
}

/// <summary>Decodes, transforms, and encodes bounded raster data for all workspaces.</summary>
internal static class ImageStudioImaging
{
    /// <summary>The longest image edge in pixels; wide enough for 5K and 8K-wide screenshots.</summary>
    internal const int MaximumDimension = 8192;

    /// <summary>The largest image area in pixels, which bounds every pixel buffer to 64 MiB.</summary>
    internal const int MaximumPixels = 16_777_216;

    private const long MaximumSourceBytes = 64L * 1024 * 1024;

    /// <summary>Validates dimensions before allocating a pixel buffer.</summary>
    /// <param name="width">The requested width in pixels.</param>
    /// <param name="height">The requested height in pixels.</param>
    /// <param name="maximumPixels">The largest allowed area.</param>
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

        var resized = sampler == StudioResampling.Nearest
            ? ResizeNearest(source, width, height, cancellation)
            : ResizeSmooth(source, width, height, cancellation);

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

    /// <summary>Chooses the output format from the file name, or the supplied format when the extension is not an image type.</summary>
    /// <param name="path">The destination the user chose, including any extension they typed.</param>
    /// <param name="fallback">The format selected in the dialog, used for an unrecognized or missing extension.</param>
    internal static StudioImageFormat FormatForPath(string path, StudioImageFormat fallback) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => StudioImageFormat.Png,
            ".jpg" or ".jpeg" or ".jpe" => StudioImageFormat.Jpeg,
            ".bmp" or ".dib" => StudioImageFormat.Bmp,
            ".tif" or ".tiff" => StudioImageFormat.Tiff,
            ".gif" => StudioImageFormat.Gif,
            _ => fallback
        };

    /// <summary>Copies the closest source pixel to each output pixel, keeping hard pixel edges.</summary>
    private static byte[] ResizeNearest(StudioRaster source, int width, int height, CancellationToken cancellation)
    {
        var resized = new byte[checked(width * height * 4)];
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sampleY = Math.Clamp((y + 0.5) * source.Height / height - 0.5, 0, source.Height - 1);
            for (var x = 0; x < width; x++)
            {
                var sampleX = Math.Clamp((x + 0.5) * source.Width / width - 0.5, 0, source.Width - 1);
                var offset = ((int)(sampleY + 0.5) * source.Width + (int)(sampleX + 0.5)) * 4;
                source.Pixels.AsSpan(offset, 4).CopyTo(resized.AsSpan((y * width + x) * 4, 4));
            }
        }

        return resized;
    }

    /// <summary>Blends every source pixel that contributes to each output pixel.</summary>
    /// <remarks>
    /// Each axis is handled on its own: a shrinking axis averages the whole source span an output pixel covers, so
    /// no detail is skipped, and an enlarging axis interpolates between the two nearest source pixels. Averaging
    /// premultiplied channels keeps transparent edges free of dark fringes. Output rows are independent, so they
    /// are computed in parallel; shrinking a 16-megapixel master would otherwise take a noticeable fraction of a second.
    /// </remarks>
    private static byte[] ResizeSmooth(StudioRaster source, int width, int height, CancellationToken cancellation)
    {
        var columns = BuildSpans(source.Width, width);
        var rows = BuildSpans(source.Height, height);
        var pixels = source.Pixels;
        var resized = new byte[checked(width * height * 4)];

        Parallel.For(0, height, new ParallelOptions { CancellationToken = cancellation }, y =>
        {
            var row = rows[y];
            for (var x = 0; x < width; x++)
            {
                var column = columns[x];
                double blue = 0, green = 0, red = 0, alpha = 0;
                for (var rowIndex = 0; rowIndex < row.Weights.Length; rowIndex++)
                {
                    var rowOffset = (row.Start + rowIndex) * source.Width;
                    for (var columnIndex = 0; columnIndex < column.Weights.Length; columnIndex++)
                    {
                        var weight = row.Weights[rowIndex] * column.Weights[columnIndex];
                        var offset = (rowOffset + column.Start + columnIndex) * 4;
                        blue += pixels[offset] * weight;
                        green += pixels[offset + 1] * weight;
                        red += pixels[offset + 2] * weight;
                        alpha += pixels[offset + 3] * weight;
                    }
                }

                var destination = (y * width + x) * 4;
                resized[destination] = ToChannel(blue);
                resized[destination + 1] = ToChannel(green);
                resized[destination + 2] = ToChannel(red);
                resized[destination + 3] = ToChannel(alpha);
            }
        });

        return resized;
    }

    /// <summary>Lists, for every output position on one axis, the source pixels that feed it and their weights.</summary>
    private static SampleSpan[] BuildSpans(int sourceLength, int targetLength)
    {
        var scale = (double)sourceLength / targetLength;
        var spans = new SampleSpan[targetLength];
        for (var index = 0; index < targetLength; index++)
        {
            spans[index] = scale > 1 ? AverageSpan(index, scale, sourceLength) : InterpolationSpan(index, scale, sourceLength);
        }

        return spans;
    }

    /// <summary>Weights each source pixel by how much of it lies inside the span one output pixel covers.</summary>
    private static SampleSpan AverageSpan(int index, double scale, int sourceLength)
    {
        var start = index * scale;
        var end = start + scale;
        var first = Math.Min((int)start, sourceLength - 1);
        var last = Math.Max(first, Math.Min((int)Math.Ceiling(end), sourceLength) - 1);
        var weights = new double[last - first + 1];
        var total = 0d;
        for (var offset = 0; offset < weights.Length; offset++)
        {
            var pixel = first + offset;
            weights[offset] = Math.Max(0, Math.Min(end, pixel + 1) - Math.Max(start, pixel));
            total += weights[offset];
        }

        for (var offset = 0; offset < weights.Length; offset++)
        {
            weights[offset] = total > 0 ? weights[offset] / total : 1d / weights.Length;
        }

        return new SampleSpan(first, weights);
    }

    /// <summary>Weights the two source pixels on either side of an output pixel's center.</summary>
    private static SampleSpan InterpolationSpan(int index, double scale, int sourceLength)
    {
        var sample = Math.Clamp((index + 0.5) * scale - 0.5, 0, sourceLength - 1);
        var left = (int)sample;
        var fraction = sample - left;

        return fraction > 0 && left + 1 < sourceLength
            ? new SampleSpan(left, [1 - fraction, fraction])
            : new SampleSpan(left, [1d]);
    }

    /// <summary>Rounds an accumulated channel value into the byte range.</summary>
    private static byte ToChannel(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);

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

    /// <summary>Holds the consecutive source pixels that contribute to one output position and their weights.</summary>
    /// <param name="Start">The index of the first contributing source pixel.</param>
    /// <param name="Weights">The share of each consecutive source pixel; the shares add up to one.</param>
    private readonly record struct SampleSpan(int Start, double[] Weights);
}
