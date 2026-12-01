using System.IO;
using System.Text;

namespace Briareus.Tools.Markdown;

/// <summary>Reads and safely replaces local UTF-8 Markdown documents.</summary>
internal static class MarkdownFiles
{
    /// <summary>Gets the maximum document size in UTF-16 code units supported by the workspace.</summary>
    internal const int MaximumCharacters = 2_000_000;

    private const int Utf8BomLength = 3;
    private const int MaximumFileBytes = MaximumCharacters * 3 + Utf8BomLength;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    /// <summary>Opens a bounded UTF-8 document without normalizing its line endings.</summary>
    internal static async Task<MarkdownFileContent> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (input.Length > MaximumFileBytes)
        {
            throw new InvalidDataException("The Markdown document exceeds the two-million-character limit.");
        }

        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, cancellationToken);
        var hasUtf8Bom = bytes.AsSpan().StartsWith(Utf8WithBom.Preamble);
        var text = Utf8.GetString(bytes.AsSpan(hasUtf8Bom ? Utf8BomLength : 0));
        EnsureSupportedLength(text);
        return new MarkdownFileContent(text, hasUtf8Bom);
    }

    /// <summary>Writes the requested UTF-8 content and replaces the destination only after the write succeeds.</summary>
    internal static async Task WriteAsync(string path, string text, bool hasUtf8Bom,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureSupportedLength(text);

        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination)
            ?? throw new IOException("Choose a folder for the Markdown document.");
        var temporaryPath = Path.Combine(directory, $".briareus-{Guid.NewGuid():N}.tmp");
        var createdTemporaryFile = false;
        try
        {
            await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             bufferSize: 4096, FileOptions.Asynchronous))
            {
                createdTemporaryFile = true;
                await using var writer = new StreamWriter(output, hasUtf8Bom ? Utf8WithBom : Utf8);
                await writer.WriteAsync(text.AsMemory(), cancellationToken);
                await writer.FlushAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destination, overwrite: true);
        }
        finally
        {
            if (createdTemporaryFile)
            {
                TryRemoveTemporaryFile(temporaryPath);
            }
        }
    }

    /// <summary>Rejects documents larger than the editor can display.</summary>
    private static void EnsureSupportedLength(string text)
    {
        if (text.Length > MaximumCharacters)
        {
            throw new InvalidDataException("The Markdown document exceeds the two-million-character limit.");
        }
    }

    /// <summary>Removes an incomplete temporary write while preserving the primary operation result.</summary>
    private static void TryRemoveTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A failed cleanup must not obscure an earlier save error.
        }
    }
}

/// <summary>Holds the original decoded text and its UTF-8 byte order mark choice.</summary>
/// <param name="Text">Exact Markdown text before the editor changes it.</param>
/// <param name="HasUtf8Bom">Whether the file started with a UTF-8 byte order mark.</param>
internal sealed record MarkdownFileContent(string Text, bool HasUtf8Bom);
