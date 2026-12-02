using System.Globalization;
using System.Text.Json;
using Briareus.JsonSchema.Core;

namespace Briareus.DevUi.Host;

/// <summary>Uses Briareus's deterministic schema engine to suggest checks for a supplied response.</summary>
internal static class ApiResponseAssistant
{
    private const string Sample = """
        {"status":"ok","orders":[{"id":"order-1","total":15.25}],"hasMore":false}
        """;
    private const int MaximumJsonLength = 32 * 1024;
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    /// <summary>Infers schema and sends a proposed status or JSON Pointer check to the local conversation.</summary>
    internal static string Analyze(string prompt)
    {
        var json = prompt.Trim();
        int? status = null;
        if (json.Equals("sample", StringComparison.OrdinalIgnoreCase))
        {
            json = Sample;
            status = 200;
        }
        else if (json.StartsWith("status=", StringComparison.OrdinalIgnoreCase) && json.IndexOf('\n') is var separator and >= 0)
        {
            if (!int.TryParse(json.AsSpan(7, separator - 7).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ||
                parsed is < 100 or > 599)
            {
                return "Start with a valid HTTP status such as `status=200`, followed by the JSON on the next line.";
            }

            status = parsed;
            json = json[(separator + 1)..].Trim();
        }

        if (json.Length == 0 || json.Length > MaximumJsonLength)
        {
            return "Paste one JSON response of up to 32 KiB of characters, or type **sample**.";
        }

        try
        {
            using var response = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            var schema = JsonSchemaOperations.Infer(json);
            var check = JsonSerializer.Serialize(CreateCheck(response.RootElement, status), Format);
            var hint = "Review the proposed check before copying its values into API Client. " +
                "Sample values should become assertions only if they are expected to remain stable.";
            return schema.Length > MaximumJsonLength
                ? $"{hint}\n\n```json\n{check}\n```\n\nThe inferred schema is too large to include here."
                : $"{hint}\n\n**Proposed API Client check**\n\n```json\n{check}\n```\n\n**Inferred JSON Schema**\n\n```json\n{schema}\n```";
        }
        catch (JsonException)
        {
            return "I could not read a single JSON response. Paste valid JSON, optionally after a `status=200` line, or type **sample**.";
        }
    }

    /// <summary>Suggests a top-level result marker from a fixed set of common public response keys.</summary>
    private static object CreateCheck(JsonElement response, int? status)
    {
        if (response.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in new[] { "status", "success", "ok", "hasMore" })
            {
                if (response.TryGetProperty(name, out var value) &&
                    (value.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number ||
                    value.ValueKind == JsonValueKind.String && value.GetString()?.Length <= 32))
                {
                    return new { expectedStatus = status, jsonPointer = "/" + name, expectedJson = value.GetRawText() };
                }
            }
        }

        return new { expectedStatus = status, jsonPointer = "", expectedJson = "" };
    }
}
