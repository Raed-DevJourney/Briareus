using System.Text;

namespace Briareus.JsonSchema.Core;

/// <summary>Reads and reformats the source tokens of an already validated JSON document.</summary>
internal static class JsonEditorText
{
    private const int IndentWidth = 2;

    /// <summary>Rewrites whitespace and retains the exact spelling of each token.</summary>
    internal static string? Format(string text)
    {
        var lineBreak = GetLineBreak(text);
        var result = new StringBuilder(text.Length);
        var depth = 0;
        var previous = '\0';

        for (var start = SkipWhitespace(text, 0); start < text.Length;)
        {
            var token = text[start];
            var end = FindTokenEnd(text, start);
            var closesContainer = token is '}' or ']';
            var startsLine = closesContainer ? previous is not ('{' or '[') : previous is '{' or '[' or ',';
            depth -= closesContainer ? 1 : 0;

            var spacing = startsLine ? lineBreak.Length + depth * IndentWidth : previous == ':' ? 1 : 0;
            if (result.Length + spacing + end - start > JsonEditorOperations.MaximumDocumentLength)
            {
                return null;
            }

            if (startsLine)
            {
                result.Append(lineBreak).Append(' ', depth * IndentWidth);
            }
            else if (spacing == 1)
            {
                result.Append(' ');
            }

            result.Append(text.AsSpan(start, end - start));
            depth += token is '{' or '[' ? 1 : 0;
            previous = token;
            start = SkipWhitespace(text, end);
        }

        return result.ToString();
    }

    /// <summary>Skips whitespace allowed by the JSON grammar.</summary>
    internal static int SkipWhitespace(ReadOnlySpan<char> text, int offset)
    {
        while (offset < text.Length && IsWhitespace(text[offset]))
        {
            offset++;
        }

        return offset;
    }

    /// <summary>Finds a raw UTF-16 code unit that has no matching surrogate.</summary>
    internal static int? FindUnpairedSurrogate(ReadOnlySpan<char> text)
    {
        for (var offset = 0; offset < text.Length; offset++)
        {
            if (!char.IsSurrogate(text[offset]))
            {
                continue;
            }

            if (offset + 1 == text.Length || !char.IsSurrogatePair(text[offset], text[offset + 1]))
            {
                return offset;
            }

            offset++;
        }

        return null;
    }

    /// <summary>Finds the end of a string, structural character, number, or literal.</summary>
    internal static int FindTokenEnd(ReadOnlySpan<char> text, int start)
    {
        if (start == text.Length)
        {
            return start;
        }

        if (text[start] == '"')
        {
            return FindQuotedTokenEnd(text, start + 1);
        }

        var end = start + 1;
        if (!IsStructural(text[start]))
        {
            while (end < text.Length && !IsWhitespace(text[end]) && !IsStructural(text[end]))
            {
                end++;
            }
        }

        return end;
    }

    /// <summary>Scans a validated string until its unescaped closing quote.</summary>
    private static int FindQuotedTokenEnd(ReadOnlySpan<char> text, int offset)
    {
        while (offset < text.Length)
        {
            var current = text[offset++];
            if (current == '"')
            {
                return offset;
            }

            if (current == '\\' && offset < text.Length)
            {
                offset++;
            }
        }

        return text.Length;
    }

    /// <summary>Uses the first document line break convention or the platform convention for one-line input.</summary>
    private static string GetLineBreak(ReadOnlySpan<char> text)
    {
        var index = text.IndexOfAny('\r', '\n');
        return index switch
        {
            < 0 => Environment.NewLine,
            _ when text[index] == '\n' => "\n",
            _ when index + 1 < text.Length && text[index + 1] == '\n' => "\r\n",
            _ => "\r"
        };
    }

    /// <summary>Recognizes insignificant JSON whitespace.</summary>
    private static bool IsWhitespace(char value) => value is ' ' or '\t' or '\r' or '\n';

    /// <summary>Recognizes the punctuation separating JSON tokens.</summary>
    private static bool IsStructural(char value) => value is '{' or '}' or '[' or ']' or ':' or ',';
}
