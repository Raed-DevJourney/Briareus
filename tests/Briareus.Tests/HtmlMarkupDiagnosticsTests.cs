using Briareus.Tools.HtmlEditor;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies HTML syntax diagnostics for documents and common editor fragments.</summary>
public sealed class HtmlMarkupDiagnosticsTests
{
    /// <summary>Checks complete pages, optional end tags and doctypes, void elements, and contextual snippets.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("<!doctype html><html lang='en'><head><title>Editor</title></head><body><h1>Hi</h1></body></html>")]
    [InlineData("<html lang='en'><body><main>Page</main></body></html>")]
    [InlineData("<section><p>One<p>Two<img src='' /><br></section>")]
    [InlineData("<ul><li>One<li>Two</ul>")]
    [InlineData("<!-- fragment --><tr><td>One<td>Two</tr>")]
    [InlineData("<THEAD>\n<tr><th>Heading</thead>")]
    [InlineData("<td><input disabled><td>Body")]
    [InlineData("<col><col/>")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'><circle r='5'/></svg>")]
    public void Analyze_AcceptsValidDocumentsAndFragments(string html) =>
        Assert.Empty(HtmlMarkupDiagnostics.Analyze(html));

    /// <summary>Checks that a mismatched closing tag reports its original line, column, and tag range.</summary>
    [Fact]
    public void Analyze_ReportsMismatchedTagAtSourcePosition()
    {
        const string html = "<main>\r\n  <span>Title</main>";
        var issue = Assert.Single(HtmlMarkupDiagnostics.Analyze(html));
        Assert.Equal(HtmlSourceKind.Html, issue.Kind);
        Assert.Equal(2, issue.Line);
        Assert.Equal(14, issue.Column);
        Assert.Equal("</main".Length, issue.Length);
        Assert.Contains("closing tag does not match", issue.Message, StringComparison.Ordinal);
        Assert.False(issue.IsWarning);
    }

    /// <summary>Checks that duplicate attributes are detected at their original opening tag.</summary>
    [Fact]
    public void Analyze_ReportsDuplicateAttributes()
    {
        const string html = "<p>Intro</p>\r\n<div ID='one' id='two'></div>";
        var issue = Assert.Single(HtmlMarkupDiagnostics.Analyze(html));
        Assert.Equal(2, issue.Line);
        Assert.Equal(1, issue.Column);
        Assert.Contains("duplicate attributes", issue.Message, StringComparison.Ordinal);
    }

    /// <summary>Checks that diagnostics retain their original line even when parser coordinates wrap.</summary>
    [Fact]
    public void Analyze_PreservesSourceLocationPast65535Lines()
    {
        var html = string.Concat(Enumerable.Repeat("\r\n", 70_000)) + "</main>";
        var issue = Assert.Single(HtmlMarkupDiagnostics.Analyze(html));
        Assert.Equal(70_001, issue.Line);
        Assert.Equal(1, issue.Column);
    }

    /// <summary>Checks unclosed attributes, raw text, and ordinary HTML elements.</summary>
    [Theory]
    [InlineData("<div title='unfinished", "before a tag, attribute, or comment was closed")]
    [InlineData("<script>const value = 1;", "before a tag, attribute, or comment was closed")]
    [InlineData("<section><strong>Unclosed", "missing a required closing tag")]
    [InlineData("<section />", "needs an explicit closing tag")]
    public void Analyze_ExplainsIncompleteSource(string html, string expectedMessage) =>
        Assert.Contains(HtmlMarkupDiagnostics.Analyze(html), issue => issue.Message.Contains(expectedMessage, StringComparison.Ordinal));

    /// <summary>Checks that reports from a large set of errors do not fill the workspace.</summary>
    [Fact]
    public void Analyze_BoundsTheNumberOfReportedErrors()
    {
        var html = string.Concat(Enumerable.Repeat("</section>", 300));
        Assert.Equal(100, HtmlMarkupDiagnostics.Analyze(html).Count);
    }

    /// <summary>Checks that source past the editor limit is rejected before parsing.</summary>
    [Fact]
    public void Analyze_RejectsOversizedSource()
    {
        var html = new string(' ', HtmlEditorDocument.MaxSourceCharacters + 1);
        var issue = Assert.Single(HtmlMarkupDiagnostics.Analyze(html));
        Assert.Contains("limited to", issue.Message, StringComparison.Ordinal);
    }
}
