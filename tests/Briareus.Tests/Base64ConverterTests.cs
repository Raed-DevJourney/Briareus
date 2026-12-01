using System.IO;
using System.Text;
using Briareus.Tools.Base64;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies Base64 conversion, size limits, and the local file round trip.</summary>
public sealed class Base64ConverterTests
{
    /// <summary>Checks standard padding for all remainders and UTF-8 encoding of Unicode.</summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("f", "Zg==")]
    [InlineData("fo", "Zm8=")]
    [InlineData("foo", "Zm9v")]
    [InlineData("Café 🌍", "Q2Fmw6kg8J+MjQ==")]
    public void TextRoundTrip_UsesStandardUtf8Base64(string text, string base64)
    {
        Assert.Equal(base64, Base64Codec.EncodeText(text));
        Assert.Equal(text, Base64Codec.DecodeText(base64));
    }

    /// <summary>Checks that wrapped text can be pasted without altering the decoded content.</summary>
    [Fact]
    public void DecodeText_AcceptsAsciiWhitespace()
    {
        Assert.Equal("Hello!", Base64Codec.DecodeText(" \tSGVs\r\nbG8h \n"));
        Assert.Equal("H", Base64Codec.DecodeText("SA== \r\n"));
        Assert.Empty(Base64Codec.DecodeBytes("  \t\r\n"));
    }

    /// <summary>Checks that malformed strings and nonstandard variants are rejected.</summary>
    [Theory]
    [InlineData("Zg")]
    [InlineData("Zg=A")]
    [InlineData("Zg===")]
    [InlineData("====")]
    [InlineData("!m9v")]
    [InlineData("-_8=")]
    [InlineData("Zm9v\u00A0")]
    [InlineData("data:text/plain;base64,Zg==")]
    public void DecodeBytes_RejectsMalformedBase64(string input) =>
        Assert.Throws<FormatException>(() => Base64Codec.DecodeBytes(input));

    /// <summary>Checks that binary input and broken UTF-16 are not silently converted to replacement characters.</summary>
    [Fact]
    public void TextConversion_RejectsInvalidUnicode()
    {
        Assert.Throws<FormatException>(() => Base64Codec.DecodeText("/w=="));
        Assert.Throws<FormatException>(() => Base64Codec.EncodeText("\uD800"));
    }

    /// <summary>Checks that a well-formed value is bounded by the decoded byte length.</summary>
    [Fact]
    public void DecodeBytes_RejectsOversizedDecodedValue()
    {
        var characterCount = (Base64Codec.MaxBinaryBytes / 3 + 1) * 4;
        Assert.Throws<InvalidDataException>(() => Base64Codec.DecodeBytes(new string('A', characterCount)));
    }

    /// <summary>Checks that Base64 near the decoded limit round-trips without truncation.</summary>
    [Fact]
    public void ByteRoundTrip_AcceptsMaximumSize()
    {
        var original = new byte[Base64Codec.MaxBinaryBytes];
        original[^1] = 0xFF;
        Assert.Equal(original, Base64Codec.DecodeBytes(Base64Codec.EncodeBytes(original)));
    }

    /// <summary>Checks that multibyte text is limited by its UTF-8 size.</summary>
    [Fact]
    public void EncodeText_RejectsOversizedUtf8Value()
    {
        var characterCount = Base64Codec.MaxBinaryBytes / 3 + 1;
        Assert.Throws<InvalidDataException>(() => Base64Codec.EncodeText(new string('€', characterCount)));
    }

    /// <summary>Checks that files with zero bytes and invalid UTF-8 retain their exact binary content.</summary>
    [Fact]
    public async Task FileConversion_PreservesBytesAndReplacesExistingOutput()
    {
        var directory = Directory.CreateTempSubdirectory("BriareusBase64-");
        try
        {
            byte[] source = [0x00, 0xFF, 0xEF, 0xBB, 0xBF, 0x0D, 0x0A, 0x80];
            var original = Path.Combine(directory.FullName, "Original.bin");
            var encoded = Path.Combine(directory.FullName, "Encoded.b64");
            var restored = Path.Combine(directory.FullName, "Restored.bin");
            await File.WriteAllBytesAsync(original, source);
            await File.WriteAllBytesAsync(restored, [0x7F]);

            var base64 = Base64Codec.EncodeBytes(await Base64Codec.ReadFileAsync(original));
            await Base64Codec.SaveTextAsync(encoded, base64);
            Assert.Equal(Encoding.ASCII.GetBytes(base64), await File.ReadAllBytesAsync(encoded));

            var restoredBytes = Base64Codec.DecodeBytes(await File.ReadAllTextAsync(encoded));
            await Base64Codec.SaveBytesAsync(restored, restoredBytes);

            Assert.Equal(source, await File.ReadAllBytesAsync(restored));
            Assert.DoesNotContain(directory.EnumerateFiles(), file => file.Extension == ".tmp");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Checks that oversized files are rejected before their bytes are loaded.</summary>
    [Fact]
    public async Task ReadFile_RejectsOversizedInput()
    {
        var directory = Directory.CreateTempSubdirectory("BriareusBase64-");
        try
        {
            var path = Path.Combine(directory.FullName, "Large.bin");
            using (var file = File.Create(path))
            {
                file.SetLength(Base64Codec.MaxBinaryBytes + 1L);
            }

            await Assert.ThrowsAsync<InvalidDataException>(() => Base64Codec.ReadFileAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Checks that a failed write keeps an existing destination and removes its temporary file.</summary>
    [Fact]
    public async Task SaveText_WhenEncodingFails_KeepsThePreviousFile()
    {
        var directory = Directory.CreateTempSubdirectory("BriareusBase64-");
        try
        {
            var path = Path.Combine(directory.FullName, "Output.txt");
            await File.WriteAllTextAsync(path, "Previous content");

            await Assert.ThrowsAsync<EncoderFallbackException>(() => Base64Codec.SaveTextAsync(path, "\uD800"));

            Assert.Equal("Previous content", await File.ReadAllTextAsync(path));
            Assert.Single(directory.EnumerateFiles());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
