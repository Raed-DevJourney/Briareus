using System.IO;
using System.Text;
using Briareus.Tools.Markdown;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies the Markdown plugin's local UTF-8 file handling and replacement behavior.</summary>
public sealed class MarkdownFilesTests
{
    /// <summary>Checks that input line endings, Unicode, and the UTF-8 BOM survive opening and saving.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenAndSave_PreserveExactUtf8(bool withBom)
    {
        var directory = Directory.CreateTempSubdirectory("BriareusMarkdown-");
        try
        {
            const string source = "# Café ☕\r\n\r\nA line with trailing spaces.  \r\n";
            var original = Path.Combine(directory.FullName, "Original.md");
            var saved = Path.Combine(directory.FullName, "Saved.markdown");
            await File.WriteAllTextAsync(original, source, new UTF8Encoding(withBom));

            var document = await MarkdownFiles.ReadAsync(original, CancellationToken.None);
            Assert.Equal(source, document.Text);
            Assert.Equal(withBom, document.HasUtf8Bom);
            await MarkdownFiles.WriteAsync(saved, document.Text, document.HasUtf8Bom, CancellationToken.None);

            Assert.Equal(await File.ReadAllBytesAsync(original), await File.ReadAllBytesAsync(saved));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Checks that unsuccessful saves leave the previous file available to reopen.</summary>
    [Fact]
    public async Task FailedOrCancelledSave_LeavesExistingDocumentIntact()
    {
        var directory = Directory.CreateTempSubdirectory("BriareusMarkdown-");
        try
        {
            const string original = "# Previous version";
            var file = Path.Combine(directory.FullName, "Notes.md");
            await File.WriteAllTextAsync(file, original);
            await Assert.ThrowsAsync<InvalidDataException>(() => MarkdownFiles.WriteAsync(file,
                new string('x', MarkdownFiles.MaximumCharacters + 1), false, CancellationToken.None));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MarkdownFiles.WriteAsync(file,
                "Unsaved edits", false, new CancellationToken(canceled: true)));

            Assert.Equal(original, await File.ReadAllTextAsync(file));
            Assert.Single(directory.EnumerateFiles());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Checks that invalid UTF-8 and overlong decoded text are rejected before editing.</summary>
    [Fact]
    public async Task Open_RejectsInvalidUtf8AndOverlongText()
    {
        var directory = Directory.CreateTempSubdirectory("BriareusMarkdown-");
        try
        {
            var file = Path.Combine(directory.FullName, "Notes.md");
            await File.WriteAllBytesAsync(file, [0xc3, 0x28]);
            await Assert.ThrowsAsync<DecoderFallbackException>(() => MarkdownFiles.ReadAsync(file, CancellationToken.None));

            await File.WriteAllTextAsync(file, new string('x', MarkdownFiles.MaximumCharacters + 1));
            await Assert.ThrowsAsync<InvalidDataException>(() => MarkdownFiles.ReadAsync(file, CancellationToken.None));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
