using System.IO;
using System.Text.Json;
using Briareus.Tools.McpInspector;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises the SDK and process transport against a separate local MCP server.</summary>
public sealed class McpInspectorIntegrationTests
{
    /// <summary>Negotiates legacy MCP, follows pagination, invokes a tool, and captures diagnostics.</summary>
    [Fact]
    public async Task LegacyStdioDiscoversAndCallsTools()
    {
        var trace = new McpInspectorTrace();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var session = await McpInspectorSession.ConnectAsync(
            FixtureTarget(McpInspectorEra.Legacy), new([], false, null, false), trace.Record, timeout.Token);

        Assert.Equal("2025-11-25", session.Information.GetProperty("protocolVersion").GetString());
        var tools = await McpInspectorActions.ListAsync(session, McpInspectorPrimitive.Tools, timeout.Token);
        Assert.Equal(new[] { "echo", "fixture_status" }, tools.Select(tool => tool.Address));

        var result = await McpInspectorActions.ExecuteAsync(
            session, tools[0], """{"message":"Hello from Briareus"}""", true, timeout.Token);
        Assert.Equal("Hello from Briareus", result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Contains(trace.Items, entry => entry.Method == "tools/call" && entry.LatencyMilliseconds is not null);
        Assert.Contains(trace.Items, entry => entry.Payload.Contains("fixture ready", StringComparison.Ordinal));
    }

    /// <summary>Starts and cancels a modern subscription while retaining normal RPC functionality.</summary>
    [Fact]
    public async Task ModernStdioAcknowledgesAndCancelsSubscriptions()
    {
        var trace = new McpInspectorTrace();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var session = await McpInspectorSession.ConnectAsync(
            FixtureTarget(McpInspectorEra.Modern, "--modern"), new([], false, null, false), trace.Record, timeout.Token);

        var filter = await session.StartSubscriptionAsync(new() { ToolsListChanged = true }, timeout.Token);
        Assert.True(filter.ToolsListChanged);
        Assert.True(session.HasModernSubscription);
        await session.RequestAsync("server/discover", null, timeout.Token);
        Assert.Contains(trace.Items, entry => entry.Method == "notifications/tools/list_changed");

        await session.StopSubscriptionAsync();
        Assert.False(session.HasModernSubscription);
        await session.RequestAsync("server/discover", null, timeout.Token);
        Assert.Contains(trace.Items, entry => entry.Direction == "Sent" && entry.Method == "notifications/cancelled");
    }

    /// <summary>Uses the desktop adapter callback for a real SDK continuation and omits private form values from the trace.</summary>
    [Fact]
    public async Task ModernStdioResolvesReviewedElicitation()
    {
        var trace = new McpInspectorTrace();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var invocationCount = 0;
        var options = new McpInspectorOptions([], false, null, false, (request, _) =>
        {
            Assert.Equal("Review the synthetic fixture.", request?.Message);
            invocationCount++;
            return ValueTask.FromResult(new ElicitResult
            {
                Action = "accept",
                Content = new Dictionary<string, JsonElement> { ["label"] = JsonSerializer.SerializeToElement("fixture-private") }
            });
        });
        await using var session = await McpInspectorSession.ConnectAsync(
            FixtureTarget(McpInspectorEra.Modern, "--modern"), options, trace.Record, timeout.Token);
        using var parameters = JsonDocument.Parse("""{"name":"elicitation_fixture","arguments":{}}""");
        var result = await session.RequestAsync("tools/call", parameters.RootElement, timeout.Token);

        Assert.Equal(1, invocationCount);
        Assert.Equal("accept", result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.DoesNotContain(trace.Items, entry => entry.Payload.Contains("fixture-private", StringComparison.Ordinal) ||
            entry.Payload.Contains("fixture-opaque-state", StringComparison.Ordinal));
    }

    /// <summary>Discovers the current revision and sends a normal request without the legacy handshake.</summary>
    [Fact]
    public async Task ModernStdioDiscoversServerAndSetsRequestLogLevel()
    {
        var trace = new McpInspectorTrace();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var session = await McpInspectorSession.ConnectAsync(
            FixtureTarget(McpInspectorEra.Modern, "--modern"), new([], false, null, false), trace.Record, timeout.Token);

        Assert.Equal("2026-07-28", session.Information.GetProperty("protocolVersion").GetString());
        Assert.Equal("Briareus MCP fixture", session.Information.GetProperty("serverInfo").GetProperty("name").GetString());
        using var parameters = JsonDocument.Parse("{}");
        await session.RequestAsync("server/discover", McpInspectorActions.WithLogLevel(parameters.RootElement, "info"), timeout.Token);
        Assert.Contains(trace.Items, entry => entry.Method == "server/discover");
        Assert.Contains(trace.Items, entry => entry.Direction == "Sent" && entry.Method == "server/discover" &&
            entry.Payload.Contains("\"io.modelcontextprotocol/logLevel\":\"info\"", StringComparison.Ordinal));
        Assert.DoesNotContain(trace.Items, entry => entry.Method == "initialize");
    }

    /// <summary>Creates an explicit local connection profile for the compiled fixture.</summary>
    private static McpInspectorTarget FixtureTarget(McpInspectorEra era, params string[] arguments) => new(
        McpInspectorTransport.StandardIo, Path.Combine(AppContext.BaseDirectory, "McpFixture", "Briareus.McpFixture.exe"),
        arguments, null, new Dictionary<string, string>(), new Dictionary<string, string>(), era, TimeSpan.FromSeconds(10));
}
