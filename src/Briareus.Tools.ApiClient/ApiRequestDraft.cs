using System.ComponentModel;
using System.Net;
using System.Runtime.CompilerServices;

namespace Briareus.Tools.ApiClient;

/// <summary>Stores the local, credential-free settings for an HTTP request.</summary>
/// <param name="Version">The on-disk format version.</param>
/// <param name="Method">An HTTP method or custom verb.</param>
/// <param name="Url">An HTTP endpoint with optional variable references.</param>
/// <param name="Protocol">The desired HTTP protocol version.</param>
/// <param name="TimeoutSeconds">The end-to-end deadline in seconds.</param>
/// <param name="Query">Additional query parameters in request order.</param>
/// <param name="Headers">Additional headers in request order.</param>
/// <param name="BodyFormat">The request content format.</param>
/// <param name="Body">The text or form fields to send.</param>
/// <param name="GraphQlVariables">Optional GraphQL variables encoded as an object.</param>
/// <param name="ExpectedStatus">The optional expected HTTP status.</param>
/// <param name="MaximumMilliseconds">The optional elapsed-time assertion.</param>
/// <param name="JsonPointer">An optional JSON response path to check.</param>
/// <param name="ExpectedJson">The JSON value expected at that path.</param>
internal sealed record ApiRequestDraft(int Version, string Method, string Url, ApiProtocol Protocol, int TimeoutSeconds,
    ApiField[] Query, ApiField[] Headers, ApiBodyFormat BodyFormat, string Body,
    string GraphQlVariables, string ExpectedStatus, string MaximumMilliseconds, string JsonPointer, string ExpectedJson)
{
    /// <summary>Gets the version supported by the request editor.</summary>
    public const int CurrentVersion = 1;
}

/// <summary>Represents one editable, optionally enabled key and value.</summary>
internal sealed class ApiField : INotifyPropertyChanged
{
    private bool enabled = true;
    private string name = string.Empty;
    private string value = string.Empty;

    /// <summary>Initializes a blank editable row.</summary>
    public ApiField()
    {
    }

    /// <summary>Initializes a key and value.</summary>
    public ApiField(string name, string value)
    {
        Name = name;
        Value = value;
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets or sets whether this row participates in the request.</summary>
    public bool Enabled
    {
        get => enabled;
        set => SetField(ref enabled, value);
    }

    /// <summary>Gets or sets the HTTP header or parameter name.</summary>
    public string Name
    {
        get => name;
        set => SetField(ref name, value);
    }

    /// <summary>Gets or sets the row value.</summary>
    public string Value
    {
        get => value;
        set => SetField(ref this.value, value);
    }

    /// <summary>Copies a row to isolate a running request from subsequent edits.</summary>
    internal ApiField Snapshot() => new(Name, Value) { Enabled = Enabled };

    /// <summary>Updates a field and notifies the binding.</summary>
    private void SetField<T>(ref T field, T updated, [CallerMemberName] string? property = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, updated))
        {
            field = updated;
            PropertyChanged?.Invoke(this, new(property));
        }
    }
}

/// <summary>Identifies HTTP version negotiation options.</summary>
internal enum ApiProtocol
{
    /// <summary>Prefers HTTP/2 and allows a compatible lower version.</summary>
    Automatic,
    /// <summary>Requires HTTP/1.1.</summary>
    Http11,
    /// <summary>Requires HTTP/2.</summary>
    Http2,
    /// <summary>Requires HTTP/3.</summary>
    Http3
}

/// <summary>Identifies the encoding of the request body.</summary>
internal enum ApiBodyFormat
{
    /// <summary>Omits the body.</summary>
    None,
    /// <summary>Sends UTF-8 JSON.</summary>
    Json,
    /// <summary>Sends UTF-8 XML.</summary>
    Xml,
    /// <summary>Sends UTF-8 HTML source.</summary>
    Html,
    /// <summary>Sends UTF-8 YAML source.</summary>
    Yaml,
    /// <summary>Sends plain UTF-8 text.</summary>
    Text,
    /// <summary>Encodes key-value lines as an HTML form.</summary>
    Form,
    /// <summary>Sends text fields and optional local files as multipart form data.</summary>
    Multipart,
    /// <summary>Streams one local binary file.</summary>
    Binary,
    /// <summary>Sends a GraphQL query and variables as JSON.</summary>
    GraphQl
}

/// <summary>Identifies an authentication mode kept in memory.</summary>
internal enum ApiAuthenticationMode
{
    /// <summary>Omits an authentication entry.</summary>
    None,
    /// <summary>Uses an HTTP bearer token.</summary>
    Bearer,
    /// <summary>Uses an HTTP Basic username and password.</summary>
    Basic,
    /// <summary>Sends an API key in a named header.</summary>
    Header,
    /// <summary>Sends an API key as a query parameter.</summary>
    Query
}

/// <summary>Holds one request's transient authentication information.</summary>
/// <param name="Mode">The selected authentication scheme.</param>
/// <param name="Name">The username or key parameter name.</param>
/// <param name="Secret">The password, token, or API key.</param>
internal sealed record ApiAuthentication(ApiAuthenticationMode Mode, string Name, string Secret);

/// <summary>Associates a local file with its multipart field and optional media type.</summary>
/// <param name="Path">The operator-selected local file.</param>
/// <param name="Field">The form field name.</param>
/// <param name="MediaType">An optional content type for this attachment.</param>
internal sealed record ApiAttachment(string Path, string Field, string? MediaType);

/// <summary>Contains a response and the wall-clock timings measured by this client.</summary>
/// <param name="Status">The numeric HTTP status.</param>
/// <param name="Reason">The reason phrase if supplied.</param>
/// <param name="Version">The negotiated HTTP version.</param>
/// <param name="HeaderDelay">Elapsed time until response headers arrived.</param>
/// <param name="Elapsed">Elapsed time including body download.</param>
/// <param name="Headers">The safely displayed header and trailer lines.</param>
/// <param name="ContentType">The server-provided media type.</param>
/// <param name="Charset">The declared character encoding.</param>
/// <param name="Body">The complete captured body.</param>
internal sealed record ApiResponse(HttpStatusCode Status, string Reason, Version Version, TimeSpan HeaderDelay,
    TimeSpan Elapsed, string Headers, string? ContentType, string? Charset, byte[] Body);
