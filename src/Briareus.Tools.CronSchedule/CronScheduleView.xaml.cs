using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Briareus.Tools.CronSchedule;

/// <summary>Provides the native schedule builder and expression explainer.</summary>
public partial class CronScheduleView : UserControl
{
    private static readonly PresetDefinition[] Presets =
    [
        new("Custom", null),
        new("Every 15 minutes", "*/15 * * * *"),
        new("Hourly on the hour", "0 * * * *"),
        new("Daily at 09:00", "0 9 * * *"),
        new("Weekdays at 09:00", "0 9 * * mon-fri"),
        new("Mondays at 09:00", "0 9 * * mon"),
        new("Weekends at 09:00", "0 9 * * sun,sat"),
        new("First of the month at 09:00", "0 9 1 * *"),
        new("January 1 at midnight", "0 0 1 jan *")
    ];

    private readonly TextBox[] builderFields;
    private bool applyingPreset = true;

    /// <summary>Initializes five named fields with a daily starter schedule.</summary>
    public CronScheduleView()
    {
        InitializeComponent();
        builderFields = [Minute, Hour, DayOfMonth, Month, DayOfWeek];
        foreach (var field in builderFields)
        {
            field.MaxLength = CronScheduleParser.MaximumFieldLength + 1;
        }

        ExplainInput.MaxLength = CronScheduleParser.MaximumExpressionLength + 1;
        Preset.ItemsSource = Presets;
        applyingPreset = false;
        Preset.SelectedIndex = 3;
        RefreshExplanation();
    }

    /// <summary>Applies all five fields from the selected preset as one change.</summary>
    private void OnPresetChanged(object sender, SelectionChangedEventArgs args)
    {
        if (applyingPreset || Preset.SelectedItem is not PresetDefinition { Expression: { } expression })
        {
            return;
        }

        applyingPreset = true;
        var values = expression.Split(' ');
        for (var index = 0; index < builderFields.Length; index++)
        {
            builderFields[index].Text = values[index];
        }

        applyingPreset = false;
        RefreshBuilder();
    }

    /// <summary>Updates generated output without replacing any builder field the user is editing.</summary>
    private void OnBuilderFieldChanged(object sender, TextChangedEventArgs args)
    {
        if (applyingPreset)
        {
            return;
        }

        Preset.SelectedIndex = 0;
        RefreshBuilder();
    }

    /// <summary>Displays the current expression, explanation, and any field feedback.</summary>
    private void RefreshBuilder()
    {
        var analysis = CronScheduleParser.AnalyzeFields(builderFields.Select(field => field.Text).ToArray());
        BuildResult.Text = analysis.Expression ?? string.Empty;
        BuildExplanation.Text = analysis.Explanation ?? string.Empty;
        CopyExpression.IsEnabled = ExplainGenerated.IsEnabled = analysis.Expression is not null;
        ShowStatus(BuildStatus, analysis.Error ?? analysis.Warning, analysis.Error is not null);
    }

    /// <summary>Copies the validated schedule and announces its clipboard status.</summary>
    private void OnCopyExpression(object sender, RoutedEventArgs args)
    {
        try
        {
            Clipboard.SetText(BuildResult.Text);
            ShowStatus(BuildStatus, "Copied the cron expression to the clipboard.");
        }
        catch (ExternalException)
        {
            ShowStatus(BuildStatus, "The clipboard is busy. Try copying again.", isError: true);
        }
    }

    /// <summary>Sends the generated expression to the separate explanation view.</summary>
    private void OnExplainGenerated(object sender, RoutedEventArgs args)
    {
        ExplainInput.Text = BuildResult.Text;
        WorkspaceTabs.SelectedItem = ExplainTab;
        ExplainInput.Focus();
    }

    /// <summary>Parses new pasted or typed expressions as the user edits them.</summary>
    private void OnExplainTextChanged(object sender, TextChangedEventArgs args)
    {
        if (ExplainResult is not null)
        {
            RefreshExplanation();
        }
    }

    /// <summary>Shows English output for valid input and replaces stale output for invalid input.</summary>
    private void RefreshExplanation()
    {
        var source = ExplainInput.Text;
        if (string.IsNullOrWhiteSpace(source))
        {
            ExplainResult.Clear();
            ShowStatus(ExplainStatus, "Enter a cron expression to explain it.");
            return;
        }

        var analysis = CronScheduleParser.Analyze(source);
        ExplainResult.Text = analysis.Explanation ?? string.Empty;
        ShowStatus(ExplainStatus, analysis.Error ?? analysis.Warning ?? "Valid Unix cron expression.", analysis.Error is not null);
    }

    /// <summary>Styles and announces a change to the current workflow status.</summary>
    private static void ShowStatus(TextBlock status, string? message, bool isError = false)
    {
        status.SetResourceReference(ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        status.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        var text = message ?? string.Empty;
        if (status.Text != text)
        {
            status.Text = text;
            UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>Pairs a named builder preset with its five-field schedule.</summary>
    /// <param name="Name">The visible preset name.</param>
    /// <param name="Expression">The preset schedule, or null for custom fields.</param>
    private sealed record PresetDefinition(string Name, string? Expression);
}
