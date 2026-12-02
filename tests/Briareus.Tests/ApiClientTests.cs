using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Xml;
using Briareus.Tools.ApiClient;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises request composition, local drafts, response inspection, and loopback HTTP.</summary>
public sealed class ApiClientTests
{
    private static readonly ApiAuthentication NoAuthentication = new(ApiAuthenticationMode.None, string.Empty, string.Empty);

    /// <summary>Preserves ordered repeated parameters, escapes values, and omits disabled rows.</summary>
    [Fact]
    public void Build_EscapesRepeatedQueryParametersAndOmitsDisabledEntries()
    {
        var draft = CreateDraft("https://example.invalid/items?existing=a%20b") with
        {
            Method = "PURGE",
            Query = [new("tag", "spaces & more"), new("tag", "c#"), new("hidden", "value") { Enabled = false }],
            Headers = [new("Accept", "application/json"), new("X-Tenant", "local")]
        };

        using var request = ApiClientTransport.Build(draft, NoAuthentication, []);
        Assert.Equal("PURGE", request.Method.Method);
        Assert.Equal("?existing=a%20b&tag=spaces%20%26%20more&tag=c%23", request.RequestUri!.Query);
        Assert.Equal("application/json", Assert.Single(request.Headers.Accept).MediaType);
        Assert.Equal("local", Assert.Single(request.Headers.GetValues("X-Tenant")));
    }

    /// <summary>Protects cleartext remote requests from sending credentials and rejects malformed XML.</summary>
    [Fact]
    public void Build_ValidatesEndpointAndBodyWithoutMakingARequest()
    {
        var draft = CreateDraft("http://example.invalid/");
        Assert.Throws<ArgumentException>(() => ApiClientTransport.Build(draft,
            new ApiAuthentication(ApiAuthenticationMode.Bearer, string.Empty, "example-token"), []));
        Assert.Throws<ArgumentException>(() => ApiClientTransport.Build(draft with { Headers = [new("Host", "different.invalid")] },
            NoAuthentication, []));
        Assert.Throws<XmlException>(() => ApiClientTransport.Build(draft with
        {
            BodyFormat = ApiBodyFormat.Xml,
            Body = """<!DOCTYPE record [<!ENTITY e "test">]><record>&e;</record>"""
        }, NoAuthentication, []));
    }

    /// <summary>Builds the interoperable GraphQL envelope and resolves a generated variable once per request.</summary>
    [Fact]
    public async Task Build_ComposesGraphQlWithSessionVariables()
    {
        const string query = "query ($id: ID!) { item(id: $id) { name } }";
        var draft = CreateDraft("https://{{host}}/graphql") with
        {
            Method = "POST",
            BodyFormat = ApiBodyFormat.GraphQl,
            Body = query,
            GraphQlVariables = """{"id":"{{$guid}}", "again":"{{$guid}}"}"""
        };
        var resolved = ApiRequestInputs.Resolve(draft, ApiRequestInputs.ReadVariables("host=example.invalid"));
        using var request = ApiClientTransport.Build(resolved, NoAuthentication, []);
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
        var variables = body.RootElement.GetProperty("variables");

        Assert.Equal("example.invalid", request.RequestUri!.Host);
        Assert.Equal(query, body.RootElement.GetProperty("query").GetString());
        Assert.True(Guid.TryParse(variables.GetProperty("id").GetString(), out _));
        Assert.Equal(variables.GetProperty("id").GetString(), variables.GetProperty("again").GetString());
    }

    /// <summary>Saves a compatible, readable draft without including credentials or losing row states.</summary>
    [Fact]
    public async Task DraftFile_RoundTripsReferencesAndRejectsLiteralCredentials()
    {
        var folder = Directory.CreateTempSubdirectory("BriareusApiDraft-");
        var path = Path.Combine(folder.FullName, "sample.json");
        try
        {
            var draft = CreateDraft("https://example.invalid/items?access_token={{token}}") with
            {
                Headers = [new("X-Api-Key", "{{key}}"), new("X-Disabled", "literal sample") { Enabled = false }],
                Query = [new("filter", "active")]
            };

            await ApiDraftFile.SaveAsync(path, draft, CancellationToken.None);
            var text = await File.ReadAllTextAsync(path);
            var saved = await ApiDraftFile.OpenAsync(path, CancellationToken.None);
            Assert.Contains("\"version\": 1", text, StringComparison.Ordinal);
            Assert.Equal(draft.Url, saved.Url);
            Assert.False(saved.Headers[1].Enabled);
            Assert.Equal("{{key}}", saved.Headers[0].Value);
            await Assert.ThrowsAsync<InvalidDataException>(() => ApiDraftFile.SaveAsync(path,
                draft with { Headers = [new("Authorization", "Bearer forbidden-literal")] }, CancellationToken.None));
            Assert.Equal(text, await File.ReadAllTextAsync(path));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            folder.Delete();
        }
    }

    /// <summary>Shows structured responses and checks status, elapsed time, and escaped JSON Pointer paths.</summary>
    [Fact]
    public void ResponseInspector_FormatsJsonAndEvaluatesChecks()
    {
        var response = new ApiResponse(HttpStatusCode.Created, "Created", HttpVersion.Version11, TimeSpan.FromMilliseconds(4),
            TimeSpan.FromMilliseconds(10), string.Empty, "application/problem+json", "utf-8",
            Encoding.UTF8.GetBytes("""{"response/key":[{"~valid":true}]}"""));
        var draft = CreateDraft("http://localhost/") with
        {
            ExpectedStatus = "201",
            MaximumMilliseconds = "50",
            JsonPointer = "/response~1key/0/~0valid",
            ExpectedJson = "true"
        };

        Assert.Contains(Environment.NewLine, ApiResponseInspector.DisplayBody(response, true));
        Assert.All(ApiResponseInspector.Evaluate(draft, response).Split(Environment.NewLine), line => Assert.StartsWith("Pass", line));
        Assert.Contains("Fail", ApiResponseInspector.Evaluate(draft with { ExpectedJson = "false" }, response), StringComparison.Ordinal);
    }

    /// <summary>Formats JSON with readable text while showing invisible format characters as visible escapes.</summary>
    [Fact]
    public void ResponseInspector_FormatsReadableTextAndEscapesInvisibleFormatCharacters()
    {
        const string city = "café 東京 O'Brien <a> & b+c";
        const string hidden = "pay\u202Eeeyap\u200B";
        var response = new ApiResponse(HttpStatusCode.OK, "OK", HttpVersion.Version11, TimeSpan.FromMilliseconds(4),
            TimeSpan.FromMilliseconds(10), string.Empty, "application/json", "utf-8",
            JsonSerializer.SerializeToUtf8Bytes(new { city, hidden }));

        var shown = ApiResponseInspector.DisplayBody(response, format: true);

        Assert.Contains(city, shown, StringComparison.Ordinal);
        Assert.Contains("""pay\u202Eeeyap\u200B""", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("\u200B", shown, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(shown);
        Assert.Equal(hidden, document.RootElement.GetProperty("hidden").GetString());
    }

    /// <summary>Sends a composed JSON request only to a local fixture and reports response metadata.</summary>
    [Fact]
    public async Task SendAsync_UsesLoopbackAndCapturesHeadersAndBody()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var requestOnWire = ServeOneAsync(listener,
            "201 Created", "application/json", """{"message":"loopback"}""", "Set-Cookie: private=value\r\n", timeout.Token);
        var draft = CreateDraft($"http://127.0.0.1:{port}/echo") with
        {
            Method = "POST",
            Query = [new("name", "Briareus tools")],
            Headers = [new("X-Test", "hello")],
            BodyFormat = ApiBodyFormat.Json,
            Body = """{"sample":true}"""
        };

        var response = await ApiClientTransport.SendAsync(draft,
            new ApiAuthentication(ApiAuthenticationMode.Bearer, string.Empty, "local-test-token"), [], timeout.Token);
        var sent = await requestOnWire;
        Assert.Equal(HttpStatusCode.Created, response.Status);
        Assert.Contains("POST /echo?name=Briareus%20tools HTTP/1.1", sent, StringComparison.Ordinal);
        Assert.Contains("Authorization: Bearer local-test-token", sent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("X-Test: hello", sent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("{\"sample\":true}", sent, StringComparison.Ordinal);
        Assert.Contains("Set-Cookie: [redacted]", response.Headers, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("""{"message":"loopback"}""", Encoding.UTF8.GetString(response.Body));
        Assert.True(response.Elapsed >= response.HeaderDelay);
    }

    /// <summary>Returns a redirect response without following a new target.</summary>
    [Fact]
    public async Task SendAsync_ShowsRedirectWithoutFollowingIt()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var requestOnWire = ServeOneAsync(listener,
            "302 Found", "text/plain", string.Empty, "Location: http://127.0.0.1:1/next\r\n", timeout.Token);
        var response = await ApiClientTransport.SendAsync(CreateDraft($"http://127.0.0.1:{port}/first"), NoAuthentication, [], timeout.Token);
        await requestOnWire;
        Assert.Equal(HttpStatusCode.Found, response.Status);
        Assert.Contains("Location: http://127.0.0.1:1/next", response.Headers, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Creates a minimal, bounded HTTP request definition for testing.</summary>
    private static ApiRequestDraft CreateDraft(string url) => new(ApiRequestDraft.CurrentVersion, "GET", url, ApiProtocol.Http11, 5,
        [], [], ApiBodyFormat.None, string.Empty, "{}", string.Empty, string.Empty, string.Empty, string.Empty);

    /// <summary>Accepts a valid HTTP request once and returns the requested local test response.</summary>
    private static async Task<string> ServeOneAsync(TcpListener listener, string status, string type, string body, string headers,
        CancellationToken token)
    {
        using var client = await listener.AcceptTcpClientAsync(token);
        await using var network = client.GetStream();
        using var reader = new StreamReader(network, Encoding.UTF8, leaveOpen: true);
        var request = new StringBuilder();
        var length = 0;
        while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
        {
            request.AppendLine(line);
            const string lengthHeader = "Content-Length:";
            if (line.StartsWith(lengthHeader, StringComparison.OrdinalIgnoreCase))
            {
                Assert.True(int.TryParse(line.AsSpan(lengthHeader.Length).Trim(), out length));
                Assert.InRange(length, 0, 65_536);
            }
        }

        if (length != 0)
        {
            var buffer = new char[length];
            Assert.Equal(length, await reader.ReadBlockAsync(buffer.AsMemory(), token));
            request.Append(buffer);
        }

        var prefix = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nConnection: close\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n{headers}\r\n";
        await network.WriteAsync(Encoding.UTF8.GetBytes(prefix + body), token);
        return request.ToString();
    }
}
