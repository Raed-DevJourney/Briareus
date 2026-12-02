using Briareus.Tools.YamlEditor;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies syntax and structure checks independently of the YAML editor view.</summary>
public sealed class YamlValidationTests
{
    /// <summary>Accepts YAML streams with comments, syntax styles, local tags, and multiple documents.</summary>
    [Fact]
    public void Validate_AcceptsWellFormedDocuments()
    {
        const string source = """
            # Document one
            ---
            common: &defaults
              enabled: true
              server: 'localhost'
              message: |
                first line
                second line
            selected: *defaults
            values: [1, 2, 3]
            sample: !custom data
            ---
            name: app
            """;

        var result = YamlValidator.Validate(source);

        Assert.True(result.IsValid);
        Assert.Equal(2, result.DocumentCount);
    }

    /// <summary>Preserves string values where quoting or a standard tag changes the resolved type.</summary>
    [Theory]
    [InlineData("1: number\n\"1\": string")]
    [InlineData("true: boolean\n!!str true: string")]
    [InlineData("!!float -1: float\n-1: integer")]
    [InlineData("8e999: left\n9e999: right")]
    [InlineData("note: \"has\\ta tab\"\nnext: item")]
    [InlineData("text: |\n  \tvalid literal tab\n")]
    [InlineData("node: &self [*self]")]
    [InlineData("first: &item old\nsecond: &item new\nthird: *item")]
    [InlineData("note: hello 🌍")]
    public void Validate_AcceptsDistinctResolvedValues(string source)
    {
        var result = YamlValidator.Validate(source);

        Assert.True(result.IsValid);
        Assert.Equal(1, result.DocumentCount);
    }

    /// <summary>Distinguishes an empty stream from an explicit empty YAML document.</summary>
    [Theory]
    [InlineData("", 0)]
    [InlineData("# comment\n\n", 0)]
    [InlineData("---\n", 1)]
    [InlineData("...\n...\n...", 0)]
    [InlineData("...\n---\nfirst: value", 1)]
    [InlineData("...\nkey: value", 1)]
    [InlineData("one\n...\n- first\n- second", 2)]
    [InlineData("one\n...\n[1, 2]", 2)]
    [InlineData("one\n...\n{a: b}", 2)]
    [InlineData("one\n...\n&root plain", 2)]
    [InlineData("%YAML 1.2\n---\nhello\n...\n%YAML 1.2\n---\nworld", 2)]
    public void Validate_CountsDocuments(string source, int count)
    {
        var result = YamlValidator.Validate(source);

        Assert.True(result.IsValid);
        Assert.Equal(count, result.DocumentCount);
    }

    /// <summary>Reports invalid YAML with a one-based source position.</summary>
    [Theory]
    [InlineData("root:\n  valid: [one, two}\n", 2)]
    [InlineData("root:\n\tchild: true", 2)]
    [InlineData("root:\n  two: 2\n three: 3\n", 3)]
    [InlineData("name: \"unclosed\n", 1)]
    [InlineData("first: &item old\n---\nsecond: *item", 3)]
    [InlineData("first: *item\nlater: &item value", 1)]
    [InlineData("root: !!int invalid", 1)]
    [InlineData("root: !!str [one]", 1)]
    [InlineData("name: \"bad\\U00110000\"", 1)]
    [InlineData("good: true\0invalid: true", 1)]
    [InlineData("... unexpected", 1)]
    [InlineData("one\n... unexpected", 2)]
    [InlineData("one\n...\n---\n[ first, second", 4)]
    public void Validate_ReportsSyntaxAndStructureErrors(string source, int expectedLine)
    {
        var result = YamlValidator.Validate(source);

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Line == expectedLine && diagnostic.Column > 0);
    }

    /// <summary>Reports duplicate mapping keys on the second occurrence after resolving tags and aliases.</summary>
    [Theory]
    [InlineData("first: 1\n'first': 2", 2)]
    [InlineData("map:\n  entry: 1\n  !!str 'entry': 2", 3)]
    [InlineData("0xB: first\n0o13: second", 2)]
    [InlineData("0o13: first\n+11: second", 2)]
    [InlineData("0.01e2: first\n1.00: second", 2)]
    [InlineData("NULL: first\n~: second", 2)]
    [InlineData("? [a, b]\n: first\n? ['a', b]\n: second", 3)]
    [InlineData("? {a: 1, b: 2}\n: first\n? {b: 2, a: 1}\n: second", 3)]
    [InlineData("? &key [a, b]\n: first\n? *key\n: second", 3)]
    public void Validate_ReportsEquivalentMappingKeys(string source, int expectedLine)
    {
        var result = YamlValidator.Validate(source);

        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(expectedLine, error.Line);
        Assert.True(error.Column > 0);
        Assert.Contains("Duplicate mapping key", error.Message);
    }

    /// <summary>Preserves separate diagnostics in source order for navigation.</summary>
    [Fact]
    public void Validate_ReturnsAllDetectedIssuesInSourceOrder()
    {
        var result = YamlValidator.Validate("enabled: yes\n\"enabled\": no\nlink: *unknown");

        Assert.Collection(
            result.Diagnostics,
            first => Assert.Equal((2, 1), (first.Line, first.Column)),
            second => Assert.Equal((3, 7), (second.Line, second.Column)));
    }

    /// <summary>Positions an unclosed collection at the actual end of the editable text.</summary>
    [Fact]
    public void Validate_ReportsEndOfFileOnTheLastPhysicalLine()
    {
        var result = YamlValidator.Validate("root:\r\n  list: [1, 2");

        var error = Assert.Single(result.Diagnostics);
        Assert.Equal((2, 14), (error.Line, error.Column));
    }

    /// <summary>Bounds source and nesting to keep validation responsive for large or hostile YAML.</summary>
    [Fact]
    public void Validate_StopsAtResourceLimits()
    {
        var oversized = YamlValidator.Validate(new string('a', YamlValidator.MaximumSourceLength + 1));
        var deeplyNested = YamlValidator.Validate(new string('[', 160) + "0" + new string(']', 160));

        Assert.Contains("characters", Assert.Single(oversized.Diagnostics).Message);
        Assert.Contains("nested collections", Assert.Single(deeplyNested.Diagnostics).Message);
    }

    /// <summary>Reports the same bounded number of errors when individual parser events identify multiple issues.</summary>
    [Fact]
    public void Validate_CapsDiagnosticCount()
    {
        var source = string.Join('\n', Enumerable.Repeat("!!int invalid: value", 60));

        var result = YamlValidator.Validate(source);

        Assert.Equal(101, result.Diagnostics.Count);
        Assert.Contains("Validation stopped after 100 errors", result.Diagnostics[^1].Message);
    }

    /// <summary>Stops immediately when a newer edit has cancelled the previous validation.</summary>
    [Fact]
    public void Validate_HonorsCancellation()
    {
        Assert.Throws<OperationCanceledException>(() => YamlValidator.Validate("a: b", new CancellationToken(canceled: true)));
    }
}
