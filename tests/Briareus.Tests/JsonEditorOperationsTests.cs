using Briareus.JsonSchema.Core;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies the source-preserving JSON editor and its diagnostic positions.</summary>
public sealed class JsonEditorOperationsTests
{
    /// <summary>Formatting preserves spellings, property order, and the inferred schema.</summary>
    [Fact]
    public void Analyze_FormatsOnlyWhitespaceAndIsIdempotent()
    {
        const string source = """ { "z" : [ "a  b", "\u0061\t\"\\", -1.50E+003 ], "α" : { }, "a" : [] } """;
        var expected = string.Join(Environment.NewLine, new[]
        {
            "{",
            """  "z": [""",
            """    "a  b",""",
            """    "\u0061\t\"\\",""",
            "    -1.50E+003",
            "  ],",
            """  "α": {},""",
            """  "a": []""",
            "}"
        });

        var analysis = JsonEditorOperations.Analyze(source);

        Assert.Null(analysis.Diagnostic);
        Assert.Equal(expected, analysis.FormattedJson);
        Assert.Equal(JsonSchemaOperations.Infer(source), analysis.Schema);
        Assert.Equal(analysis, JsonEditorOperations.Analyze(expected));
    }

    /// <summary>The formatter retains the existing document line break convention.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void Analyze_KeepsEstablishedLineBreaks(string lineBreak)
    {
        var analysis = JsonEditorOperations.Analyze($"[{lineBreak} true,\tfalse ]");

        Assert.Equal($"[{lineBreak}  true,{lineBreak}  false{lineBreak}]", analysis.FormattedJson);
    }

    /// <summary>Empty editor input has neither a syntax marker nor an inferred schema.</summary>
    [Fact]
    public void Analyze_LeavesBlankInputWithoutOutput()
    {
        Assert.Equal(new JsonEditorAnalysis(null, null, null), JsonEditorOperations.Analyze(" \t\r\n"));
    }

    /// <summary>Multibyte characters earlier on the line do not displace a syntax marker.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void Analyze_ReportsSyntaxErrorAtUtf16Column(string lineBreak)
    {
        const string secondLine = """  "clé": "é😀" !""";
        var text = $"{{{lineBreak}{secondLine}{lineBreak}}}";

        var analysis = JsonEditorOperations.Analyze(text);
        var diagnostic = Assert.IsType<JsonEditorDiagnostic>(analysis.Diagnostic);

        Assert.Null(analysis.Schema);
        Assert.Null(analysis.FormattedJson);
        Assert.Equal(2, diagnostic.Line);
        Assert.Equal(secondLine.IndexOf('!') + 1, diagnostic.Column);
        Assert.Equal(text.IndexOf('!'), diagnostic.Offset);
        Assert.Equal(1, diagnostic.Length);
        Assert.DoesNotContain("BytePositionInLine", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A supplementary character at an error is marked as one complete UTF-16 pair.</summary>
    [Fact]
    public void Analyze_MarksBothCodeUnitsOfAnInvalidToken()
    {
        var diagnostic = Assert.IsType<JsonEditorDiagnostic>(JsonEditorOperations.Analyze("[😀]").Diagnostic);

        Assert.Equal(1, diagnostic.Line);
        Assert.Equal(2, diagnostic.Column);
        Assert.Equal(1, diagnostic.Offset);
        Assert.Equal(2, diagnostic.Length);
    }

    /// <summary>An incomplete document can report a caret position at the end of the buffer.</summary>
    [Fact]
    public void Analyze_ReportsEndOfDocumentWithoutOverrunningText()
    {
        const string source = "{\"payload\":\r\n";
        var diagnostic = Assert.IsType<JsonEditorDiagnostic>(JsonEditorOperations.Analyze(source).Diagnostic);

        Assert.Equal(2, diagnostic.Line);
        Assert.Equal(1, diagnostic.Column);
        Assert.Equal(source.Length, diagnostic.Offset);
        Assert.Equal(0, diagnostic.Length);
    }

    /// <summary>Duplicate names are recognized across distinct escape spellings in one object.</summary>
    [Fact]
    public void Analyze_MarksDuplicatePropertyAtItsSecondSpelling()
    {
        const string property = "\"\\u0061\"";
        const string secondLine = """  "outer": {"a": 1, "\u0061": 2}""";
        var source = $"{{\r\n{secondLine}\r\n}}";

        var diagnostic = Assert.IsType<JsonEditorDiagnostic>(JsonEditorOperations.Analyze(source).Diagnostic);

        Assert.Equal(2, diagnostic.Line);
        Assert.Equal(secondLine.IndexOf(property, StringComparison.Ordinal) + 1, diagnostic.Column);
        Assert.Equal(property, source.Substring(diagnostic.Offset, diagnostic.Length));
        Assert.Contains("duplicate", diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Unpaired UTF-16 input is reported at its source character.</summary>
    [Fact]
    public void Analyze_ReportsInvalidUnicodeCharacter()
    {
        const string head = "{\"name\":\"";
        var source = head + '\uD800' + "\"}";
        var diagnostic = Assert.IsType<JsonEditorDiagnostic>(JsonEditorOperations.Analyze(source).Diagnostic);

        Assert.Equal(head.Length, diagnostic.Offset);
        Assert.Equal(1, diagnostic.Length);
        Assert.Contains("Unicode", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A Unicode escape preventing a property name from decoding is marked distinctly.</summary>
    [Fact]
    public void Analyze_ReportsMalformedPropertyEscape()
    {
        const string property = "\"\\uD800\"";
        var source = "{" + property + ":1}";
        var diagnostic = Assert.IsType<JsonEditorDiagnostic>(JsonEditorOperations.Analyze(source).Diagnostic);

        Assert.Equal(1, diagnostic.Offset);
        Assert.Equal(property.Length, diagnostic.Length);
        Assert.Contains("Unicode escape", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>Caret offsets remain attached to their original tokens, including string whitespace.</summary>
    [Fact]
    public void MapOffset_PreservesTokenPositionsAndEndOfDocument()
    {
        const string source = """ {"label":"a  b",  "score": 2} """;
        var analysis = JsonEditorOperations.Analyze(source);
        var formatted = Assert.IsType<string>(analysis.FormattedJson);
        var property = source.IndexOf("\"score\"", StringComparison.Ordinal);
        var stringWhitespace = source.IndexOf("a  b", StringComparison.Ordinal) + 2;

        Assert.Equal(formatted.IndexOf("\"score\"", StringComparison.Ordinal), JsonEditorOperations.MapOffset(source, formatted, property));
        Assert.Equal(formatted.IndexOf("a  b", StringComparison.Ordinal) + 2, JsonEditorOperations.MapOffset(source, formatted, stringWhitespace));
        Assert.Equal(formatted.Length, JsonEditorOperations.MapOffset(source, formatted, source.Length));
    }

    /// <summary>Deep JSON uses the same limit as schema inference.</summary>
    [Fact]
    public void Analyze_PointsToOpeningDelimiterAtTheNestingLimit()
    {
        const int nesting = 129;
        var source = new string('[', nesting) + "0" + new string(']', nesting);
        var diagnostic = Assert.IsType<JsonEditorDiagnostic>(JsonEditorOperations.Analyze(source).Diagnostic);

        Assert.Equal(nesting - 1, diagnostic.Offset);
        Assert.Contains("depth", diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A compact valid document still yields a schema when indentation would exceed the editor limit.</summary>
    [Fact]
    public void Analyze_KeepsSchemaWhenFormattingWouldExpandPastTheLimit()
    {
        const int nesting = 120;
        var source = new string('[', nesting) + string.Join(",", Enumerable.Repeat("0", 20_000)) + new string(']', nesting);
        var analysis = JsonEditorOperations.Analyze(source);

        Assert.Null(analysis.Diagnostic);
        Assert.Null(analysis.FormattedJson);
        Assert.NotNull(analysis.Schema);
    }
}
