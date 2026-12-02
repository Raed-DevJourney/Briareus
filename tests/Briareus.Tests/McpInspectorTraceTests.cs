using System.IO;
using System.Text.Json;
using Briareus.Tools.McpInspector;
using Xunit;

namespace Briareus.Tests;

/// <summary>Checks wire classification, timings, redaction, and offline trace handling.</summary>
public sealed class McpInspectorTraceTests
{
    /// <summary>Correlates a tool response without conflating numeric and string identifiers.</summary>
    [Fact]
    public void Record_CorrelatesTypedRequestIds()
    {
        var trace = new McpInspectorTrace();
        var now = DateTimeOffset.UnixEpoch;
        trace.Record(new(now, "Sent", """{"jsonrpc":"2.0","id":1,"method":"tools/list"}"""));
        trace.Record(new(now.AddMilliseconds(10), "Sent", """{"jsonrpc":"2.0","id":"1","method":"ping"}"""));
        trace.Record(new(now.AddMilliseconds(21), "Received", """{"jsonrpc":"2.0","id":"1","result":{}}"""));
        trace.Record(new(now.AddMilliseconds(100), "Received", """{"jsonrpc":"2.0","id":1,"result":{"tools":[]}}"""));

        Assert.Equal("ping", trace.Items[2].Method);
        Assert.Equal(11, trace.Items[2].LatencyMilliseconds);
        Assert.Equal("tools/list", trace.Items[3].Method);
        Assert.Equal(100, trace.Items[3].LatencyMilliseconds);
    }

    /// <summary>Flags malformed envelopes and separates process diagnostics from protocol messages.</summary>
    [Fact]
    public void Record_ReportsProtocolIssuesAndSeparateConsoleFrames()
    {
        var trace = new McpInspectorTrace();
        trace.Record(new(DateTimeOffset.UnixEpoch, "Received", """{"id":2,"error":{"code":"internal","message":"Failed"}}"""));
        trace.Record(new(DateTimeOffset.UnixEpoch, "Received", "boot progress"));
        trace.Record(new(DateTimeOffset.UnixEpoch, "stderr", "boot warning"));

        Assert.Contains("jsonrpc", trace.Items[0].Issue);
        Assert.Contains("integer code", trace.Items[0].Issue);
        Assert.Equal("Invalid", trace.Items[1].Kind);
        Assert.Equal("Console", trace.Items[2].Kind);
        Assert.Null(trace.Items[2].Issue);
    }

    /// <summary>Redacts connection values, sensitive properties, and line-oriented credentials before exporting.</summary>
    [Fact]
    public void Export_RemovesKnownAndStructuredSecrets()
    {
        var trace = new McpInspectorTrace(["Bearer demo-private"]);
        trace.Record(new(DateTimeOffset.UnixEpoch, "Sent",
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"access_token":"private-access","message":"demo-private"}}""",
            "Mcp-Session-Id: private-session"));
        trace.Record(new(DateTimeOffset.UnixEpoch, "stderr", "Authorization: Basic private-basic"));

        var exported = trace.ExportJson();
        using var document = JsonDocument.Parse(exported);
        Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
        Assert.DoesNotContain("demo-private", exported);
        Assert.DoesNotContain("private-access", exported);
        Assert.DoesNotContain("private-session", exported);
        Assert.DoesNotContain("private-basic", exported);
        Assert.Contains("[redacted]", exported);
    }

    /// <summary>Omits a truncated frame which may end partway through a configured secret.</summary>
    [Fact]
    public void Record_OmitsTruncatedTransportFrames()
    {
        var trace = new McpInspectorTrace(["partial-secret-value"]);
        trace.Record(new(DateTimeOffset.UnixEpoch, "stderr", "prefix partial-secret", "Capture truncated"));

        Assert.Equal("Omitted", Assert.Single(trace.Items).Kind);
        Assert.DoesNotContain("partial-secret", trace.ExportJson());
    }

    /// <summary>Imports review data without recreating pending correlations and preserves a trace on errors.</summary>
    [Fact]
    public void Import_ReplacesReviewDataAtomically()
    {
        var source = new McpInspectorTrace();
        source.Record(new(DateTimeOffset.UnixEpoch, "Sent", """{"jsonrpc":"2.0","id":1,"method":"ping"}"""));
        var destination = new McpInspectorTrace();
        destination.Import(source.ExportJson());
        destination.Record(new(DateTimeOffset.UnixEpoch, "Received", """{"jsonrpc":"2.0","id":1,"result":{}}"""));

        Assert.Null(destination.Items[1].LatencyMilliseconds);
        Assert.Throws<InvalidDataException>(() => destination.Import("""{"version":9,"entries":[]}"""));
        Assert.Equal(2, destination.Items.Count);
    }

    /// <summary>Keeps retained trace size bounded under repeated output.</summary>
    [Fact]
    public void Record_KeepsOnlyTheLatestFrames()
    {
        var trace = new McpInspectorTrace();
        for (var index = 0; index < 425; index++)
        {
            trace.Record(new(DateTimeOffset.UnixEpoch, "stderr", "Message " + index));
        }

        Assert.Equal(400, trace.Items.Count);
        Assert.Equal("Message 25", trace.Items[0].Payload);
        Assert.Equal("Message 424", trace.Items[^1].Payload);
    }
}
