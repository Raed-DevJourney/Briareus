using System.Buffers.Binary;
using System.IO;
using Briareus.Tools.Markdown;
using Xunit;

namespace Briareus.Tests;

/// <summary>Checks the bounds and encoding of raster images selected for Markdown insertion.</summary>
public sealed class MarkdownImagesTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNQmPP/PwAFVgK77S7+jgAAAABJRU5ErkJggg==";
    private const string Gif = "R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";
    private const string Webp = "UklGRh4AAABXRUJQVlA4TBEAAAAvAAAAAAfQ//73v/+BiOh/AAA=";

    /// <summary>Verifies image bytes are embedded directly and the detected MIME type controls rendering.</summary>
    [Theory]
    [InlineData(Png, "png")]
    [InlineData(Gif, "gif")]
    [InlineData(Webp, "webp")]
    public async Task ReadDataUrlAsync_EmbedsValidatedRasterBytes(string base64, string mediaType)
    {
        await WithImageFileAsync(Convert.FromBase64String(base64), async path =>
        {
            var result = await MarkdownImages.ReadDataUrlAsync(path, CancellationToken.None);
            Assert.Equal($"data:image/{mediaType};base64,{base64}", result);
        });
    }

    /// <summary>Verifies the picker import rejects spoofed formats and resource-intensive images.</summary>
    [Fact]
    public async Task ReadDataUrlAsync_RejectsForeignFormatsAndOversizedImages()
    {
        await WithImageFileAsync("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), AssertRejectedAsync);
        await WithImageFileAsync(new byte[MarkdownImages.MaximumBytes + 1], AssertRejectedAsync);

        var image = Convert.FromBase64String(Png);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(16), 8192);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(20), 8192);
        await WithImageFileAsync(image, AssertRejectedAsync);
    }

    /// <summary>Checks a picker failure does not produce an embeddable result.</summary>
    private static Task AssertRejectedAsync(string path) =>
        Assert.ThrowsAsync<InvalidDataException>(() => MarkdownImages.ReadDataUrlAsync(path, CancellationToken.None));

    /// <summary>Provides a temporary selection that is removed after the assertion.</summary>
    private static async Task WithImageFileAsync(byte[] bytes, Func<string, Task> assertImage)
    {
        var directory = Directory.CreateTempSubdirectory("BriareusMarkdownImage-");
        var path = Path.Combine(directory.FullName, "selection.png");
        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            await assertImage(path);
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }
}
