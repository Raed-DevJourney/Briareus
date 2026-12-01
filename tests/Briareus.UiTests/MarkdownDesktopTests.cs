using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Verifies that the packaged Markdown tool can start inside the Windows desktop shell.</summary>
[Collection("Briareus desktop")]
public sealed class MarkdownDesktopTests
{
    /// <summary>Opens the installed tool, checks the file commands, and confirms a new editor is ready.</summary>
    [DesktopFact]
    public void MarkdownEditor_OpensUntitledDocumentInDesktop()
    {
        WithApp((window, _) =>
        {
            var tools = Find(window, "InstalledTools").AsListBox();
            Assert.Single(tools.Items, item => item.Name == "Markdown Editor").Select();
            var status = Find(window, "MarkdownStatus");
            Retry.WhileFalse(() => status.Name == "Ready to write.", TimeSpan.FromSeconds(30), throwOnTimeout: true,
                timeoutMessage: "The Markdown web client did not connect to the desktop plugin.");

            Assert.Contains("Untitled.md", Find(window, "MarkdownFileName").Name, StringComparison.Ordinal);
            Assert.True(Find(window, "MarkdownNewButton").IsEnabled);
            Assert.True(Find(window, "MarkdownOpenButton").IsEnabled);
            Assert.NotNull(Find(window, "MarkdownSaveButton"));
            Assert.NotNull(Find(window, "MarkdownSaveAsButton"));
            Assert.NotNull(Find(window, "MarkdownWorkflowHelp"));
        });
    }
}
