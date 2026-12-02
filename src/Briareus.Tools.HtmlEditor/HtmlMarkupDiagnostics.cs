using AngleSharp.Html.Dom.Events;
using AngleSharp.Html.Parser;

namespace Briareus.Tools.HtmlEditor;

/// <summary>Reports HTML5 parser errors against the source text in the editor.</summary>
internal static class HtmlMarkupDiagnostics
{
    private const int MaxDiagnostics = 100;

    /// <summary>Checks a whole HTML document or an HTML fragment and returns one-based error locations.</summary>
    internal static IReadOnlyList<HtmlDiagnostic> Analyze(string html)
    {
        if (html.Length > HtmlEditorDocument.MaxSourceCharacters)
        {
            return [new HtmlDiagnostic(HtmlSourceKind.Html, 1, 1, 1,
                $"HTML is limited to {HtmlEditorDocument.MaxSourceCharacters:N0} characters.")];
        }

        var diagnostics = new List<HtmlDiagnostic>();
        List<int>? lineStarts = null;
        var parser = new HtmlParser(new HtmlParserOptions { IsEmbedded = true, IsScripting = false });
        parser.Error += (_, args) =>
        {
            if (args is HtmlErrorEvent error && diagnostics.Count < MaxDiagnostics)
            {
                var offset = Math.Clamp(error.Position.Index, 0, html.Length);
                lineStarts ??= GetLineStarts(html);
                var line = lineStarts.BinarySearch(offset);
                if (line < 0)
                {
                    line = ~line - 1;
                }

                diagnostics.Add(new HtmlDiagnostic(HtmlSourceKind.Html, line + 1, offset - lineStarts[line] + 1,
                    GetHighlightLength(html, offset), GetMessage(error)));
            }
        };

        if (GetFragmentContext(html) is { } context)
        {
            using var document = new HtmlParser().ParseDocument("");
            parser.ParseFragment(html, document.CreateElement(context));
        }
        else
        {
            using var document = parser.ParseDocument(html);
        }

        return diagnostics;
    }

    /// <summary>Records source line offsets for coordinates beyond the parser's 16-bit line and column fields.</summary>
    private static List<int> GetLineStarts(string html)
    {
        var starts = new List<int> { 0 };
        for (var index = 0; index < html.Length; index++)
        {
            if (html[index] is not ('\r' or '\n'))
            {
                continue;
            }

            if (html[index] == '\r' && index + 1 < html.Length && html[index + 1] == '\n')
            {
                index++;
            }

            starts.Add(index + 1);
        }

        return starts;
    }

    /// <summary>Finds an appropriate parser context for snippets that require a table parent.</summary>
    private static string? GetFragmentContext(string html)
    {
        var input = html.AsSpan().TrimStart();
        while (input.StartsWith("<!--", StringComparison.Ordinal))
        {
            var end = input.IndexOf("-->", StringComparison.Ordinal);
            if (end < 0)
            {
                return null;
            }

            input = input[(end + 3)..].TrimStart();
        }

        if (input.Length < 2 || input[0] != '<' || !char.IsAsciiLetter(input[1]))
        {
            return null;
        }

        var tag = input[1..];
        var delimiter = tag.IndexOfAny(" \t\r\n\f/>");
        if (delimiter >= 0)
        {
            tag = tag[..delimiter];
        }

        if (tag.Length > "colgroup".Length)
        {
            return null;
        }

        return tag.ToString().ToLowerInvariant() switch
        {
            "caption" or "colgroup" or "thead" or "tbody" or "tfoot" => "table",
            "col" => "colgroup",
            "tr" => "tbody",
            "td" or "th" => "tr",
            _ => null
        };
    }

    /// <summary>Marks the tag name when the parser reports an error at the start of a tag.</summary>
    private static int GetHighlightLength(string html, int offset)
    {
        if (offset < 0 || offset >= html.Length || html[offset] != '<')
        {
            return 1;
        }

        var end = offset + 1;
        if (end < html.Length && html[end] == '/')
        {
            end++;
        }

        while (end < html.Length && (char.IsAsciiLetterOrDigit(html[end]) || html[end] is '-' or ':'))
        {
            end++;
        }

        return end - offset;
    }

    /// <summary>Explains common errors in editing terms and preserves detailed parser messages for other cases.</summary>
    private static string GetMessage(HtmlErrorEvent error) => (HtmlParseError)error.Code switch
    {
        HtmlParseError.EOF => "The HTML ended before a tag, attribute, or comment was closed.",
        HtmlParseError.BodyClosedWrong => "An element is missing a required closing tag.",
        HtmlParseError.TagClosingMismatch or HtmlParseError.TagDoesNotMatchCurrentNode =>
            "This closing tag does not match the open element.",
        HtmlParseError.TagCannotBeSelfClosed => "This HTML element needs an explicit closing tag.",
        HtmlParseError.AttributeDuplicateOmitted => "This element has duplicate attributes. Remove the extra attribute.",
        _ => error.Message
    };
}
