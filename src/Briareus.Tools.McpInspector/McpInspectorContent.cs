using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Json.Schema;

namespace Briareus.Tools.McpInspector;

/// <summary>Validates tool values against JSON Schema without retrieving schema documents.</summary>
internal static class McpInspectorSchema
{
    /// <summary>Returns a bounded explanation of a mismatch or an unavailable local schema.</summary>
    public static string? ReadIssue(JsonElement schema, JsonElement instance)
    {
        if (schema.ValueKind is not (JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False))
        {
            return "The server supplied an invalid JSON Schema. Expected a schema object or boolean.";
        }

        if (schema.GetRawText().Length > 128 * 1024 || instance.GetRawText().Length > 512 * 1024)
        {
            return "The schema or its data exceeds the local validation size limit.";
        }

        try
        {
            var schemaRegistry = new SchemaRegistry
            {
                Fetch = static (_, _) => throw new JsonSchemaException("A schema reference could not be resolved within the supplied schema.")
            };
            var compiled = JsonSchema.Build(schema, new BuildOptions
            {
                Dialect = Dialect.Draft202012,
                SchemaRegistry = schemaRegistry
            });
            var evaluation = compiled.Evaluate(instance, new EvaluationOptions
            {
                OutputFormat = OutputFormat.List,
                IncludeApplicatorErrors = true
            });

            return evaluation.IsValid ? null : ReadEvaluationErrors(evaluation);
        }
        catch (Exception exception) when (exception is JsonException or JsonSchemaException or ArgumentException or
            FormatException or InvalidOperationException or NotSupportedException or RegexMatchTimeoutException)
        {
            var message = exception.Message;
            return $"Local schema evaluation could not finish. {(message.Length <= 600 ? message : message[..600] + "…")}";
        }
    }

    /// <summary>Collects a short set of validation failures alongside their instance locations.</summary>
    private static string ReadEvaluationErrors(EvaluationResults evaluation)
    {
        var diagnostics = new List<string>();
        IEnumerable<EvaluationResults> entries = evaluation.Details ?? [evaluation];
        foreach (var entry in entries)
        {
            if (entry.IsValid || entry.Errors is null)
            {
                continue;
            }

            var path = entry.InstanceLocation.ToString();
            foreach (var error in entry.Errors.Values)
            {
                var location = path.Length == 0 ? "$" : path;
                diagnostics.Add($"{location}  {(error.Length <= 350 ? error : error[..350] + "…")}");
                if (diagnostics.Count == 3)
                {
                    return string.Join(Environment.NewLine, diagnostics);
                }
            }
        }

        return diagnostics.Count == 0 ? "The value does not match the JSON Schema." :
            string.Join(Environment.NewLine, diagnostics);
    }
}

/// <summary>Expands RFC 6570 expressions in MCP resource templates.</summary>
internal static class McpInspectorUriTemplate
{
    private const int MaximumUriLength = 32_768;
    private const string ReservedCharacters = ":/?#[]@!$&'()*+,;=";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Expands the template from a JSON object of scalar, list, or map values.</summary>
    public static string Expand(string template, JsonElement variables)
    {
        if (template.Length > 8_192 || variables.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Use a URI template up to 8,192 characters and a JSON object of variables.");
        }

        var result = new StringBuilder();
        var cursor = 0;
        while (cursor < template.Length)
        {
            var boundary = template.AsSpan(cursor).IndexOfAny('{', '}');
            if (boundary == -1)
            {
                result.Append(template.AsSpan(cursor));
                break;
            }

            boundary += cursor;
            var end = template.IndexOf('}', boundary + 1);
            if (template[boundary] == '}' || end == -1)
            {
                throw new FormatException("The resource URI template contains an unmatched brace.");
            }

            result.Append(template.AsSpan(cursor, boundary - cursor));
            AppendExpression(result, template[(boundary + 1)..end], variables);
            cursor = end + 1;
            if (result.Length > MaximumUriLength)
            {
                throw new FormatException("The expanded resource URI exceeds 32,768 characters.");
            }
        }

        if (result.Length > MaximumUriLength)
        {
            throw new FormatException("The expanded resource URI exceeds 32,768 characters.");
        }

        return result.ToString();
    }

    /// <summary>Appends a URI-template operator's prefix and expanded variables.</summary>
    private static void AppendExpression(StringBuilder result, string expression, JsonElement variables)
    {
        if (expression.Length == 0)
        {
            throw new FormatException("The resource URI template contains an empty expression.");
        }

        var settings = Operator.Read(expression[0]);
        var variableNames = settings.IsExplicit ? expression[1..] : expression;
        var first = true;
        foreach (var specification in variableNames.Split(','))
        {
            var (name, explode, prefixLength) = ReadVariable(specification);
            if (!variables.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            foreach (var component in ExpandValue(name, value, explode, prefixLength, settings))
            {
                if (first)
                {
                    result.Append(settings.Prefix);
                    first = false;
                }
                else
                {
                    result.Append(settings.Separator);
                }

                result.Append(component);
                if (result.Length > MaximumUriLength)
                {
                    throw new FormatException("The expanded resource URI exceeds 32,768 characters.");
                }
            }
        }
    }

    /// <summary>Reads a variable name and its optional explode or prefix modifier.</summary>
    private static (string Name, bool Explode, int PrefixLength) ReadVariable(string specification)
    {
        var explode = specification.EndsWith('*');
        var modifier = specification.IndexOf(':');
        var prefixLength = 0;
        string name;
        if (modifier >= 0)
        {
            var digits = specification.AsSpan(modifier + 1);
            if (digits.Length is < 1 or > 4 || digits[0] == '0' ||
                !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out prefixLength))
            {
                throw new FormatException("A URI template prefix must be an integer from 1 to 9999.");
            }

            name = specification[..modifier];
        }
        else
        {
            name = explode ? specification[..^1] : specification;
        }

        if (!IsVariableName(name))
        {
            throw new FormatException($"The URI template contains an invalid variable name '{name}'.");
        }

        return (name, explode, prefixLength);
    }

    /// <summary>Checks the characters allowed in an RFC 6570 variable name.</summary>
    private static bool IsVariableName(string name)
    {
        if (name.Length == 0 || name.StartsWith('.') || name.EndsWith('.') || name.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        for (var index = 0; index < name.Length; index++)
        {
            var character = name[index];
            if (char.IsAsciiLetterOrDigit(character) || character is '_' or '.')
            {
                continue;
            }

            if (!IsPercentTriplet(name, index))
            {
                return false;
            }

            index += 2;
        }

        return true;
    }

    /// <summary>Expands the data for a scalar, list, or associative variable.</summary>
    private static IEnumerable<string> ExpandValue(string name, JsonElement value, bool explode, int prefixLength,
        Operator settings)
    {
        if (value.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object))
        {
            var scalar = ReadScalar(value);
            if (prefixLength > 0)
            {
                scalar = ReadPrefix(scalar, prefixLength);
            }

            yield return NameValue(name, Encode(scalar, settings.AllowReserved), settings);
            yield break;
        }

        if (prefixLength > 0)
        {
            throw new FormatException($"The URI template prefix for '{name}' applies only to scalar values.");
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            var values = value.EnumerateArray().Select(entry => Encode(ReadScalar(entry), settings.AllowReserved));
            foreach (var component in ExpandList(name, values, explode, settings))
            {
                yield return component;
            }

            yield break;
        }

        var pairs = value.EnumerateObject().Select(entry => (Key: Encode(entry.Name, settings.AllowReserved),
            Value: Encode(ReadScalar(entry.Value), settings.AllowReserved)));
        if (explode)
        {
            foreach (var pair in pairs)
            {
                yield return pair.Value.Length == 0 && settings.OmitEmptyEquals ? pair.Key : $"{pair.Key}={pair.Value}";
            }
        }
        else if (pairs.Any())
        {
            yield return NameValue(name, string.Join(',', pairs.SelectMany(pair => new[] { pair.Key, pair.Value })), settings);
        }
    }

    /// <summary>Joins a list with commas or gives each list value its own expanded component.</summary>
    private static IEnumerable<string> ExpandList(string name, IEnumerable<string> values, bool explode, Operator settings)
    {
        using var iterator = values.GetEnumerator();
        if (!iterator.MoveNext())
        {
            yield break;
        }

        if (explode)
        {
            do
            {
                yield return NameValue(name, iterator.Current, settings);
            }
            while (iterator.MoveNext());
        }
        else
        {
            var list = new StringBuilder(iterator.Current);
            while (iterator.MoveNext())
            {
                list.Append(',').Append(iterator.Current);
                if (list.Length > MaximumUriLength)
                {
                    throw new FormatException("The expanded resource URI exceeds 32,768 characters.");
                }
            }

            yield return NameValue(name, list.ToString(), settings);
        }
    }

    /// <summary>Emits a named value for query and path-parameter operators.</summary>
    private static string NameValue(string name, string value, Operator settings) => !settings.Named ? value :
        value.Length == 0 && settings.OmitEmptyEquals ? name : $"{name}={value}";

    /// <summary>Returns the wire spelling of a scalar and rejects nested composite values.</summary>
    private static string ReadScalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        JsonValueKind.Null => string.Empty,
        _ => throw new FormatException("A URI template list or map can contain only scalar values.")
    };

    /// <summary>Takes a prefix counted in Unicode scalars rather than UTF-16 code units.</summary>
    private static string ReadPrefix(string value, int length)
    {
        var offset = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (length-- == 0)
            {
                return value[..offset];
            }

            offset += rune.Utf16SequenceLength;
        }

        return value;
    }

    /// <summary>Encodes UTF-8 bytes according to the template operator's reserved-character behavior.</summary>
    private static string Encode(string value, bool allowReserved)
    {
        if (value.Length > MaximumUriLength)
        {
            throw new FormatException("A resource URI template variable exceeds 32,768 characters.");
        }

        var encoded = new StringBuilder();
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsAsciiLetterOrDigit(character) || character is '-' or '.' or '_' or '~' ||
                (allowReserved && ReservedCharacters.Contains(character)))
            {
                encoded.Append(character);
            }
            else if (allowReserved && IsPercentTriplet(value, index))
            {
                encoded.Append(value.AsSpan(index, 3));
                index += 2;
            }
            else
            {
                var length = char.IsHighSurrogate(character) ? 2 : 1;
                if (length > value.Length - index)
                {
                    throw new FormatException("The resource URI template contains an invalid Unicode character.");
                }

                AppendEncodedScalar(encoded, value.AsSpan(index, length));
                index += length - 1;
            }
        }

        return encoded.ToString();
    }

    /// <summary>Appends the percent-encoded UTF-8 sequence of a Unicode scalar.</summary>
    private static void AppendEncodedScalar(StringBuilder output, ReadOnlySpan<char> scalar)
    {
        Span<byte> bytes = stackalloc byte[4];
        var length = StrictUtf8.GetBytes(scalar, bytes);
        foreach (var value in bytes[..length])
        {
            output.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Checks whether a string contains a percent-encoded octet at the specified position.</summary>
    private static bool IsPercentTriplet(string value, int index) => index + 2 < value.Length && value[index] == '%' &&
        char.IsAsciiHexDigit(value[index + 1]) && char.IsAsciiHexDigit(value[index + 2]);

    /// <summary>Defines the prefix, separator, and escaping behavior of an expression operator.</summary>
    /// <param name="Prefix">The text preceding the first component.</param>
    /// <param name="Separator">The character between expanded components.</param>
    /// <param name="AllowReserved">Whether to preserve reserved URI characters.</param>
    /// <param name="Named">Whether scalar and list values must include the variable name.</param>
    /// <param name="OmitEmptyEquals">Whether an empty named value excludes the equals sign.</param>
    /// <param name="IsExplicit">Whether the first expression character is the operator.</param>
    private readonly record struct Operator(string Prefix, char Separator, bool AllowReserved = false, bool Named = false,
        bool OmitEmptyEquals = false, bool IsExplicit = true)
    {
        /// <summary>Returns the expansion settings for an optional expression operator.</summary>
        public static Operator Read(char value) => value switch
        {
            '+' => new("", ',', AllowReserved: true),
            '#' => new("#", ',', AllowReserved: true),
            '.' => new(".", '.'),
            '/' => new("/", '/'),
            ';' => new(";", ';', Named: true, OmitEmptyEquals: true),
            '?' => new("?", '&', Named: true),
            '&' => new("&", '&', Named: true),
            _ => new("", ',', IsExplicit: false)
        };
    }
}
