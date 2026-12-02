using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Briareus.Tools.McpInspector;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises MCP protocol and transport lifecycles over a local HTTP connection.</summary>
public sealed class McpInspectorHttpIntegrationTests
{
    private const string SessionId = "fixture-session";
    private const string ApiHeader = "X-Briareus-Fixture";
    private const string ApiHeaderValue = "fixture-value";
    private static readonly JsonElement RoutingTool = JsonSerializer.Deserialize<JsonElement>(
        """
        {
          "name": "fixture_route",
          "inputSchema": {
            "type": "object",
            "properties": { "region": { "type": "string", "x-mcp-header": "Region" } },
            "required": ["region"]
          }
        }
        """);

    /// <summary>Connects, pings through a response SSE stream, and terminates the negotiated HTTP session.</summary>
    [Fact]
    public async Task StreamableHttp_UsesSessionHeadersAndClosesTheServerSession()
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = new UriBuilder("http", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, "mcp");
        var observations = new ConcurrentQueue<ObservedRequest>();
        var server = ServeAsync(listener, observations, lifetime.Token);
        var trace = new ConcurrentQueue<McpInspectorWireEvent>();
        var target = new McpInspectorTarget(McpInspectorTransport.StreamableHttp, endpoint.Uri.AbsoluteUri,
            [], null, new Dictionary<string, string>(), new Dictionary<string, string> { [ApiHeader] = ApiHeaderValue },
            McpInspectorEra.Legacy, TimeSpan.FromSeconds(5));

        try
        {
            await using (var session = await McpInspectorSession.ConnectAsync(target, new McpInspectorOptions([], false, null, false),
                trace.Enqueue, lifetime.Token))
            {
                Assert.Equal("2025-11-25", session.Information.GetProperty("protocolVersion").GetString());
                Assert.Equal("Loopback fixture", session.Information.GetProperty("serverInfo").GetProperty("name").GetString());
                var result = await session.RequestAsync("ping", null, lifetime.Token);
                Assert.Equal(JsonValueKind.Object, result.ValueKind);
            }

            await server.WaitAsync(lifetime.Token);
            var initialize = Assert.Single(observations, call => call.Method == "initialize");
            Assert.Null(initialize.SessionId);
            Assert.Contains(observations, call => call.Method == "notifications/initialized" && call.SessionId == SessionId);
            Assert.Contains(observations, call => call.Method == "ping" && call.SessionId == SessionId);
            Assert.Contains(observations, call => call.Verb == "DELETE" && call.SessionId == SessionId);
            Assert.All(observations, call => Assert.Equal(ApiHeaderValue, call.CustomHeader));
            Assert.Contains(trace, entry => entry.Direction == "Sent" && entry.Payload.Contains("\"ping\"", StringComparison.Ordinal));
            Assert.Contains(trace, entry => entry.Direction == "Received" && entry.Payload.Contains("\"result\"", StringComparison.Ordinal));
            Assert.Contains(trace, entry => entry.Direction == "HTTP" &&
                entry.TransportDetails?.Contains("text/event-stream", StringComparison.Ordinal) == true);
        }
        finally
        {
            await lifetime.CancelAsync();
            try
            {
                await server;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
            }
        }
    }

    /// <summary>Uses modern discovery and maps a published tool schema annotation to the corresponding HTTP routing header.</summary>
    [Fact]
    public async Task ModernStreamableHttp_MirrorsPublishedRoutingArgument()
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = new UriBuilder("http", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, "mcp");
        var requests = new ConcurrentQueue<ObservedRequest>();
        var server = ServeAsync(listener, requests, lifetime.Token);
        var target = new McpInspectorTarget(McpInspectorTransport.StreamableHttp, endpoint.Uri.AbsoluteUri, [], null,
            new Dictionary<string, string>(), new Dictionary<string, string>(), McpInspectorEra.Modern, TimeSpan.FromSeconds(5));
        try
        {
            await using var client = await McpInspectorSession.ConnectAsync(target, new([], false, null, false),
                static _ => { }, lifetime.Token);
            var tools = await McpInspectorActions.ListAsync(client, McpInspectorPrimitive.Tools, lifetime.Token);
            var tool = Assert.Single(tools);
            var result = await McpInspectorActions.ExecuteAsync(client, tool, """{"region":"sample-region"}""", true, lifetime.Token);
            Assert.Equal("complete", result.GetProperty("resultType").GetString());
            var sent = Assert.Single(requests, request => request.Method == "tools/call");
            Assert.Equal("sample-region", sent.RoutingParameter);
            Assert.Equal("2026-07-28", sent.ProtocolVersion);
            Assert.Null(sent.SessionId);
        }
        finally
        {
            await lifetime.CancelAsync();
            try
            {
                await server;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
            }
        }
    }

    /// <summary>Accepts independent HTTP requests until the inspector terminates its MCP session.</summary>
    private static async Task ServeAsync(TcpListener listener, ConcurrentQueue<ObservedRequest> observations,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            using var socket = await listener.AcceptTcpClientAsync(cancellationToken);
            await using var stream = socket.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096, leaveOpen: true);
            var requestLine = await reader.ReadLineAsync(cancellationToken);
            if (requestLine is null)
            {
                continue;
            }

            var verb = requestLine.Split(' ', 2)[0];
            var headers = await ReadHeadersAsync(reader, cancellationToken);
            var sessionId = headers.GetValueOrDefault("Mcp-Session-Id");
            var customHeader = headers.GetValueOrDefault(ApiHeader);
            if (verb == "GET")
            {
                observations.Enqueue(new ObservedRequest(verb, null, sessionId, customHeader));
                await WriteResponseAsync(stream, "405 Method Not Allowed", null, null, null, cancellationToken);
                continue;
            }

            if (verb == "DELETE")
            {
                observations.Enqueue(new ObservedRequest(verb, null, sessionId, customHeader));
                await WriteResponseAsync(stream, "204 No Content", null, null, null, cancellationToken);
                return;
            }

            var body = await ReadBodyAsync(reader, headers, cancellationToken);
            using var rpc = JsonDocument.Parse(body);
            var method = rpc.RootElement.GetProperty("method").GetString();
            observations.Enqueue(new ObservedRequest(verb, method, sessionId, customHeader,
                headers.GetValueOrDefault("Mcp-Param-Region"), headers.GetValueOrDefault("Mcp-Protocol-Version")));
            await RespondToRpcAsync(stream, rpc.RootElement, method, cancellationToken);
        }
    }

    /// <summary>Reads the test client's request headers using case-insensitive HTTP header names.</summary>
    private static async Task<Dictionary<string, string>> ReadHeadersAsync(StreamReader reader,
        CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 } line)
        {
            var colon = line.IndexOf(':');
            headers.Add(line[..colon], line[(colon + 1)..].Trim());
        }

        return headers;
    }

    /// <summary>Reads the small ASCII fixture payload using either HTTP length or chunked framing.</summary>
    private static async Task<string> ReadBodyAsync(StreamReader reader, Dictionary<string, string> headers,
        CancellationToken cancellationToken)
    {
        const int maximumBodyCharacters = 64 * 1024;
        if (headers.TryGetValue("Content-Length", out var value))
        {
            var length = int.Parse(value, CultureInfo.InvariantCulture);
            if (length < 0 || length > maximumBodyCharacters)
            {
                throw new InvalidDataException("The fixture request exceeded its body size limit.");
            }

            return await ReadPartAsync(reader, length, cancellationToken);
        }

        if (!headers.TryGetValue("Transfer-Encoding", out var encoding) ||
            !encoding.Equals("chunked", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The fixture request did not use a supported body framing.");
        }

        var content = new StringBuilder();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            var size = int.Parse(line.Split(';', 2)[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            if (size < 0 || size > maximumBodyCharacters - content.Length)
            {
                throw new InvalidDataException("The fixture request exceeded its body size limit.");
            }

            if (size == 0)
            {
                await ReadHeadersAsync(reader, cancellationToken);
                return content.ToString();
            }

            content.Append(await ReadPartAsync(reader, size, cancellationToken));
            if (await reader.ReadLineAsync(cancellationToken) != string.Empty)
            {
                throw new InvalidDataException("A fixture request body chunk was not terminated.");
            }
        }

        throw new EndOfStreamException("The fixture request ended before the final body chunk.");
    }

    /// <summary>Reads exactly the requested number of characters or reports an incomplete frame.</summary>
    private static async Task<string> ReadPartAsync(StreamReader reader, int length, CancellationToken cancellationToken)
    {
        var buffer = new char[length];
        if (await reader.ReadBlockAsync(buffer.AsMemory(), cancellationToken) != length)
        {
            throw new EndOfStreamException("The loopback request body ended early.");
        }

        return new string(buffer);
    }

    /// <summary>Answers the legacy handshake and returns the ping result as a streamed SSE event.</summary>
    private static Task RespondToRpcAsync(Stream stream, JsonElement request, string? method, CancellationToken cancellationToken)
    {
        if (method == "notifications/initialized")
        {
            return WriteResponseAsync(stream, "202 Accepted", null, null, null, cancellationToken);
        }

        var id = request.GetProperty("id");
        object? modernResult = method switch
        {
            "server/discover" => new
            {
                resultType = "complete",
                supportedVersions = new[] { "2026-07-28" },
                capabilities = new { tools = new { } },
                ttlMs = 0,
                cacheScope = "private"
            },
            "tools/list" => new { resultType = "complete", tools = new[] { RoutingTool }, ttlMs = 0, cacheScope = "private" },
            "tools/call" => new { resultType = "complete", content = new[] { new { type = "text", text = "ok" } } },
            _ => null
        };
        if (modernResult is not null)
        {
            return WriteResponseAsync(stream, "200 OK", "application/json",
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result = modernResult }), null, cancellationToken);
        }

        if (method == "initialize")
        {
            var initialize = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id,
                result = new
                {
                    protocolVersion = "2025-11-25",
                    capabilities = new Dictionary<string, string>(),
                    serverInfo = new { name = "Loopback fixture", version = "1.0" }
                }
            });
            return WriteResponseAsync(stream, "200 OK", "application/json", initialize, SessionId, cancellationToken);
        }

        var result = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result = new Dictionary<string, string>() });
        return WriteResponseAsync(stream, "200 OK", "text/event-stream", $"id: ping-result\ndata: {result}\n\n",
            null, cancellationToken);
    }

    /// <summary>Writes one complete HTTP response and closes that request's TCP connection.</summary>
    private static async Task WriteResponseAsync(Stream stream, string status, string? contentType, string? content,
        string? sessionId, CancellationToken cancellationToken)
    {
        var response = new StringBuilder($"HTTP/1.1 {status}\r\nConnection: close\r\n");
        if (contentType is not null)
        {
            response.Append($"Content-Type: {contentType}\r\n");
        }

        if (sessionId is not null)
        {
            response.Append($"Mcp-Session-Id: {sessionId}\r\n");
        }

        var contentBytes = Encoding.UTF8.GetBytes(content ?? string.Empty);
        if (status != "204 No Content")
        {
            response.Append($"Content-Length: {contentBytes.Length}\r\n");
        }

        response.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response.ToString()), cancellationToken);
        await stream.WriteAsync(contentBytes, cancellationToken);
    }

    /// <summary>Contains the request behavior asserted by the integration test.</summary>
    /// <param name="Verb">The HTTP method.</param>
    /// <param name="Method">The JSON-RPC method if the request has an envelope.</param>
    /// <param name="SessionId">The session identifier received by the fixture.</param>
    /// <param name="CustomHeader">The custom test header received by the fixture.</param>
    /// <param name="RoutingParameter">The schema-derived routing parameter, when applicable.</param>
    /// <param name="ProtocolVersion">The per-request protocol version, when applicable.</param>
    private sealed record ObservedRequest(string Verb, string? Method, string? SessionId, string? CustomHeader,
        string? RoutingParameter = null, string? ProtocolVersion = null);
}
