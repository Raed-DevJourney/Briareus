using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Briareus.Tools.McpInspector;

/// <summary>Truncates transport observations and forwards the SDK's diagnostics to the trace.</summary>
internal sealed class McpInspectorTransportTrace(Action<McpInspectorWireEvent> capture) : ILoggerFactory
{
    internal const int MaximumCapturedCharacters = 256 * 1024;

    /// <summary>Forwards one bounded observation without allowing a UI callback to interrupt MCP.</summary>
    internal void Record(string direction, string payload, string? details = null)
    {
        if (payload.Length > MaximumCapturedCharacters)
        {
            payload = payload[..MaximumCapturedCharacters];
            details = details is null ? "Capture truncated" : $"{details} • Capture truncated";
        }

        try
        {
            capture(new McpInspectorWireEvent(DateTimeOffset.UtcNow, direction, payload, details));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(ex.GetType().Name);
        }
    }

    /// <summary>Serializes the MCP SDK envelope after decoding or before it is sent.</summary>
    internal void RecordMessage(string direction, JsonRpcMessage message)
    {
        try
        {
            Record(direction, JsonSerializer.Serialize(message, McpJsonUtilities.DefaultOptions));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            Record("Diagnostic", "The SDK message could not be serialized for the trace.");
        }
    }

    /// <summary>Supplies an independent logger for an SDK component.</summary>
    public ILogger CreateLogger(string categoryName) => new DiagnosticLogger(this, categoryName);

    /// <summary>Uses the per-session diagnostic sink for the entire SDK connection.</summary>
    public void AddProvider(ILoggerProvider provider) =>
        throw new NotSupportedException("The MCP inspector uses one diagnostic sink per connection.");

    /// <summary>Completes the diagnostic factory, which owns no disposable resources.</summary>
    public void Dispose()
    {
    }

    /// <summary>Records actionable warnings without tracing SDK request headers or environment values.</summary>
    private sealed class DiagnosticLogger(McpInspectorTransportTrace trace, string category) : ILogger
    {
        /// <summary>Uses no ambient scope for each plain diagnostic row.</summary>
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        /// <summary>Limits SDK messages to warning and error events.</summary>
        public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Warning and < LogLevel.None;

        /// <summary>Records the known diagnostic type without rendering exception data from the peer.</summary>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                trace.Record("Diagnostic", eventId.Name ?? logLevel.ToString(), category);
            }
        }
    }
}

/// <summary>Observes MCP envelopes while retaining the SDK's session transport and delivery semantics.</summary>
internal sealed class McpInspectorTracedTransport(IClientTransport source, McpInspectorTransportTrace trace,
    bool captureIncoming) : IClientTransport
{
    internal const string RequestedLogLevelKey = "Briareus.McpInspector.RequestedLogLevel";
    /// <summary>Gets the endpoint name used by the SDK for diagnostics.</summary>
    public string Name => source.Name;

    /// <summary>Connects the SDK transport and observes its message reader and writer.</summary>
    public async Task<ITransport> ConnectAsync(CancellationToken cancellationToken = default)
    {
        var transport = await source.ConnectAsync(cancellationToken).ConfigureAwait(false);
        return new TracedConnection(transport, trace, captureIncoming);
    }

    /// <summary>Proxies one connected transport and traces individual message envelopes.</summary>
    private sealed class TracedConnection : ITransport
    {
        private readonly ITransport _source;
        private readonly McpInspectorTransportTrace _trace;

        /// <summary>Wraps the received message reader without adding another message queue.</summary>
        internal TracedConnection(ITransport source, McpInspectorTransportTrace trace, bool captureIncoming)
        {
            _source = source;
            _trace = trace;
            MessageReader = new TracedReader(source, this, trace, captureIncoming);
        }

        /// <summary>Gets the underlying transport's MCP session identifier.</summary>
        public string? SessionId => _source.SessionId;

        /// <summary>Gets the SDK message reader that observes inbound envelopes.</summary>
        public ChannelReader<JsonRpcMessage> MessageReader { get; }

        /// <summary>Captures an outbound envelope and passes it to the connected transport.</summary>
        public Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
        {
            // The SDK owns reserved metadata. Its generic request path removes a log level
            // even when the operator supplied one, so restore the vetted value at the transport boundary.
            if (message is JsonRpcRequest { Params: JsonObject args } && args["_meta"] is JsonObject metadata &&
                message.Context?.Items?.TryGetValue(RequestedLogLevelKey, out var configured) == true && configured is string level)
            {
                metadata[MetaKeys.LogLevel] = level;
            }

            _trace.RecordMessage("Sent", message);
            return _source.SendMessageAsync(message, cancellationToken);
        }

        /// <summary>Closes the connected SDK transport.</summary>
        public ValueTask DisposeAsync() => _source.DisposeAsync();
    }

    /// <summary>Observes a message only when the SDK consumes it.</summary>
    private sealed class TracedReader(ITransport source, ITransport traced, McpInspectorTransportTrace trace,
        bool captureIncoming) : ChannelReader<JsonRpcMessage>
    {
        /// <summary>Gets the source reader's completion task.</summary>
        public override Task Completion => source.MessageReader.Completion;

        /// <summary>Captures a successful read and preserves the return route for replies.</summary>
        public override bool TryRead([MaybeNullWhen(false)] out JsonRpcMessage item)
        {
            if (!source.MessageReader.TryRead(out item))
            {
                return false;
            }

            if (item.Context is { } context && ReferenceEquals(context.RelatedTransport, source))
            {
                context.RelatedTransport = traced;
            }

            if (captureIncoming)
            {
                trace.RecordMessage("Received", item);
            }

            return true;
        }

        /// <summary>Waits for the underlying transport to make a message available.</summary>
        public override ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default) =>
            source.MessageReader.WaitToReadAsync(cancellationToken);
    }
}
