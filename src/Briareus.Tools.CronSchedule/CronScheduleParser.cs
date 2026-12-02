using System.Globalization;

namespace Briareus.Tools.CronSchedule;

/// <summary>Holds a validated cron expression and English description, or its validation message.</summary>
/// <param name="Expression">The whitespace-normalized expression, or null for an invalid schedule.</param>
/// <param name="Explanation">The English description of the schedule.</param>
/// <param name="Error">The syntax validation message, when present.</param>
/// <param name="Warning">A scheduling issue with an otherwise valid expression.</param>
internal sealed record CronScheduleAnalysis(string? Expression, string? Explanation, string? Error, string? Warning = null);

/// <summary>Parses five-field Unix cron expressions and describes their matching rules.</summary>
internal static class CronScheduleParser
{
    /// <summary>Gets the supported length of a pasted expression.</summary>
    internal const int MaximumExpressionLength = 1024;

    /// <summary>Gets the supported length of each field in the schedule builder.</summary>
    internal const int MaximumFieldLength = 203;

    private static readonly DateTimeFormatInfo EnglishCalendar = DateTimeFormatInfo.InvariantInfo;
    private static readonly CronFieldDefinition[] Fields =
    [
        new("Minute", 0, 59),
        new("Hour", 0, 23),
        new("Day of month", 1, 31),
        new("Month", 1, 12, EnglishCalendar.AbbreviatedMonthNames),
        new("Day of week", 0, 7, EnglishCalendar.AbbreviatedDayNames)
    ];

    /// <summary>Validates and explains a five-field schedule or a conventional cron shortcut.</summary>
    internal static CronScheduleAnalysis Analyze(string source)
    {
        if (source.Length > MaximumExpressionLength)
        {
            return Invalid($"Use up to {MaximumExpressionLength} characters for the cron expression.");
        }

        var expression = source.Trim();
        if (expression.Contains('\n') || expression.Contains('\r'))
        {
            return Invalid("Enter one cron expression on a single line.");
        }

        if (expression.StartsWith('@'))
        {
            return AnalyzeShortcut(expression);
        }

        var fields = expression.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != Fields.Length)
        {
            return Invalid("Enter five fields in this order: minute, hour, day of month, month, and day of week.");
        }

        return AnalyzeFields(fields);
    }

    /// <summary>Validates and explains the builder fields without letting an empty field shift the positions.</summary>
    internal static CronScheduleAnalysis AnalyzeFields(IReadOnlyList<string> fields)
    {
        if (fields.Count != Fields.Length)
        {
            return Invalid("Provide all five schedule fields.");
        }

        var parsed = new CronField[Fields.Length];
        var normalized = new string[Fields.Length];
        for (var index = 0; index < Fields.Length; index++)
        {
            var field = fields[index].Trim();
            var definition = Fields[index];
            if (field.Length == 0 || field.Length > MaximumFieldLength)
            {
                return Invalid($"Field {index + 1} · {definition.Name}: Enter a value up to {MaximumFieldLength} characters. Use * for any.");
            }

            if (!CronField.TryParse(field, definition, out var parsedField, out var error))
            {
                return Invalid($"Field {index + 1} · {definition.Name}: {error}");
            }

            parsed[index] = parsedField;
            normalized[index] = field.ToLowerInvariant();
        }

        return Describe(string.Join(' ', normalized), parsed);
    }

    /// <summary>Explains shortcuts with the same rules as their explicit calendar expressions.</summary>
    private static CronScheduleAnalysis AnalyzeShortcut(string shortcut)
    {
        if (shortcut == "@reboot")
        {
            return new(shortcut, "Once at system startup.", null);
        }

        var equivalent = shortcut switch
        {
            "@hourly" => "0 * * * *",
            "@daily" or "@midnight" => "0 0 * * *",
            "@weekly" => "0 0 * * 0",
            "@monthly" => "0 0 1 * *",
            "@yearly" or "@annually" => "0 0 1 1 *",
            _ => null
        };

        if (equivalent is null)
        {
            return Invalid("Use a supported shortcut such as @hourly, @daily, @weekly, @monthly, @yearly, or @reboot by itself.");
        }

        var analysis = Analyze(equivalent);
        return new(shortcut, $"{analysis.Explanation} Equivalent expression: {equivalent}", null, analysis.Warning);
    }

    /// <summary>Combines the clock, date and month matches using the Unix cron day rule.</summary>
    private static CronScheduleAnalysis Describe(string expression, CronField[] fields)
    {
        var minute = fields[0];
        var hour = fields[1];
        var dayOfMonth = fields[2];
        var month = fields[3];
        var dayOfWeek = fields[4];
        var requireBothDays = dayOfMonth.StartsWithWildcard || dayOfWeek.StartsWithWildcard;
        var date = DescribeDate(dayOfMonth, dayOfWeek, requireBothDays);
        var months = month.MatchesAll ? "" : $" in {JoinOptions(month.Values.Select(EnglishCalendar.GetMonthName))}";

        var canMatchDayOfMonth = month.Values.Any(selectedMonth => dayOfMonth.Values[0] <= DateTime.DaysInMonth(2000, selectedMonth));
        var warning = requireBothDays && !canMatchDayOfMonth ? "No calendar date matches the selected day and month." : null;
        return new(expression, $"{DescribeTime(minute, hour)}{months} {date}.", null, warning);
    }

    /// <summary>Describes exact times directly and minute selections within their matching hour.</summary>
    private static string DescribeTime(CronField minute, CronField hour)
    {
        if (minute.Values.Length == 1 && !hour.MatchesAll)
        {
            return $"At {JoinOptions(hour.Values.Select(value => FormattableString.Invariant($"{value:00}:{minute.Values[0]:00}")))}";
        }

        var hourSummary = hour.MatchesAll ? "of every hour"
            : $"during the {JoinOptions(hour.Values.Select(value => FormattableString.Invariant($"{value:00}:00")))} {(hour.Values.Length == 1 ? "hour" : "hours")}";

        if (minute.MatchesAll)
        {
            return hour.MatchesAll ? "Every minute" : $"Every minute {hourSummary}";
        }

        if (minute.Values is [0] && hour.MatchesAll)
        {
            return "At the start of every hour";
        }

        if (hour.MatchesAll && minute.TryGetWildcardStep(out var step))
        {
            return $"Every {step} minutes within each hour (at {JoinOptions(minute.Values.Select(value => FormattableString.Invariant($":{value:00}")))})";
        }

        var minuteLabel = minute.Values.Length == 1 ? "minute" : "minutes";
        return $"At {minuteLabel} {JoinOptions(minute.Values.Select(FormatNumber))} {hourSummary}";
    }

    /// <summary>Applies AND when either day starts with a wildcard and OR otherwise.</summary>
    private static string DescribeDate(CronField dayOfMonth, CronField dayOfWeek, bool requireBothDays)
    {
        var date = JoinOptions(dayOfMonth.Values.Select(FormatNumber));
        var weekdays = JoinOptions(dayOfWeek.Values.Select(value => EnglishCalendar.GetDayName((DayOfWeek)value)));
        var dayLabel = dayOfMonth.Values.Length == 1 ? "day" : "days";
        if (!requireBothDays)
        {
            return dayOfMonth.MatchesAll || dayOfWeek.MatchesAll ? "every day"
                : $"when either the day of the month is {date}, or the weekday is {weekdays}";
        }

        if (dayOfMonth.MatchesAll)
        {
            return dayOfWeek.MatchesAll ? "every day" : $"on {weekdays}";
        }

        return dayOfWeek.MatchesAll ? $"on {dayLabel} {date} of the month"
            : $"on {dayLabel} {date} of the month only when the weekday is {weekdays}";
    }

    /// <summary>Formats a cron field value with invariant decimal digits.</summary>
    private static string FormatNumber(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formats alternatives as an English list.</summary>
    private static string JoinOptions(IEnumerable<string> options)
    {
        var values = options.ToArray();
        return values.Length switch
        {
            1 => values[0],
            2 => $"{values[0]} or {values[1]}",
            _ => $"{string.Join(", ", values[..^1])}, or {values[^1]}"
        };
    }

    /// <summary>Creates a syntax failure without returning a usable expression.</summary>
    private static CronScheduleAnalysis Invalid(string error) => new(null, null, error);
}
