using System.IO;
using System.Text;

namespace Briareus.PluginHost;

/// <summary>Reads the optional usage guide that a tool package ships beside its manifest.</summary>
/// <remarks>
/// The guide is Markdown text that the host displays in its help window. It is data, not code, so a package
/// can explain itself without the host knowing anything about the tool.
/// </remarks>
internal static class ToolGuide
{
    /// <summary>The file name of a package's guide.</summary>
    internal const string FileName = "help.md";

    private const int MaximumBytes = 512 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Reads the guide in a package directory.</summary>
    /// <param name="directory">The package directory that holds the manifest.</param>
    /// <returns>The guide's Markdown, or null when the package has no guide.</returns>
    /// <exception cref="InvalidDataException">The guide is too large, is not UTF-8 text, or is a linked file.</exception>
    internal static string? Read(string directory)
    {
        var path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
        {
            return null;
        }

        PackagePaths.CheckFile(directory, path);
        var bytes = ReadBounded(path);

        try
        {
            return StrictUtf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException($"The tool's {FileName} must be UTF-8 text.");
        }
    }

    /// <summary>Reads the file without trusting its reported length to stay within the limit.</summary>
    private static byte[] ReadBounded(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaximumBytes)
        {
            throw new InvalidDataException($"The tool's {FileName} exceeds the 512 KB limit.");
        }

        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
