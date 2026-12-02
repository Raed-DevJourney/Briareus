using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Briareus.Tools.ApiClient;

/// <summary>Sends one explicitly requested HTTP operation and captures its bounded response.</summary>
internal static class ApiClientTransport
{
    private const int MaximumResponseBytes = 32 * 1024 * 1024;
    private const long MaximumUploadBytes = 64L * 1024 * 1024;
    private static readonly HashSet<string> ManagedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Content-Length", "Transfer-Encoding", "Connection", "TE", "Trailer", "Upgrade", "Proxy-Authorization",
        "Expect", "Keep-Alive", "Proxy-Connection"
    };

    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        MaxResponseHeadersLength = 64,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Sends the materialized draft with an overall deadline and no implicit redirects or authentication reuse.</summary>
    public static async Task<ApiResponse> SendAsync(ApiRequestDraft draft, ApiAuthentication authentication,
        IReadOnlyList<ApiAttachment> attachments, CancellationToken cancellationToken,
        IProgress<string>? eventText = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(draft.TimeoutSeconds));
        try
        {
            using var request = Build(draft, authentication, attachments);
            var watch = Stopwatch.StartNew();
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            var headersReceived = watch.Elapsed;
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            var streamEvents = string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase) ? eventText : null;
            var bytes = await ReadBodyAsync(response.Content, streamEvents, timeout.Token).ConfigureAwait(false);
            return new ApiResponse(response.StatusCode, response.ReasonPhrase ?? string.Empty, response.Version, headersReceived,
                watch.Elapsed, ReadHeaders(response), mediaType, response.Content.Headers.ContentType?.CharSet, bytes);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The request exceeded its {draft.TimeoutSeconds}-second deadline.");
        }
    }

    /// <summary>Composes the HTTP message without contacting the endpoint.</summary>
    internal static HttpRequestMessage Build(ApiRequestDraft draft, ApiAuthentication authentication,
        IReadOnlyList<ApiAttachment> attachments)
    {
        if (!IsToken(draft.Method))
        {
            throw new ArgumentException("Enter a valid HTTP method, such as GET or POST.");
        }

        var uri = ReadEndpoint(draft.Url);
        var query = draft.Query.Where(field => field.Enabled && field.Name.Length != 0).ToList();
        var headers = draft.Headers.Where(field => field.Enabled && field.Name.Length != 0).ToArray();
        var hasCredentials = authentication.Mode != ApiAuthenticationMode.None || headers.Any(field => ApiRequestInputs.IsSensitiveField(field.Name)) ||
            query.Concat(ApiRequestInputs.ReadUrlQuery(uri.Query)).Any(field => ApiRequestInputs.IsSensitiveField(field.Name));
        if (hasCredentials && uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback)
        {
            throw new ArgumentException("Use HTTPS for requests with credentials. HTTP credentials are accepted on loopback for local development.");
        }

        if (authentication.Mode == ApiAuthenticationMode.Query)
        {
            if (string.IsNullOrWhiteSpace(authentication.Name) || authentication.Name.Any(char.IsControl))
            {
                throw new ArgumentException("Enter an API key query parameter name.");
            }

            if (authentication.Secret.Length == 0)
            {
                throw new ArgumentException("Enter an API key in the Session tab.");
            }

            if (query.Concat(ApiRequestInputs.ReadUrlQuery(uri.Query)).Any(field =>
                    string.Equals(field.Name, authentication.Name, StringComparison.Ordinal)))
            {
                throw new ArgumentException("The API key query parameter is already present in the URL or table.");
            }

            query.Add(new ApiField(authentication.Name, authentication.Secret));
        }

        var request = new HttpRequestMessage(new HttpMethod(draft.Method), AppendQuery(uri, query));
        try
        {
            (request.Version, request.VersionPolicy) = draft.Protocol switch
            {
                ApiProtocol.Http11 => (HttpVersion.Version11, HttpVersionPolicy.RequestVersionExact),
                ApiProtocol.Http2 => (HttpVersion.Version20, HttpVersionPolicy.RequestVersionExact),
                ApiProtocol.Http3 => (HttpVersion.Version30, HttpVersionPolicy.RequestVersionExact),
                _ => (HttpVersion.Version20, HttpVersionPolicy.RequestVersionOrLower)
            };
            request.Headers.TryAddWithoutValidation("User-Agent", "Briareus-ApiClient/1.0");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
            request.Content = BuildContent(draft, attachments);
            foreach (var headerName in headers.Select(field => field.Name).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (headerName.Equals("User-Agent", StringComparison.OrdinalIgnoreCase) || headerName.Equals("Accept", StringComparison.OrdinalIgnoreCase))
                {
                    request.Headers.Remove(headerName);
                }

                if (headerName.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && request.Content is not null &&
                    draft.BodyFormat != ApiBodyFormat.Multipart)
                {
                    request.Content.Headers.ContentType = null;
                }
            }

            foreach (var header in headers)
            {
                AddHeader(request, header.Name, header.Value);
            }

            ApplyAuthentication(request, authentication);
            return request;
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }

    /// <summary>Parses an explicit HTTP endpoint without inline credentials, fragments, or control characters.</summary>
    internal static Uri ReadEndpoint(string address)
    {
        if (address.Length > 16_384 || address.Any(char.IsControl) ||
            !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || uri.UserInfo.Length != 0 ||
            uri.Fragment.Length != 0 || string.IsNullOrEmpty(uri.Host))
        {
            throw new ArgumentException("Enter an absolute HTTP or HTTPS URL without embedded credentials or fragments.");
        }

        return uri;
    }

    /// <summary>Identifies a header that the HTTP transport populates itself.</summary>
    internal static bool IsManagedHeader(string name) => ManagedHeaders.Contains(name);

    /// <summary>Appends repeated escaped query pairs while preserving any existing encoded query.</summary>
    internal static Uri AppendQuery(Uri uri, IReadOnlyCollection<ApiField> pairs)
    {
        if (pairs.Count == 0)
        {
            return uri;
        }

        var builder = new UriBuilder(uri);
        var combined = new StringBuilder(builder.Query.TrimStart('?'));
        foreach (var field in pairs)
        {
            if (combined.Length != 0)
            {
                combined.Append('&');
            }

            combined.Append(Uri.EscapeDataString(field.Name));
            combined.Append('=');
            combined.Append(Uri.EscapeDataString(field.Value));
            if (combined.Length > 65_536)
            {
                throw new ArgumentException("The encoded URL query is longer than 65,536 characters.");
            }
        }

        builder.Query = combined.ToString();
        return builder.Uri;
    }

    /// <summary>Builds the selected media type and streams file-backed payloads.</summary>
    private static HttpContent? BuildContent(ApiRequestDraft draft, IReadOnlyList<ApiAttachment> attachments) =>
        draft.BodyFormat switch
        {
            ApiBodyFormat.None => null,
            ApiBodyFormat.Json => ParseJson(draft.Body),
            ApiBodyFormat.Xml => ParseXml(draft.Body),
            ApiBodyFormat.Html => new StringContent(draft.Body, Encoding.UTF8, "text/html"),
            ApiBodyFormat.Yaml => new StringContent(draft.Body, Encoding.UTF8, "application/yaml"),
            ApiBodyFormat.Text => new StringContent(draft.Body, Encoding.UTF8, "text/plain"),
            ApiBodyFormat.Form => new FormUrlEncodedContent(ApiRequestInputs.ParseFields(draft.Body, "Form")
                .Select(field => new KeyValuePair<string, string>(field.Name, field.Value))),
            ApiBodyFormat.Multipart => BuildMultipart(draft.Body, attachments),
            ApiBodyFormat.Binary => attachments.Count == 1 ? OpenAttachment(attachments[0], MaximumUploadBytes) :
                throw new ArgumentException("Select exactly one local file for a binary body."),
            ApiBodyFormat.GraphQl => BuildGraphQl(draft.Body, draft.GraphQlVariables),
            _ => throw new ArgumentOutOfRangeException(nameof(draft))
        };

    /// <summary>Validates JSON and sends the user's existing source bytes.</summary>
    private static StringContent ParseJson(string text)
    {
        using var document = JsonDocument.Parse(text);
        return new StringContent(text, Encoding.UTF8, "application/json");
    }

    /// <summary>Validates XML without DTD processing or external resource resolution.</summary>
    private static StringContent ParseXml(string text)
    {
        // StringContent emits UTF-8. Do not retain a conflicting source encoding declaration.
        return new StringContent(SerializeXmlUtf8(ReadXml(text)), Encoding.UTF8, "application/xml");
    }

    /// <summary>Reads an XML document as data with bounded parsing and no external entity resolution.</summary>
    internal static XDocument ReadXml(string text, bool preserveWhitespace = true)
    {
        using var input = new StringReader(text);
        using var xml = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 1_048_576
        });
        return XDocument.Load(xml, preserveWhitespace ? LoadOptions.PreserveWhitespace : LoadOptions.None);
    }

    /// <summary>Writes the document without an encoding declaration for a UTF-8 request.</summary>
    private static string SerializeXmlUtf8(XDocument document) => document.ToString(SaveOptions.DisableFormatting);

    /// <summary>Builds the standard JSON envelope for the authored GraphQL request.</summary>
    private static StringContent BuildGraphQl(string query, string variables)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new ArgumentException("Enter a GraphQL query or mutation on the Body tab.");
        }

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(variables) ? "{}" : variables);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("GraphQL variables must be a JSON object.");
        }

        var payload = JsonSerializer.Serialize(new { query, variables = document.RootElement });
        return new StringContent(payload, Encoding.UTF8, "application/json");
    }

    /// <summary>Creates multipart fields and owns the attachment streams until request disposal.</summary>
    private static HttpContent BuildMultipart(string text, IReadOnlyList<ApiAttachment> attachments)
    {
        if (attachments.Count > 20)
        {
            throw new ArgumentException("A multipart request can include up to 20 files.");
        }

        var content = new MultipartFormDataContent();
        try
        {
            foreach (var field in ApiRequestInputs.ParseFields(text, "Multipart text fields"))
            {
                if (!IsToken(field.Name))
                {
                    throw new ArgumentException("Multipart field names must be valid HTTP tokens.");
                }
                content.Add(new StringContent(field.Value, Encoding.UTF8), field.Name);
            }

            var remainingBytes = MaximumUploadBytes;
            foreach (var attachment in attachments)
            {
                if (!IsToken(attachment.Field))
                {
                    throw new ArgumentException("Multipart attachment field names must be valid HTTP tokens.");
                }

                var part = OpenAttachment(attachment, remainingBytes);
                try
                {
                    remainingBytes -= part.Headers.ContentLength.GetValueOrDefault();
                    content.Add(part, attachment.Field, Path.GetFileName(attachment.Path));
                }
                catch
                {
                    part.Dispose();
                    throw;
                }
            }

            return content;
        }
        catch
        {
            content.Dispose();
            throw;
        }
    }

    /// <summary>Opens one local upload under the remaining size budget.</summary>
    private static StreamContent OpenAttachment(ApiAttachment attachment, long maximum)
    {
        var mediaType = string.IsNullOrWhiteSpace(attachment.MediaType) ? "application/octet-stream" : attachment.MediaType;
        var parsed = MediaTypeHeaderValue.Parse(mediaType);
        var stream = new FileStream(attachment.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > maximum)
        {
            stream.Dispose();
            throw new IOException("Selected attachments exceed the combined 64 MiB upload limit.");
        }

        return new StreamContent(stream) { Headers = { ContentType = parsed, ContentLength = stream.Length } };
    }

    /// <summary>Adds one validated user header to its request or content collection.</summary>
    private static void AddHeader(HttpRequestMessage request, string name, string value)
    {
        if (!IsToken(name) || value.Any(character => char.IsControl(character) && character != '\t'))
        {
            throw new ArgumentException("Header names and values must follow the HTTP header syntax.");
        }

        if (IsManagedHeader(name) ||
            (request.Content is MultipartFormDataContent && name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"The {name} header is managed by the HTTP transport.");
        }

        if (!request.Headers.TryAddWithoutValidation(name, value) &&
            request.Content?.Headers.TryAddWithoutValidation(name, value) != true)
        {
            throw new ArgumentException($"The {name} header cannot be used with this draft.");
        }
    }

    /// <summary>Adds dedicated session credentials after validating their placement.</summary>
    private static void ApplyAuthentication(HttpRequestMessage request, ApiAuthentication authentication)
    {
        if (authentication.Mode is ApiAuthenticationMode.None or ApiAuthenticationMode.Query)
        {
            return;
        }

        if (authentication.Secret.Length == 0 || authentication.Secret.Any(char.IsControl))
        {
            throw new ArgumentException("Add a nonempty credential on the Session tab.");
        }

        if (authentication.Mode == ApiAuthenticationMode.Header)
        {
            if (!IsToken(authentication.Name))
            {
                throw new ArgumentException("Enter a valid API key header name.");
            }
            if (request.Headers.Contains(authentication.Name))
            {
                throw new ArgumentException("The API key header is already present.");
            }

            AddHeader(request, authentication.Name, authentication.Secret);
            return;
        }

        if (request.Headers.Contains("Authorization"))
        {
            throw new ArgumentException("Authentication is set on both the Headers and Session tabs.");
        }

        if (authentication.Mode == ApiAuthenticationMode.Bearer)
        {
            if (authentication.Secret.Any(char.IsWhiteSpace))
            {
                throw new ArgumentException("Enter only the bearer token without spaces or an authorization prefix.");
            }
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authentication.Secret);
            return;
        }

        if (authentication.Name.Length == 0 || authentication.Name.Contains(':') || authentication.Name.Any(char.IsControl))
        {
            throw new ArgumentException("Enter a Basic authentication username without a colon.");
        }

        var credential = Encoding.UTF8.GetBytes($"{authentication.Name}:{authentication.Secret}");
        try
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credential));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(credential);
        }
    }

    /// <summary>Recognizes an RFC HTTP token without whitespace or delimiters.</summary>
    private static bool IsToken(string value) => value.Length is > 0 and <= 128 && value.All(character =>
        char.IsAsciiLetterOrDigit(character) || "!#$%&'*+-.^_\u0060|~".Contains(character));

    /// <summary>Downloads a bounded response body and reports live UTF-8 snapshots for SSE.</summary>
    private static async Task<byte[]> ReadBodyAsync(HttpContent content, IProgress<string>? eventText, CancellationToken token)
    {
        if (content.Headers.ContentLength > MaximumResponseBytes)
        {
            throw new IOException("The response body exceeds the 32 MiB capture limit.");
        }

        await using var source = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var clock = Stopwatch.StartNew();
        try
        {
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
            {
                if (output.Length + read > MaximumResponseBytes)
                {
                    throw new IOException("The response body exceeds the 32 MiB capture limit.");
                }

                output.Write(buffer, 0, read);
                if (eventText is not null && (output.Length == read || clock.ElapsedMilliseconds >= 200))
                {
                    const int previewBytes = 96 * 1024;
                    var count = (int)Math.Min(output.Length, previewBytes);
                    eventText.Report(Encoding.UTF8.GetString(output.GetBuffer(), (int)output.Length - count, count));
                    clock.Restart();
                }
            }

            return output.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    /// <summary>Formats response, content, and trailer headers while masking conventional credential fields.</summary>
    private static string ReadHeaders(HttpResponseMessage response)
    {
        return string.Join(Environment.NewLine, response.Headers.Concat(response.Content.Headers).Concat(response.TrailingHeaders)
            .SelectMany(header => ApiRequestInputs.IsSensitiveField(header.Key)
                ? new[] { $"{header.Key}: [redacted]" }
                : header.Value.Select(value => $"{header.Key}: {value}")));
    }
}
