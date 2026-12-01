using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Briareus.JsonSchema.Core;

/// <summary>Infers structural validation keywords by combining observed JSON values.</summary>
internal static class JsonExampleInference
{
    /// <summary>Combines same-position samples and emits their inferred JSON Schema.</summary>
    internal static JsonObject Infer(IEnumerable<JsonElement> examples)
    {
        var alternatives = examples
            .GroupBy(example => example.ValueKind == JsonValueKind.False ? JsonValueKind.True : example.ValueKind)
            .OrderBy(group => group.Key)
            .Select(group => InferKind(group.Key, group))
            .ToArray();

        return alternatives.Length switch
        {
            0 => new JsonObject(),
            1 => alternatives[0],
            _ => new JsonObject { ["anyOf"] = new JsonArray(alternatives) }
        };
    }

    /// <summary>Emits the schema for a single JSON value kind.</summary>
    private static JsonObject InferKind(JsonValueKind kind, IEnumerable<JsonElement> examples) => kind switch
    {
        JsonValueKind.Object => InferObject(examples),
        JsonValueKind.Array => InferArray(examples),
        JsonValueKind.String => new JsonObject { ["type"] = "string" },
        JsonValueKind.Number => new JsonObject { ["type"] = examples.All(IsInteger) ? "integer" : "number" },
        JsonValueKind.True or JsonValueKind.False => new JsonObject { ["type"] = "boolean" },
        JsonValueKind.Null => new JsonObject { ["type"] = "null" },
        _ => throw new FormatException("The example contains an unsupported JSON value.")
    };

    /// <summary>Combines member observations and requires members present in every object.</summary>
    private static JsonObject InferObject(IEnumerable<JsonElement> examples)
    {
        var count = 0;
        var members = new SortedDictionary<string, List<JsonElement>>(StringComparer.Ordinal);

        foreach (var example in examples)
        {
            count++;
            foreach (var member in example.EnumerateObject())
            {
                if (!members.TryGetValue(member.Name, out var values))
                {
                    values = [];
                    members.Add(member.Name, values);
                }

                values.Add(member.Value);
            }
        }

        var schema = new JsonObject { ["type"] = "object" };
        if (members.Count == 0)
        {
            return schema;
        }

        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var (name, values) in members)
        {
            properties.Add(name, Infer(values));
            if (values.Count == count)
            {
                required.Add(name);
            }
        }

        schema["properties"] = properties;
        if (required.Count != 0)
        {
            schema["required"] = required;
        }

        return schema;
    }

    /// <summary>Combines all observed array entries into one item schema.</summary>
    private static JsonObject InferArray(IEnumerable<JsonElement> examples)
    {
        var items = Infer(examples.SelectMany(example => example.EnumerateArray()));
        var schema = new JsonObject { ["type"] = "array" };
        if (items.Count != 0)
        {
            schema["items"] = items;
        }

        return schema;
    }

    /// <summary>Checks integrality using the JSON token without numeric rounding or an exponent limit.</summary>
    private static bool IsInteger(JsonElement example)
    {
        var token = example.GetRawText().AsSpan();
        var exponentStart = token.IndexOfAny('e', 'E');
        var mantissa = exponentStart < 0 ? token : token[..exponentStart];
        var decimalPoint = mantissa.IndexOf('.');
        var fractionalDigits = decimalPoint < 0 ? 0 : mantissa.Length - decimalPoint - 1;
        var trailingZeroes = 0;
        var hasNonzero = false;

        for (var index = mantissa.Length - 1; index >= 0; index--)
        {
            if (mantissa[index] is '.' or '-')
            {
                continue;
            }

            if (mantissa[index] != '0')
            {
                hasNonzero = true;
                break;
            }

            trailingZeroes++;
        }

        if (!hasNonzero)
        {
            return true;
        }

        if (exponentStart < 0)
        {
            return fractionalDigits <= trailingZeroes;
        }

        var exponent = token[(exponentStart + 1)..];
        if (int.TryParse(exponent, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var shift))
        {
            return shift >= fractionalDigits - trailingZeroes;
        }

        return exponent[0] != '-';
    }
}
