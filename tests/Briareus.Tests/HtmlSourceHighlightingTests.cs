using Briareus.Tools.HtmlEditor;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using Xunit;

namespace Briareus.Tests;

/// <summary>Checks the editor stylesheet grammar through AvalonEdit's highlighting engine.</summary>
public sealed class HtmlSourceHighlightingTests
{
    /// <summary>Verifies that editable CSS lines, including empty lines and hex colors, can be highlighted.</summary>
    [Fact]
    public void CssHighlighting_ParsesSelectorsHexColorsAndQuotedValues()
    {
        const string stylesheet = """
            /* A stylesheet
               comment */

            @media (max-width: 640px) {
              #banner, .primary {
                color: #aaccff88;
                content: "A \"quoted\" word";
              }
            }
            """;

        var document = new TextDocument(stylesheet);
        using var highlighter = new DocumentHighlighter(document, HtmlSourceEditor.CreateCssHighlighting());
        var sections = Enumerable.Range(1, document.LineCount)
            .SelectMany(line => highlighter.HighlightLine(line).Sections)
            .ToArray();

        Assert.Contains(sections, section =>
            section.Color.Name == "Digits" && document.GetText(section.Offset, section.Length) == "#aaccff88");
        Assert.Contains(sections, section =>
            section.Color.Name == "Tags" && document.GetText(section.Offset, section.Length) == "#banner");
        Assert.Contains(sections, section =>
            section.Color.Name == "AtRule" && document.GetText(section.Offset, section.Length) == "@media");
    }
}
