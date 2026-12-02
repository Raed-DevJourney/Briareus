using System.Net.Http;
using System.Text.Json;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;

namespace Briareus.Tools.McpInspector;

/// <summary>Configures HTTP for the approved MCP origin and records nonsensitive transport details.</summary>
internal static class McpInspectorHttpTransport
{
    private static readonly HashSet<string> ReservedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Accept", "Connection", "Content-Length", "Content-Type", "Cookie2", "Expect", "Host",
        "Keep-Alive", "Last-Event-ID", "Proxy-Authorization", "Proxy-Connection", "TE", "Trailer",
        "Transfer-Encoding", "Upgrade"
    };

    /// <summary>Creates an SDK HTTP transport and returns the HTTP client to its session owner.</summary>
    internal static (IClientTransport Transport, HttpClient Client, IDisposable? OAuthListener) Create(McpInspectorTarget target,
        McpInspectorTransportTrace trace)
    {
        if (!Uri.TryCreate(target.Address, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme is not ("http" or "https") || endpoint.Host.Length == 0 ||
            endpoint.UserInfo.Length != 0 || endpoint.Fragment.Length != 0)
        {
            throw new ArgumentException("Enter an absolute HTTP or HTTPS endpoint without credentials or a fragment.");
        }

        var headers = ValidateHeaders(target.Headers);
        if (endpoint.Scheme == "http" && !endpoint.IsLoopback && (headers.Count != 0 || target.OAuth is not null))
        {
            throw new ArgumentException("Use HTTPS for a remote MCP endpoint when supplying custom headers or using OAuth.");
        }

        if (target.OAuth is not null && headers.ContainsKey("Authorization"))
        {
            throw new ArgumentException("Choose browser OAuth or a custom Authorization header before connecting.");
        }

        var mode = target.Transport switch
        {
            McpInspectorTransport.StreamableHttp => HttpTransportMode.StreamableHttp,
            McpInspectorTransport.LegacySse => HttpTransportMode.Sse,
            _ => throw new ArgumentOutOfRangeException(nameof(target), "Unknown MCP HTTP transport.")
        };
        var issuer = target.OAuth?.TrustedIssuer;
        if (issuer is not null && (!HasTrustedOrigin(issuer, issuer) || issuer.Query.Length != 0 || issuer.Fragment.Length != 0))
        {
            throw new ArgumentException("The trusted OAuth issuer must be an HTTPS URI, or HTTP on loopback, without a query or fragment.");
        }

        var handler = new OriginHandler(endpoint, issuer, target.Timeout, trace)
        {
            InnerHandler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = target.Timeout,
                MaxResponseHeadersLength = 64
            }
        };
        var httpClient = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        McpInspectorOAuthLoopback? listener = null;
        try
        {
            if (target.OAuth is { } oauth)
            {
                listener = new McpInspectorOAuthLoopback(oauth.RedirectPort);
            }

            var options = new HttpClientTransportOptions
            {
                Endpoint = endpoint,
                Name = mode == HttpTransportMode.Sse ? "Legacy SSE" : "Streamable HTTP",
                TransportMode = mode,
                ConnectionTimeout = target.Timeout,
                AdditionalHeaders = headers,
                OAuth = listener is null ? null : CreateOAuthOptions(endpoint, target.OAuth!, listener)
            };
            return (new HttpClientTransport(options, httpClient, trace, ownsHttpClient: false), httpClient, listener);
        }
        catch
        {
            httpClient.Dispose();
            listener?.Dispose();
            throw;
        }
    }

    /// <summary>Delegates discovery, PKCE, state, issuer validation, and token lifetime to the MCP SDK.</summary>
    private static ClientOAuthOptions CreateOAuthOptions(Uri endpoint, McpInspectorOAuthConfiguration settings,
        McpInspectorOAuthLoopback listener)
    {
        var trustedOrigin = settings.TrustedIssuer ?? endpoint;
        return new ClientOAuthOptions
        {
            ClientId = settings.ClientId,
            ClientSecret = settings.ClientSecret,
            ClientMetadataDocumentUri = settings.MetadataDocument,
            RedirectUri = listener.RedirectUri,
            Scopes = settings.Scopes.Count == 0 ? null : [.. settings.Scopes],
            AuthServerSelector = servers => servers.FirstOrDefault(server =>
                HasTrustedOrigin(server, trustedOrigin) &&
                (settings.TrustedIssuer is null || server == settings.TrustedIssuer)),
            AuthorizationCallbackHandler = (context, token) => listener.AuthorizeAsync(context, trustedOrigin, token),
            DynamicClientRegistration = new() { ClientName = "Briareus MCP Inspector", ApplicationType = "native" }
        };
    }

    /// <summary>Checks the origin of an approved authorization or browser endpoint with an HTTPS-or-loopback floor.</summary>
    internal static bool HasTrustedOrigin(Uri location, Uri trustedOrigin) =>
        location.IsAbsoluteUri && location.UserInfo.Length == 0 &&
        (location.Scheme == Uri.UriSchemeHttps || (location.Scheme == Uri.UriSchemeHttp && location.IsLoopback)) &&
        IsSameOrigin(location, trustedOrigin);

    /// <summary>Compares parsed origin components without accepting user information.</summary>
    private static bool IsSameOrigin(Uri location, Uri expected) =>
        string.Equals(location.Scheme, expected.Scheme, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(location.IdnHost, expected.IdnHost, StringComparison.OrdinalIgnoreCase) &&
        location.Port == expected.Port;

    /// <summary>Accepts user headers while keeping routing, framing, and negotiation headers under SDK control.</summary>
    private static Dictionary<string, string> ValidateHeaders(IReadOnlyDictionary<string, string> source)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var probe = new HttpRequestMessage();
        foreach (var (name, value) in source)
        {
            if (ReservedHeaders.Contains(name) || name.StartsWith("Mcp-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"The '{name}' header is managed by the transport.");
            }

            if (name.Length > 128 || value.Length > 8192 || value.Any(character => char.IsControl(character) && character != '\t') ||
                !probe.Headers.TryAddWithoutValidation(name, value) || !result.TryAdd(name, value))
            {
                throw new ArgumentException("Custom HTTP headers must have unique HTTP header names and valid values.");
            }
        }

        return result;
    }

    /// <summary>Prevents legacy SSE from forwarding requests or credentials to another origin.</summary>
    private sealed class OriginHandler(Uri endpoint, Uri? approvedIssuer, TimeSpan headerTimeout, McpInspectorTransportTrace trace)
        : DelegatingHandler
    {
        /// <summary>Verifies the origin and captures status and protocol header presence.</summary>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri is not { IsAbsoluteUri: true } uri || uri.UserInfo.Length != 0)
            {
                throw new HttpRequestException("The request had an invalid MCP or OAuth endpoint.");
            }

            if (!IsSameOrigin(uri, endpoint) &&
                (approvedIssuer is null || !HasTrustedOrigin(uri, approvedIssuer) ||
                    !await IsOAuthRequestAsync(request, cancellationToken).ConfigureAwait(false)))
            {
                throw new HttpRequestException("The endpoint advertised a different HTTP origin. Review the trusted OAuth issuer in the connection settings.");
            }

            var details = new List<string>();
            if (request.Headers.Contains("Last-Event-ID"))
            {
                details.Add("Resuming from a previous SSE event");
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var timeout = request.Method == HttpMethod.Delete && headerTimeout > TimeSpan.FromSeconds(5)
                ? TimeSpan.FromSeconds(5) : headerTimeout;
            deadline.CancelAfter(timeout);
            HttpResponseMessage response;
            try
            {
                response = await base.SendAsync(request, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                throw new TimeoutException($"MCP HTTP {request.Method.Method} timed out while waiting for response headers.");
            }
            if (response.Headers.Contains("Mcp-Session-Id"))
            {
                details.Add("MCP session identifier present");
            }

            if (response.Content.Headers.ContentType?.MediaType is { } contentType)
            {
                details.Add(contentType);
            }

            trace.Record("HTTP", $"{request.Method.Method} {(int)response.StatusCode}",
                details.Count == 0 ? null : string.Join(" • ", details));
            return response;
        }

        /// <summary>Limits approved cross-origin traffic to OAuth metadata and form/token requests.</summary>
        private static async Task<bool> IsOAuthRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Headers.Any(header => header.Key.StartsWith("Mcp-", StringComparison.OrdinalIgnoreCase)) ||
                request.Headers.Accept.Any(value => value.MediaType == "text/event-stream") ||
                request.Headers.Authorization?.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) == true)
            {
                return false;
            }

            if (request.Method == HttpMethod.Get && request.Content is null)
            {
                return request.RequestUri?.AbsolutePath.StartsWith("/.well-known/", StringComparison.Ordinal) == true;
            }

            if (request.Method != HttpMethod.Post || request.Content is null)
            {
                return false;
            }

            if (request.Content is FormUrlEncodedContent)
            {
                return true;
            }

            if (request.Content is not ByteArrayContent body || body.Headers.ContentLength is not (> 0 and <= 16_384) ||
                body.Headers.ContentType?.MediaType != "application/json")
            {
                return false;
            }

            using var document = JsonDocument.Parse(await body.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false));
            return document.RootElement is { ValueKind: JsonValueKind.Object } root &&
                !root.TryGetProperty("jsonrpc", out _) &&
                root.TryGetProperty("client_name", out var name) && name.ValueKind == JsonValueKind.String &&
                name.GetString() == "Briareus MCP Inspector" && root.TryGetProperty("redirect_uris", out var redirects) &&
                redirects.ValueKind == JsonValueKind.Array;
        }
    }
}
