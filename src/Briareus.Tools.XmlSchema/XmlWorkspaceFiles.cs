using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Briareus.Tools.XmlSchema;

/// <summary>Reads local XML and atomically publishes XML documents or inferred schema sets.</summary>
internal static partial class XmlWorkspaceFiles
{
    private const int MaximumFileBytes = XmlSchemaOperations.MaximumCharacters * 4 + 4;
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Utf8Bom = new UTF8Encoding(true, true);
    private static readonly Encoding Utf16LittleEndian = new UnicodeEncoding(false, true, true);
    private static readonly Encoding Utf16BigEndian = new UnicodeEncoding(true, true, true);
    private static readonly Encoding Utf32LittleEndian = new UTF32Encoding(false, true, true);
    private static readonly Encoding Utf32BigEndian = new UTF32Encoding(true, true, true);

    /// <summary>Holds the editable text and its detected file encoding.</summary>
    /// <param name="Text">The original decoded text, including its XML declaration and line endings.</param>
    /// <param name="Encoding">The detected encoding, including its byte-order mark preference.</param>
    internal sealed record FileContents(string Text, Encoding Encoding);

    /// <summary>Opens a bounded XML source file even when its markup is incomplete.</summary>
    internal static async Task<FileContents> ReadAsync(string path)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (input.Length > MaximumFileBytes)
        {
            throw new InvalidDataException("The XML file exceeds the two-million-character limit.");
        }

        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes);
        var (encoding, preambleLength) = DetectEncoding(bytes);
        var source = encoding.GetString(bytes.AsSpan(preambleLength));
        EnsureSupportedLength(source);
        return new(source, encoding);
    }

    /// <summary>Writes XML using its declared encoding and replaces the target only after a successful write.</summary>
    internal static async Task WriteAsync(string path, string source, Encoding? originalEncoding = null)
    {
        EnsureSupportedLength(source);
        var declared = ParseDeclaredEncoding(source);
        var encoding = SelectWriteEncoding(declared, originalEncoding);
        var target = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(target) ?? throw new IOException("Choose a folder for the XML file.");
        var staging = Path.Combine(folder, $".briareus-{Guid.NewGuid():N}.tmp");
        var write = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
            FileOptions.Asynchronous);
        try
        {
            await using (write)
            {
                await using var writer = new StreamWriter(write, encoding);
                await writer.WriteAsync(source);
            }

            File.Move(staging, target, overwrite: true);
        }
        finally
        {
            TryDelete(staging, File.Delete);
        }
    }

    /// <summary>Publishes a complete schema set in a new folder with relative imports intact.</summary>
    internal static async Task<string> WriteSchemaSetAsync(string parentPath, IReadOnlyList<XmlSchemaDocument> schemas)
    {
        var folder = Path.GetFullPath(parentPath);
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var staging = Path.Combine(folder, $".briareus-{suffix}.tmp");
        var target = Path.Combine(folder, $"Schema set {suffix}");
        Directory.CreateDirectory(staging);
        var files = new List<string>(schemas.Count);
        try
        {
            foreach (var schema in schemas)
            {
                if (schema.Name.Length == 0 || Path.GetFileName(schema.Name) != schema.Name)
                {
                    throw new InvalidDataException("An inferred schema has an invalid export file name.");
                }

                var path = Path.Combine(staging, schema.Name);
                var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                    FileOptions.Asynchronous);
                files.Add(path);
                await using (output)
                {
                    await using var writer = new StreamWriter(output, Utf8);
                    await writer.WriteAsync(schema.Text);
                }
            }

            Directory.Move(staging, target);
            return target;
        }
        finally
        {
            foreach (var path in files)
            {
                TryDelete(path, File.Delete);
            }

            TryDelete(staging, path => Directory.Delete(path));
        }
    }

    /// <summary>Recognizes Unicode signatures and legacy declarations before decoding the document.</summary>
    private static (Encoding Encoding, int PreambleLength) DetectEncoding(ReadOnlySpan<byte> bytes)
    {
        foreach (var encoding in new[] { Utf32LittleEndian, Utf32BigEndian, Utf8Bom, Utf16LittleEndian, Utf16BigEndian })
        {
            if (bytes.StartsWith(encoding.Preamble))
            {
                return (encoding, encoding.Preamble.Length);
            }
        }

        if (bytes.StartsWith(new byte[] { 0, 0, 0, 60 }))
        {
            return (Utf32BigEndian, 0);
        }

        if (bytes.StartsWith(new byte[] { 60, 0, 0, 0 }))
        {
            return (Utf32LittleEndian, 0);
        }

        if (bytes.StartsWith(new byte[] { 0, 60, 0 }))
        {
            return (Utf16BigEndian, 0);
        }

        if (bytes.StartsWith(new byte[] { 60, 0 }))
        {
            return (Utf16LittleEndian, 0);
        }

        var declarationProbe = Encoding.ASCII.GetString(bytes[..Math.Min(bytes.Length, 4096)]);
        return (ParseDeclaredEncoding(declarationProbe) ?? Utf8, 0);
    }

    /// <summary>Matches the declared encoding in the initial XML declaration.</summary>
    private static Encoding? ParseDeclaredEncoding(string source)
    {
        var declaration = EncodingDeclaration().Match(source);
        if (!declaration.Success)
        {
            return null;
        }

        var name = declaration.Groups["name"].Value;
        try
        {
            return Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(name, EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback) ?? throw new InvalidDataException($"The XML encoding '{name}' is unsupported.");
        }
    }

    /// <summary>Preserves a compatible original encoding and otherwise uses the XML declaration or UTF-8.</summary>
    private static Encoding SelectWriteEncoding(Encoding? declared, Encoding? original)
    {
        if (declared is null)
        {
            // Without an encoding declaration, XML requires UTF-8 or UTF-16 with an identifiable byte order.
            return original is not null && original.CodePage is 1200 or 1201 or 65001 ? original : Utf8;
        }

        if (original?.CodePage == declared.CodePage)
        {
            return original;
        }

        return declared.CodePage == 65001 ? Utf8 : declared;
    }

    /// <summary>Rejects a source longer than can be opened by the tool.</summary>
    private static void EnsureSupportedLength(string source)
    {
        if (source.Length > XmlSchemaOperations.MaximumCharacters)
        {
            throw new InvalidDataException("The XML file exceeds the two-million-character limit.");
        }
    }

    /// <summary>Cleans up a file or empty directory created by the current save operation.</summary>
    private static void TryDelete(string path, Action<string> delete)
    {
        try
        {
            delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The cleanup result must not replace the original save result.
        }
    }

    /// <summary>Recognizes a quoted encoding name inside the initial XML declaration.</summary>
    [GeneratedRegex("""\A<\?xml\s+[^?]{0,4096}?\bencoding\s*=\s*(?<quote>['"])(?<name>[a-zA-Z][a-zA-Z0-9._-]*)\k<quote>""")]
    private static partial Regex EncodingDeclaration();
}
