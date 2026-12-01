using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Indentation;

namespace Briareus.Tools.JsonSchema;

/// <summary>Keeps Enter aligned with surrounding JSON objects and arrays.</summary>
internal sealed class JsonIndentationStrategy : DefaultIndentationStrategy
{
    /// <summary>The number of spaces in one indentation level.</summary>
    internal const int Width = 2;

    /// <inheritdoc />
    public override void IndentLine(TextDocument document, DocumentLine line)
    {
        if (line.PreviousLine is not { } previousLine)
        {
            return;
        }

        var previousIndent = document.GetText(TextUtilities.GetWhitespaceAfter(document, previousLine.Offset));
        var currentIndent = TextUtilities.GetWhitespaceAfter(document, line.Offset);
        var beforeBreak = document.GetText(previousLine).AsSpan().TrimEnd();
        var afterBreak = document.GetText(line).AsSpan().TrimStart();
        var opensContainer = EndsWithOpeningDelimiter(beforeBreak);
        var closesContainer = afterBreak is ['}' or ']', ..];
        var indentation = (opensContainer, closesContainer) switch
        {
            (true, false) => previousIndent + new string(' ', Width),
            (false, true) when previousIndent.EndsWith('\t') => previousIndent[..^1],
            (false, true) => previousIndent[..Math.Max(0, previousIndent.Length - Width)],
            _ => previousIndent
        };

        var replaceWidth = Math.Min(currentIndent.Length, line.Length);
        document.Replace(line.Offset, replaceWidth, indentation, OffsetChangeMappingType.RemoveAndInsert);
    }

    /// <summary>Recognizes a trailing opening bracket when it is outside a JSON string.</summary>
    private static bool EndsWithOpeningDelimiter(ReadOnlySpan<char> line)
    {
        if (line is not [.., '{' or '['])
        {
            return false;
        }

        var inString = false;
        for (var index = 0; index < line.Length; index++)
        {
            if (inString && line[index] == '\\')
            {
                index++;
            }
            else if (line[index] == '"')
            {
                inString = !inString;
            }
        }

        return !inString;
    }
}
