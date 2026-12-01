using System.IO;
using System.Text;

namespace Briareus.Tools.JsonSchema;

/// <summary>Reads bounded source files and atomically writes UTF-8 exports.</summary>
internal static class ToolFiles
{
    private const int MaxFileBytes = 4 * 1024 * 1024;
    internal const int MaxSourceCharacters = 4 * 1024 * 1024;
    internal const int MaxSourceFiles = 64;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Reads text from a file of up to 4 MiB, recognizing Unicode byte order marks.</summary>
    public static async Task<string> ReadTextAsync(string path)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, FileOptions.Asynchronous);
        if (stream.Length > MaxFileBytes)
        {
            throw new IOException($"'{Path.GetFileName(path)}' exceeds the 4 MiB file limit.");
        }

        using var reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync();
    }

    /// <summary>Combines previously selected C# files with newly selected sources.</summary>
    public static async Task<Dictionary<string, string>> ReadSourcesAsync(
        IEnumerable<string> paths,
        IReadOnlyDictionary<string, string> loadedSources)
    {
        var newPaths = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var sources = new Dictionary<string, string>(loadedSources, StringComparer.OrdinalIgnoreCase);
        if (sources.Count + newPaths.Count(path => !sources.ContainsKey(path)) > MaxSourceFiles)
        {
            throw new IOException($"Select at most {MaxSourceFiles} C# files for one model.");
        }

        var totalCharacters = sources.Values.Sum(source => source.Length);
        foreach (var path in newPaths)
        {
            var source = await ReadTextAsync(path);
            var previousLength = sources.TryGetValue(path, out var previous) ? previous.Length : 0;
            totalCharacters += source.Length - previousLength;
            if (totalCharacters > MaxSourceCharacters)
            {
                throw new IOException("The selected C# source files exceed the combined four million character limit.");
            }

            sources[path] = source;
        }

        return sources;
    }

    /// <summary>Writes and closes a sibling temporary file before replacing or creating the destination.</summary>
    public static async Task SaveTextAsync(string path, string content)
    {
        var directory = Path.GetDirectoryName(path) ?? throw new IOException("The export path has no directory.");
        var temporaryPath = Path.Combine(directory, Path.GetRandomFileName());
        var temporaryFileCreated = false;
        try
        {
            await using (var stream = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 4096, FileOptions.Asynchronous))
            {
                temporaryFileCreated = true;
                await using var writer = new StreamWriter(stream, Utf8, leaveOpen: true);
                await writer.WriteAsync(content);
            }

            if (File.Exists(path))
            {
                File.Replace(temporaryPath, path, destinationBackupFileName: null);
            }
            else
            {
                File.Move(temporaryPath, path);
            }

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

    /// <summary>Removes a temporary file when possible without replacing the primary I/O error.</summary>
    private static void TryRemoveTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
