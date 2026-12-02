using ModelContextProtocol.Protocol;

namespace Briareus.Tools.McpInspector;

/// <summary>Specifies how the inspector reaches a configured MCP server.</summary>
internal enum McpInspectorTransport
{
    /// <summary>Manages an explicitly selected process using redirected standard streams.</summary>
    StandardIo,

    /// <summary>Uses an MCP Streamable HTTP endpoint.</summary>
    StreamableHttp,

    /// <summary>Uses the historical separate SSE and HTTP POST endpoints.</summary>
    LegacySse
}

/// <summary>Selects the protocol compatibility mode for a connection.</summary>
internal enum McpInspectorEra
{
    /// <summary>Negotiates a compatible protocol revision.</summary>
    Automatic,

    /// <summary>Uses the initialization handshake protocol.</summary>
    Legacy,

    /// <summary>Uses the per-request metadata protocol.</summary>
    Modern
}

/// <summary>Contains ephemeral connection settings approved by the operator.</summary>
/// <param name="Transport">The server transport.</param>
/// <param name="Address">The executable path for stdio or the service URL for HTTP.</param>
/// <param name="Arguments">A list of individual process arguments.</param>
/// <param name="WorkingDirectory">The optional process working directory.</param>
/// <param name="Environment">Environment variables specific to the launched process.</param>
/// <param name="Headers">Headers to attach to the chosen HTTP server.</param>
/// <param name="Era">The protocol compatibility selection.</param>
/// <param name="Timeout">The maximum time allowed per operation.</param>
/// <param name="OAuth">The optional interactive authentication settings for an HTTP connection.</param>
internal sealed record McpInspectorTarget(McpInspectorTransport Transport, string Address, IReadOnlyList<string> Arguments,
    string? WorkingDirectory, IReadOnlyDictionary<string, string> Environment, IReadOnlyDictionary<string, string> Headers,
    McpInspectorEra Era, TimeSpan Timeout, McpInspectorOAuthConfiguration? OAuth = null);

/// <summary>Contains connection-only values for the SDK-managed OAuth authorization code flow.</summary>
/// <param name="TrustedIssuer">An explicitly approved foreign authorization issuer, if required.</param>
/// <param name="ClientId">The optional client ID from the provider's registration.</param>
/// <param name="ClientSecret">The optional client secret configured with the issuer.</param>
/// <param name="MetadataDocument">The optional public HTTPS Client ID Metadata Document URI.</param>
/// <param name="Scopes">Optional scope hints used when the server supplies none.</param>
/// <param name="RedirectPort">The registered loopback port, or zero for an available port.</param>
internal sealed record McpInspectorOAuthConfiguration(Uri? TrustedIssuer, string? ClientId,
    string? ClientSecret, Uri? MetadataDocument, IReadOnlyList<string> Scopes, int RedirectPort);

/// <summary>Contains explicitly enabled client capability simulations.</summary>
/// <param name="Roots">The roots the server may ask the inspector to list.</param>
/// <param name="EnableRoots">Whether to advertise roots support.</param>
/// <param name="MockSamplingText">The optional deterministic sampling response.</param>
/// <param name="DeclineElicitation">Whether to advertise elicitation and decline its requests.</param>
/// <param name="ReviewElicitation">An optional callback for user-reviewed form elicitation.</param>
internal sealed record McpInspectorOptions(IReadOnlyList<McpInspectorRoot> Roots, bool EnableRoots,
    string? MockSamplingText, bool DeclineElicitation,
    Func<ElicitRequestParams?, CancellationToken, ValueTask<ElicitResult>>? ReviewElicitation = null);

/// <summary>Represents one explicitly configured root URI.</summary>
/// <param name="Uri">The root URI.</param>
/// <param name="Name">An optional display name.</param>
internal sealed record McpInspectorRoot(string Uri, string? Name);

/// <summary>Contains one event captured at the MCP transport boundary.</summary>
/// <param name="Timestamp">The local capture time.</param>
/// <param name="Direction">The direction or diagnostic source.</param>
/// <param name="Payload">The incoming frame or process diagnostic.</param>
/// <param name="TransportDetails">Optional non-secret transport metadata.</param>
internal sealed record McpInspectorWireEvent(DateTimeOffset Timestamp, string Direction, string Payload,
    string? TransportDetails = null);

/// <summary>Contains the bounded, redacted details of one inspector event.</summary>
/// <param name="Timestamp">The local capture time.</param>
/// <param name="Direction">The direction or diagnostic source.</param>
/// <param name="Kind">The JSON-RPC envelope type or diagnostic category.</param>
/// <param name="Method">The method if available.</param>
/// <param name="Id">The JSON-RPC request identifier if present.</param>
/// <param name="LatencyMilliseconds">Observed round-trip duration for a correlated reply.</param>
/// <param name="ByteCount">The UTF-8 byte count before trace redaction.</param>
/// <param name="Payload">The redacted body or process message.</param>
/// <param name="Details">Optional redacted transport metadata.</param>
/// <param name="Issue">An envelope or correlation issue.</param>
internal sealed record McpInspectorTraceEntry(DateTimeOffset Timestamp, string Direction, string Kind, string Method,
    string? Id, double? LatencyMilliseconds, int ByteCount, string Payload, string? Details, string? Issue);
