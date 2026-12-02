using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Briareus.Tools.McpInspector;

/// <summary>Owns the MCP client and issues explicitly requested JSON-RPC operations.</summary>
internal sealed class McpInspectorSession : IAsyncDisposable
{
    private const string LegacySseVersion = "2024-11-05";
    private const string LegacyVersion = "2025-11-25";
    private const string ModernVersion = "2026-07-28";

    private readonly McpClient _client;
    private readonly HttpClient? _httpClient;
    private readonly IDisposable? _transportAccess;
    private readonly TimeSpan _timeout;
    private readonly McpInspectorTarget _target;
    private readonly McpInspectorTransportTrace _trace;
    private McpInspectorSubscription? _subscription;
    private int _disposed;

    /// <summary>Stores the negotiated client and its session metadata.</summary>
    private McpInspectorSession(McpClient client, HttpClient? httpClient, IDisposable? transportAccess,
        McpInspectorTarget target, McpInspectorTransportTrace trace)
    {
        _client = client;
        _httpClient = httpClient;
        _transportAccess = transportAccess;
        _timeout = target.Timeout;
        _target = target;
        _trace = trace;
        Information = JsonSerializer.SerializeToElement(new
        {
            protocolVersion = client.NegotiatedProtocolVersion,
            serverInfo = client.ServerInfo,
            capabilities = client.ServerCapabilities,
            instructions = client.ServerInstructions,
            transport = target.Transport.ToString()
        }, McpJsonUtilities.DefaultOptions);
    }

    /// <summary>Gets the server information and capabilities negotiated during connection.</summary>
    internal JsonElement Information { get; }

    /// <summary>Gets the negotiated SDK client for opt-in Inspector extensions.</summary>
    internal McpClient Client => _client;

    /// <summary>Gets whether the connection uses request-scoped protocol metadata.</summary>
    internal bool IsModern => StringComparer.Ordinal.Compare(_client.NegotiatedProtocolVersion, ModernVersion) >= 0;

    /// <summary>Gets whether the selected endpoint has an open subscription stream.</summary>
    internal bool HasModernSubscription => _subscription?.IsActive == true;

    /// <summary>Connects to the selected target and negotiates the selected MCP protocol.</summary>
    internal static async Task<McpInspectorSession> ConnectAsync(McpInspectorTarget target, McpInspectorOptions options,
        Action<McpInspectorWireEvent> capture, CancellationToken cancellationToken)
    {
        if (target.Timeout < TimeSpan.FromSeconds(1) || target.Timeout > TimeSpan.FromMinutes(5))
        {
            throw new ArgumentOutOfRangeException(nameof(target), "The timeout must be between one and 300 seconds.");
        }

        var trace = new McpInspectorTransportTrace(capture);
        var connectLimit = target.OAuth is not null && target.Timeout < TimeSpan.FromMinutes(2)
            ? TimeSpan.FromMinutes(2) : target.Timeout;
        using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectTimeout.CancelAfter(connectLimit);
        var clientOptions = new McpClientOptions
        {
            ClientInfo = new Implementation { Name = "Briareus MCP Inspector", Version = "1.0.0" },
            Capabilities = options.DeclineElicitation || options.ReviewElicitation is not null ? new ClientCapabilities
            {
                Elicitation = new ElicitationCapability { Form = new(), Url = options.ReviewElicitation is null ? new() : null }
            } : null,
            ProtocolVersion = GetProtocolVersion(target),
            InitializationTimeout = connectLimit,
            DiscoverProbeTimeout = TimeSpan.FromTicks(Math.Min(TimeSpan.FromSeconds(5).Ticks, target.Timeout.Ticks / 2)),
            Handlers = CreateHandlers(options)
        };
        IClientTransport transport;
        HttpClient? httpClient = null;
        IDisposable? transportAccess = null;
        if (target.Transport == McpInspectorTransport.StandardIo)
        {
            transport = new McpInspectorProcessTransport(target, trace);
        }
        else
        {
            (transport, httpClient, transportAccess) = McpInspectorHttpTransport.Create(target, trace);
        }

        McpClient? client = null;
        try
        {
            transport = new McpInspectorTracedTransport(transport, trace,
                captureIncoming: target.Transport != McpInspectorTransport.StandardIo);
            client = await McpClient.CreateAsync(transport, clientOptions, trace, connectTimeout.Token)
                .ConfigureAwait(false);
            return new McpInspectorSession(client, httpClient, transportAccess, target, trace);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await DisposeConnectionAsync(client, httpClient, transportAccess).ConfigureAwait(false);
            throw new TimeoutException("The MCP connection timed out.");
        }
        catch
        {
            await DisposeConnectionAsync(client, httpClient, transportAccess).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Registers discovered tool definitions for the SDK's schema-derived HTTP headers.</summary>
    internal void CacheDiscoveredTools(IEnumerable<McpInspectorItem> tools)
    {
        if (!IsModern || _target.Transport != McpInspectorTransport.StreamableHttp)
        {
            return;
        }

        _client.ClearKnownTools();
        foreach (var item in tools)
        {
            try
            {
                CacheToolForRouting(item);
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException)
            {
                _trace.Record("Diagnostic", "A tool definition could not be registered for MCP routing headers.");
            }
        }
    }

    /// <summary>Lets the SDK validate the exact selected tool before applying any schema-derived routing headers.</summary>
    internal void CacheToolForRouting(McpInspectorItem tool)
    {
        if (IsModern && _target.Transport == McpInspectorTransport.StreamableHttp && tool.InputSchema is { } &&
            tool.Definition.Deserialize<Tool>(McpJsonUtilities.DefaultOptions) is { } definition)
        {
            _client.AddKnownTools([definition]);
        }
    }

    /// <summary>Opens a long-lived modern subscription and returns the server's acknowledged filter.</summary>
    internal async Task<SubscriptionsListenNotifications> StartSubscriptionAsync(SubscriptionsListenNotifications filter,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        if (!IsModern)
        {
            throw new NotSupportedException("This server uses the legacy MCP subscription mechanism.");
        }

        if (HasModernSubscription)
        {
            throw new InvalidOperationException("Stop the current subscription before starting another.");
        }

        await StopSubscriptionAsync().ConfigureAwait(false);
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        var subscription = new McpInspectorSubscription(_client, filter, _trace);
        _subscription = subscription;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            return await subscription.AcknowledgeAsync(_timeout, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await StopSubscriptionAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Stops the modern stream and cancels its request on the current transport.</summary>
    internal async Task StopSubscriptionAsync()
    {
        var subscription = Interlocked.Exchange(ref _subscription, null);
        if (subscription is not null)
        {
            await subscription.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Sends a JSON-RPC request, including ping, and returns its result.</summary>
    internal async Task<JsonElement> RequestAsync(string method, JsonElement? parameters, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        using var operationTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        operationTimeout.CancelAfter(_timeout);
        try
        {
            var request = new JsonRpcRequest { Method = method, Params = ParseParameters(parameters) };
            if (IsModern && request.Params is JsonObject args && args["_meta"] is JsonObject metadata &&
                metadata.TryGetPropertyValue(MetaKeys.LogLevel, out var logLevel))
            {
                if (logLevel is not JsonValue value || !value.TryGetValue<string>(out string? level) || level is null)
                {
                    throw new ArgumentException("The MCP request log level must be a string.");
                }

                request.Context = new JsonRpcMessageContext
                {
                    Items = new Dictionary<string, object?>
                    {
                        [McpInspectorTracedTransport.RequestedLogLevelKey] = McpInspectorActions.ReadLogLevel(level)
                    }
                };
            }

            var response = await _client.SendRequestAsync(request, operationTimeout.Token).ConfigureAwait(false);
            return JsonSerializer.SerializeToElement(response.Result, McpJsonUtilities.DefaultOptions);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested &&
            operationTimeout.IsCancellationRequested)
        {
            throw new TimeoutException($"The MCP request '{method}' timed out.");
        }
    }

    /// <summary>Sends a JSON-RPC notification without waiting for a reply.</summary>
    internal async Task NotifyAsync(string method, JsonElement? parameters, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        using var operationTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        operationTimeout.CancelAfter(_timeout);
        try
        {
            var notification = new JsonRpcNotification { Method = method, Params = ParseParameters(parameters) };
            await _client.SendMessageAsync(notification, operationTimeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested &&
            operationTimeout.IsCancellationRequested)
        {
            throw new TimeoutException($"The MCP notification '{method}' timed out.");
        }
    }

    /// <summary>Closes the protocol session before releasing the HTTP client it may still need.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            try
            {
                await StopSubscriptionAsync().ConfigureAwait(false);
            }
            finally
            {
                await DisposeConnectionAsync(_client, _httpClient, _transportAccess).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Chooses the protocol revision or allows the SDK to negotiate it.</summary>
    private static string? GetProtocolVersion(McpInspectorTarget target) => target.Era switch
    {
        McpInspectorEra.Modern => ModernVersion,
        McpInspectorEra.Legacy or McpInspectorEra.Automatic when target.Transport == McpInspectorTransport.LegacySse
            => LegacySseVersion,
        McpInspectorEra.Legacy => LegacyVersion,
        McpInspectorEra.Automatic => null,
        _ => throw new ArgumentOutOfRangeException(nameof(target), "Unknown MCP protocol compatibility mode.")
    };

    /// <summary>Creates handlers only for capabilities the operator has enabled.</summary>
    private static McpClientHandlers CreateHandlers(McpInspectorOptions options)
    {
        var handlers = new McpClientHandlers();
        // The SDK retains these callbacks for legacy servers and for input-required continuations.
#pragma warning disable MCP9005
        if (options.EnableRoots)
        {
            var roots = options.Roots.Select(CreateRoot).ToArray();
            handlers.RootsHandler = (_, token) =>
            {
                token.ThrowIfCancellationRequested();
                return ValueTask.FromResult(new ListRootsResult { Roots = roots });
            };
        }

        if (options.MockSamplingText is { } mockText)
        {
            handlers.SamplingHandler = (_, _, token) =>
            {
                token.ThrowIfCancellationRequested();
                return ValueTask.FromResult(new CreateMessageResult
                {
                    Content = [new TextContentBlock { Text = mockText }],
                    Model = "briareus-mock",
                    StopReason = "endTurn",
                    Role = Role.Assistant
                });
            };
        }
#pragma warning restore MCP9005

        if (options.ReviewElicitation is { } review)
        {
            handlers.ElicitationHandler = (request, token) => review(request, token);
        }
        else if (options.DeclineElicitation)
        {
            handlers.ElicitationHandler = (_, token) =>
            {
                token.ThrowIfCancellationRequested();
                return ValueTask.FromResult(new ElicitResult { Action = "decline" });
            };
        }

        return handlers;
    }

    // This protocol type is also used for the legacy roots callback.
#pragma warning disable MCP9005
    /// <summary>Validates a user-provided root without accessing its contents.</summary>
    private static Root CreateRoot(McpInspectorRoot root)
    {
        if (!Uri.TryCreate(root.Uri, UriKind.Absolute, out var uri) || !uri.IsFile ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new ArgumentException("MCP roots must be absolute file URIs.");
        }

        return new Root { Uri = uri.AbsoluteUri, Name = root.Name };
    }
#pragma warning restore MCP9005

    /// <summary>Converts optional editable parameters to the SDK JSON DOM.</summary>
    private static JsonNode? ParseParameters(JsonElement? parameters) =>
        parameters is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } value
            ? JsonNode.Parse(value.GetRawText())
            : null;

    /// <summary>Closes both connection owners even if the MCP close fails.</summary>
    private static async ValueTask DisposeConnectionAsync(McpClient? client, HttpClient? httpClient, IDisposable? transportAccess)
    {
        try
        {
            if (client is not null)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            httpClient?.Dispose();
            transportAccess?.Dispose();
        }
    }
}
