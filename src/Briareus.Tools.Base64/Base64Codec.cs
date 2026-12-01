using System.IO;
using System.Text;

namespace Briareus.Tools.Base64;

/// <summary>Converts bounded Base64 values and reads or saves their exact bytes on disk.</summary>
internal static class Base64Codec
{
    /// <summary>Gets the maximum size of a file or decoded value, in bytes.</summary>
    internal const int MaxBinaryBytes = 16 * 1024 * 1024;

    /// <summary>Gets the maximum length of pasted Base64, including whitespace.</summary>
    internal const int MaxBase64Characters = 24 * 1024 * 1024;

    private const string BinaryLimitMessage = "The input exceeds 16 MiB. Choose a smaller file or a shorter value.";
    private const string InvalidBase64Message = "Enter standard Base64 with the required = padding.";
    private const int FileBufferSize = 64 * 1024;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Encodes text as UTF-8 without adding a byte order mark.</summary>
    internal static string EncodeText(string input)
    {
        try
        {
            if (input.Length > MaxBinaryBytes || Utf8.GetByteCount(input) > MaxBinaryBytes)
            {
                throw new InvalidDataException(BinaryLimitMessage);
            }

            return EncodeBytes(Utf8.GetBytes(input));
        }
        catch (EncoderFallbackException exception)
        {
            throw new FormatException("The text contains invalid Unicode. Remove the invalid character and try again.", exception);
        }
    }

    /// <summary>Encodes bytes as standard Base64 with padding and without line wrapping.</summary>
    internal static string EncodeBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxBinaryBytes)
        {
            throw new InvalidDataException(BinaryLimitMessage);
        }

        return Convert.ToBase64String(bytes);
    }

    /// <summary>Decodes Base64 as UTF-8 and rejects invalid UTF-8 bytes.</summary>
    internal static string DecodeText(string base64)
    {
        var bytes = DecodeBytes(base64);
        try
        {
            return Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new FormatException("The Base64 is valid, but the decoded bytes are not UTF-8 text. If they contain an image, use Base64 to image.", exception);
        }
    }

    /// <summary>Decodes a standard Base64 string with optional spaces, tabs, and line breaks.</summary>
    internal static byte[] DecodeBytes(string base64)
    {
        if (base64.Length > MaxBase64Characters)
        {
            throw new InvalidDataException($"Paste a shorter Base64 value. The limit is {MaxBase64Characters:N0} characters, including whitespace.");
        }

        var decodedLength = GetDecodedLength(base64);
        if (decodedLength > MaxBinaryBytes)
        {
            throw new InvalidDataException(BinaryLimitMessage);
        }

        if (decodedLength == 0)
        {
            return [];
        }

        var bytes = new byte[decodedLength];
        if (!Convert.TryFromBase64String(base64, bytes, out var written) || written != decodedLength)
        {
            throw new FormatException(InvalidBase64Message);
        }

        return bytes;
    }

    /// <summary>Reads a file without text conversion, rejecting size changes and files over the input limit.</summary>
    internal static async Task<byte[]> ReadFileAsync(string path)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            FileBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (!input.CanSeek)
        {
            throw new InvalidDataException("Select a regular file to convert.");
        }

        var length = input.Length;
        if (length > MaxBinaryBytes)
        {
            throw new InvalidDataException(BinaryLimitMessage);
        }

        var bytes = new byte[(int)length];
        var read = await input.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false).ConfigureAwait(false);
        if (read != bytes.Length || await input.ReadAsync(new byte[1].AsMemory()).ConfigureAwait(false) != 0)
        {
            throw new IOException("The file changed while it was being read. Close any program writing to it and try again.");
        }

        return bytes;
    }

    /// <summary>Saves text as UTF-8 without a byte order mark.</summary>
    internal static Task SaveTextAsync(string path, string text) => SaveAsync(path, async stream =>
    {
        await using var writer = new StreamWriter(stream, Utf8, leaveOpen: true);
        await writer.WriteAsync(text).ConfigureAwait(false);
    });

    /// <summary>Saves the supplied bytes without re-encoding or changing them.</summary>
    internal static Task SaveBytesAsync(string path, byte[] bytes) =>
        SaveAsync(path, stream => stream.WriteAsync(bytes.AsMemory()).AsTask());

    /// <summary>Calculates the buffer size before decoding and validates the complete group length.</summary>
    private static int GetDecodedLength(ReadOnlySpan<char> base64)
    {
        var characterCount = 0;
        var last = '\0';
        var previous = '\0';
        foreach (var character in base64)
        {
            if (character is ' ' or '\t' or '\r' or '\n')
            {
                continue;
            }

            characterCount++;
            previous = last;
            last = character;
        }

        if (characterCount % 4 != 0)
        {
            throw new FormatException(InvalidBase64Message);
        }

        var padding = last == '=' ? previous == '=' ? 2 : 1 : 0;
        return characterCount / 4 * 3 - padding;
    }

    /// <summary>Writes a sibling temporary file before replacing the destination.</summary>
    private static async Task SaveAsync(string path, Func<FileStream, Task> writeAsync)
    {
        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination) ?? throw new IOException("Choose a folder for the output file.");
        var temporaryPath = Path.Combine(directory, $".briareus-{Guid.NewGuid():N}.tmp");
        var temporaryFileCreated = false;
        try
        {
            await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             FileBufferSize, FileOptions.Asynchronous))
            {
                temporaryFileCreated = true;
                await writeAsync(output).ConfigureAwait(false);
            }

            File.Move(temporaryPath, destination, overwrite: true);
            temporaryFileCreated = false;
        }
        finally
        {
            if (temporaryFileCreated)
            {
                TryRemoveTemporaryFile(temporaryPath);
            }
        }
    }

    /// <summary>Removes an incomplete write without replacing the primary save error.</summary>
    private static void TryRemoveTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A failed cleanup must not obscure the original save error.
        }
    }
}
