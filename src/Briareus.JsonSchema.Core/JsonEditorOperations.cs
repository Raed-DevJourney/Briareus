using System.Text.Json;

namespace Briareus.JsonSchema.Core;

/// <summary>Validates and formats JSON documents for interactive editing.</summary>
public static class JsonEditorOperations
{
    /// <summary>Gets the maximum number of UTF-16 code units in an editor document.</summary>
    public const int MaximumDocumentLength = 4 * 1024 * 1024;

    /// <summary>Analyzes source text and produces a whitespace-only format and an inferred schema.</summary>
    /// <param name="text">The text entered in the editor.</param>
    /// <returns>The first problem, the successful outputs, or an empty result for blank input.</returns>
    public static JsonEditorAnalysis Analyze(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length > MaximumDocumentLength)
        {
            var diagnostic = JsonEditorLocations.At(text, MaximumDocumentLength,
                $"JSON documents are limited to {MaximumDocumentLength:N0} characters.");
            return new JsonEditorAnalysis(null, null, diagnostic);
        }

        if (JsonEditorText.SkipWhitespace(text, 0) == text.Length)
        {
            return new JsonEditorAnalysis(null, null, null);
        }

        try
        {
            using var document = JsonSchemaOperations.Parse(text);
            var schema = JsonSchemaOperations.Infer(document.RootElement);
            return new JsonEditorAnalysis(JsonEditorText.Format(text), schema, null);
        }
        catch (JsonException error)
        {
            var diagnostic = error.LineNumber is null ? JsonEditorLocations.FindPropertyError(text, error.Message) : null;
            return new JsonEditorAnalysis(null, null, diagnostic ?? JsonEditorLocations.FromJsonException(text, error));
        }
        catch (ArgumentException) when (JsonEditorText.FindUnpairedSurrogate(text) is int offset)
        {
            var diagnostic = JsonEditorLocations.At(text, offset, "Remove or replace the invalid Unicode character.");
            return new JsonEditorAnalysis(null, null, diagnostic);
        }
        catch (InvalidOperationException) when (JsonEditorLocations.FindPropertyError(text) is { } diagnostic)
        {
            return new JsonEditorAnalysis(null, null, diagnostic);
        }
    }

    /// <summary>Maps a source caret or selection boundary through a whitespace-only format.</summary>
    /// <param name="original">The source text used to produce <paramref name="formatted"/>.</param>
    /// <param name="formatted">The formatted text with the same JSON tokens.</param>
    /// <param name="offset">The UTF-16 offset in the source text.</param>
    /// <returns>The corresponding UTF-16 offset in the formatted text.</returns>
    public static int MapOffset(string original, string formatted, int offset)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(formatted);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, original.Length);

        if (offset == original.Length || original == formatted)
        {
            return offset == original.Length ? formatted.Length : offset;
        }

        var originalEnd = 0;
        var formattedEnd = 0;
        while (originalEnd < original.Length && formattedEnd < formatted.Length)
        {
            var originalStart = JsonEditorText.SkipWhitespace(original, originalEnd);
            var formattedStart = JsonEditorText.SkipWhitespace(formatted, formattedEnd);
            if (offset == originalStart)
            {
                return formattedStart;
            }

            if (offset < originalStart)
            {
                var intraWhitespace = offset - originalEnd;
                return Math.Min(formattedEnd + intraWhitespace, formattedStart);
            }

            originalEnd = JsonEditorText.FindTokenEnd(original, originalStart);
            formattedEnd = JsonEditorText.FindTokenEnd(formatted, formattedStart);
            if (offset < originalEnd)
            {
                return Math.Min(formattedStart + offset - originalStart, formattedEnd);
            }
        }

        return formatted.Length;
    }
}
