using Briareus.Tools.CronSchedule;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies Unix cron parsing and the generated English descriptions.</summary>
public sealed class CronScheduleTests
{
    /// <summary>Explains a daily schedule and normalizes separating whitespace.</summary>
    [Fact]
    public void Analyze_DailyTimeUsesReadableClock()
    {
        var result = CronScheduleParser.Analyze("  0\t9  * * *\r\n");

        Assert.Equal("0 9 * * *", result.Expression);
        Assert.Equal("At 09:00 every day.", result.Explanation);
        Assert.Null(result.Error);
    }

    /// <summary>Explains steps within their field, avoiding a misleading continuous interval.</summary>
    [Fact]
    public void Analyze_MinuteStepsRestartWithEachHour()
    {
        var result = CronScheduleParser.Analyze("*/35 * * * *");

        Assert.Equal("Every 35 minutes within each hour (at :00 or :35) every day.", result.Explanation);
    }

    /// <summary>Explains named ranges, value lists, and their inclusive ends.</summary>
    [Fact]
    public void Analyze_UsesEnglishMonthAndDayNames()
    {
        var result = CronScheduleParser.Analyze("5,10-30/10 8,16 * JAN-MAR MON,WED");

        Assert.Equal("5,10-30/10 8,16 * jan-mar mon,wed", result.Expression);
        Assert.Contains("5, 10, 20, or 30", result.Explanation!);
        Assert.Contains("08:00 or 16:00", result.Explanation!);
        Assert.Contains("Monday or Wednesday", result.Explanation!);
        Assert.Contains("January, February, or March", result.Explanation!);
    }

    /// <summary>Shows the union of the two day fields when both start with a restricted value.</summary>
    [Fact]
    public void Analyze_UsesOrForTwoRestrictedDayFields()
    {
        var result = CronScheduleParser.Analyze("30 4 1,15 * FRI");

        Assert.Equal("At 04:30 when either the day of the month is 1 or 15, or the weekday is Friday.", result.Explanation);
    }

    /// <summary>Makes the month constraint apply to both alternatives in the description.</summary>
    [Fact]
    public void Analyze_DescribesMonthBeforeEitherDayCondition()
    {
        var result = CronScheduleParser.Analyze("30 4 1,15 JAN FRI");

        Assert.Equal("At 04:30 in January when either the day of the month is 1 or 15, or the weekday is Friday.",
            result.Explanation);
    }

    /// <summary>A leading wildcard uses intersection even when a step restricts the resulting days.</summary>
    [Theory]
    [InlineData("0 9 */15 * MON", "days 1, 16, or 31 of the month only when the weekday is Monday")]
    [InlineData("0 9 1 * */3", "day 1 of the month only when the weekday is Sunday, Wednesday, or Saturday")]
    [InlineData("0 9 */31,2 * MON", "days 1 or 2 of the month only when the weekday is Monday")]
    [InlineData("0 9 2,*/31 * MON", "either the day of the month is 1 or 2, or the weekday is Monday")]
    public void Analyze_PreservesLeadingWildcardSemantics(string source, string expected)
    {
        var result = CronScheduleParser.Analyze(source);

        Assert.Contains(expected, result.Explanation!);
    }

    /// <summary>Recognizes Sunday as zero, seven or its name, including at a range end.</summary>
    [Theory]
    [InlineData("0", "on Sunday.")]
    [InlineData("7", "on Sunday.")]
    [InlineData("Sun", "on Sunday.")]
    [InlineData("0,7,Sun", "on Sunday.")]
    [InlineData("fri-sun", "on Sunday, Friday, or Saturday.")]
    [InlineData("fri-7", "on Sunday, Friday, or Saturday.")]
    public void Analyze_RecognizesBothSundayValues(string day, string expected)
    {
        var result = CronScheduleParser.Analyze($"0 0 * * {day}");

        Assert.EndsWith(expected, result.Explanation!);
    }

    /// <summary>Describes standard shortcuts and gives their five-field expansions when available.</summary>
    [Theory]
    [InlineData("@hourly", "0 * * * *")]
    [InlineData("@daily", "0 0 * * *")]
    [InlineData("@midnight", "0 0 * * *")]
    [InlineData("@weekly", "0 0 * * 0")]
    [InlineData("@monthly", "0 0 1 * *")]
    [InlineData("@yearly", "0 0 1 1 *")]
    [InlineData("@annually", "0 0 1 1 *")]
    [InlineData("@reboot", "system startup")]
    public void Analyze_ExplainsCronShortcuts(string source, string expected)
    {
        var result = CronScheduleParser.Analyze(source);

        Assert.Equal(source, result.Expression);
        Assert.Contains(expected, result.Explanation!);
    }

    /// <summary>Reports the offending field and keeps syntax errors out of the generated result.</summary>
    [Theory]
    [InlineData("61 * * * *", "Field 1 · Minute")]
    [InlineData("0 24 * * *", "Field 2 · Hour")]
    [InlineData("0 0 0 * *", "Field 3 · Day of month")]
    [InlineData("0 0 * xyz *", "Field 4 · Month")]
    [InlineData("0 0 * * 8", "Field 5 · Day of week")]
    [InlineData("0 0 * * wed-mon", "lower value first")]
    [InlineData("0 0 * nov-feb *", "lower value first")]
    [InlineData("*/0 * * * *", "positive whole number")]
    [InlineData("1/2 * * * *", "Apply steps")]
    [InlineData("0,,15 * * * *", "single comma")]
    [InlineData("0, * * * *", "trailing commas")]
    [InlineData("0\0 * * * *", "Field 1 · Minute")]
    [InlineData("*/2\0 * * * *", "positive whole number")]
    [InlineData("١ * * * *", "Field 1 · Minute")]
    [InlineData("* * * *", "five fields")]
    [InlineData("* * * * * echo", "five fields")]
    [InlineData("* * * * *\n* * * * *", "single line")]
    [InlineData("@unknown", "supported shortcut")]
    public void Analyze_ProvidesAnActionableError(string source, string expected)
    {
        var result = CronScheduleParser.Analyze(source);

        Assert.Contains(expected, result.Error!);
        Assert.Null(result.Expression);
        Assert.Null(result.Explanation);
    }

    /// <summary>Warns only when neither day condition can match a real date.</summary>
    [Theory]
    [InlineData("0 0 31 feb *", true)]
    [InlineData("0 0 30 feb *", true)]
    [InlineData("0 0 29 feb *", false)]
    [InlineData("0 0 31 feb mon", false)]
    [InlineData("0 0 31 feb */2", true)]
    public void Analyze_DetectsImpossibleCalendarDates(string source, bool warn)
    {
        var result = CronScheduleParser.Analyze(source);

        Assert.Null(result.Error);
        Assert.Equal(warn, result.Warning is not null);
    }

    /// <summary>Keeps the location of an unfilled builder field.</summary>
    [Fact]
    public void AnalyzeFields_ReportsTheActualEmptyField()
    {
        var result = CronScheduleParser.AnalyzeFields(["0", "9", "", "*", "*"]);

        Assert.StartsWith("Field 3 · Day of month", result.Error!);
    }

    /// <summary>Bounds pasted and builder source lengths before analysis.</summary>
    [Fact]
    public void Analyze_RejectsOversizedInput()
    {
        var parsed = CronScheduleParser.Analyze(new string('0', CronScheduleParser.MaximumExpressionLength + 1));
        var built = CronScheduleParser.AnalyzeFields([new string('0', CronScheduleParser.MaximumFieldLength + 1), "9", "*", "*", "*"]);

        Assert.Contains("characters", parsed.Error!);
        Assert.StartsWith("Field 1 · Minute", built.Error!);
    }
}
