using System.IO;
using System.Text;

namespace Briareus.Tools.YamlEditor;

/// <summary>Reads and safely replaces bounded UTF-8 YAML files.</summary>
internal static class YamlEditorFiles
{
    private const int MaximumFileBytes = YamlValidator.MaximumSourceLength * 3 + 3;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    /// <summary>Reads exact source text and keeps track of a UTF-8 byte-order mark.</summary>
    internal static async Task<YamlEditorFileContent> ReadAsync(string path)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (!input.CanSeek)
        {
            throw new InvalidDataException("Choose a regular YAML file.");
        }

        var length = input.Length;
        if (length > MaximumFileBytes)
        {
            throw CreateLengthError();
        }

        var bytes = new byte[(int)length + 1];
        var bytesRead = await input.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false).ConfigureAwait(false);
        if (bytesRead != length)
        {
            throw new IOException("The file changed while being read. Open it again to load the latest version.");
        }

        var sourceBytes = bytes.AsSpan(0, bytesRead);
        var hasUtf8Bom = sourceBytes.StartsWith(Utf8WithBom.Preamble);
        try
        {
            var text = Utf8.GetString(hasUtf8Bom ? sourceBytes[Utf8WithBom.Preamble.Length..] : sourceBytes);
            EnsureSupportedLength(text);
            return new YamlEditorFileContent(text, hasUtf8Bom);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("The file must contain valid UTF-8 text.", exception);
        }
    }

    /// <summary>Writes complete UTF-8 text before replacing the selected destination.</summary>
    internal static async Task WriteAsync(string path, string text, bool hasUtf8Bom)
    {
        EnsureSupportedLength(text);
        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination) ?? throw new IOException("Choose a folder for the YAML file.");
        var temporary = Path.Combine(directory, $".briareus-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             bufferSize: 4096, FileOptions.Asynchronous))
            {
                created = true;
                await using var writer = new StreamWriter(output, hasUtf8Bom ? Utf8WithBom : Utf8, leaveOpen: true);
                await writer.WriteAsync(text).ConfigureAwait(false);
            }

            File.Move(temporary, destination, overwrite: true);
            created = false;
        }
        catch (EncoderFallbackException exception)
        {
            throw new InvalidDataException("The source contains an invalid Unicode character and could not be saved as UTF-8.",
                exception);
        }
        finally
        {
            if (created)
            {
                RemoveTemporaryFile(temporary);
            }
        }
    }

    /// <summary>Checks the file text against the same length accepted by validation.</summary>
    private static void EnsureSupportedLength(string text)
    {
        if (text.Length > YamlValidator.MaximumSourceLength)
        {
            throw CreateLengthError();
        }
    }

    /// <summary>Creates an error describing the supported YAML size.</summary>
    private static InvalidDataException CreateLengthError() =>
        new($"YAML files are limited to {YamlValidator.MaximumSourceLength:N0} characters.");

    /// <summary>Removes an incomplete write without replacing an earlier file error.</summary>
    private static void RemoveTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preserve the original failure even if the temporary file cannot be deleted.
        }
    }
}

/// <summary>Represents the YAML source and its original UTF-8 byte-order mark choice.</summary>
/// <param name="Text">Exact decoded source including the original line endings.</param>
/// <param name="HasUtf8Bom">Whether a UTF-8 byte-order mark was present in the source file.</param>
internal sealed record YamlEditorFileContent(string Text, bool HasUtf8Bom);
