using System.Globalization;
using System.Text.Json.Nodes;

namespace Briareus.JsonSchema.Core;

/// <summary>Builds finite, editable examples from schemas produced by the C# source workflow.</summary>
internal sealed class CSharpSchemaExample
{
    private readonly JsonObject root;
    private readonly HashSet<JsonObject> activeSchemas = [];
    private int remainingNodes = 4096;

    /// <summary>Retains the root for resolving generated local references.</summary>
    internal CSharpSchemaExample(JsonObject root) => this.root = root;

    /// <summary>Creates a best-effort example with standard placeholders and bounded recursion.</summary>
    internal JsonNode? Create() => Build(root, 0).Value;

    /// <summary>Builds an example, stopping when a recursive shape offers no finite alternative.</summary>
    private Example Build(JsonObject schema, int depth)
    {
        if (depth > 64 || remainingNodes-- <= 0 || !activeSchemas.Add(schema))
        {
            return default;
        }

        try
        {
            if (schema["$ref"]?.GetValue<string>() is { } reference)
            {
                var target = reference == "#" ? root : (JsonObject)root["$defs"]![
                    Uri.UnescapeDataString(reference["#/$defs/".Length..])
                        .Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)]!;
                return Build(target, depth + 1);
            }

            if (schema["examples"] is JsonArray { Count: > 0 } examples)
            {
                return new Example(true, examples[0]?.DeepClone());
            }

            if (schema["enum"] is JsonArray { Count: > 0 } values)
            {
                return new Example(true, values[0]?.DeepClone());
            }

            if (schema["anyOf"] is JsonArray alternatives)
            {
                foreach (var alternative in alternatives.OfType<JsonObject>())
                {
                    var example = Build(alternative, depth + 1);
                    if (example.Complete)
                    {
                        return example;
                    }
                }

                return default;
            }

            return schema["type"]?.GetValue<string>() switch
            {
                "object" => BuildObject(schema, depth),
                "array" => BuildArray(schema, depth),
                "string" => new Example(true, BuildString(schema)),
                "integer" => BuildNumber(schema, integer: true),
                "number" => BuildNumber(schema, integer: false),
                "boolean" => new Example(true, JsonValue.Create(false)),
                _ => new Example(true, null)
            };
        }
        finally
        {
            activeSchemas.Remove(schema);
        }
    }

    /// <summary>Populates required and finite optional members to show the DTO's document shape.</summary>
    private Example BuildObject(JsonObject schema, int depth)
    {
        var result = new JsonObject();
        if (schema["properties"] is not JsonObject properties)
        {
            return new Example(true, result);
        }

        var required = (schema["required"] as JsonArray)?.Select(name => name!.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal) ?? [];
        var complete = true;
        foreach (var (name, shape) in properties.OrderByDescending(member => required.Contains(member.Key)))
        {
            var example = Build((JsonObject)shape!, depth + 1);
            if (example.Complete || required.Contains(name))
            {
                result.Add(name, example.Value);
                complete &= example.Complete;
            }
        }

        return new Example(complete, result);
    }

    /// <summary>Builds a short collection respecting the generated cardinality bounds when feasible.</summary>
    private Example BuildArray(JsonObject schema, int depth)
    {
        var result = new JsonArray();
        var minimum = DecimalKeyword(schema, "minItems") ?? 0;
        var maximum = DecimalKeyword(schema, "maxItems") ?? decimal.MaxValue;
        if (schema["items"] is JsonObject items)
        {
            var count = Math.Min(Math.Max(minimum, 1), Math.Min(maximum, 64));
            for (var index = 0; index < count; index++)
            {
                var example = Build(items, depth + 1);
                if (!example.Complete)
                {
                    break;
                }

                result.Add(example.Value);
            }
        }

        return new Example(result.Count >= minimum, result);
    }

    /// <summary>Uses valid placeholders for known string formats and adjusts unformatted lengths.</summary>
    private static JsonValue? BuildString(JsonObject schema)
    {
        var value = schema["format"]?.GetValue<string>() switch
        {
            "date-time" => "2000-01-01T00:00:00Z",
            "date" => "2000-01-01",
            "time-local" or "time-span" => "00:00:00",
            "uuid" => "00000000-0000-0000-0000-000000000000",
            "uri" or "uri-reference" => "https://example.test/",
            "email" => "user@example.test",
            "version" => "1.0",
            _ => null
        };

        if (value is not null)
        {
            return JsonValue.Create(value);
        }

        var minimum = DecimalKeyword(schema, "minLength") ?? 0;
        var maximum = DecimalKeyword(schema, "maxLength") ?? decimal.MaxValue;
        var length = (int)Math.Min(Math.Max(minimum, 4), Math.Min(maximum, 256));
        return JsonValue.Create(schema["contentEncoding"]?.GetValue<string>() == "base64"
            ? "AA=="
            : "text".PadRight(length, 'x')[..length]);
    }

    /// <summary>Chooses a finite number within declarative bounds when possible.</summary>
    private static Example BuildNumber(JsonObject schema, bool integer)
    {
        var minimum = DecimalKeyword(schema, "minimum") ?? decimal.MinValue;
        var maximum = DecimalKeyword(schema, "maximum") ?? decimal.MaxValue;
        var exclusiveMinimum = DecimalKeyword(schema, "exclusiveMinimum");
        var exclusiveMaximum = DecimalKeyword(schema, "exclusiveMaximum");
        if (integer)
        {
            minimum = Math.Ceiling(minimum);
            maximum = Math.Floor(maximum);
            if (exclusiveMinimum is { } low && low < decimal.MaxValue)
            {
                minimum = Math.Max(minimum, Math.Floor(low) + 1);
            }

            if (exclusiveMaximum is { } high && high > decimal.MinValue)
            {
                maximum = Math.Min(maximum, Math.Ceiling(high) - 1);
            }
        }
        else
        {
            minimum = Math.Max(minimum, exclusiveMinimum ?? decimal.MinValue);
            maximum = Math.Min(maximum, exclusiveMaximum ?? decimal.MaxValue);
        }

        if (minimum > maximum)
        {
            return default;
        }

        var number = Math.Clamp(0m, minimum, maximum);
        if (!integer && (number == exclusiveMinimum || number == exclusiveMaximum))
        {
            number = minimum / 2 + maximum / 2;
        }

        return new Example(number != exclusiveMinimum && number != exclusiveMaximum, JsonValue.Create(number));
    }

    /// <summary>Reads a generated decimal keyword without depending on its JSON node storage type.</summary>
    private static decimal? DecimalKeyword(JsonObject schema, string keyword) =>
        decimal.TryParse(schema[keyword]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    /// <summary>A candidate sample value and whether it can be included as an example.</summary>
    /// <param name="Complete">Whether every required part of the sample could be populated.</param>
    /// <param name="Value">The example JSON value.</param>
    private readonly record struct Example(bool Complete, JsonNode? Value);
}
