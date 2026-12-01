using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Briareus.JsonSchema.Core;

/// <summary>Adapts JSON parser byte coordinates to editor source positions.</summary>
internal static class JsonEditorLocations
{
    /// <summary>Creates a UTF-16 diagnostic from a System.Text.Json error.</summary>
    internal static JsonEditorDiagnostic FromJsonException(string text, JsonException error)
    {
        const string suffix = "LineNumber:";
        var suffixStart = error.Message.LastIndexOf(suffix, StringComparison.Ordinal);
        var message = suffixStart > 0 ? error.Message[..suffixStart].TrimEnd(' ', '|') : error.Message;
        var offset = FindUtf16Offset(text, error.LineNumber ?? 0, error.BytePositionInLine ?? 0);
        return At(text, offset, message);
    }

    /// <summary>Locates an error in the original document, including LF, CRLF, and lone CR lines.</summary>
    internal static JsonEditorDiagnostic At(string text, int offset, string message, int? markLength = null)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        var line = 1;
        var start = 0;

        for (var index = 0; index < offset; index++)
        {
            if (text[index] == '\n' || text[index] == '\r' && (index + 1 == text.Length || text[index + 1] != '\n'))
            {
                line++;
                start = index + 1;
            }
        }

        var length = markLength ?? (offset == text.Length ? 0 : 1);
        if (markLength is null && offset + 1 < text.Length && char.IsSurrogatePair(text, offset))
        {
            length = 2;
        }

        return new JsonEditorDiagnostic(message, line, offset - start + 1, offset, length);
    }

    /// <summary>Locates a malformed name or a duplicate key when the document parser omitted its position.</summary>
    internal static JsonEditorDiagnostic? FindPropertyError(string text, string? duplicateMessage = null)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = JsonSchemaOperations.MaximumDepth });
        var scopes = new Stack<HashSet<string>>();

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    scopes.Push(new HashSet<string>(StringComparer.Ordinal));
                    break;
                case JsonTokenType.EndObject:
                    scopes.Pop();
                    break;
                case JsonTokenType.PropertyName:
                    string name;
                    try
                    {
                        name = reader.GetString()!;
                    }
                    catch (InvalidOperationException)
                    {
                        return AtProperty(text, bytes, ref reader, "This property name contains an invalid Unicode escape.");
                    }

                    if (!scopes.Peek().Add(name))
                    {
                        return AtProperty(text, bytes, ref reader, duplicateMessage ?? "This property already exists in the object.");
                    }

                    break;
            }
        }

        return null;
    }

    /// <summary>Marks the quoted spelling of a property name in the input.</summary>
    private static JsonEditorDiagnostic AtProperty(string text, byte[] bytes, ref Utf8JsonReader reader, string message)
    {
        var offset = Encoding.UTF8.GetCharCount(bytes.AsSpan(0, (int)reader.TokenStartIndex));
        var length = Encoding.UTF8.GetCharCount(reader.ValueSpan) + 2;
        return At(text, offset, message, length);
    }

    /// <summary>Finds an absolute UTF-16 position from a zero-based parser line and byte column.</summary>
    private static int FindUtf16Offset(ReadOnlySpan<char> text, long line, long byteColumn)
    {
        var offset = 0;
        for (long current = 0; current < line && offset < text.Length; current++)
        {
            var lineFeed = text[offset..].IndexOf('\n');
            offset = lineFeed < 0 ? text.Length : offset + lineFeed + 1;
        }

        while (offset < text.Length && byteColumn > 0)
        {
            var decoded = Rune.DecodeFromUtf16(text[offset..], out var rune, out var charLength);
            if (decoded != OperationStatus.Done || byteColumn < rune.Utf8SequenceLength)
            {
                break;
            }

            byteColumn -= rune.Utf8SequenceLength;
            offset += charLength;
        }

        return offset;
    }
}
