using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Briareus.Tools.McpInspector;

/// <summary>Parses user-entered settings and formats safe values for the inspector workspace.</summary>
internal static class McpInspectorPresentation
{
    private const int MaximumTraceFileBytes = 40 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Returns configured values that should be removed from diagnostic text.</summary>
    internal static IReadOnlyList<string> FindSecretValues(IEnumerable<string> candidates) => candidates
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .SelectMany(value => value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)
            ? new[] { value, value[(value.IndexOf(' ') + 1)..].Trim() }
            : new[] { value })
        .Where(value => value.Length != 0)
        .Distinct(StringComparer.Ordinal)
        .OrderByDescending(value => value.Length)
        .ToArray();

    /// <summary>Redacts configured credentials and limits the visible size of a diagnostic.</summary>
    internal static string MaskText(string message, IReadOnlyList<string> secrets)
    {
        foreach (var secret in secrets)
        {
            message = message.Replace(secret, "[redacted]", StringComparison.Ordinal);
        }

        const int maximum = 2048;
        return message.Length <= maximum ? message : string.Concat(message.AsSpan(0, maximum), "…");
    }

    /// <summary>Reads the ordered array of process arguments.</summary>
    internal static IReadOnlyList<string> ReadArgumentArray(string text)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "[]" : text);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > 100 ||
            root.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.String || value.GetString()!.Length > 4096))
        {
            throw new ArgumentException("Arguments must be a JSON array of at most 100 strings, each up to 4096 characters.");
        }

        return root.EnumerateArray().Select(value => value.GetString()!).ToArray();
    }

    /// <summary>Reads a JSON object with unique keys and string values.</summary>
    internal static IReadOnlyDictionary<string, string> ReadStringMap(string text, string field)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException($"{field} must be a JSON object with string values.");
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (result.Count >= 64 || string.IsNullOrWhiteSpace(property.Name) || property.Value.ValueKind != JsonValueKind.String ||
                !result.TryAdd(property.Name, property.Value.GetString()!))
            {
                throw new ArgumentException($"{field} can contain up to 64 unique, nonempty keys with string values.");
            }
        }

        return result;
    }

    /// <summary>Reads the file URIs the user has agreed to share as MCP roots.</summary>
    internal static IReadOnlyList<McpInspectorRoot> ReadRoots(string text)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "[]" : text);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > 64)
        {
            throw new ArgumentException("Roots must be a JSON array of at most 64 objects.");
        }

        var roots = new List<McpInspectorRoot>(root.GetArrayLength());
        foreach (var entry in root.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("uri", out var value) ||
                value.ValueKind != JsonValueKind.String || !value.GetString()!.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri) || !uri.IsFile ||
                uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            {
                throw new ArgumentException("Each root must have an absolute file URI in its uri property.");
            }

            string? name = null;
            if (entry.TryGetProperty("name", out var nameValue))
            {
                if (nameValue.ValueKind != JsonValueKind.String)
                {
                    throw new ArgumentException("The optional name of a root must be a string.");
                }

                name = nameValue.GetString();
            }

            roots.Add(new McpInspectorRoot(uri.AbsoluteUri, name));
        }

        return roots;
    }

    /// <summary>Reads a JSON-RPC method with no whitespace, control characters, or reserved prefix.</summary>
    internal static string ReadMethod(string text)
    {
        var method = text.Trim();
        if (method.Length is 0 or > 256 || method.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)) ||
            method.StartsWith("rpc.", StringComparison.Ordinal))
        {
            throw new ArgumentException("Enter a method name up to 256 characters without spaces or the reserved rpc. prefix.");
        }

        return method;
    }

    /// <summary>Reads the negotiated version from the server information in the current session.</summary>
    internal static string? ReadProtocolVersion(JsonElement information) =>
        information.ValueKind == JsonValueKind.Object && information.TryGetProperty("protocolVersion", out var version) &&
        version.ValueKind == JsonValueKind.String ? version.GetString() : null;

    /// <summary>Builds editable defaults for a prompt or resource template completion request.</summary>
    internal static JsonElement CreateCompletionParameters(McpInspectorItem item)
    {
        var isPrompt = item.Kind == McpInspectorPrimitive.Prompts;
        var reference = isPrompt
            ? JsonSerializer.SerializeToElement(new { type = "ref/prompt", name = item.Address })
            : JsonSerializer.SerializeToElement(new { type = "ref/resource", uri = item.Address });
        var name = isPrompt ? FirstPromptArgument(item.Definition) : FirstTemplateArgument(item.Address);
        return JsonSerializer.SerializeToElement(new { @ref = reference, argument = new { name = name ?? "argument", value = "" } });
    }

    /// <summary>Finds the first declared prompt argument when the server advertises one.</summary>
    private static string? FirstPromptArgument(JsonElement definition)
    {
        if (definition.ValueKind != JsonValueKind.Object || !definition.TryGetProperty("arguments", out var arguments) ||
            arguments.ValueKind != JsonValueKind.Array || arguments.GetArrayLength() == 0)
        {
            return null;
        }

        var argument = arguments[0];
        return argument.ValueKind == JsonValueKind.Object && argument.TryGetProperty("name", out var name) &&
            name.ValueKind == JsonValueKind.String ? name.GetString() : null;
    }

    /// <summary>Finds the first variable name in a URI template expression.</summary>
    private static string? FirstTemplateArgument(string template)
    {
        var open = template.IndexOf('{');
        var close = open < 0 ? -1 : template.IndexOf('}', open + 1);
        return close > open + 1
            ? template[(open + 1)..close].TrimStart('+', '#', '.', '/', ';', '?', '&').Split(',', '*', ':')[0]
            : null;
    }

    /// <summary>Returns true when a trace row matches both the category and the search text.</summary>
    internal static bool MatchesTrace(McpInspectorTraceEntry entry, int category, string search)
    {
        var matchesCategory = category switch
        {
            1 => entry.Kind == "Request",
            2 => entry.Kind is "Response" or "Error",
            3 => entry.Kind == "Notification",
            4 => entry.Direction == "stderr" || entry.Method == "notifications/message",
            5 => entry.Issue is not null || entry.Kind == "Error" || entry.Direction == "Diagnostic",
            _ => true
        };

        return matchesCategory && (search.Length == 0 || Contains(entry.Method, search) || Contains(entry.Id, search) ||
            Contains(entry.Kind, search) || Contains(entry.Direction, search) || Contains(entry.Payload, search) ||
            Contains(entry.Details, search) || Contains(entry.Issue, search));
    }

    /// <summary>Matches a case-insensitive substring in an optional trace field.</summary>
    private static bool Contains(string? field, string search) => field?.Contains(search, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Summarizes response blocks while preserving their complete values in the JSON pane.</summary>
    internal static string DescribeContent(JsonElement result)
    {
        const int maximumParts = 4;
        if (result.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        var parts = new List<string>(maximumParts + 1);
        foreach (var group in new[] { "content", "messages", "contents" })
        {
            if (!result.TryGetProperty(group, out var blocks) || blocks.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var entry in blocks.EnumerateArray())
            {
                if (parts.Count == maximumParts)
                {
                    parts.Add("More blocks in the JSON result");
                    return string.Join("  ·  ", parts);
                }

                var block = group == "messages" && entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("content", out var message)
                    ? message : entry;
                if (DescribeBlock(block) is { } description)
                {
                    parts.Add(description);
                }
            }
        }

        if (result.TryGetProperty("structuredContent", out _))
        {
            parts.Add("Structured JSON");
        }

        return string.Join("  ·  ", parts);
    }

    /// <summary>Summarizes a text, media, or resource block without opening or decoding it.</summary>
    private static string? DescribeBlock(JsonElement block)
    {
        if (block.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var type = ReadStringProperty(block, "type");
        var mime = ReadStringProperty(block, "mimeType");
        var uri = ReadStringProperty(block, "uri");
        var text = ReadStringProperty(block, "text");
        var summary = type switch
        {
            "image" => mime is null ? "Image" : $"Image ({mime})",
            "audio" => mime is null ? "Audio" : $"Audio ({mime})",
            "resource_link" => uri is null ? "Resource link" : $"Resource link {uri}",
            "resource" => "Embedded resource",
            "text" when string.IsNullOrWhiteSpace(text) => "Text",
            _ => text ?? uri ?? type
        };

        return summary?.Length > 160 ? string.Concat(summary.AsSpan(0, 160), "…") : summary;
    }

    /// <summary>Reads a string-valued property from a response object.</summary>
    private static string? ReadStringProperty(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Formats the capture metadata and issues associated with a selected trace row.</summary>
    internal static string DescribeTrace(McpInspectorTraceEntry entry)
    {
        var description = new StringBuilder();
        description.Append(entry.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.CurrentCulture));
        description.Append(CultureInfo.CurrentCulture, $"  ·  {entry.Direction}  ·  {entry.Kind}  ·  {entry.ByteCount:N0} bytes");
        if (entry.Method.Length != 0) description.Append($"  ·  {entry.Method}");
        if (entry.Id is not null) description.Append($"  ·  ID {entry.Id}");
        if (entry.LatencyMilliseconds is { } duration) description.Append(CultureInfo.CurrentCulture, $"  ·  {duration:N1} ms");
        if (entry.Details is not null) description.AppendLine().Append(entry.Details);
        if (entry.Issue is not null) description.AppendLine().Append(entry.Issue);
        return description.ToString();
    }

    /// <summary>Reads an outgoing request from a complete, redacted JSON-RPC trace payload.</summary>
    internal static bool TryReadReplay(McpInspectorTraceEntry entry, out string method, out JsonElement? parameters)
    {
        method = string.Empty;
        parameters = null;
        if (entry.Direction != "Sent" || entry.Kind != "Request")
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(entry.Payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("jsonrpc", out var version) ||
                version.ValueKind != JsonValueKind.String || version.GetString() != "2.0" ||
                !root.TryGetProperty("id", out var id) || id.ValueKind is not (JsonValueKind.Number or JsonValueKind.String) ||
                !root.TryGetProperty("method", out var name) || name.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            if (root.TryGetProperty("params", out var arguments))
            {
                if (arguments.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null)) return false;
                parameters = arguments.ValueKind == JsonValueKind.Object ? arguments.Clone() : null;
            }

            method = ReadMethod(name.GetString()!);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Reads a bounded UTF-8 trace from a user-selected path.</summary>
    internal static async Task<string> ReadTraceFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > MaximumTraceFileBytes)
        {
            throw new InvalidDataException("Select an Inspector trace smaller than 40 MB.");
        }

        var bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        try
        {
            var hasBom = bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF });
            return StrictUtf8.GetString(bytes.AsSpan(hasBom ? 3 : 0));
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("The trace file must use UTF-8 encoding.", exception);
        }
    }

    /// <summary>Writes a complete trace atomically in the destination directory and releases temporary files.</summary>
    internal static async Task WriteTraceFileAsync(string path, string payload, CancellationToken cancellationToken)
    {
        var destination = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".briareus-trace-{Guid.NewGuid():N}.tmp");
        var ownsTemporary = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, FileOptions.Asynchronous))
            {
                ownsTemporary = true;
                await using var writer = new StreamWriter(stream, StrictUtf8);
                await writer.WriteAsync(payload.AsMemory(), cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary)
            {
                try { File.Delete(temporary); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}

/// <summary>Provides the display fields used by the shared Briareus list item template.</summary>
/// <param name="Entry">The redacted trace record represented by the row.</param>
internal sealed record McpTraceRow(McpInspectorTraceEntry Entry)
{
    /// <summary>Gets the primary label for a captured message.</summary>
    public string Name => Entry.Method.Length == 0 ? $"{Entry.Direction} · {Entry.Kind}" : $"{Entry.Direction} · {Entry.Method}";

    /// <summary>Gets relevant message dimensions and the local capture time.</summary>
    public string Summary => string.Create(CultureInfo.CurrentCulture,
        $"{Entry.Timestamp.ToLocalTime():HH:mm:ss.fff}  ·  {Entry.Kind}  ·  {Entry.ByteCount:N0} bytes{(Entry.Issue is null ? "" : "  ·  Issue")}");

    /// <summary>Gets the supporting text for the list row.</summary>
    public string Description => Summary;
}
