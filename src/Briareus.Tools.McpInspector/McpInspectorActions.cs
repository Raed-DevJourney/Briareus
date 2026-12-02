using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Briareus.Tools.McpInspector;

/// <summary>Identifies a server primitive visible in the inspector.</summary>
internal enum McpInspectorPrimitive
{
    /// <summary>Callable operations.</summary>
    Tools,

    /// <summary>Readable resources with concrete URIs.</summary>
    Resources,

    /// <summary>Readable resource URI templates.</summary>
    Templates,

    /// <summary>Reusable server prompts.</summary>
    Prompts
}

/// <summary>Contains a discovered server primitive and its original protocol definition.</summary>
/// <param name="Kind">The primitive category.</param>
/// <param name="Name">The name to display.</param>
/// <param name="Address">The wire name, resource URI, or URI template.</param>
/// <param name="Description">The server-provided description.</param>
/// <param name="Definition">The complete primitive definition.</param>
internal sealed record McpInspectorItem(McpInspectorPrimitive Kind, string Name, string Address, string? Description,
    JsonElement Definition)
{
    /// <summary>Gets the optional tool input schema.</summary>
    public JsonElement? InputSchema => GetDefinitionMember("inputSchema");

    /// <summary>Gets the optional tool output schema.</summary>
    public JsonElement? OutputSchema => GetDefinitionMember("outputSchema");

    /// <summary>Gets the optional server-provided tool annotations.</summary>
    public JsonElement? Annotations => GetDefinitionMember("annotations");

    /// <summary>Returns a definition member when it exists.</summary>
    private JsonElement? GetDefinitionMember(string name) =>
        Definition.ValueKind == JsonValueKind.Object && Definition.TryGetProperty(name, out var value) ? value : null;
}

/// <summary>Maps interactive inspector operations to MCP request methods and parameter shapes.</summary>
internal static class McpInspectorActions
{
    private const int MaximumPages = 32;
    private const int MaximumItems = 2_048;
    private const int MaximumInputLength = 256 * 1024;
    private const string ModernProtocolVersion = "2026-07-28";

    // The relaxed encoder is appropriate because the text is shown in a plain text box and never placed in HTML or script.
    private static readonly JsonSerializerOptions DisplayOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonElement EmptyParameters = JsonSerializer.SerializeToElement(new { });

    /// <summary>Discovers a category using server pagination cursors.</summary>
    public static async Task<IReadOnlyList<McpInspectorItem>> ListAsync(McpInspectorSession session, McpInspectorPrimitive kind,
        CancellationToken cancellationToken)
    {
        var items = await ListPagesAsync(session.RequestAsync, kind, cancellationToken).ConfigureAwait(false);
        if (kind == McpInspectorPrimitive.Tools)
        {
            session.CacheDiscoveredTools(items);
        }

        return items;
    }

    /// <summary>Discovers a category through the supplied request function.</summary>
    internal static async Task<IReadOnlyList<McpInspectorItem>> ListPagesAsync(
        Func<string, JsonElement?, CancellationToken, Task<JsonElement>> request, McpInspectorPrimitive kind,
        CancellationToken cancellationToken)
    {
        var (method, resultName, identifier) = kind switch
        {
            McpInspectorPrimitive.Tools => ("tools/list", "tools", "name"),
            McpInspectorPrimitive.Resources => ("resources/list", "resources", "uri"),
            McpInspectorPrimitive.Templates => ("resources/templates/list", "resourceTemplates", "uriTemplate"),
            McpInspectorPrimitive.Prompts => ("prompts/list", "prompts", "name"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        var items = new List<McpInspectorItem>();
        var addresses = new HashSet<string>(StringComparer.Ordinal);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;

        for (var page = 0; page < MaximumPages; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parameters = cursor is null ? EmptyParameters : JsonSerializer.SerializeToElement(new { cursor });
            var result = await request(method, parameters, cancellationToken).ConfigureAwait(false);
            if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(resultName, out var collection) ||
                collection.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException($"{method} returned no {resultName} array.");
            }

            foreach (var definition in collection.EnumerateArray())
            {
                var address = ReadString(definition, identifier);
                if (string.IsNullOrWhiteSpace(address))
                {
                    throw new InvalidDataException($"An item from {method} is missing its {identifier}.");
                }

                if (addresses.Add(address))
                {
                    if (items.Count == MaximumItems)
                    {
                        throw new InvalidDataException($"{method} returned more than {MaximumItems:N0} items.");
                    }

                    var name = ReadString(definition, "title") ?? ReadString(definition, "name") ?? address;
                    items.Add(new McpInspectorItem(kind, name, address, ReadString(definition, "description"), definition.Clone()));
                }
            }

            if (!result.TryGetProperty("nextCursor", out var nextCursor) || nextCursor.ValueKind == JsonValueKind.Null)
            {
                return items;
            }

            if (nextCursor.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException($"{method} returned a nextCursor that is not a string.");
            }

            cursor = nextCursor.GetString()!;
            if (!cursors.Add(cursor))
            {
                throw new InvalidDataException($"{method} repeated a pagination cursor.");
            }
        }

        throw new InvalidDataException($"{method} continued beyond the limit of {MaximumPages} pages.");
    }

    /// <summary>Calls a tool, reads a resource, or retrieves a prompt with operator-supplied arguments.</summary>
    public static async Task<JsonElement> ExecuteAsync(McpInspectorSession session, McpInspectorItem item, string input,
        bool validate, CancellationToken cancellationToken)
    {
        var (method, parameters) = await Task.Run(() => PrepareExecution(item, input, validate), cancellationToken)
            .ConfigureAwait(false);
        if (item.Kind == McpInspectorPrimitive.Tools)
        {
            session.CacheToolForRouting(item);
        }

        return await session.RequestAsync(method, parameters, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Composes parameters for the selected primitive operation.</summary>
    internal static (string Method, JsonElement Parameters) PrepareExecution(McpInspectorItem item, string input, bool validate)
    {
        var arguments = item.Kind == McpInspectorPrimitive.Resources ? EmptyParameters : ReadParameters(input);
        return item.Kind switch
        {
            McpInspectorPrimitive.Tools => ("tools/call", PrepareToolCall(item, arguments, validate)),
            McpInspectorPrimitive.Resources => ("resources/read", UriParameters(item.Address)),
            McpInspectorPrimitive.Templates => ("resources/read", UriParameters(ExpandUriTemplate(item.Address, arguments))),
            McpInspectorPrimitive.Prompts => ("prompts/get", PreparePromptGet(item, arguments)),
            _ => throw new ArgumentOutOfRangeException(nameof(item))
        };
    }

    /// <summary>Subscribes or unsubscribes a resource URI on a server that supports the legacy request pair.</summary>
    public static Task<JsonElement> SetSubscriptionAsync(McpInspectorSession session, string uri, bool subscribe,
        CancellationToken cancellationToken)
    {
        if (UsesModernMetadata(session))
        {
            throw new NotSupportedException("This protocol revision uses the streaming subscriptions/listen method for resource updates.");
        }

        return session.RequestAsync(subscribe ? "resources/subscribe" : "resources/unsubscribe", UriParameters(uri),
            cancellationToken);
    }

    /// <summary>Requests completion for an argument of a prompt or resource reference.</summary>
    public static Task<JsonElement> CompleteAsync(McpInspectorSession session, McpInspectorItem item, string argument,
        string prefix, string context, CancellationToken cancellationToken)
    {
        return session.RequestAsync("completion/complete", PrepareCompletion(item, argument, prefix, context), cancellationToken);
    }

    /// <summary>Composes a completion reference, prefix, and optional previously resolved arguments.</summary>
    internal static JsonElement PrepareCompletion(McpInspectorItem item, string argument, string prefix, string context)
    {
        if (string.IsNullOrWhiteSpace(argument))
        {
            throw new ArgumentException("Enter the name of the argument to complete.", nameof(argument));
        }

        object reference = item.Kind switch
        {
            McpInspectorPrimitive.Prompts => new { type = "ref/prompt", name = item.Address },
            McpInspectorPrimitive.Resources or McpInspectorPrimitive.Templates => new { type = "ref/resource", uri = item.Address },
            _ => throw new InvalidOperationException("Choose a prompt, resource, or resource template to complete an argument.")
        };

        var parameters = new Dictionary<string, object>
        {
            ["ref"] = reference,
            ["argument"] = new { name = argument.Trim(), value = prefix }
        };

        if (!string.IsNullOrWhiteSpace(context))
        {
            var arguments = ReadParameters(context);
            EnsureStringArguments(arguments, "Completion context");
            parameters["context"] = new { arguments };
        }

        return JsonSerializer.SerializeToElement(parameters);
    }

    /// <summary>Sets the connection-wide logging level on a server that supports the legacy request.</summary>
    public static Task<JsonElement> SetLogLevelAsync(McpInspectorSession session, string level, CancellationToken cancellationToken)
    {
        if (UsesModernMetadata(session))
        {
            throw new NotSupportedException("Set the log level for a request in its _meta.io.modelcontextprotocol/logLevel field.");
        }

        return session.RequestAsync("logging/setLevel", JsonSerializer.SerializeToElement(new { level = ReadLogLevel(level) }),
            cancellationToken);
    }

    /// <summary>Adds a modern MCP log level to request metadata while retaining other parameters.</summary>
    public static JsonElement WithLogLevel(JsonElement parameters, string level)
    {
        if (parameters.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Request parameters must be a JSON object.", nameof(parameters));
        }

        var updatedParameters = parameters.EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);
        var metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (updatedParameters.TryGetValue("_meta", out var existingMetadata))
        {
            if (existingMetadata.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("The _meta parameter must be a JSON object.", nameof(parameters));
            }

            metadata = existingMetadata.EnumerateObject()
                .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);
        }

        metadata["io.modelcontextprotocol/logLevel"] = JsonSerializer.SerializeToElement(ReadLogLevel(level));
        updatedParameters["_meta"] = JsonSerializer.SerializeToElement(metadata);
        return JsonSerializer.SerializeToElement(updatedParameters);
    }

    /// <summary>Parses a JSON parameter object or supplies an empty object for blank input.</summary>
    public static JsonElement ReadParameters(string text)
    {
        if (text.Length > MaximumInputLength)
        {
            throw new ArgumentException($"Request parameters can contain up to {MaximumInputLength:N0} characters.", nameof(text));
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return EmptyParameters;
        }

        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 48, AllowDuplicateProperties = false });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Enter a JSON object for request parameters.", nameof(text));
        }

        return document.RootElement.Clone();
    }

    /// <summary>Expands a resource template using an object of URI-template variables.</summary>
    public static string ExpandUriTemplate(string template, JsonElement variables) =>
        McpInspectorUriTemplate.Expand(template, variables);

    /// <summary>Reports why a declared tool output schema could not validate the returned structured content.</summary>
    public static string? ReadOutputIssue(McpInspectorItem item, JsonElement result)
    {
        if (item.Kind != McpInspectorPrimitive.Tools || item.OutputSchema is not { } schema || IsToolError(result) ||
            RequiresClientInput(result))
        {
            return null;
        }

        return result.ValueKind == JsonValueKind.Object && result.TryGetProperty("structuredContent", out var content)
            ? McpInspectorSchema.ReadIssue(schema, content)
            : "The server declared an output schema and returned no structuredContent.";
    }

    /// <summary>Checks whether a tool returned a protocol-level result with a tool execution error.</summary>
    public static bool IsToolError(JsonElement result) =>
        result.ValueKind == JsonValueKind.Object && result.TryGetProperty("isError", out var value) &&
        value.ValueKind == JsonValueKind.True;

    /// <summary>Checks whether the server needs further client input before producing a final result.</summary>
    public static bool RequiresClientInput(JsonElement result) => ReadString(result, "resultType") == "input_required";

    /// <summary>Formats the response without omitting content blocks or metadata.</summary>
    public static string FormatResult(JsonElement result) =>
        EscapeFormatCharacters(JsonSerializer.Serialize(result, DisplayOptions));

    /// <summary>Replaces invisible Unicode format characters with JSON escapes so hidden or reordered text stays visible.</summary>
    /// <remarks>Such characters can only occur inside string values of serialized JSON, where an escape is equivalent.</remarks>
    private static string EscapeFormatCharacters(string json)
    {
        StringBuilder? escaped = null;

        for (var index = 0; index < json.Length; index++)
        {
            var character = json[index];
            if (char.GetUnicodeCategory(character) != UnicodeCategory.Format)
            {
                escaped?.Append(character);
                continue;
            }

            escaped ??= new StringBuilder(json, 0, index, json.Length + 16);
            escaped.Append(CultureInfo.InvariantCulture, $"\\u{(int)character:X4}");
        }

        return escaped?.ToString() ?? json;
    }

    /// <summary>Creates tool call parameters with an optional schema check and a distinct progress token.</summary>
    private static JsonElement PrepareToolCall(McpInspectorItem item, JsonElement arguments, bool validate)
    {
        if (validate && item.InputSchema is { } schema && McpInspectorSchema.ReadIssue(schema, arguments) is { } issue)
        {
            throw new ArgumentException($"Tool arguments could not pass input schema validation. {issue}", nameof(arguments));
        }

        return JsonSerializer.SerializeToElement(new
        {
            name = item.Address,
            arguments,
            _meta = new { progressToken = $"briareus-{Guid.NewGuid():N}" }
        });
    }

    /// <summary>Builds a prompt request after checking string arguments and required names.</summary>
    private static JsonElement PreparePromptGet(McpInspectorItem item, JsonElement arguments)
    {
        EnsureStringArguments(arguments, "Prompt arguments");
        if (item.Definition.ValueKind == JsonValueKind.Object &&
            item.Definition.TryGetProperty("arguments", out var fields) && fields.ValueKind == JsonValueKind.Array)
        {
            foreach (var field in fields.EnumerateArray())
            {
                if (ReadString(field, "name") is { } name && field.TryGetProperty("required", out var required) &&
                    required.ValueKind == JsonValueKind.True && !arguments.TryGetProperty(name, out _))
                {
                    throw new ArgumentException($"The prompt requires the '{name}' argument.", nameof(arguments));
                }
            }
        }

        return JsonSerializer.SerializeToElement(new { name = item.Address, arguments });
    }

    /// <summary>Checks that every argument uses the protocol's string representation.</summary>
    private static void EnsureStringArguments(JsonElement arguments, string label)
    {
        foreach (var argument in arguments.EnumerateObject())
        {
            if (argument.Value.ValueKind != JsonValueKind.String)
            {
                throw new ArgumentException($"{label} require string values. The value for '{argument.Name}' is {argument.Value.ValueKind}.",
                    nameof(arguments));
            }
        }
    }

    /// <summary>Validates a concrete resource URI without interpreting it or opening an external location.</summary>
    private static JsonElement UriParameters(string uri)
    {
        if (uri.Length > 32_768 || uri.Any(char.IsControl) || !Uri.TryCreate(uri, UriKind.Absolute, out _))
        {
            throw new ArgumentException("Enter an absolute resource URI up to 32,768 characters.", nameof(uri));
        }

        return JsonSerializer.SerializeToElement(new { uri });
    }

    /// <summary>Normalizes one of the protocol's logging levels.</summary>
    internal static string ReadLogLevel(string level)
    {
        var normalized = level.Trim().ToLowerInvariant();
        if (normalized is not ("debug" or "info" or "notice" or "warning" or "error" or "critical" or "alert" or "emergency"))
        {
            throw new ArgumentException("Choose a valid MCP logging level.", nameof(level));
        }

        return normalized;
    }

    /// <summary>Determines whether the negotiated protocol uses metadata on individual requests.</summary>
    private static bool UsesModernMetadata(McpInspectorSession session) =>
        string.CompareOrdinal(ReadString(session.Information, "protocolVersion"), ModernProtocolVersion) >= 0;

    /// <summary>Reads a string member when the server supplies one.</summary>
    private static string? ReadString(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.String ? property.GetString() : null;
}
