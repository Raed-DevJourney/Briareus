using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Briareus.Tools.CronSchedule;

/// <summary>Defines the numeric bounds and optional names accepted by a cron field.</summary>
/// <param name="Name">The displayed field name.</param>
/// <param name="Minimum">The lowest allowed value.</param>
/// <param name="Maximum">The highest allowed value.</param>
/// <param name="Names">Optional case-insensitive abbreviations indexed from the minimum.</param>
internal sealed record CronFieldDefinition(string Name, int Minimum, int Maximum, string[]? Names = null);

/// <summary>Stores a cron field's selected values and its leading wildcard flag.</summary>
/// <param name="Values">The selected values in numerical order with Sunday represented as zero.</param>
/// <param name="StartsWithWildcard">Whether the original field starts with an asterisk.</param>
/// <param name="MatchesAll">Whether the selected values cover the field.</param>
/// <param name="Expression">The original field text.</param>
internal sealed record CronField(int[] Values, bool StartsWithWildcard, bool MatchesAll, string Expression)
{
    /// <summary>Parses a comma-separated list of values, wildcards, ranges and optional steps.</summary>
    internal static bool TryParse(string source, CronFieldDefinition definition,
        [NotNullWhen(true)] out CronField? result, [NotNullWhen(false)] out string? error)
    {
        var selected = new SortedSet<int>();
        foreach (var part in source.AsSpan().Split(','))
        {
            error = AddPart(source.AsSpan()[part], definition, selected);
            if (error is not null)
            {
                result = null;
                return false;
            }
        }

        var isDayOfWeek = IsDayOfWeek(definition);
        if (isDayOfWeek && selected.Remove(7))
        {
            selected.Add(0);
        }

        var fullCount = definition.Maximum - definition.Minimum + (isDayOfWeek ? 0 : 1);
        result = new(selected.ToArray(), source.StartsWith('*'), selected.Count == fullCount, source);
        error = null;
        return true;
    }

    /// <summary>Recognizes a single wildcard step whose selected values recur within the field.</summary>
    internal bool TryGetWildcardStep(out int step)
    {
        step = 0;
        return Values.Length > 1 && Expression.StartsWith("*/", StringComparison.Ordinal) &&
            TryReadNumber(Expression.AsSpan(2), out step);
    }

    /// <summary>Adds the allowed values for one component, returning a validation message on failure.</summary>
    private static string? AddPart(ReadOnlySpan<char> part, CronFieldDefinition definition, SortedSet<int> selected)
    {
        if (part.IsEmpty)
        {
            return "Separate values with a single comma and omit trailing commas.";
        }

        var stepIndex = part.IndexOf('/');
        var term = stepIndex < 0 ? part : part[..stepIndex];
        var step = 1;
        if (stepIndex >= 0 && (!TryReadNumber(part[(stepIndex + 1)..], out step) || step < 1))
        {
            return "Use a positive whole number after / to set a step.";
        }

        var minimum = definition.Minimum;
        var maximum = definition.Maximum;
        if (!term.SequenceEqual("*"))
        {
            var separator = term.IndexOf('-');
            if (separator < 0)
            {
                if (stepIndex >= 0)
                {
                    return "Apply steps to * or a range, for example */5 or 10-30/5.";
                }

                if (!TryReadValue(term, definition, out minimum))
                {
                    return InvalidValue(definition);
                }

                maximum = minimum;
            }
            else if (!TryReadValue(term[..separator], definition, out minimum) ||
                     !TryReadValue(term[(separator + 1)..], definition, out maximum))
            {
                return InvalidValue(definition);
            }
            else if (minimum > maximum && maximum == 0 && IsDayOfWeek(definition))
            {
                maximum = 7;
            }
            else if (minimum > maximum)
            {
                return "Put the lower value first in a range. Use a list for values that wrap around.";
            }
        }

        // The subtraction-based condition also keeps large, valid step values from overflowing.
        for (var current = minimum; ; current += step)
        {
            selected.Add(current);
            if (step > maximum - current)
            {
                return null;
            }
        }
    }

    /// <summary>Reads either an allowed number or a documented three-letter abbreviation.</summary>
    private static bool TryReadValue(ReadOnlySpan<char> source, CronFieldDefinition definition, out int value)
    {
        if (TryReadNumber(source, out value))
        {
            return value >= definition.Minimum && value <= definition.Maximum;
        }

        if (source.Length == 3 && definition.Names is { } names)
        {
            for (var index = 0; index < names.Length; index++)
            {
                if (source.Equals(names[index], StringComparison.OrdinalIgnoreCase))
                {
                    value = definition.Minimum + index;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Reads a plain decimal integer in the cron expression syntax.</summary>
    private static bool TryReadNumber(ReadOnlySpan<char> source, out int value)
    {
        value = 0;
        return !source.IsEmpty && source.IndexOfAnyExceptInRange('0', '9') < 0 &&
            int.TryParse(source, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Identifies the weekday field, which reserves two values for Sunday.</summary>
    private static bool IsDayOfWeek(CronFieldDefinition definition) => definition is { Minimum: 0, Maximum: 7 };

    /// <summary>Formats the range and naming guidance for an invalid cron field value.</summary>
    private static string InvalidValue(CronFieldDefinition definition) => definition.Names is null
        ? $"Use a value from {definition.Minimum} to {definition.Maximum}, *, or a list or range."
        : $"Use a value from {definition.Minimum} to {definition.Maximum} or a three-letter name such as {definition.Names[0]}.";
}
