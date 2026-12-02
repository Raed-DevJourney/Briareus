using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Briareus.Tools.McpInspector;

/// <summary>Removes known connection secrets and common credential fields from diagnostic output.</summary>
internal sealed partial class McpInspectorRedactor
{
    private const string Replacement = "[redacted]";
    private readonly string[] secrets;

    /// <summary>Records configured credentials in memory for this trace only.</summary>
    internal McpInspectorRedactor(IEnumerable<string>? secrets)
    {
        this.secrets = (secrets ?? []).SelectMany(SecretForms).Distinct(StringComparer.Ordinal)
            .OrderByDescending(value => value.Length).ToArray();
    }

    /// <summary>Redacts structured fields without invalidating the JSON envelope.</summary>
    internal string Json(JsonElement root)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            WriteElement(writer, root);
        }

        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }

    /// <summary>Redacts known values and common credential assignments in text diagnostics.</summary>
    internal string Text(string input)
    {
        foreach (var secret in secrets)
        {
            if (input.Equals(secret, StringComparison.Ordinal))
            {
                return Replacement;
            }

            if (secret.Length >= 3)
            {
                input = input.Replace(secret, Replacement, StringComparison.Ordinal);
            }
        }

        return CredentialAssignments().Replace(input, "$1" + Replacement);
    }

    /// <summary>Recursively preserves JSON structure and redacts credential values.</summary>
    private void WriteElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                var isElicitation = element.TryGetProperty("action", out var action) && action.ValueKind == JsonValueKind.String &&
                    action.GetString() is "accept" or "decline" or "cancel";
                foreach (var property in element.EnumerateObject())
                {
                    writer.WritePropertyName(Text(property.Name));
                    if (IsSensitive(property.Name) || (isElicitation && property.NameEquals("content")))
                    {
                        writer.WriteStringValue(Replacement);
                    }
                    else
                    {
                        WriteElement(writer, property.Value);
                    }
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteElement(writer, item);
                }
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(Text(element.GetString()!));
                break;
            case JsonValueKind.Number:
                var number = element.GetRawText();
                var safeNumber = Text(number);
                if (number == safeNumber)
                {
                    element.WriteTo(writer);
                }
                else
                {
                    writer.WriteStringValue(safeNumber);
                }
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    /// <summary>Recognizes conventional credential property names across casing and separators.</summary>
    private static bool IsSensitive(string name)
    {
        var normalized = string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return normalized is "authorization" or "proxyauthorization" or "oauth" or "oauth2" or "cookie" or "setcookie" or
            "password" or "passwd" or "secret" or "token" or "bearertoken" or "mcpsessionid" or
            "sessiontoken" or "credentials" or "apikey" or "xapikey" or "accesstoken" or "refreshtoken" or
            "idtoken" or "clientsecret" or "privatekey" or "codeverifier" or "connectionstring" or
            "inputresponses" or "requeststate";
    }

    /// <summary>Matches both a full authorization value and its standalone credential.</summary>
    private static IEnumerable<string> SecretForms(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            yield break;
        }

        yield return value;
        var separator = value.IndexOf(' ');
        if (separator > 0 && (value[..separator].Equals("Bearer", StringComparison.OrdinalIgnoreCase) ||
                             value[..separator].Equals("Basic", StringComparison.OrdinalIgnoreCase)))
        {
            var token = value[(separator + 1)..].Trim();
            if (token.Length != 0)
            {
                yield return token;
            }
        }
    }

    /// <summary>Finds conventional credential assignments in process output and text bodies.</summary>
    [GeneratedRegex("""(\b(?:proxy-authorization|authorization|x-api-key|api[_-]?key|access[_-]?token|refresh[_-]?token|client[_-]?secret|password|cookie|mcp-session-id)["']?\s*[:=]\s*)[^\r\n]*""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex CredentialAssignments();
}
