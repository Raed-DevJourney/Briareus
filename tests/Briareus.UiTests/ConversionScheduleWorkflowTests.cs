using FlaUI.Core.AutomationElements;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Checks the packaged measurement and scheduling tools through Windows UI Automation.</summary>
[Collection("Briareus desktop")]
public sealed class ConversionScheduleWorkflowTests
{
    /// <summary>Checks an offset conversion, direction swap, and physically invalid temperature.</summary>
    [DesktopFact]
    public void UnitConverter_ConvertsSwapsAndValidatesTemperature()
    {
        WithApp((window, _) =>
        {
            SelectTool(window, "Unit Converter");
            Find(window, "UnitCategory").AsComboBox().Select("Temperature");
            var input = Find(window, "UnitSourceValue").Patterns.Value.Pattern;
            var output = Find(window, "UnitResult").Patterns.Value.Pattern;
            input.SetValue("100");
            WaitFor(() => output.Value.Value == "212", "100 degrees Celsius converted to 212 degrees Fahrenheit.");
            Assert.True(output.IsReadOnly.Value);

            Find(window, "UnitSwap").AsButton().Invoke();
            WaitFor(() => input.Value.Value == "212" && output.Value.Value == "100",
                "Swap used the converted value as the input in the opposite direction.");

            input.SetValue("-500");
            WaitFor(() => Find(window, "UnitStatus").Name.Contains("absolute zero", StringComparison.OrdinalIgnoreCase),
                "The converter displayed an error below absolute zero.");
            Assert.False(Find(window, "UnitCopy").IsEnabled);
        });
    }

    /// <summary>Builds a schedule and checks an explanation and a field-specific validation error.</summary>
    [DesktopFact]
    public void CronSchedule_BuildsAndExplainsFiveFieldExpressions()
    {
        WithApp((window, _) =>
        {
            SelectTool(window, "Cron Schedule");
            Assert.True(Find(window, "CronBuildTab").AsTabItem().IsSelected);
            var expression = Find(window, "CronExpressionOutput").Patterns.Value.Pattern;
            Assert.Equal("0 9 * * *", expression.Value.Value);
            Assert.True(expression.IsReadOnly.Value);
            Find(window, "CronMinute").Patterns.Value.Pattern.SetValue("15");
            WaitFor(() => expression.Value.Value == "15 9 * * *", "The edited schedule produced a new cron expression.");

            Find(window, "CronExplainGenerated").AsButton().Invoke();
            WaitFor(() => Find(window, "CronExplainTab").AsTabItem().IsSelected,
                "Explain opened the second tab with the generated expression.");
            var input = Find(window, "CronExpressionInput").Patterns.Value.Pattern;
            Assert.Equal("15 9 * * *", input.Value.Value);
            input.SetValue("30 4 1,15 * FRI");
            var explanation = Find(window, "CronExplanationOutput").Patterns.Value.Pattern;
            WaitFor(() => explanation.Value.Value.Contains("Friday", StringComparison.OrdinalIgnoreCase) &&
                explanation.Value.Value.Contains(" or ", StringComparison.OrdinalIgnoreCase),
                "The description explained the alternate day-of-month and weekday conditions.");

            input.SetValue("61 * * * *");
            WaitFor(() => Find(window, "CronExplainStatus").Name.Contains("minute", StringComparison.OrdinalIgnoreCase),
                "The invalid expression identified the minute field.");
        });
    }
}
