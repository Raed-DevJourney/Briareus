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
            Assert.False(Find(guide, "HelpSections").IsEnabled);
            Assert.Contains("No matching guide", Find(guide, "HelpEmptyState").Name, StringComparison.Ordinal);

            Find(guide, "HelpSearch").Patterns.Value.Pattern.SetValue(string.Empty);
            WaitFor(() => TopicNames(topics).Length == GeneralTopics.Length + tools.Length, "Clearing the search listed every topic again");

            Find(guide, "HelpClose").AsButton().Invoke();
            WaitFor(() => TryFindGuide(window) is null, "The guide closed");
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

    /// <summary>Ctrl+F from the document focuses topic search; closed-list arrows can select successive sections.</summary>
    [DesktopFact]
    public void Guide_KeyboardSearchAndSectionNavigationWork()
    {
        WithApp((window, _) =>
        {
            Find(window, "AppHelpButton").AsButton().Invoke();
            var guide = FindGuide(window);
            guide.AsWindow().SetForeground();
            var reader = Find(guide, "HelpReader");
            Find(guide, "HelpSearch").Focus();
            reader.Focus();
            WaitFor(() => window.Automation.FocusedElement()?.Properties.ProcessId.Value == window.Properties.ProcessId.Value,
                "The guide received keyboard focus before sending its shortcut");
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_F);
            WaitFor(() => Find(guide, "HelpSearch").Properties.HasKeyboardFocus.Value, "Ctrl+F focused topic search instead of native Find");

            var sections = Find(guide, "HelpSections").AsComboBox();
            sections.Focus();
            Keyboard.Type(VirtualKeyShort.DOWN);
            WaitFor(() => sections.SelectedItem?.Name == "The Briareus window", "The first section remained selected");
            Keyboard.Type(VirtualKeyShort.DOWN);
            WaitFor(() => sections.SelectedItem?.Name == "Open the guide", "The next arrow selected the next section");
        });
    }

    /// <summary>Choosing an already-selected section scrolls back to it after reading elsewhere.</summary>
    [DesktopFact]
    public void Guide_RevisitsSelectedSection()
    {
        WithApp((window, _) =>
        {
            Find(window, "AppHelpButton").AsButton().Invoke();
            var guide = FindGuide(window);
            var sections = Find(guide, "HelpSections").AsComboBox();
            var scroll = Find(guide, "HelpReader").Patterns.Scroll.Pattern;
            sections.Select("Saving your work");
            WaitFor(() => scroll.VerticalScrollPercent.Value > 0, "The guide scrolled to its last section");
            scroll.SetScrollPercent(-1, 0);
            WaitFor(() => scroll.VerticalScrollPercent.Value == 0, "The reader scrolled back to the top");
            sections.Focus();
            sections.Expand();
            Keyboard.Type(VirtualKeyShort.RETURN);

            WaitFor(() => scroll.VerticalScrollPercent.Value > 0, "Reselecting the same section jumped back to it");
        });
    }

    /// <summary>Dismissing the section list must preserve the reading position rather than jumping to its current selection.</summary>
    [DesktopFact]
    public void Guide_CancellingSectionChoiceKeepsReadingPosition()
    {
        WithApp((window, _) =>
        {
            Find(window, "AppHelpButton").AsButton().Invoke();
            var guide = FindGuide(window);
            var sections = Find(guide, "HelpSections").AsComboBox();
            var scroll = Find(guide, "HelpReader").Patterns.Scroll.Pattern;
            sections.Select("Saving your work");
            WaitFor(() => scroll.VerticalScrollPercent.Value > 0, "The last section was selected");
            scroll.SetScrollPercent(-1, 0);
            WaitFor(() => scroll.VerticalScrollPercent.Value == 0, "The reader moved away from the selected section");
            sections.Focus();
            sections.Expand();
            Keyboard.Type(VirtualKeyShort.ESCAPE);

            WaitFor(() => sections.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value == ExpandCollapseState.Collapsed,
                "Escape cancelled the section choice");
            Assert.Equal(0, scroll.VerticalScrollPercent.Value);
            Assert.NotNull(TryFindGuide(window));
        });
    }

    /// <summary>Context help reaches the shell from a real focused WebView2 editor, not just native controls.</summary>
    [DesktopFact]
    public void F1_FromMarkdownBrowserOpensContextGuide()
    {
        WithApp((window, _) =>
        {
            SelectTool(window, "Markdown Editor");
            Retry.WhileFalse(() => Find(window, "MarkdownStatus").Name == "Ready to write.",
                TimeSpan.FromSeconds(30), throwOnTimeout: true);
            window.SetForeground();
            var editor = Find(window, "MarkdownBrowser").FindFirstDescendant(condition => condition.ByName("Formatted Markdown editor"));
            Assert.NotNull(editor);
            editor.Focus();
            WaitFor(() => editor.Properties.HasKeyboardFocus.Value, "The embedded Markdown editor received keyboard focus");
            Keyboard.Type(VirtualKeyShort.F1);
            var guide = FindGuide(window);

            WaitFor(() => Find(guide, "HelpTopics").AsListBox().SelectedItem?.Name == "Markdown Editor",
                "F1 inside WebView2 opened its tool guide");
        });
    }

    /// <summary>Reopens a minimized independent guide and closes it when the shell closes.</summary>
    [DesktopFact]
    public void AppHelp_RestoresMinimizedGuide()
    {
        WithApp((window, _) =>
        {
            Find(window, "AppHelpButton").AsButton().Invoke();
            var guide = FindGuide(window).AsWindow();
            guide.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Minimized);
            Find(window, "AppHelpButton").AsButton().Invoke();

            WaitFor(() => guide.Patterns.Window.Pattern.WindowVisualState.Value == WindowVisualState.Normal,
                "App help restored the minimized guide");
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
            guide = Retry.WhileNull(() => TryFindGuide(window),
                TimeSpan.FromSeconds(3), throwOnTimeout: false, ignoreException: true).Result;
        }

        Assert.True(guide is not null, "F1 opened the guide.");
        return guide;
    }

    /// <summary>Finds the guide window, which the shell owns.</summary>
    private static AutomationElement FindGuide(Window window)
    {
        var guide = Retry.WhileNull(() => TryFindGuide(window),
            TimeSpan.FromSeconds(10), throwOnTimeout: true, ignoreException: true, timeoutMessage: "The guide window did not open.").Result;
        Assert.NotNull(guide);
        return guide;
    }

    /// <summary>Finds only this test process's independent guide window, never another user's instance.</summary>
    private static AutomationElement? TryFindGuide(Window window) =>
        window.Automation.GetDesktop().FindFirstChild(condition =>
            condition.ByAutomationId("BriareusHelp").And(condition.ByProcessId(window.Properties.ProcessId.Value)));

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
