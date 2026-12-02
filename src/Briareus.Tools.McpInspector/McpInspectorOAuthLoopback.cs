using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ModelContextProtocol.Authentication;

namespace Briareus.Tools.McpInspector;

/// <summary>Receives the SDK authorization response on an IPv4 loopback address for one Inspector connection.</summary>
internal sealed class McpInspectorOAuthLoopback : IDisposable
{
    private const string RedirectPath = "/briareus/mcp/oauth";
    private const int MaximumRequestLength = 16 * 1024;
    private readonly TcpListener _listener;

    /// <summary>Reserves an IPv4 loopback port before the SDK prepares its authorization URI.</summary>
    internal McpInspectorOAuthLoopback(int port)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start(8);
        RedirectUri = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{RedirectPath}");
    }

    /// <summary>Gets the loopback redirect URI used for OAuth registration and sign-in.</summary>
    internal Uri RedirectUri { get; }

    /// <summary>Releases the callback listener when its MCP connection is closed.</summary>
    public void Dispose() => _listener.Stop();

    /// <summary>Opens the configured system browser and accepts only the matching OAuth authorization response.</summary>
    internal async Task<AuthorizationResult?> AuthorizeAsync(AuthorizationCallbackContext context, Uri trustedIssuer,
        CancellationToken cancellationToken)
    {
        if (context.RedirectUri != RedirectUri || !McpInspectorHttpTransport.HasTrustedOrigin(context.AuthorizationUri, trustedIssuer) ||
            !ReadParameters(context.AuthorizationUri.Query).TryGetValue("state", out var expectedState))
        {
            throw new InvalidOperationException("The OAuth sign-in URI does not match the approved issuer or loopback redirect.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var browser = Process.Start(new ProcessStartInfo
        {
            FileName = context.AuthorizationUri.AbsoluteUri,
            UseShellExecute = true
        });

        while (true)
        {
            using var client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(2));
            using var stream = client.GetStream();
            try
            {
                var target = await ReadRequestTargetAsync(stream, deadline.Token).ConfigureAwait(false);
                var result = ParseCallback(target, expectedState);
                await ReplyAsync(stream, result is not null, deadline.Token).ConfigureAwait(false);
                if (result is not null)
                {
                    return result.Code is not null ? result : null;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // An incomplete local request must not prevent the browser from reaching the callback.
            }
            catch (IOException) when (!cancellationToken.IsCancellationRequested)
            {
                // The browser may abandon speculative or favicon requests; wait for the actual callback.
            }
        }
    }

    /// <summary>Validates the callback route and state while preserving the SDK's issuer check.</summary>
    internal static AuthorizationResult? ParseCallback(string? target, string expectedState)
    {
        if (target is null || !target.StartsWith(RedirectPath + "?", StringComparison.Ordinal) ||
            target.Contains('#') || expectedState.Length == 0)
        {
            return null;
        }

        var values = ReadParameters(target[(RedirectPath.Length + 1)..]);
        if (!values.TryGetValue("state", out var state) || !StringComparer.Ordinal.Equals(state, expectedState))
        {
            return null;
        }

        if (values.TryGetValue("code", out var code) && !string.IsNullOrWhiteSpace(code) && !values.ContainsKey("error"))
        {
            return new AuthorizationResult { Code = code, State = state, Iss = values.GetValueOrDefault("iss") };
        }

        return values.ContainsKey("error") && !values.ContainsKey("code")
            ? new AuthorizationResult { Code = null, State = state, Iss = values.GetValueOrDefault("iss") }
            : null;
    }

    /// <summary>Reads a bounded request header and returns the target of a loopback GET.</summary>
    private static async Task<string?> ReadRequestTargetAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var request = new byte[MaximumRequestLength];
        int total = 0;
        while (total < request.Length)
        {
            int added = await stream.ReadAsync(request.AsMemory(total), cancellationToken).ConfigureAwait(false);
            if (added == 0)
            {
                return null;
            }

            total += added;
            if (request.AsSpan(0, total).IndexOf("\r\n\r\n"u8) >= 0)
            {
                var firstLineLength = request.AsSpan(0, total).IndexOf("\r\n"u8);
                string[] firstLine = Encoding.ASCII.GetString(request, 0, firstLineLength).Split(' ');
                return firstLine.Length == 3 && firstLine[0] == "GET" && firstLine[2] is "HTTP/1.1" or "HTTP/1.0"
                    ? firstLine[1] : null;
            }
        }

        return null;
    }

    /// <summary>Decodes OAuth query parameters and rejects ambiguous duplicate names.</summary>
    private static Dictionary<string, string> ReadParameters(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = pair.IndexOf('=');
            if (separator < 1 || !result.TryAdd(WebUtility.UrlDecode(pair[..separator]), WebUtility.UrlDecode(pair[(separator + 1)..])))
            {
                return new(StringComparer.Ordinal);
            }
        }

        return result;
    }

    /// <summary>Returns a static, non-cacheable page without echoing the authorization code or URL.</summary>
    private static async Task ReplyAsync(NetworkStream stream, bool accepted, CancellationToken cancellationToken)
    {
        var body = accepted ? "Return to Briareus to complete sign-in." : "This is not the Briareus OAuth callback.";
        var status = accepted ? "200 OK" : "400 Bad Request";
        var response = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\n" +
            $"Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\nContent-Length: {body.Length}\r\n\r\n{body}");
        await stream.WriteAsync(response, cancellationToken).ConfigureAwait(false);
    }
}
