using System.Text.Json;

namespace Briareus.McpFixture;

/// <summary>Serves deterministic MCP responses over stdio for integration tests.</summary>
internal static class Program
{
    private const string LegacyVersion = "2025-11-25";
    private const string ModernVersion = "2026-07-28";
    private static readonly object ServerInfo = new { name = "Briareus MCP fixture", version = "1.0.0" };
    private static readonly object Capabilities = new { tools = new { } };
    private static readonly object ModernCapabilities = new { tools = new { listChanged = true }, resources = new { subscribe = true } };
    private static readonly JsonElement EchoSchema = JsonSerializer.Deserialize<JsonElement>(
        """
        {"type":"object","properties":{"message":{"type":"string"}},"required":["message"]}
        """);
    private static readonly JsonElement EmptySchema = JsonSerializer.Deserialize<JsonElement>(
        """
        {"type":"object"}
        """);

    /// <summary>Reads one request per line until the inspector closes the process input.</summary>
    public static async Task Main(string[] arguments)
    {
        var modern = arguments.Contains("--modern", StringComparer.Ordinal);
        Console.Error.WriteLine("Briareus MCP fixture ready");
        while (await Console.In.ReadLineAsync() is { } line)
        {
            using var request = JsonDocument.Parse(line);
            var message = request.RootElement;
            var method = message.GetProperty("method").GetString();
            if (!message.TryGetProperty("id", out var id))
            {
                continue;
            }

            message.TryGetProperty("params", out var parameters);
            if (modern && method == "subscriptions/listen")
            {
                await WriteSubscriptionEventsAsync(id, parameters);
                continue;
            }

            var result = CreateResult(method, parameters, modern);
            object response = result is null
                ? new { jsonrpc = "2.0", id, error = new { code = -32601, message = "Method not found" } }
                : new { jsonrpc = "2.0", id, result };
            await Console.Out.WriteLineAsync(JsonSerializer.Serialize(response));
        }

        var shutdownMarker = Array.IndexOf(arguments, "--shutdown-marker");
        if (shutdownMarker >= 0 && shutdownMarker + 1 < arguments.Length)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(400));
            await File.WriteAllTextAsync(arguments[shutdownMarker + 1], "stdin closed");
        }
    }

    /// <summary>Writes the acknowledgement and one fixture change without completing the listen request.</summary>
    private static async Task WriteSubscriptionEventsAsync(JsonElement id, JsonElement parameters)
    {
        var meta = new Dictionary<string, JsonElement> { ["io.modelcontextprotocol/subscriptionId"] = id };
        await Console.Out.WriteLineAsync(JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            method = "notifications/subscriptions/acknowledged",
            @params = new { _meta = meta, notifications = parameters.GetProperty("notifications") }
        }));
        await Console.Out.WriteLineAsync(JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            method = "notifications/tools/list_changed",
            @params = new { _meta = meta }
        }));
    }

    /// <summary>Returns the fixture result for a supported method.</summary>
    private static object? CreateResult(string? method, JsonElement parameters, bool modern) => method switch
    {
        "server/discover" when modern => new
        {
            supportedVersions = new[] { ModernVersion },
            capabilities = ModernCapabilities,
            _meta = new Dictionary<string, object> { ["io.modelcontextprotocol/serverInfo"] = ServerInfo }
        },
        "initialize" when !modern => new
        {
            protocolVersion = LegacyVersion,
            serverInfo = ServerInfo,
            capabilities = Capabilities
        },
        "ping" when !modern => new { },
        "tools/call" when modern && parameters.GetProperty("name").GetString() == "elicitation_fixture" =>
            CreateElicitationResult(parameters),
        "tools/list" when parameters.ValueKind == JsonValueKind.Object &&
                          parameters.TryGetProperty("cursor", out _) =>
            new { tools = new[] { new { name = "fixture_status", inputSchema = EmptySchema } } },
        "tools/list" => new { tools = new[] { new { name = "echo", inputSchema = EchoSchema } }, nextCursor = "page-2" },
        "tools/call" when parameters.GetProperty("name").GetString() == "echo" => new
        {
            content = new[] { new { type = "text", text = parameters.GetProperty("arguments").GetProperty("message") } },
            isError = false
        },
        _ => null
    };

    /// <summary>Requires one form response before completing a modern tool call.</summary>
    private static object CreateElicitationResult(JsonElement parameters)
    {
        if (parameters.TryGetProperty("inputResponses", out var replies))
        {
            var action = replies.GetProperty("confirmation").GetProperty("action").GetString();
            return new { resultType = "complete", content = new[] { new { type = "text", text = action } } };
        }

        return new
        {
            resultType = "input_required",
            requestState = "fixture-opaque-state",
            inputRequests = new
            {
                confirmation = new
                {
                    method = "elicitation/create",
                    @params = new
                    {
                        mode = "form",
                        message = "Review the synthetic fixture.",
                        requestedSchema = new
                        {
                            type = "object",
                            properties = new { label = new { type = "string" } },
                            required = new[] { "label" }
                        }
                    }
                }
            }
        };
    }
}
