using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Briareus.Tools.YamlEditor;

/// <summary>Resolves YAML 1.2 core scalar tags and their values for mapping key comparisons.</summary>
internal static partial class YamlScalarIdentity
{
    /// <summary>The namespace used by the predefined YAML tags.</summary>
    internal const string CoreTagPrefix = "tag:yaml.org,2002:";
    private const string StringTag = CoreTagPrefix + "str";
    private const string NullTag = CoreTagPrefix + "null";
    private const string BooleanTag = CoreTagPrefix + "bool";
    private const string IntegerTag = CoreTagPrefix + "int";
    private const string FloatTag = CoreTagPrefix + "float";
    private const string SequenceTag = CoreTagPrefix + "seq";
    private const string MappingTag = CoreTagPrefix + "map";
    private const int MaximumConvertedDigits = 1024;
    private const RegexOptions ScalarPatternOptions = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    /// <summary>Creates the resolved tag, comparison value, and any explicit tag error for a scalar.</summary>
    internal static Identity Create(Scalar scalar)
    {
        var value = scalar.Value;
        if (scalar.Tag == "!" || (scalar.Tag.IsEmpty && scalar.Style != ScalarStyle.Plain))
        {
            return new(StringTag, value);
        }

        if (scalar.Tag.IsEmpty || scalar.Tag.IsNonSpecific)
        {
            return ResolveImplicitTag(value);
        }

        var tag = scalar.Tag.Value;
        return tag switch
        {
            NullTag when IsNull(value) => new(tag, string.Empty),
            BooleanTag when IsBoolean(value) => new(tag, value.ToLowerInvariant()),
            IntegerTag when IntegerPattern().IsMatch(value) => new(tag, NormalizeInteger(value)),
            FloatTag when IsFloat(value) => new(tag, NormalizeFloat(value)),
            NullTag or BooleanTag or IntegerTag or FloatTag or SequenceTag or MappingTag =>
                new(tag, value, $"The scalar is incompatible with its explicit !!{tag[CoreTagPrefix.Length..]} tag."),
            _ => new(tag, value)
        };
    }

    /// <summary>Identifies the built-in tags whose node types the validator understands.</summary>
    internal static bool IsCoreTag(string tag) => tag is StringTag or NullTag or BooleanTag or IntegerTag or FloatTag or SequenceTag or MappingTag;

    /// <summary>Resolves an unquoted scalar according to the YAML 1.2 core schema.</summary>
    private static Identity ResolveImplicitTag(string value)
    {
        if (IsNull(value))
        {
            return new(NullTag, string.Empty);
        }

        if (IsBoolean(value))
        {
            return new(BooleanTag, value.ToLowerInvariant());
        }

        if (value[0] is >= '0' and <= '9' or '+' or '-' or '.')
        {
            if (IntegerPattern().IsMatch(value))
            {
                return new(IntegerTag, NormalizeInteger(value));
            }

            if (IsFloat(value))
            {
                return new(FloatTag, NormalizeFloat(value));
            }
        }

        return new(StringTag, value);
    }

    /// <summary>Recognizes the permitted spelling variants of null.</summary>
    private static bool IsNull(string value) => value is "" or "~" or "null" or "Null" or "NULL";

    /// <summary>Recognizes the permitted spelling variants of a Boolean.</summary>
    private static bool IsBoolean(string value) => value is "true" or "True" or "TRUE" or "false" or "False" or "FALSE";

    /// <summary>Recognizes the supported numeric spellings and special floating-point values.</summary>
    private static bool IsFloat(string value)
    {
        var unsigned = value.AsSpan();
        if (unsigned.Length != 0 && unsigned[0] is '+' or '-')
        {
            unsigned = unsigned[1..];
        }

        return unsigned is ".inf" or ".Inf" or ".INF"
            || value is ".nan" or ".NaN" or ".NAN"
            || FloatPattern().IsMatch(value);
    }

    /// <summary>Converts normal-sized octal and hexadecimal integers into exact decimal comparison values.</summary>
    private static string NormalizeInteger(string value)
    {
        if (value.StartsWith("0x", StringComparison.Ordinal) || value.StartsWith("0o", StringComparison.Ordinal))
        {
            var digits = value.AsSpan(2).TrimStart('0');
            if (digits.IsEmpty)
            {
                return "0";
            }

            // Bound conversion work on very large explicit keys while still checking equal spellings.
            if (digits.Length > MaximumConvertedDigits)
            {
                return string.Concat(value.AsSpan(0, 2), digits).ToLowerInvariant();
            }

            if (value[1] == 'x')
            {
                // A leading zero keeps the hexadecimal value unsigned.
                var unsigned = string.Concat("0", digits);
                return BigInteger.Parse(unsigned, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
                    .ToString(CultureInfo.InvariantCulture);
            }

            var octal = BigInteger.Zero;
            foreach (var digit in digits)
            {
                octal = (octal << 3) + (digit - '0');
            }

            return octal.ToString(CultureInfo.InvariantCulture);
        }

        var decimalDigits = value.AsSpan().TrimStart('+').TrimStart('-').TrimStart('0');
        return decimalDigits.IsEmpty
            ? "0"
            : value[0] == '-' ? string.Concat("-", decimalDigits) : decimalDigits.ToString();
    }

    /// <summary>Normalizes finite values with exact decimal digits and an exponent to avoid rounding distinct keys.</summary>
    private static string NormalizeFloat(string value)
    {
        var start = value[0] is '-' or '+' ? 1 : 0;
        if (value.AsSpan(start).Equals(".inf", StringComparison.OrdinalIgnoreCase))
        {
            return value[0] == '-' ? "-.inf" : ".inf";
        }

        if (value.Equals(".nan", StringComparison.OrdinalIgnoreCase))
        {
            return ".nan";
        }

        var exponentIndex = value.AsSpan().IndexOfAny('e', 'E');
        var endOfSignificand = exponentIndex == -1 ? value.Length : exponentIndex;
        var significand = value[start..endOfSignificand];
        var decimalPoint = significand.IndexOf('.');
        var decimalPlaces = decimalPoint == -1 ? 0 : significand.Length - decimalPoint - 1;
        var significantDigits = significand.Replace(".", string.Empty, StringComparison.Ordinal).AsSpan().TrimStart('0');
        if (significantDigits.IsEmpty)
        {
            return "0";
        }

        var exponent = BigInteger.Zero;
        if (exponentIndex != -1)
        {
            var exponentText = value.AsSpan(exponentIndex + 1);
            var exponentDigits = exponentText.TrimStart('+').TrimStart('-').TrimStart('0');
            if (exponentDigits.Length > MaximumConvertedDigits)
            {
                return value;
            }

            if (!exponentDigits.IsEmpty)
            {
                exponent = BigInteger.Parse(exponentDigits, NumberStyles.None, CultureInfo.InvariantCulture);
                if (exponentText[0] == '-')
                {
                    exponent = -exponent;
                }
            }
        }

        var normalizedDigits = significantDigits.TrimEnd('0');
        exponent += significantDigits.Length - normalizedDigits.Length - decimalPlaces;
        return string.Concat(
            value[0] == '-' ? "-" : string.Empty,
            normalizedDigits,
            "e",
            exponent.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Creates the integer grammar from the YAML 1.2 core schema.</summary>
    [GeneratedRegex(@"\A(?:[-+]?[0-9]+|0o[0-7]+|0x[0-9a-fA-F]+)\z", ScalarPatternOptions)]
    private static partial Regex IntegerPattern();

    /// <summary>Creates the finite floating-point grammar from the YAML 1.2 core schema.</summary>
    [GeneratedRegex(@"\A[-+]?(?:\.[0-9]+|[0-9]+(?:\.[0-9]*)?)(?:[eE][-+]?[0-9]+)?\z", ScalarPatternOptions)]
    private static partial Regex FloatPattern();

    /// <summary>Holds the resolved tag, its comparison value, and any validation error.</summary>
    /// <param name="Tag">The resolved YAML tag.</param>
    /// <param name="Content">The key comparison value.</param>
    /// <param name="Error">A message when the node does not satisfy its explicit core tag.</param>
    internal readonly record struct Identity(string Tag, string Content, string? Error = null);
}
