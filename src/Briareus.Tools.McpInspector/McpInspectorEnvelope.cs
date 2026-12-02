using System.Text.Json;

namespace Briareus.Tools.McpInspector;

/// <summary>Describes the JSON-RPC envelope captured by the inspector.</summary>
/// <param name="Kind">The envelope type.</param>
/// <param name="Method">The requested method, when present.</param>
/// <param name="IdKey">A correlation key that distinguishes string and numeric identifiers.</param>
/// <param name="Id">The readable request identifier.</param>
/// <param name="Issue">The envelope validation issues.</param>
internal sealed record McpInspectorEnvelope(string Kind, string Method, string? IdKey, string? Id, string? Issue)
{
    /// <summary>Classifies an envelope and reports observable JSON-RPC structural problems.</summary>
    internal static McpInspectorEnvelope Inspect(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new McpInspectorEnvelope("Invalid", string.Empty, null, null, "Expected one JSON-RPC object.");
        }

        var issues = new List<string>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (root.EnumerateObject().Any(property => !names.Add(property.Name)))
        {
            issues.Add("Duplicate members occur in the JSON-RPC object.");
        }

        if (!root.TryGetProperty("jsonrpc", out var version) || version.ValueKind != JsonValueKind.String ||
            version.GetString() != "2.0")
        {
            issues.Add("The jsonrpc field must be 2.0.");
        }

        var hasId = root.TryGetProperty("id", out var id);
        var (key, label) = ReadId(id);
        var hasMethod = root.TryGetProperty("method", out var methodValue);
        var method = hasMethod && methodValue.ValueKind == JsonValueKind.String
            ? methodValue.GetString() ?? string.Empty : string.Empty;
        var hasResult = root.TryGetProperty("result", out _);
        var hasError = root.TryGetProperty("error", out var error);
        string kind;
        if (hasMethod)
        {
            kind = hasId ? "Request" : "Notification";
            if (string.IsNullOrWhiteSpace(method) || hasResult || hasError)
            {
                issues.Add("A method call needs a method name and cannot contain a result or error.");
            }
            if (hasId && key is null)
            {
                issues.Add("A request ID must be a string or a number.");
            }
            if (root.TryGetProperty("params", out var parameters) &&
                parameters.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object))
            {
                issues.Add("The params field must be an object or array.");
            }
        }
        else
        {
            kind = hasError ? "Error" : hasResult ? "Response" : "Invalid";
            if (hasResult == hasError)
            {
                issues.Add("A response needs exactly one of result or error.");
            }
            if (!hasId || (key is null && !(hasError && id.ValueKind == JsonValueKind.Null)))
            {
                issues.Add("The response is missing a valid request ID.");
            }
            if (hasError && !ValidError(error))
            {
                issues.Add("The error must contain an integer code and a message string.");
            }
        }

        return new McpInspectorEnvelope(kind, method, key, label, issues.Count > 0 ? string.Join(" ", issues) : null);
    }

    /// <summary>Retains both the displayed identifier and its first-level JSON type.</summary>
    private static (string? Key, string? Label) ReadId(JsonElement id) => id.ValueKind switch
    {
        JsonValueKind.String => ("string:" + id.GetString(), id.GetString()),
        JsonValueKind.Number => ("number:" + id.GetRawText(), id.GetRawText()),
        JsonValueKind.Null => (null, "null"),
        _ => (null, null)
    };

    /// <summary>Checks the required fields of a JSON-RPC error.</summary>
    private static bool ValidError(JsonElement error) => error.ValueKind == JsonValueKind.Object &&
        error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number &&
        code.TryGetInt32(out _) && error.TryGetProperty("message", out var message) &&
        message.ValueKind == JsonValueKind.String;
}
