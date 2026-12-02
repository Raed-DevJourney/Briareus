using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Exercises the guide window: its topics, search, section list, and context help from a tool.</summary>
[Collection("Briareus desktop")]
public sealed class HelpGuideWorkflowTests
{
    private static readonly string[] GeneralTopics =
        ["Getting started", "Keyboard and accessibility", "Files and privacy", "Installing plug-ins", "Troubleshooting"];

    /// <summary>Opens the overview, lists a guide for every installed tool, and narrows the list by searching.</summary>
    [DesktopFact]
    public void AppHelp_ListsAGuideForEveryToolAndSearchesThem()
    {
        WithApp((window, _) =>
        {
            var tools = Find(window, "InstalledTools").AsListBox().Items.Select(item => item.Name).ToArray();
            Find(window, "AppHelpButton").AsButton().Invoke();
            var guide = FindGuide(window);

            var topics = Find(guide, "HelpTopics").AsListBox();
            WaitFor(() => topics.SelectedItem?.Name == "Getting started", "The guide opened at the overview");
            Assert.Equal(GeneralTopics.Concat(tools), TopicNames(topics));
            Assert.Contains("Tools included with Briareus", ReadGuideText(guide), StringComparison.Ordinal);

            Find(guide, "HelpSearch").Patterns.Value.Pattern.SetValue("passphrase");
            var status = Find(guide, "HelpSearchStatus");
            WaitFor(() => status.Name.Contains("mention", StringComparison.Ordinal), "The search result was announced");
            Assert.Contains("Hashing & Encryption", TopicNames(topics));
            Assert.DoesNotContain("Cron Schedule", TopicNames(topics));

            Find(guide, "HelpSearch").Patterns.Value.Pattern.SetValue("no-such-word-anywhere");
            WaitFor(() => status.Name.StartsWith("No topic mentions", StringComparison.Ordinal), "An empty search explained itself");
            Assert.Empty(TopicNames(topics));

            Find(guide, "HelpSearch").Patterns.Value.Pattern.SetValue(string.Empty);
            WaitFor(() => TopicNames(topics).Length == GeneralTopics.Length + tools.Length, "Clearing the search listed every topic again");

            Find(guide, "HelpClose").AsButton().Invoke();
            WaitFor(() => window.FindFirstDescendant(condition => condition.ByAutomationId("BriareusHelp")) is null, "The guide closed");
            Assert.True(Find(window, "InstalledTools").IsEnabled);
        });
    }

    /// <summary>Opens the guide for the tool in use when F1 is pressed, and jumps to one of its sections.</summary>
    [DesktopFact]
    public void F1_OpensTheGuideForTheCurrentTool()
    {
        WithApp((window, _) =>
        {
            SelectTool(window, "JWT Viewer");
            var guide = PressF1(window);

            var topics = Find(guide, "HelpTopics").AsListBox();
            WaitFor(() => topics.SelectedItem?.Name == "JWT Viewer", "F1 opened the guide for the selected tool");
            var text = ReadGuideText(guide);
            Assert.Contains("Decoding is not verifying", text, StringComparison.Ordinal);
            Assert.DoesNotContain("**", text, StringComparison.Ordinal);

            var sections = Find(guide, "HelpSections").AsComboBox();
            sections.Expand();
            var names = sections.Items.Select(item => item.Name).ToArray();
            sections.Collapse();
            Assert.Equal(["When to use it", "Quick start", "Read the result", "Reading times in claims", "Limits", "Privacy and safety", "Troubleshooting"], names);

            // The guide is not modal: the tool behind it stays usable while the guide is open.
            Assert.True(Find(window, "InstalledTools").IsEnabled);
            SelectTool(window, "Unit Converter");
            Find(window, "AppHelpButton").AsButton().Invoke();
            WaitFor(() => topics.SelectedItem?.Name == "Getting started", "The same guide window moved to the overview");
        });
    }

    /// <summary>Presses F1 in the main window and returns the guide it opens.</summary>
    /// <remarks>
    /// A real key press reaches the application only while its window is in the foreground, and Windows may
    /// refuse a foreground request when another program is in use. The key is therefore sent again, a few
    /// times, until the guide appears.
    /// </remarks>
    private static AutomationElement PressF1(Window window)
    {
        AutomationElement? guide = null;
        for (var attempt = 0; attempt < 4 && guide is null; attempt++)
        {
            window.SetForeground();
            Find(window, "InstalledTools").Focus();
            Keyboard.Type(VirtualKeyShort.F1);
            guide = Retry.WhileNull(() => window.FindFirstDescendant(condition => condition.ByAutomationId("BriareusHelp")),
                TimeSpan.FromSeconds(3), throwOnTimeout: false, ignoreException: true).Result;
        }

        Assert.True(guide is not null, "F1 opened the guide.");
        return guide;
    }

    /// <summary>Finds the guide window, which the shell owns.</summary>
    private static AutomationElement FindGuide(Window window)
    {
        var desktop = window.Automation.GetDesktop();
        var guide = Retry.WhileNull(() =>
            window.FindFirstDescendant(condition => condition.ByAutomationId("BriareusHelp"))
            ?? desktop.FindFirstChild(condition => condition.ByAutomationId("BriareusHelp")),
            TimeSpan.FromSeconds(10), throwOnTimeout: true, ignoreException: true, timeoutMessage: "The guide window did not open.").Result;
        Assert.NotNull(guide);
        return guide;
    }

    /// <summary>Lists the names of the topics currently shown, without their group headings.</summary>
    private static string[] TopicNames(ListBox topics) =>
        topics.FindAllDescendants(condition => condition.ByControlType(ControlType.ListItem)).Select(item => item.Name).ToArray();

    /// <summary>Reads the text of the guide being shown.</summary>
    private static string ReadGuideText(AutomationElement guide)
    {
        var reader = Find(guide, "HelpReader");
        var document = reader.Patterns.Text.IsSupported
            ? reader
            : reader.FindFirstDescendant(condition => condition.ByControlType(ControlType.Document));
        Assert.NotNull(document);
        return document.Patterns.Text.Pattern.DocumentRange.GetText(-1);
    }
}
