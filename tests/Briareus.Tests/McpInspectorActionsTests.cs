using System.IO;
using System.Text.Json;
using Briareus.Tools.McpInspector;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies MCP discovery, request composition, and local schema and template handling.</summary>
public sealed class McpInspectorActionsTests
{
    /// <summary>Checks the cursor sent to the second page and retains wire names and tool metadata.</summary>
    [Fact]
    public async Task ListPagesAsync_FollowsCursorAndRetainsDefinition()
    {
        var seenCursors = new List<string?>();
        var items = await McpInspectorActions.ListPagesAsync((method, parameters, _) =>
        {
            Assert.Equal("tools/list", method);
            var cursor = parameters.GetValueOrDefault().TryGetProperty("cursor", out var value) ? value.GetString() : null;
            seenCursors.Add(cursor);
            return Task.FromResult(McpInspectorActions.ReadParameters(cursor switch
            {
                null => """
                    {"tools":[{"name":"first","title":"First tool","inputSchema":{"type":"object"},"annotations":{"readOnlyHint":true}}],"nextCursor":"page 2"}
                    """,
                "page 2" => """
                    {"tools":[{"name":"first"},{"name":"second"}]}
                    """,
                _ => throw new InvalidOperationException("Encountered an unexpected test cursor.")
            }));
        }, McpInspectorPrimitive.Tools, CancellationToken.None);

        Assert.Equal(new string?[] { null, "page 2" }, seenCursors);
        Assert.Collection(items,
            first =>
            {
                Assert.Equal("first", first.Address);
                Assert.Equal("First tool", first.Name);
                Assert.Equal("object", first.InputSchema.GetValueOrDefault().GetProperty("type").GetString());
                Assert.True(first.Annotations.GetValueOrDefault().GetProperty("readOnlyHint").GetBoolean());
            },
            second => Assert.Equal("second", second.Address));
    }

    /// <summary>Checks that a server repeating its cursor cannot cause a discovery loop.</summary>
    [Fact]
    public async Task ListPagesAsync_ReportsRepeatedCursor()
    {
        var response = McpInspectorActions.ReadParameters("""{"resources":[],"nextCursor":"same"}""");
        var requests = 0;
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => McpInspectorActions.ListPagesAsync((_, _, _) =>
        {
            requests++;
            return Task.FromResult(response);
        }, McpInspectorPrimitive.Resources, CancellationToken.None));

        Assert.Equal(2, requests);
        Assert.Contains("repeated", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Checks that blank request parameters represent an empty object.</summary>
    [Fact]
    public void ReadParameters_UsesEmptyObjectForBlankInput() =>
        Assert.Empty(McpInspectorActions.ReadParameters(" \r\n ").EnumerateObject());

    /// <summary>Checks that values such as arrays do not become MCP parameter sets.</summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("42")]
    public void ReadParameters_RequiresAnObject(string value) =>
        Assert.Throws<ArgumentException>(() => McpInspectorActions.ReadParameters(value));

    /// <summary>Checks that ambiguous duplicate fields are rejected in request text.</summary>
    [Fact]
    public void ReadParameters_RejectsDuplicates() =>
        Assert.ThrowsAny<JsonException>(() => McpInspectorActions.ReadParameters("""{"name":"first","name":"second"}"""));

    /// <summary>Checks validation against a local schema, explicit bypass, and per-invocation progress tokens.</summary>
    [Fact]
    public void PrepareExecution_ValidatesToolArgumentsAndCreatesUniqueProgressTokens()
    {
        var tool = MakeItem(McpInspectorPrimitive.Tools, "greet",
            """
            {"inputSchema":{"type":"object","properties":{"count":{"$ref":"#/$defs/count"}},"required":["count"],"$defs":{"count":{"type":"integer","minimum":1}}}}
            """);

        var invalid = Assert.Throws<ArgumentException>(() => McpInspectorActions.PrepareExecution(tool, """{"count":0}""", true));
        Assert.Contains("input schema", invalid.Message, StringComparison.OrdinalIgnoreCase);
        var (method, valid) = McpInspectorActions.PrepareExecution(tool, """{"count":1}""", true);
        var (_, bypassed) = McpInspectorActions.PrepareExecution(tool, """{"count":0}""", false);

        Assert.Equal("tools/call", method);
        Assert.Equal("greet", valid.GetProperty("name").GetString());
        Assert.Equal(1, valid.GetProperty("arguments").GetProperty("count").GetInt32());
        Assert.Equal(0, bypassed.GetProperty("arguments").GetProperty("count").GetInt32());
        Assert.NotEqual(valid.GetProperty("_meta").GetProperty("progressToken").GetString(),
            bypassed.GetProperty("_meta").GetProperty("progressToken").GetString());
    }

    /// <summary>Checks that schema references outside the supplied document do not become a retrieval request.</summary>
    [Fact]
    public void PrepareExecution_ReportsUnresolvableExternalSchema()
    {
        var tool = MakeItem(McpInspectorPrimitive.Tools, "external",
            """{"inputSchema":{"$ref":"https://example.invalid/not-part-of-the-tool.json"}}""");

        var exception = Assert.Throws<ArgumentException>(() => McpInspectorActions.PrepareExecution(tool, "{}", true));

        Assert.Contains("schema", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Checks JSON Schema output against structured content and preserves tool error responses.</summary>
    [Fact]
    public void ReadOutputIssue_DetectsSchemaMismatchAndToolError()
    {
        var tool = MakeItem(McpInspectorPrimitive.Tools, "status",
            """{"outputSchema":{"type":"object","properties":{"ready":{"type":"boolean"}},"required":["ready"]}}""");
        var correct = McpInspectorActions.ReadParameters("""{"structuredContent":{"ready":true},"content":[{"type":"text","text":"ready"}]}""");
        var incorrect = McpInspectorActions.ReadParameters("""{"structuredContent":{"ready":"yes"}}""");
        var error = McpInspectorActions.ReadParameters("""{"isError":true,"content":[{"type":"text","text":"try again"}]}""");

        Assert.Null(McpInspectorActions.ReadOutputIssue(tool, correct));
        Assert.Contains("structuredContent", McpInspectorActions.ReadOutputIssue(tool, McpInspectorActions.ReadParameters("{}")));
        Assert.NotNull(McpInspectorActions.ReadOutputIssue(tool, incorrect));
        Assert.True(McpInspectorActions.IsToolError(error));
        Assert.Null(McpInspectorActions.ReadOutputIssue(tool, error));
        Assert.Contains("try again", McpInspectorActions.FormatResult(error));
    }

    /// <summary>Formats results with readable text while showing invisible format characters as visible escapes.</summary>
    [Fact]
    public void FormatResult_KeepsTextReadableAndEscapesInvisibleFormatCharacters()
    {
        const string text = "it's <b>bold</b> & café 日本語 +1";
        const string hidden = "ignore\u202Eprevious\u200B";
        var result = JsonSerializer.SerializeToElement(new { text, hidden });

        var shown = McpInspectorActions.FormatResult(result);

        Assert.Contains(text, shown, StringComparison.Ordinal);
        Assert.Contains("""ignore\u202Eprevious\u200B""", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("\u200B", shown, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(shown);
        Assert.Equal(hidden, document.RootElement.GetProperty("hidden").GetString());
    }

    /// <summary>Checks that prompt values are strings and required fields are present.</summary>
    [Fact]
    public void PrepareExecution_ValidatesPromptArgumentShape()
    {
        var prompt = MakeItem(McpInspectorPrimitive.Prompts, "plan", """{"arguments":[{"name":"topic","required":true}]}""");

        Assert.Throws<ArgumentException>(() => McpInspectorActions.PrepareExecution(prompt, "{}", true));
        Assert.Throws<ArgumentException>(() => McpInspectorActions.PrepareExecution(prompt, """{"topic":1}""", true));
        var (method, parameters) = McpInspectorActions.PrepareExecution(prompt, """{"topic":"MCP"}""", true);

        Assert.Equal("prompts/get", method);
        Assert.Equal("MCP", parameters.GetProperty("arguments").GetProperty("topic").GetString());
    }

    /// <summary>Checks named query, path, matrix, reserved, and Unicode variable expansions.</summary>
    [Theory]
    [InlineData("docs://library{/item}{?q,missing}", """{"item":"a/b","q":"hello world"}""", "docs://library/a%2Fb?q=hello%20world")]
    [InlineData("docs://library{/tags*}{;empty,missing}{?options*}", """{"tags":["a","b c"],"empty":"","options":{"a":"x+y","b":true}}""", "docs://library/a/b%20c;empty?a=x%2By&b=true")]
    [InlineData("docs://library/{+unclean}", """{"unclean":"one/two%20words"}""", "docs://library/one/two%20words")]
    [InlineData("docs://library/{letter:1}", """{"letter":"🌍Earth"}""", "docs://library/%F0%9F%8C%8D")]
    public void ExpandUriTemplate_ExpandsSupportedOperators(string template, string values, string expected) =>
        Assert.Equal(expected, McpInspectorActions.ExpandUriTemplate(template, McpInspectorActions.ReadParameters(values)));

    /// <summary>Checks that a template read and template completion refer to the correct wire form.</summary>
    [Fact]
    public void PrepareCompletion_UsesTemplateReferenceAndPriorArguments()
    {
        var item = MakeItem(McpInspectorPrimitive.Templates, "docs://library{/item}", "{}");
        var (method, read) = McpInspectorActions.PrepareExecution(item, """{"item":"lesson 1"}""", true);
        var completion = McpInspectorActions.PrepareCompletion(item, "item", "less", """{"section":"intro"}""");

        Assert.Equal("resources/read", method);
        Assert.Equal("docs://library/lesson%201", read.GetProperty("uri").GetString());
        Assert.Equal("ref/resource", completion.GetProperty("ref").GetProperty("type").GetString());
        Assert.Equal(item.Address, completion.GetProperty("ref").GetProperty("uri").GetString());
        Assert.Equal("less", completion.GetProperty("argument").GetProperty("value").GetString());
        Assert.Equal("intro", completion.GetProperty("context").GetProperty("arguments").GetProperty("section").GetString());
    }

    /// <summary>Checks that the log-level option preserves the progress token and other request parameters.</summary>
    [Fact]
    public void WithLogLevel_PreservesProgressMetadata()
    {
        var prior = McpInspectorActions.ReadParameters("""{"name":"greet","_meta":{"progressToken":"request-1"}}""");

        var result = McpInspectorActions.WithLogLevel(prior, "Warning");

        Assert.Equal("greet", result.GetProperty("name").GetString());
        Assert.Equal("request-1", result.GetProperty("_meta").GetProperty("progressToken").GetString());
        Assert.Equal("warning", result.GetProperty("_meta").GetProperty("io.modelcontextprotocol/logLevel").GetString());
    }

    /// <summary>Creates a primitive with the provided wire definition.</summary>
    private static McpInspectorItem MakeItem(McpInspectorPrimitive kind, string address, string definition) =>
        new(kind, address, address, null, McpInspectorActions.ReadParameters(definition));
}
