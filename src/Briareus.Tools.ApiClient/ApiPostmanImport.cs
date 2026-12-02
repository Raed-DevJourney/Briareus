using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Briareus.Tools.ApiClient;

/// <summary>Holds a named Postman request converted to the local editor model.</summary>
/// <param name="Name">The request's folder path and display name.</param>
/// <param name="Draft">The imported, editable request.</param>
/// <param name="Note">An optional note about data that needs review before sending.</param>
internal sealed record ApiImportedRequest(string Name, ApiRequestDraft Draft, string? Note);

/// <summary>Reads Postman collection v2.0 and v2.1 requests without running scripts or making network calls.</summary>
internal static partial class ApiPostmanImport
{
    private const int MaximumFileBytes = 8 * 1024 * 1024;
    private const int MaximumRequests = 256;
    private static readonly JsonDocumentOptions ParserOptions = new() { MaxDepth = 48 };

    /// <summary>Opens a bounded collection file and converts its requests.</summary>
    public static async Task<IReadOnlyList<ApiImportedRequest>> ReadFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (input.Length > MaximumFileBytes)
        {
            throw new InvalidDataException("Postman collection files can be up to 8 MiB.");
        }

        using var document = await JsonDocument.ParseAsync(input, ParserOptions, cancellationToken).ConfigureAwait(false);
        return ReadCollection(document.RootElement);
    }

    /// <summary>Converts the JSON representation of one collection.</summary>
    internal static IReadOnlyList<ApiImportedRequest> Read(string json)
    {
        if (json.Length > MaximumFileBytes)
        {
            throw new InvalidDataException("Postman collection files can be up to 8 MiB.");
        }

        using var document = JsonDocument.Parse(json, ParserOptions);
        return ReadCollection(document.RootElement);
    }

    /// <summary>Checks the collection format and collects supported request items.</summary>
    private static IReadOnlyList<ApiImportedRequest> ReadCollection(JsonElement root)
    {
        var declaration = ReadString(Member(Member(root, "info"), "schema"));
        if (!IsSupportedCollection(declaration))
        {
            throw new InvalidDataException("Choose a Postman collection exported as v2.0 or v2.1.");
        }

        var results = new List<ApiImportedRequest>();
        Visit(Member(root, "item"), string.Empty, results);
        if (results.Count == 0)
        {
            throw new InvalidDataException("The collection does not contain a supported HTTP request.");
        }

        return results;
    }

    /// <summary>Recognizes supported published schema identifiers without making a network request.</summary>
    private static bool IsSupportedCollection(string? declaration) =>
        Uri.TryCreate(declaration, UriKind.Absolute, out var schema) &&
        (schema.Scheme is "http" or "https") &&
        (schema.Host is "schema.getpostman.com" or "schema.postman.com") &&
        schema.AbsolutePath is
            "/json/collection/v2.0.0/collection.json" or "/json/collection/v2.1.0/collection.json" or
            "/collection/json/v2.0.0/draft-04/collection.json" or "/collection/json/v2.1.0/draft-04/collection.json";

    /// <summary>Visits requests in collection order while preserving a visible folder path.</summary>
    private static void Visit(JsonElement entries, string prefix, List<ApiImportedRequest> results)
    {
        if (entries.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var entry in entries.EnumerateArray())
        {
            var name = ReadString(Member(entry, "name")) ?? "Untitled";
            var path = prefix + (name.Length > 100 ? name[..100] + "…" : name);
            var children = Member(entry, "item");
            if (children.ValueKind == JsonValueKind.Array)
            {
                Visit(children, path + " / ", results);
            }
            else if (ReadRequest(Member(entry, "request"), path) is { } imported)
            {
                if (results.Count == MaximumRequests)
                {
                    throw new InvalidDataException("Import a collection with up to 256 requests.");
                }

                results.Add(imported);
            }
        }
    }

    /// <summary>Maps a Postman HTTP request into fields the editor can safely review.</summary>
    private static ApiImportedRequest? ReadRequest(JsonElement request, string name)
    {
        var url = request.ValueKind == JsonValueKind.String ? request : Member(request, "url");
        var address = ReadString(url) ?? ReadString(Member(url, "raw")) ?? ReadUrlComponents(url);
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        if (Uri.TryCreate(address, UriKind.Absolute, out var absolute) &&
            (absolute.Scheme is not ("http" or "https") || absolute.UserInfo.Length != 0))
        {
            return null;
        }

        var query = Member(url, "query");
        var headers = ReadHeaders(Member(request, "header")).Where(field => !ApiClientTransport.IsManagedHeader(field.Name)).ToArray();
        var addressWithoutSecrets = ReadAddress(address, query.ValueKind == JsonValueKind.Array);
        var (format, body, variables, note) = ReadBody(Member(request, "body"));
        var draft = new ApiRequestDraft(ApiRequestDraft.CurrentVersion, ReadString(Member(request, "method")) ?? "GET",
            addressWithoutSecrets, ApiProtocol.Automatic, 30, ReadFields(query), headers, format,
            body, variables, string.Empty, string.Empty, string.Empty, string.Empty);
        ApiDraftFile.Validate(draft);
        return new ApiImportedRequest(name, draft, note);
    }

    /// <summary>Reconstructs a request URL when the collection stores only individual URL components.</summary>
    private static string? ReadUrlComponents(JsonElement url)
    {
        var host = JoinParts(Member(url, "host"), '.');
        if (host.Length == 0)
        {
            return null;
        }

        var protocol = ReadString(Member(url, "protocol"));
        var port = ReadString(Member(url, "port"));
        var path = JoinParts(Member(url, "path"), '/');
        return (string.IsNullOrEmpty(protocol) ? string.Empty : protocol + "://") +
            host + (string.IsNullOrEmpty(port) ? string.Empty : ":" + port) +
            (path.Length == 0 ? string.Empty : "/" + path.TrimStart('/'));
    }

    /// <summary>Joins string URL segments or the values of typed path segments.</summary>
    private static string JoinParts(JsonElement element, char separator) => element.ValueKind == JsonValueKind.Array
        ? string.Join(separator, element.EnumerateArray().Select(part => ReadString(part) ?? ReadString(Member(part, "value"))))
        : ReadString(element) ?? string.Empty;

    /// <summary>Imports the structured header list or legacy header text.</summary>
    private static ApiField[] ReadHeaders(JsonElement headers)
    {
        if (ReadString(headers) is not { } raw)
        {
            return ReadFields(headers);
        }

        var fields = new List<ApiField>();
        using var reader = new StringReader(raw);
        while (reader.ReadLine() is { } line)
        {
            var separator = line.IndexOf(':');
            if (separator > 0 && line[..separator].Trim() is { Length: > 0 } name && !ApiRequestInputs.IsSensitiveField(name))
            {
                fields.Add(new ApiField(name, line[(separator + 1)..].Trim()));
            }
        }

        return fields.ToArray();
    }

    /// <summary>Separates structured query rows and removes known sensitive parameters from a raw URL.</summary>
    private static string ReadAddress(string address, bool structuredQuery)
    {
        var separator = address.IndexOf('?');
        var path = separator < 0 ? address : address[..separator];
        path = PathParameter().Replace(path, "{{${name}}}");
        if (separator < 0 || structuredQuery)
        {
            return path;
        }

        var pairs = address[(separator + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries);
        var query = string.Join('&', pairs.Where(pair =>
        {
            var nameEnd = pair.IndexOf('=');
            return !ApiRequestInputs.IsSensitiveField(WebUtility.UrlDecode(nameEnd < 0 ? pair : pair[..nameEnd]));
        }));
        return query.Length == 0 ? path : path + "?" + query;
    }

    /// <summary>Converts supported bodies while leaving local attachments for explicit selection.</summary>
    private static (ApiBodyFormat Format, string Body, string Variables, string? Note) ReadBody(JsonElement body)
    {
        var mode = ReadString(Member(body, "mode"));
        if (Member(body, "disabled").ValueKind == JsonValueKind.True || mode is null)
        {
            return (ApiBodyFormat.None, string.Empty, "{}", null);
        }

        switch (mode)
        {
            case "raw":
                var language = ReadString(Member(Member(Member(body, "options"), "raw"), "language"));
                var format = language switch
                {
                    "json" => ApiBodyFormat.Json,
                    "xml" => ApiBodyFormat.Xml,
                    "html" => ApiBodyFormat.Html,
                    "yaml" => ApiBodyFormat.Yaml,
                    _ => ApiBodyFormat.Text
                };
                return (format, ReadString(Member(body, "raw")) ?? string.Empty, "{}", null);

            case "graphql":
                var graphQl = Member(body, mode);
                var variableElement = Member(graphQl, "variables");
                var variables = ReadString(variableElement) ??
                    (variableElement.ValueKind == JsonValueKind.Object ? variableElement.GetRawText() : "{}");
                return (ApiBodyFormat.GraphQl, ReadString(Member(graphQl, "query")) ?? string.Empty, variables, null);

            case "urlencoded":
            case "formdata":
                var form = ReadFields(Member(body, mode));
                var text = string.Join(Environment.NewLine, form.Where(field => field.Enabled).Select(field =>
                {
                    if (field.Name.Contains('=') || field.Name.Contains('\n') || field.Name.Contains('\r') ||
                        field.Value.Contains('\n') || field.Value.Contains('\r'))
                    {
                        throw new InvalidDataException("A form field contains line breaks or a name with an equals sign.");
                    }

                    return field.Name + "=" + field.Value;
                }));
                return mode == "formdata"
                    ? (ApiBodyFormat.Multipart, text, "{}", "Select any required local attachments before sending.")
                    : (ApiBodyFormat.Form, text, "{}", null);

            case "file":
                return (ApiBodyFormat.Binary, string.Empty, "{}", "Select the required local file before sending.");

            default:
                return (ApiBodyFormat.None, string.Empty, "{}", $"Review the request body. The Postman mode '{mode}' was omitted.");
        }
    }

    /// <summary>Reads structured key-value rows and ignores external file references.</summary>
    private static ApiField[] ReadFields(JsonElement fields)
    {
        if (fields.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var values = new List<ApiField>();
        foreach (var field in fields.EnumerateArray())
        {
            var name = ReadString(Member(field, "key"));
            if (string.IsNullOrWhiteSpace(name) || ReadString(Member(field, "type")) == "file" ||
                ApiRequestInputs.IsSensitiveField(name))
            {
                continue;
            }

            values.Add(new ApiField(name, ReadString(Member(field, "value")) ?? string.Empty)
            {
                Enabled = Member(field, "disabled").ValueKind != JsonValueKind.True
            });
        }

        return values.ToArray();
    }

    /// <summary>Finds a field in an optional JSON object.</summary>
    private static JsonElement Member(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var property) ? property : default;

    /// <summary>Reads a string field when it is present.</summary>
    private static string? ReadString(JsonElement element) => element.ValueKind == JsonValueKind.String ? element.GetString() : null;

    /// <summary>Matches an editable Postman colon-prefixed path variable after a slash.</summary>
    [GeneratedRegex("(?<=/):(?<name>[A-Za-z_][A-Za-z0-9_.-]{0,95})(?=/|$)", RegexOptions.CultureInvariant)]
    private static partial Regex PathParameter();
}
