using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.UIA3;
using Xunit;

namespace Briareus.UiTests;

/// <summary>Runs a desktop test against an isolated instance of the packaged application.</summary>
internal static class DesktopTestWindow
{
    /// <summary>Opens Briareus and closes the test instance after the workflow completes.</summary>
    /// <param name="check">The workflow to exercise using this instance and its scratch folder.</param>
    /// <param name="discardUnsavedChanges">Ends the isolated app process without opening its save confirmation.</param>
    internal static void WithApp(Action<Window, string> check, bool discardUnsavedChanges = false)
    {
        using var automation = new UIA3Automation();
        using var app = Application.Launch(DesktopFactAttribute.ExecutablePath!);
        var directory = Directory.CreateTempSubdirectory("BriareusUi-");
        try
        {
            var window = Retry.WhileNull(() =>
            {
                var candidate = app.GetMainWindow(automation, TimeSpan.FromMilliseconds(250));
                return candidate?.Properties.AutomationId.ValueOrDefault == "BriareusShell" ? candidate : null;
            }, TimeSpan.FromSeconds(35), throwOnTimeout: true, ignoreException: true,
                timeoutMessage: "Briareus did not open its tool window.").Result;
            Assert.NotNull(window);
            check(window, directory.FullName);
        }
        finally
        {
            if (discardUnsavedChanges && !app.HasExited)
            {
                app.Kill();
            }
            else
            {
                app.Close();
            }

            directory.Delete(recursive: true);
        }
    }

    /// <summary>Finds a visible native control by its stable UI Automation identifier.</summary>
    internal static AutomationElement Find(AutomationElement window, string automationId)
    {
        var element = Retry.WhileNull(() => window.FindFirstDescendant(condition => condition.ByAutomationId(automationId)),
            TimeSpan.FromSeconds(10), throwOnTimeout: true, timeoutMessage: $"Missing UI element {automationId}.").Result;
        Assert.NotNull(element);
        return element;
    }

    /// <summary>Activates a sidebar tool after the shell finishes opening its default workspace.</summary>
    internal static void SelectTool(Window window, string name)
    {
        Find(window, "JsonToSchemaTab");
        var tools = Find(window, "InstalledTools").AsListBox();
        var tool = Assert.Single(tools.Items, item => item.Name == name);
        tool.Select();
        WaitFor(() => tool.IsSelected, $"The sidebar selected {name}.");
    }

    /// <summary>Waits for a visible workflow state and describes the expected state on failure.</summary>
    internal static void WaitFor(Func<bool> condition, string expectation) =>
        Retry.WhileFalse(condition, TimeSpan.FromSeconds(10), throwOnTimeout: true, timeoutMessage: expectation);
}
