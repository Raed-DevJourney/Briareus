using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Briareus.Tools.Base64;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises validation and lossless clipboard encoding for Base64 image workflows.</summary>
public sealed class Base64ImagesTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNQmPP/PwAFVgK77S7+jgAAAABJRU5ErkJggg==";

    /// <summary>Verifies each supported codec provides a self-contained preview and correct save extension.</summary>
    [Theory]
    [InlineData("PNG", ".png")]
    [InlineData("JPEG", ".jpg")]
    [InlineData("GIF", ".gif")]
    [InlineData("BMP", ".bmp")]
    [InlineData("TIFF", ".tiff")]
    public void Decode_LoadsSupportedRasterFormats(string format, string extension)
    {
        BitmapEncoder encoder = format switch
        {
            "PNG" => new PngBitmapEncoder(),
            "JPEG" => new JpegBitmapEncoder(),
            "GIF" => new GifBitmapEncoder(),
            "BMP" => new BmpBitmapEncoder(),
            "TIFF" => new TiffBitmapEncoder(),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        using var stream = new MemoryStream();
        encoder.Frames.Add(BitmapFrame.Create(CreatePixel(12, 32, 64, 255)));
        encoder.Save(stream);

        var result = Base64Images.Decode(stream.ToArray());

        Assert.Equal(format, result.FormatName);
        Assert.Equal(extension, result.Extension);
        Assert.True(result.Preview.IsFrozen);
        Assert.Equal(1, result.Preview.PixelWidth);
        Assert.Equal(1, result.Preview.PixelHeight);
        var pixels = new byte[4];
        result.Preview.CopyPixels(pixels, 4, 0);
        Assert.Equal(255, pixels[3]);
    }

    /// <summary>Confirms that clipboard bitmap encoding retains color and alpha through PNG.</summary>
    [Fact]
    public void EncodePng_RoundTripsPixelAndTransparency()
    {
        var bytes = Base64Images.EncodePng(CreatePixel(12, 32, 64, 127));

        var result = Base64Images.Decode(bytes);
        var pixel = new byte[4];
        result.Preview.CopyPixels(pixel, 4, 0);

        Assert.Equal(".png", result.Extension);
        Assert.Equal(new byte[] { 12, 32, 64, 127 }, pixel);
    }

    /// <summary>Checks raw Base64 and the same bytes in a supported inline data URI.</summary>
    [Fact]
    public void DecodeBase64_AcceptsRawBase64OrMatchingRasterUri()
    {
        var expected = Convert.FromBase64String(Png);

        Assert.Equal(expected, Base64Images.DecodeBase64(Png));
        Assert.Equal(expected, Base64Images.DecodeBase64("  DATA:IMAGE/PNG;BASE64," + Png));
    }

    /// <summary>Rejects unsupported metadata and refuses image media types that disagree with the actual bytes.</summary>
    [Fact]
    public void DecodeBase64_RejectsInvalidMetadataAndMismatchedFormat()
    {
        Assert.Throws<FormatException>(() => Base64Images.DecodeBase64("data:image/svg+xml;base64," + Png));
        Assert.Throws<FormatException>(() => Base64Images.DecodeBase64("data:image/png," + Png));
        Assert.Throws<FormatException>(() => Base64Images.DecodeBase64("https://example.invalid/pixel.png"));
        Assert.Throws<InvalidDataException>(() => Base64Images.DecodeBase64("data:image/jpeg;base64," + Png));
    }

    /// <summary>Rejects non-image input, corrupt signatures without an image, and dimensions beyond the preview limit.</summary>
    [Fact]
    public void Decode_RejectsInvalidAndOversizedImages()
    {
        Assert.Throws<InvalidDataException>(() => Base64Images.Decode("<svg/>"u8.ToArray()));
        var png = Convert.FromBase64String(Png);
        Assert.Throws<InvalidDataException>(() => Base64Images.Decode(png[..8]));

        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), 8192);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), 8192);
        var exception = Assert.Throws<InvalidDataException>(() => Base64Images.Decode(png));
        Assert.Contains("16 megapixels", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Confirms the page guard terminates cyclic TIFF directories before invoking an image codec.</summary>
    [Fact]
    public void Decode_RejectsCyclicTiffPages()
    {
        byte[] tiff = [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 0, 0, 8, 0, 0, 0];

        var exception = Assert.Throws<InvalidDataException>(() => Base64Images.Decode(tiff));

        Assert.Contains("256 frames or pages", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Creates an in-memory BGRA pixel for deterministic encoding tests.</summary>
    private static BitmapSource CreatePixel(byte blue, byte green, byte red, byte alpha) =>
        BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { blue, green, red, alpha }, 4);
}
