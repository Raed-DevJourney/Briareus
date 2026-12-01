using System.Text.Json;

namespace Briareus.JsonSchema.Core;

/// <summary>Indexes local JSON Schema references and checks the supported schema vocabulary.</summary>
internal sealed class JsonSchemaStructure
{
    private static readonly HashSet<string> SupportedDialects = new(StringComparer.Ordinal)
    {
        "https://json-schema.org/draft/2020-12/schema",
        "https://json-schema.org/draft/2019-09/schema",
        "http://json-schema.org/draft-07/schema",
        "https://json-schema.org/draft-07/schema"
    };

    private readonly JsonElement root;
    private readonly Dictionary<string, JsonElement> anchors = new(StringComparer.Ordinal);
    private readonly List<string> references = [];

    /// <summary>Checks the document and indexes referenced anchors before generation.</summary>
    internal JsonSchemaStructure(JsonElement root)
    {
        this.root = root;
        Index(root, isRoot: true);
        foreach (var reference in references.Distinct(StringComparer.Ordinal))
        {
            Resolve(reference);
        }
    }

    /// <summary>Resolves an in-document pointer or anchor without network and filesystem access.</summary>
    internal JsonElement Resolve(string reference)
    {
        var fragment = DecodeFragment(reference);
        if (fragment.Length == 0)
        {
            return root;
        }

        if (!fragment.StartsWith('/'))
        {
            return anchors.TryGetValue(fragment, out var named)
                ? named
                : throw new FormatException($"The local JSON Schema anchor '{reference}' does not exist.");
        }

        var element = root;
        foreach (var rawToken in fragment[1..].Split('/'))
        {
            var token = DecodePointerToken(rawToken);
            element = element.ValueKind switch
            {
                JsonValueKind.Object when element.TryGetProperty(token, out var property) => property,
                JsonValueKind.Array when TryArrayIndex(token, element.GetArrayLength(), out var index) => element[index],
                _ => throw new FormatException($"The local JSON Schema reference '{reference}' does not exist.")
            };
        }

        CheckSchemaValue(element);
        return element;
    }

    /// <summary>Returns the annotation or last pointer token to use as a referenced model name.</summary>
    internal static string ReferenceName(string reference)
    {
        var fragment = DecodeFragment(reference);
        return fragment.Length == 0
            ? "Root"
            : DecodePointerToken(fragment[(fragment.LastIndexOf('/') + 1)..]);
    }

    /// <summary>Validates basic schema keyword structure and walks the standard subschema positions.</summary>
    private void Index(JsonElement schema, bool isRoot = false)
    {
        CheckSchemaValue(schema);
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var keyword in schema.EnumerateObject())
        {
            switch (keyword.Name)
            {
                case "$schema":
                    var dialect = ReadString(keyword.Value, keyword.Name);
                    if (!SupportedDialects.Contains(dialect.TrimEnd('#')))
                    {
                        throw new FormatException($"The JSON Schema dialect '{dialect}' is unsupported.");
                    }
                    break;
                case "$id" when !isRoot:
                    throw new FormatException("Nested '$id' values create independent schema resources. Use local '$defs' in a single resource.");
                case "$id":
                case "title":
                case "description":
                    ReadString(keyword.Value, keyword.Name);
                    break;
                case "$ref":
                    references.Add(ReadString(keyword.Value, keyword.Name));
                    break;
                case "$anchor":
                    var anchor = ReadString(keyword.Value, keyword.Name);
                    if (anchor.Length == 0 || !anchors.TryAdd(anchor, schema))
                    {
                        throw new FormatException($"The JSON Schema anchor '{anchor}' is empty or duplicated.");
                    }
                    break;
                case "$dynamicRef":
                case "$recursiveRef":
                case "$dynamicAnchor":
                case "$recursiveAnchor":
                    throw new FormatException($"The JSON Schema keyword '{keyword.Name}' uses dynamic reference scope and is unsupported.");
                case "$defs":
                case "definitions":
                case "properties":
                case "patternProperties":
                case "dependentSchemas":
                    CheckKind(keyword.Value, JsonValueKind.Object, keyword.Name);
                    foreach (var member in keyword.Value.EnumerateObject())
                    {
                        Index(member.Value);
                    }
                    break;
                case "allOf":
                case "anyOf":
                case "oneOf":
                case "prefixItems":
                    CheckKind(keyword.Value, JsonValueKind.Array, keyword.Name);
                    if (keyword.Value.GetArrayLength() == 0)
                    {
                        throw new FormatException($"The JSON Schema keyword '{keyword.Name}' must contain at least one schema.");
                    }
                    foreach (var member in keyword.Value.EnumerateArray())
                    {
                        Index(member);
                    }
                    break;
                case "items" when keyword.Value.ValueKind == JsonValueKind.Array:
                    throw new FormatException("Array-valued 'items' is unsupported. Use a single item schema for C# list properties.");
                case "items":
                case "additionalProperties":
                case "not":
                case "contains":
                case "propertyNames":
                case "if":
                case "then":
                case "else":
                case "unevaluatedProperties":
                case "unevaluatedItems":
                case "additionalItems":
                case "contentSchema":
                    Index(keyword.Value);
                    break;
                case "dependencies":
                    CheckKind(keyword.Value, JsonValueKind.Object, keyword.Name);
                    foreach (var dependency in keyword.Value.EnumerateObject())
                    {
                        if (dependency.Value.ValueKind != JsonValueKind.Array)
                        {
                            Index(dependency.Value);
                        }
                    }
                    break;
                case "type" when keyword.Value.ValueKind != JsonValueKind.String:
                    ReadStrings(keyword.Value, keyword.Name, requiredCount: 1);
                    break;
                case "required":
                    ReadStrings(keyword.Value, keyword.Name);
                    break;
                case "enum":
                    CheckKind(keyword.Value, JsonValueKind.Array, keyword.Name);
                    if (keyword.Value.GetArrayLength() == 0)
                    {
                        throw new FormatException("The JSON Schema keyword 'enum' must contain at least one value.");
                    }
                    break;
            }
        }
    }

    /// <summary>Reads a schema string annotation with a targeted diagnostic.</summary>
    internal static string ReadString(JsonElement value, string keyword)
    {
        CheckKind(value, JsonValueKind.String, keyword);
        return value.GetString()!;
    }

    /// <summary>Reads a schema array of distinct strings.</summary>
    internal static string[] ReadStrings(JsonElement value, string keyword, int requiredCount = 0)
    {
        CheckKind(value, JsonValueKind.Array, keyword);
        var strings = value.EnumerateArray().Select(item => ReadString(item, keyword)).ToArray();
        if (strings.Length < requiredCount || strings.Distinct(StringComparer.Ordinal).Count() != strings.Length)
        {
            throw new FormatException($"The JSON Schema keyword '{keyword}' must contain distinct strings.");
        }

        return strings;
    }

    /// <summary>Reads an optional keyword in a schema object.</summary>
    internal static JsonElement Keyword(JsonElement schema, string name) =>
        schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty(name, out var value) ? value : default;

    /// <summary>Rejects tokens other than schema objects and booleans.</summary>
    private static void CheckSchemaValue(JsonElement schema)
    {
        if (schema.ValueKind is not (JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False))
        {
            throw new FormatException("A JSON Schema must be an object or a boolean.");
        }
    }

    /// <summary>Rejects an incorrectly typed standard keyword value.</summary>
    private static void CheckKind(JsonElement value, JsonValueKind expected, string keyword)
    {
        if (value.ValueKind != expected)
        {
            throw new FormatException($"The JSON Schema keyword '{keyword}' expects a JSON {expected.ToString().ToLowerInvariant()}.");
        }
    }

    /// <summary>Accepts only references to the current document and decodes their URI fragments.</summary>
    private static string DecodeFragment(string reference)
    {
        if (!reference.StartsWith('#'))
        {
            throw new FormatException($"The JSON Schema reference '{reference}' is external. Only local references beginning with '#' are supported.");
        }

        return Uri.UnescapeDataString(reference[1..]);
    }

    /// <summary>Decodes a JSON Pointer segment according to RFC 6901.</summary>
    private static string DecodePointerToken(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '~' && (++index >= value.Length || value[index] is not ('0' or '1')))
            {
                throw new FormatException("A local JSON Schema reference contains an invalid JSON Pointer escape.");
            }
        }

        return value.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
    }

    /// <summary>Checks the canonical zero-based index syntax for pointer segments addressing arrays.</summary>
    private static bool TryArrayIndex(string token, int size, out int index)
    {
        index = -1;
        return token.Length != 0 && (token.Length == 1 || token[0] != '0')
            && token.All(char.IsAsciiDigit)
            && int.TryParse(token, out index)
            && index < size;
    }
}
