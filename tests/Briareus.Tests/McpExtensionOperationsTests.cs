using System.IO;
using System.Text.Json;
using Briareus.Tools.McpInspector;
using Xunit;

namespace Briareus.Tests;

/// <summary>Tests the Inspector's extension request preparation and safe display boundaries.</summary>
public sealed class McpExtensionOperationsTests
{
    /// <summary>Preserves JSON argument types when preparing a task-backed tool call.</summary>
    [Fact]
    public void CreateTaskToolRequestPreservesTypesAndSetsProgressToken()
    {
        var request = McpExtensionOperations.CreateTaskToolRequest("echo", """{"count":4,"nested":{"ok":true}}""");

        Assert.Equal("echo", request.Name);
        Assert.Equal(4, request.Arguments!["count"].GetInt32());
        Assert.True(request.Arguments["nested"].GetProperty("ok").GetBoolean());
        Assert.StartsWith("briareus-task-", request.Meta!["progressToken"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>Prevents arrays and excessive arguments from being sent as tool arguments.</summary>
    [Fact]
    public void CreateTaskToolRequestRejectsInvalidArguments()
    {
        Assert.Throws<ArgumentException>(() => McpExtensionOperations.CreateTaskToolRequest("echo", "[]"));
        Assert.Throws<ArgumentException>(() => McpExtensionOperations.CreateTaskToolRequest("echo", new string(' ', 65_537)));
        Assert.Throws<ArgumentException>(() => McpExtensionOperations.CreateTaskToolRequest("line\nbreak", "{}"));
    }

    /// <summary>Materializes a task update through the SDK task response serializer.</summary>
    [Fact]
    public void CreateTaskUpdateKeepsInputKeys()
    {
        var update = McpExtensionOperations.CreateTaskUpdate("task-42",
            """{"input-one":{"result":{"action":"decline"}}}""");

        Assert.Equal("task-42", update.TaskId);
        Assert.Contains("input-one", update.InputResponses!.Keys);
    }

    /// <summary>Verifies that empty-string cursors remain opaque and distinct from the last page.</summary>
    [Fact]
    public async Task ReadPagesFollowsOpaqueCursorUntilNull()
    {
        var cursors = new List<string?>();
        var result = await McpExtensionOperations.ReadPagesAsync<int>((cursor, _) =>
        {
            cursors.Add(cursor);
            return Task.FromResult<(IReadOnlyList<int>, string?)>(cursor is null ? ([1], "") : ([2], null));
        }, CancellationToken.None);

        Assert.Equal(new string?[] { null, "" }, cursors);
        Assert.Equal(new[] { 1, 2 }, result);
    }

    /// <summary>Rejects repeated cursors and excessive entry counts before they fill memory.</summary>
    [Fact]
    public async Task ReadPagesRejectsRepeatedCursorAndEntryOverflow()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => McpExtensionOperations.ReadPagesAsync<int>(
            (_, _) => Task.FromResult<(IReadOnlyList<int>, string?)>(([1], "again")), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidDataException>(() => McpExtensionOperations.ReadPagesAsync<int>(
            (_, _) => Task.FromResult<(IReadOnlyList<int>, string?)>((new int[501], null)), CancellationToken.None));
    }

    /// <summary>Encodes HTML in a sandboxed document with explicit network and form restrictions.</summary>
    [Fact]
    public void StaticAppDocumentKeepsServerHtmlInsideSandbox()
    {
        const string source = """
            "><p>Preview fixture</p>
            """;
        var document = McpStaticAppPreview.BuildDocument(source, "#111111", "#FFFFFF", "#40BDBD");

        Assert.Contains("sandbox srcdoc=", document, StringComparison.Ordinal);
        Assert.Contains("&quot;&gt;&lt;p&gt;Preview fixture&lt;/p&gt;", document, StringComparison.Ordinal);
        Assert.Contains("connect-src &#39;none&#39;", document, StringComparison.Ordinal);
        Assert.Contains("form-action &#39;none&#39;", document, StringComparison.Ordinal);
        Assert.DoesNotContain("<p>Preview fixture</p>", document, StringComparison.Ordinal);
        Assert.DoesNotContain("allow-scripts", document, StringComparison.Ordinal);
    }
}
