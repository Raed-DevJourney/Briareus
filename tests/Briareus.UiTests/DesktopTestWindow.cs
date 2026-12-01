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
    internal static void WithApp(Action<Window, string> check)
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
            app.Close();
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

    /// <summary>Waits for a visible workflow state and describes the expected state on failure.</summary>
    internal static void WaitFor(Func<bool> condition, string expectation) =>
        Retry.WhileFalse(condition, TimeSpan.FromSeconds(10), throwOnTimeout: true, timeoutMessage: expectation);
}
