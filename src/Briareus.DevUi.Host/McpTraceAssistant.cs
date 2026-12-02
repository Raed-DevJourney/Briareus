using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Briareus.DevUi.Host;

/// <summary>Summarizes exported MCP Inspector metadata without replaying requests or returning payloads.</summary>
internal static class McpTraceAssistant
{
    private const int MaximumInputCharacters = 65536;
    private const string Sample = """
        {"version":1,"entries":[
          {"direction":"Sent","kind":"Request","method":"server/discover"},
          {"direction":"Received","kind":"Response","method":"server/discover","latencyMilliseconds":12.5},
          {"direction":"Sent","kind":"Request","method":"tools/list"},
          {"direction":"Received","kind":"Response","method":"tools/list","latencyMilliseconds":23.4}
        ]}
        """;

    /// <summary>Accepts a version-one Briareus trace or the bundled synthetic example.</summary>
    internal static string Analyze(string input)
    {
        if (input.Trim().Equals("sample", StringComparison.OrdinalIgnoreCase))
        {
            input = Sample;
        }

        if (input.Length > MaximumInputCharacters)
        {
            return "Choose a redacted Briareus trace excerpt of at most 65,536 characters.";
        }

        try
        {
            using var document = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = 40 });
            var root = document.RootElement;
            var version = ReadMember(root, "version");
            var entries = ReadMember(root, "entries");
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1 ||
                entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() > 400)
            {
                return "Paste a version-one JSON trace exported by Briareus MCP Inspector, or enter **sample**.";
            }

            return Summarize(entries);
        }
        catch (JsonException)
        {
            return "Paste a valid JSON trace exported by Briareus MCP Inspector, or enter **sample**.";
        }
    }

    /// <summary>Summarizes in-memory metadata while excluding payloads, IDs, details, and diagnostic text.</summary>
    private static string Summarize(JsonElement entries)
    {
        var result = new StringBuilder();
        var methodCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var requests = 0;
        var responses = 0;
        var notifications = 0;
        var problems = 0;
        var timed = 0;
        var totalMilliseconds = 0d;
        var longest = 0d;
        foreach (var entry in entries.EnumerateArray())
        {
            var kind = ReadText(entry, "kind");
            requests += kind == "Request" ? 1 : 0;
            responses += kind is "Response" or "Error" ? 1 : 0;
            notifications += kind == "Notification" ? 1 : 0;
            problems += kind is "Error" or "Invalid" or "Omitted" ||
                ReadMember(entry, "issue").ValueKind == JsonValueKind.String ? 1 : 0;
            if (kind == "Request" && ReadText(entry, "method") is { } method && IsSupportedMethodName(method))
            {
                methodCounts[method] = methodCounts.GetValueOrDefault(method) + 1;
            }

            var duration = ReadMember(entry, "latencyMilliseconds");
            if (duration.ValueKind == JsonValueKind.Number && duration.TryGetDouble(out var milliseconds) &&
                milliseconds is >= 0 and <= 86_400_000)
            {
                timed++;
                totalMilliseconds += milliseconds;
                longest = Math.Max(longest, milliseconds);
            }
        }

        result.AppendLine("### MCP trace summary");
        result.AppendLine(CultureInfo.InvariantCulture, $"- Entries: {entries.GetArrayLength()}");
        result.AppendLine(CultureInfo.InvariantCulture, $"- Requests: {requests}");
        result.AppendLine(CultureInfo.InvariantCulture, $"- Responses: {responses}");
        result.AppendLine(CultureInfo.InvariantCulture, $"- Notifications: {notifications}");
        result.AppendLine(CultureInfo.InvariantCulture, $"- Problem entries: {problems}");
        if (timed != 0)
        {
            result.AppendLine(CultureInfo.InvariantCulture, $"- Correlated timings: {timed}, average {totalMilliseconds / timed:F1} ms, slowest {longest:F1} ms");
        }

        foreach (var (method, count) in methodCounts.OrderByDescending(pair => pair.Value)
                     .ThenBy(pair => pair.Key, StringComparer.Ordinal).Take(8))
        {
            result.AppendLine(CultureInfo.InvariantCulture, $"- `{method}`: {count}");
        }

        return result.ToString();
    }

    /// <summary>Recognizes short method names safe to display as code.</summary>
    private static bool IsSupportedMethodName(string method) => method.Length is > 0 and <= 100 &&
        method.All(character => char.IsAsciiLetterOrDigit(character) || character is '/' or '.' or '-' or '_');

    /// <summary>Reads an optional textual property from an event.</summary>
    private static string? ReadText(JsonElement element, string name) =>
        ReadMember(element, name) is { ValueKind: JsonValueKind.String } member ? member.GetString() : null;

    /// <summary>Safely reads an optional property from an event.</summary>
    private static JsonElement ReadMember(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var member) ? member : default;
}
